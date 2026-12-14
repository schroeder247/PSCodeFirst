// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Management.Automation;
using PSCodeFirst;

// Everything the .psd1 needs that the compiler can't infer. Cmdlets and aliases are read from the code.
[assembly: PSModule(
    Guid = "3f0b8f4e-6a52-4d8b-9a61-0c2f6c1d7e11",
    Author = "Thomas",
    Description = "Sample module for PSCodeFirst: views, type data and manifest all defined in C#.",
    Tags = new[] { "PSCodeFirst", "Sample" },
    ProjectUri = "https://example.invalid/ServerTools")]

namespace ServerTools
{
    public enum ServerStatus
    {
        Up,
        Degraded,
        Down,
    }

    // A default table, a grouped table, a detail list and a wide view: no format.ps1xml.
    [PSTableView("Default", IsDefault = true)]
    [PSTableView("ByRegion", GroupBy = nameof(Region), GroupByLabel = "Region")]
    [PSListView("Detail")]
    [PSWideView("Names", Property = nameof(Name), Columns = 4)]
    [PSDefaultDisplayProperty(nameof(Name), nameof(Status))]
    public sealed class ServerInfo
    {
        [PSColumn(Order = 0, Width = 12)]
        [PSAliasProperty("Host")]
        public string Name { get; init; } = "";

        [PSColumn(Order = 1, Label = "State", Width = 9)]
        public ServerStatus Status { get; init; }

        [PSColumn(Order = 2, Label = "CPU %", Width = 6, Alignment = Alignment.Right, Format = "N1")]
        public double CpuPercent { get; init; }

        [PSColumn(Order = 3, Label = "Uptime", Width = 12, Expression = "'{0}d {1:00}h' -f $_.Uptime.Days, $_.Uptime.Hours")]
        public TimeSpan Uptime { get; init; }

        // Only in the Detail list view.
        [PSColumn(View = "Detail")]
        public string Region { get; init; } = "";

        [PSColumn(View = "Detail", Label = "Last checked", Format = "yyyy-MM-dd HH:mm")]
        public DateTime LastChecked { get; init; }

        // Never displayed by a view, but still a normal property.
        [PSHiddenColumn]
        public string? ApiToken { get; init; }
    }

    // A type with no attributes at all: its views come from the builder in ServerToolsModule.
    public sealed class DiskInfo
    {
        public string Server { get; init; } = "";
        public string Mount { get; init; } = "";
        public long SizeBytes { get; init; }
        public long FreeBytes { get; init; }
    }

    [Cmdlet(VerbsCommon.Get, "ServerInfo")]
    [Alias("gsi")]
    [OutputType(typeof(ServerInfo))]
    public sealed class GetServerInfoCommand : PSCmdlet
    {
        [Parameter(Position = 0)]
        public string[]? Name { get; set; }

        protected override void ProcessRecord()
        {
            foreach (var server in SampleData.Servers)
            {
                if (Name is null || Array.Exists(Name, n => new WildcardPattern(n, WildcardOptions.IgnoreCase).IsMatch(server.Name)))
                {
                    WriteObject(server);
                }
            }
        }
    }

    [Cmdlet(VerbsCommon.Get, "ServerDisk")]
    [OutputType(typeof(DiskInfo))]
    public sealed class GetServerDiskCommand : PSCmdlet
    {
        protected override void ProcessRecord() => WriteObject(SampleData.Disks, enumerateCollection: true);
    }

    // Emits PSTypeName-only objects, the usual script-module pattern, formatted by name.
    [Cmdlet(VerbsDiagnostic.Test, "ServerPing")]
    [Alias("tsp")]
    [OutputType("ServerTools.PingResult")]
    public sealed class TestServerPingCommand : PSCmdlet
    {
        protected override void ProcessRecord()
        {
            foreach (var server in SampleData.Servers)
            {
                var result = new PSObject();
                result.TypeNames.Insert(0, "ServerTools.PingResult");
                result.Properties.Add(new PSNoteProperty("Target", server.Name));
                result.Properties.Add(new PSNoteProperty("LatencyMs", server.Status == ServerStatus.Down ? -1 : 12 + server.Name.Length));
                result.Properties.Add(new PSNoteProperty("Ok", server.Status != ServerStatus.Down));
                WriteObject(result);
            }
        }
    }

    /// <summary>The one class PowerShell discovers on import. The attributes above need nothing more.</summary>
    public sealed class ServerToolsModule : PSModuleDefinition
    {
        protected override void ConfigureFormats(FormatBuilder formats)
        {
            formats.Table<DiskInfo>("Default", t => t
                .Column(d => d.Server, width: 10)
                .Column(d => d.Mount, width: 8)
                .Calculated("Size (GB)", "[math]::Round($_.SizeBytes / 1GB, 1)", width: 10, alignment: Alignment.Right)
                .Calculated("Free %", "[math]::Round(100 * $_.FreeBytes / $_.SizeBytes)", width: 7, alignment: Alignment.Right)
                .AsDefault());

            formats.List<DiskInfo>("Detail", l => l
                .Item(d => d.Server)
                .Item(d => d.Mount)
                .Item(d => d.SizeBytes, "Size (bytes)", "N0")
                .Item(d => d.FreeBytes, "Free (bytes)", "N0"));

            formats.Table("ServerTools.PingResult", "Default", t => t
                .Column("Target", width: 12)
                .Column("LatencyMs", "Latency (ms)", width: 12, alignment: Alignment.Right)
                .Calculated("Result", "if ($_.Ok) { 'OK' } else { 'FAILED' }", width: 8));

            // A view for a type we don't own. It doesn't replace the built-in default; ask for it by name.
            formats.Table<System.Diagnostics.Process>("ServerTools", t => t
                .Column(p => p.Id, width: 8)
                .Column(p => p.ProcessName, "Name", width: 24)
                .Calculated("WS (MB)", "[math]::Round($_.WorkingSet64 / 1MB)", width: 9, alignment: Alignment.Right));
        }

        protected override void ConfigureTypes(TypeBuilder types)
        {
            types.For<ServerInfo>().ScriptProperty("UptimeDays", "[math]::Floor($this.Uptime.TotalDays)");
            types.For<DiskInfo>().ScriptProperty("FreePercent", "[math]::Round(100 * $this.FreeBytes / $this.SizeBytes)");
        }
    }

    internal static class SampleData
    {
        private static readonly DateTime Checked = new DateTime(2026, 12, 14, 9, 30, 0, DateTimeKind.Utc);

        public static IReadOnlyList<ServerInfo> Servers { get; } = new[]
        {
            new ServerInfo { Name = "web-01", Status = ServerStatus.Up, CpuPercent = 23.456, Uptime = new TimeSpan(12, 4, 0, 0), Region = "eu-west", LastChecked = Checked, ApiToken = "secret-1" },
            new ServerInfo { Name = "web-02", Status = ServerStatus.Degraded, CpuPercent = 91.2, Uptime = new TimeSpan(0, 7, 0, 0), Region = "eu-west", LastChecked = Checked, ApiToken = "secret-2" },
            new ServerInfo { Name = "db-01", Status = ServerStatus.Down, CpuPercent = 0, Uptime = TimeSpan.Zero, Region = "us-east", LastChecked = Checked, ApiToken = "secret-3" },
        };

        public static IReadOnlyList<DiskInfo> Disks { get; } = new[]
        {
            new DiskInfo { Server = "web-01", Mount = "/", SizeBytes = 107374182400, FreeBytes = 53687091200 },
            new DiskInfo { Server = "db-01", Mount = "/data", SizeBytes = 536870912000, FreeBytes = 26843545600 },
        };
    }
}
