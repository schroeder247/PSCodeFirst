# PSCodeFirst

Write a PowerShell binary module's views, type extensions and manifest in C#. There is no
`format.ps1xml`, no `types.ps1xml` and no hand-maintained `.psd1`.

> **Community project.** PSCodeFirst is an independent open-source project. It is not
> affiliated with, sponsored by or endorsed by Microsoft or the PowerShell team. It is MIT
> licensed, and it is experimental: version 0.x, so the API may change.

```csharp
[assembly: PSModule(Guid = "3f0b8f4e-6a52-4d8b-9a61-0c2f6c1d7e11", Author = "schroeder247")]

[PSTableView(IsDefault = true)]
[PSTableView("ByRegion", GroupBy = nameof(Region))]
[PSListView("Detail")]
[PSDefaultDisplayProperty(nameof(Name), nameof(Status))]
public sealed class ServerInfo
{
    [PSColumn(Order = 0, Width = 12)]            public string Name { get; init; }
    [PSColumn(Order = 1, Label = "State")]       public ServerStatus Status { get; init; }
    [PSColumn(Order = 2, Label = "CPU %", Format = "N1", Alignment = Alignment.Right)]
                                                 public double CpuPercent { get; init; }
    [PSColumn(View = "Detail")]                  public string Region { get; init; }
    [PSHiddenColumn]                             public string ApiToken { get; init; }
}

public sealed class ServerToolsModule : PSModuleDefinition { }   // the one line that wires it up
```

```text
PS> Get-ServerInfo

Name         State      CPU % Uptime
----         -----      ----- ------
web-01       Up          23.5 12d 04h
web-02       Degraded    91.2 0d 07h
db-01        Down         0.0 0d 00h
```

## What you get

| Piece | Replaces | How |
| --- | --- | --- |
| `[PSTableView]`, `[PSListView]`, `[PSWideView]`, `[PSColumn]`, `[PSHiddenColumn]` | `format.ps1xml` | Read from your assembly on `Import-Module` |
| `FormatBuilder` (override `ConfigureFormats`) | `format.ps1xml` for harder cases | Calculated columns, PSTypeName-only objects, views for types you don't own |
| `[PSDefaultDisplayProperty]`, `[PSAliasProperty]`, `TypeBuilder` | `types.ps1xml` | Registered with `Update-TypeData -TypeData` |
| `[assembly: PSModule]` plus the build targets | The `.psd1` | Generated after every build from your `[Cmdlet]` and `[Alias]` attributes, so exports can't drift |
| `PSModuleDefinition` | Nothing; it's new | Registers everything on import, removes it on `Remove-Module`, and doesn't duplicate on `-Force` reimport |

## Use it

PSCodeFirst is not on nuget.org yet. Until it is, build the package with `pwsh ./build.ps1`
(it goes to `artifacts/packages`) and add that folder as a local package source.

1. Reference the package. Your module already references the engine; keep that compile-only:
   ```xml
   <PackageReference Include="PSCodeFirst" Version="0.1.0" />
   <PackageReference Include="System.Management.Automation" Version="7.4.6" PrivateAssets="all" IncludeAssets="compile" />
   <PropertyGroup><CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies></PropertyGroup>
   ```
2. Add `[assembly: PSModule(Guid = "...")]` and one `public sealed class MyModule : PSModuleDefinition { }`.
3. Annotate your output types, then build. `bin/.../MyModule.psd1` is written next to the DLL and copied on `dotnet publish`.

### Builder examples

```csharp
protected override void ConfigureFormats(FormatBuilder formats)
{
    formats.Table<DiskInfo>("Default", t => t
        .Column(d => d.Server, width: 10)
        .Calculated("Size (GB)", "[math]::Round($_.SizeBytes / 1GB, 1)", alignment: Alignment.Right)
        .AsDefault());

    formats.Table("ServerTools.PingResult", "Default", t => t      // [pscustomobject] with a PSTypeName
        .Column("Target").Calculated("Result", "if ($_.Ok) { 'OK' } else { 'FAILED' }"));

    formats.Table<System.Diagnostics.Process>("ServerTools", t => t // opt-in: Format-Table -View ServerTools
        .Column(p => p.Id).Column(p => p.ProcessName, "Name"));
}

protected override void ConfigureTypes(TypeBuilder types) =>
    types.For<ServerInfo>().ScriptProperty("UptimeDays", "[math]::Floor($this.Uptime.TotalDays)");
```

