// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

// A script + binary module that uses every module manifest key, declared in C#. The manifest is
// compared key by key with one New-ModuleManifest writes from the same values (tests/pester).

using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Management.Automation.Provider;
using PSCodeFirst;

[assembly: PSModule(
    Guid = "a3c9e2d4-71b8-4f5e-9d06-2b8f4e1c7a93",
    Author = "PSCodeFirst tests",
    CompanyName = "PSCodeFirst contributors",
    Copyright = "(c) PSCodeFirst contributors. MIT License.",
    Description = "Script + binary module covering every manifest key; it's here to check quotes (') too.",
    PowerShellVersion = "7.4",
    PowerShellHostName = "ConsoleHost",
    PowerShellHostVersion = "7.0",
    DotNetFrameworkVersion = "4.7.2",
    ClrVersion = "4.0",
    ProcessorArchitecture = "None",
    CompatiblePSEditions = new[] { "Core", "Desktop" },
    RequiredAssemblies = new[] { "HybridNested.dll" },
    ScriptsToProcess = new[] { "Scripts/Init.ps1" },
    TypesToProcess = new[] { "Legacy.types.ps1xml" },
    FormatsToProcess = new[] { "Legacy.format.ps1xml" },
    NestedModules = new[] { "HybridNested.dll", "Scripts/Helpers.psm1" },
    FunctionsToExport = new[] { "Get-Status", "Set-Status" },
    VariablesToExport = new[] { "HybridGreeting" },
    AliasesToExport = new[] { "gst" },
    DscResourcesToExport = new[] { "HybridResource" },
    ModuleList = new[] { "Scripts/Helpers.psm1" },
    AutoFileList = true,
    HelpInfoUri = "https://github.com/schroeder247/PSCodeFirst",
    DefaultCommandPrefix = "Hy",
    Tags = new[] { "PSCodeFirst", "Test" },
    ProjectUri = "https://github.com/schroeder247/PSCodeFirst",
    LicenseUri = "https://github.com/schroeder247/PSCodeFirst/blob/main/LICENSE",
    IconUri = "https://github.com/schroeder247.png",
    ReleaseNotes = "First release.",
    RequireLicenseAcceptance = true,
    ExternalModuleDependencies = new[] { "SomeExternalModule" })]
[assembly: PSRequiredModule("MinimalModule", ModuleVersion = "0.3.0")]
[assembly: PSExperimentalFeature("HybridModule.FastMode", "Uses the fast code path.")]
[assembly: PSPrivateData("Theme", "dark")]

namespace HybridModule
{
    [PSTableView]
    public sealed class Widget
    {
        [PSColumn]
        public string Name { get; set; } = "";

        [PSColumn]
        public string Color { get; set; } = "";
    }

    /// <summary>Dynamic parameters: -Shade appears only when -Color is Blue.</summary>
    [Cmdlet(VerbsCommon.Get, "Widget")]
    [Alias("gwid")]
    [OutputType(typeof(Widget))]
    public sealed class GetWidgetCommand : PSCmdlet, IDynamicParameters
    {
        private RuntimeDefinedParameterDictionary? _dynamic;

        [Parameter(Position = 0)]
        [ArgumentCompleter(typeof(WidgetNameCompleter))]
        public string Name { get; set; } = "gear";

        [Parameter]
        [ValidateSet("Red", "Blue")]
        public string Color { get; set; } = "Red";

        public object? GetDynamicParameters()
        {
            if (Color != "Blue")
            {
                return null;
            }

            _dynamic = new RuntimeDefinedParameterDictionary
            {
                ["Shade"] = new RuntimeDefinedParameter("Shade", typeof(string), new Collection<System.Attribute> { new ParameterAttribute() }),
            };
            return _dynamic;
        }

        protected override void ProcessRecord()
        {
            var shade = _dynamic is not null && _dynamic["Shade"].IsSet ? "-" + _dynamic["Shade"].Value : "";
            WriteObject(new Widget { Name = Name, Color = Color + shade });
        }
    }

    public sealed class WidgetNameCompleter : IArgumentCompleter
    {
        public IEnumerable<CompletionResult> CompleteArgument(string commandName, string parameterName, string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters) =>
            new[] { "gear", "gadget", "gizmo" }.Where(n => n.StartsWith(wordToComplete, System.StringComparison.OrdinalIgnoreCase)).Select(n => new CompletionResult(n));
    }

    /// <summary>A provider: HybridDrive:\anything returns its own name.</summary>
    [CmdletProvider("HybridDrive", ProviderCapabilities.None)]
    public sealed class HybridDriveProvider : ContainerCmdletProvider
    {
        protected override Collection<PSDriveInfo> InitializeDefaultDrives() =>
            new() { new PSDriveInfo("Hy", ProviderInfo, "", "Hybrid test drive", null) };

        protected override bool IsValidPath(string path) => true;

        protected override bool ItemExists(string path) => true;

        protected override void GetItem(string path) => WriteItemObject("item:" + path, path, false);

        protected override bool HasChildItems(string path) => false;

        protected override void GetChildItems(string path, bool recurse) { }

        protected override void GetChildNames(string path, ReturnContainers returnContainers) { }
    }
}
