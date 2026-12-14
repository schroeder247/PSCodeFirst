// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Management.Automation;
using PSCodeFirst.ManifestGen;
using ServerTools;
using Xunit;

namespace PSCodeFirst.Tests
{
    public class ManifestTests
    {
        /// <summary>System.Management.Automation is RID-specific in the test output, so pass it like MSBuild does.</summary>
        private static readonly string[] References = { typeof(PSObject).Assembly.Location };

        private static readonly string SamplePath = typeof(ServerInfo).Assembly.Location;

        [Fact]
        public void ReadsCmdletsAliasesAndMetadata()
        {
            var model = ManifestReader.Read(SamplePath, References);

            Assert.Equal("ServerTools.dll", model.RootModule);
            Assert.Equal("1.2.0", model.ModuleVersion);
            Assert.Equal("preview1", model.Prerelease);
            Assert.Equal("3f0b8f4e-6a52-4d8b-9a61-0c2f6c1d7e11", model.Guid);
            Assert.False(model.GuidWasGenerated);
            Assert.Equal("Thomas", model.Author);
            Assert.Equal(new[] { "Get-ServerDisk", "Get-ServerInfo", "Test-ServerPing" }, model.CmdletsToExport);
            Assert.Equal(new[] { "gsi", "tsp" }, model.AliasesToExport);
            Assert.Equal(new[] { "PSCodeFirst", "Sample" }, model.Tags);
            Assert.Equal(new[] { "Core" }, model.CompatiblePSEditions);
        }

        [Fact]
        public void GeneratedManifestIsValidPowerShellData()
        {
            var text = ManifestWriter.Write(ManifestReader.Read(SamplePath, References));
            var file = Path.Combine(Path.GetTempPath(), $"pscf-{Guid.NewGuid():N}.psd1");
            File.WriteAllText(file, text);
            try
            {
                using var ps = PowerShell.Create();
                var data = (Hashtable)ps.AddCommand("Import-PowerShellDataFile").AddParameter("Path", file).Invoke()[0].BaseObject;

                Assert.Equal("ServerTools.dll", data["RootModule"]);
                Assert.Equal(new object[] { "Get-ServerDisk", "Get-ServerInfo", "Test-ServerPing" }, (object[])data["CmdletsToExport"]!);
                var psData = (Hashtable)((Hashtable)data["PrivateData"]!)["PSData"]!;
                Assert.Equal("preview1", psData["Prerelease"]);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Fact]
        public void QuotesAreEscaped()
        {
            Assert.Equal("'it''s'", ManifestWriter.Quote("it's"));
            Assert.Equal("'a’’b'", ManifestWriter.Quote("a’b"));

            var model = new ManifestModel { RootModule = "X.dll", Guid = Guid.Empty.ToString(), Description = "Thomas's 'quoted' module" };
            using var ps = PowerShell.Create();
            var parsed = (Hashtable)ps.AddScript(ManifestWriter.Write(model)).Invoke()[0].BaseObject;
            Assert.Equal("Thomas's 'quoted' module", parsed["Description"]);
        }

        [Fact]
        public void MissingGuidFallsBackToAStableOne()
        {
            Assert.Equal(ManifestReader.StableGuid("Mod"), ManifestReader.StableGuid("Mod"));
            Assert.NotEqual(ManifestReader.StableGuid("Mod"), ManifestReader.StableGuid("Other"));

            // The PSCodeFirst library itself has no [assembly: PSModule].
            var model = ManifestReader.Read(typeof(PSModuleDefinition).Assembly.Location, References);
            Assert.True(model.GuidWasGenerated);
            Assert.Empty(model.CmdletsToExport);
        }

        private static string RefFile()
        {
            var file = Path.Combine(Path.GetTempPath(), "pscf-refs.txt");
            File.WriteAllLines(file, References);
            return file;
        }

        [Fact]
        public void CliWritesTheFileAndReportsInMsbuildFormat()
        {
            var output = Path.Combine(Path.GetTempPath(), $"pscf-{Guid.NewGuid():N}", "ServerTools.psd1");
            try
            {
                Assert.Equal(0, Program.Main(new[] { "--assembly", SamplePath, "--output", output, "--references", RefFile() }));
                Assert.Contains("'Get-ServerInfo'", File.ReadAllText(output));

                var before = File.GetLastWriteTimeUtc(output);
                System.Threading.Thread.Sleep(20);
                Assert.Equal(0, Program.Main(new[] { "--assembly", SamplePath, "--output", output, "--references", RefFile() }));
                Assert.Equal(before, File.GetLastWriteTimeUtc(output)); // unchanged content is not rewritten

                var console = Console.Out;
                var captured = new StringWriter();
                Console.SetOut(captured);
                try
                {
                    Assert.Equal(1, Program.Main(new[] { "--assembly", SamplePath }));
                }
                finally
                {
                    Console.SetOut(console);
                }

                Assert.StartsWith("PSCodeFirst : error PSCF002: Missing --output", captured.ToString());
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(output)!, recursive: true);
            }
        }
    }
}