Lambdas must be property paths (`d => d.Server`, `d => d.Parent.Name`). Format data can't run
compiled .NET code, so anything else needs a PowerShell expression through `Calculated`, and the
builder tells you so when you try.

### Rules worth knowing

- **Default view:** PowerShell uses the first view registered for a type, so mark one `IsDefault`. Without it, tables come first, then lists, then wide views.
- **Columns:** if any property has `[PSColumn]`, only those properties are shown. Otherwise all public properties except `[PSHiddenColumn]` are shown, or the `[PSDefaultDisplayProperty]` set if there is one.
- **Admin overrides still win:** `Update-FormatData -PrependPath custom.format.ps1xml` beats the code views, and keeps winning across a module reimport.
- **Signed or data-only environments:** `Get-FormatData My.Type | Export-FormatData -Path My.format.ps1xml -IncludeScriptBlock` gives you a ps1xml to sign and ship instead.
- **Type data cleanup:** `Remove-Module` runs `Remove-TypeData` for each type name you extended, so only extend types your module owns.

## How it works, and its limits

PowerShell has no documented API for loading view objects into a running session. `Update-FormatData`
takes file paths only; see [#7845](https://github.com/PowerShell/PowerShell/issues/7845), and
[PR #27713](https://github.com/PowerShell/PowerShell/pull/27713) for in-memory XML. PSCodeFirst
therefore uses public members in an undocumented combination. It adds `SessionStateFormatEntry(ExtendedTypeDefinition)`
to `Runspace.InitialSessionState.Formats`, then runs `Update-FormatData` with no arguments to rebuild
the format table. The engine's `Remove-Module` cleanup only matches format *files*, so PSCodeFirst
tracks its own entries per runspace and removes them in `IModuleAssemblyCleanup.OnRemove`. See
`src/PSCodeFirst/SessionRegistrar.cs`.

- **Supported hosts:** PowerShell 7.4 and later (.NET 8). Tested on 7.4.6, in-process through the SDK, and on 7.7.1 as a real `pwsh`. Windows PowerShell 5.1 is not supported.
- **Undocumented API:** the registration route uses public members but is not documented, so a future engine change could break it. The tests would catch that.
- **`InitialSessionState.DisableFormatUpdates`:** in such sessions, import fails with a clear message.
- **Untested:** constrained language mode and WDAC, Windows, and macOS.
- **Speed:** each import or remove rebuilds the session's format table. That takes about 4 ms in a default session.

## Build and test

```bash
pwsh ./build.ps1            # xUnit (in-process PS 7.4), pack, package-consumer check, Pester (pwsh 7.x)
pwsh ./build.ps1 -SkipPester
```

| Suite | What it covers | Count |
| --- | --- | --- |
| `tests/PSCodeFirst.Tests` (xUnit) | Attribute reading, builder, manifest generation, and real import/remove in hosted PowerShell 7.4 | 42 |
| `tests/pester` | The sample module installed in a temp `PSModulePath`: discovery, autoload, rendering, lifecycle, overrides, export | 15 |
| `tests/package-consumer` | A module that only references the packed NuGet package builds, gets its `.psd1`, imports and formats | 1 |

## Layout

```text
src/PSCodeFirst              runtime library: attributes, builders, PSModuleDefinition, SessionRegistrar
src/PSCodeFirst/build        MSBuild targets that generate the .psd1
src/PSCodeFirst.ManifestGen  build-time manifest generator (MetadataLoadContext; never runs module code)
samples/ServerTools          sample module that uses every feature
tests/                       xUnit, Pester and package-consumer tests
```

## Contributing

Issues and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md), the
[Code of Conduct](CODE_OF_CONDUCT.md) and, for vulnerabilities, [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE), the same license as [PowerShell](https://github.com/PowerShell/PowerShell).
Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Disclaimer

This software is provided "as is", without warranty of any kind; see the [LICENSE](LICENSE). It
uses public PowerShell APIs in a way that PowerShell does not document, as described in "How it
works, and its limits" above. Future PowerShell releases may change that behavior. Test it
against the PowerShell versions you support before relying on it in production.

## Trademarks

PowerShell, Microsoft, Windows and .NET are trademarks of the Microsoft group of companies.
They are used here only to describe what this project works with. Their use does not imply
any affiliation with or endorsement by Microsoft. All other trademarks belong to their owners.
