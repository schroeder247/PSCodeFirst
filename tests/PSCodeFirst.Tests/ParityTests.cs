// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Management.Automation;
using System.Xml.Linq;
using PSCodeFirst.ManifestGen;
using ServerTools;
using Xunit;

namespace PSCodeFirst.Tests
{
    /// <summary>Unit checks for the format.ps1xml and manifest parity features (end-to-end tests are in tests/pester/Modules.Tests.ps1).</summary>
    public class ParityTests
    {
        [Fact]
        public void ConditionOnlySelectionsNameTheViewTypes()
        {
            // format.ps1xml requires a TypeName in every SelectionCondition.
            var data = new FormatBuilder()
                .AlsoApplyTo<DiskInfo>("Other.Type")
                .List<DiskInfo>("L", l => l.Item("Server").EntryFor(s => s.When("$_.SizeBytes -gt 0"), e => e.Item("Mount")))
                .Data;

            var xml = XDocument.Parse(data.ToFormatXml()!);
            var conditions = xml.Descendants("SelectionCondition").ToList();
            Assert.Equal(new[] { typeof(DiskInfo).FullName, "Other.Type" }, conditions.Select(c => c.Element("TypeName")!.Value));
            Assert.All(conditions, c => Assert.Equal("$_.SizeBytes -gt 0", c.Element("ScriptBlock")!.Value));
        }

        [Fact]
        public void ConditionalEntriesNeverUseTheObjectPath()
        {
            // The engine's object loader drops entry conditions (LoadAppliesToSectionFromObjectModel: "// TODO").
            var data = new FormatBuilder()
                .Custom<DiskInfo>("C", c => c.Layout(i => i.Property("Server")).EntryFor(s => s.When("$true"), i => i.Text("x")))
                .Data;
            Assert.Empty(data.ToExtendedTypeDefinitions());
            Assert.NotNull(data.ToFormatXml());
        }

        [Theory]
        [InlineData("table")]
        [InlineData("wide")]
        public void ConditionsOnTableRowsAndWideEntriesAreRejected(string kind)
        {
            // PowerShell evaluates them against $null (FormatViewGenerator_Table/Wide build TypeMatchItem without the object).
            var builder = new FormatBuilder();
            if (kind == "table")
            {
                builder.Table<DiskInfo>("T", t => t.Column("Server").RowFor(s => s.When("$true"), r => r.Column("Mount")));
            }
            else
            {
                builder.Wide<DiskInfo>("W", w => w.Property("Server").EntryFor(s => s.When("$true"), "Mount"));
            }

            var e = Assert.Throws<InvalidOperationException>(() => builder.Data.ToFormatXml());
            Assert.Contains("against $null", e.Message);
        }

        [Fact]
        public void OutOfBandTablesAreRejected()
        {
            var data = new FormatBuilder().Table<DiskInfo>("T", t => t.Column("Server")).Data;
            data.Formats.Single().Views.Single().OutOfBand = true;
            Assert.Throws<InvalidOperationException>(() => data.ToExtendedTypeDefinitions());
        }

        [Fact]
        public void TableRowsMustMatchTheHeaderCount()
        {
            var data = new FormatBuilder()
                .Table<DiskInfo>("T", t => t.Column("Server").Column("Mount").RowFor(s => s.Type("X"), r => r.Column("Server")))
                .Data;
            Assert.Throws<InvalidOperationException>(() => data.ToFormatXml());
        }

        [Fact]
        public void FrameIndentsAreExclusive()
        {
            Assert.Throws<ArgumentException>(() => new FormatBuilder()
                .Custom<DiskInfo>("C", c => c.Layout(i => i.Frame(f => f.Text("x"), firstLineHanging: 2, firstLineIndent: 2))));
        }

        [Fact]
        public void PropertySetsBecomeTypesXml()
        {
            var data = new ModuleFormatData();
            new TypeBuilderAccessor(data).For("My.Type").PropertySet("Basic", "A", "B");
            var xml = XDocument.Parse(data.ToTypesXml()!);
            Assert.Equal("Basic", xml.Descendants("PropertySet").Single().Element("Name")!.Value);
            Assert.Equal(new[] { "A", "B" }, xml.Descendants("ReferencedProperties").Single().Elements("Name").Select(n => n.Value));
        }

        [Fact]
        public void CodeMembersMustBeStaticMethodGroups()
        {
            var data = new ModuleFormatData();
            Assert.Throws<ArgumentException>(() => new TypeBuilderAccessor(data).For("My.Type").CodeProperty("X", o => 1));
        }

        [Fact]
        public void ManifestWriterQuotesAndWritesEveryKey()
        {
            var model = new ManifestModel { RootModule = "M.dll", Guid = Guid.Empty.ToString(), Description = "it's", DefaultCommandPrefix = "P", HelpInfoUri = "https://x", RequireLicenseAcceptance = true };
            model.RequiredModules.Add(new RequiredModuleSpec("A"));
            model.RequiredModules.Add(new RequiredModuleSpec("B", RequiredVersion: "1.0.0", Guid: Guid.Empty.ToString()));
            model.ExperimentalFeatures.Add(("M.F", "d"));
            model.PrivateData["Key"] = "v";
            var text = ManifestWriter.Write(model);

            Assert.Contains("Description = 'it''s'", text);
            Assert.Contains("RequiredModules = @('A', @{ ModuleName = 'B'; RequiredVersion = '1.0.0'; GUID = '00000000-0000-0000-0000-000000000000' })", text);
            Assert.Contains("ExperimentalFeatures = @(@{ Name = 'M.F'; Description = 'd' })", text);
            Assert.Contains("RequireLicenseAcceptance = $true", text);
            Assert.Contains("Key = 'v'", text);
            Assert.Contains("DefaultCommandPrefix = 'P'", text);
            Assert.Contains("HelpInfoURI = 'https://x'", text);
        }

        /// <summary>TypeBuilder's constructor is internal; this reaches it the way PSModuleDefinition does.</summary>
        private sealed class TypeBuilderAccessor
        {
            private readonly TypeBuilder _builder;

            public TypeBuilderAccessor(ModuleFormatData data)
            {
                _builder = (TypeBuilder)Activator.CreateInstance(typeof(TypeBuilder), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new object[] { data }, null)!;
            }

            public TypeDataBuilder<PSObject> For(string typeName) => _builder.For(typeName);
        }
    }
}
