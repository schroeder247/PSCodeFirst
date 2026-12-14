// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using ServerTools;
using Xunit;

namespace PSCodeFirst.Tests
{
    public class BuilderTests
    {
        [Fact]
        public void LambdaColumnsBecomePropertyColumns()
        {
            var builder = new FormatBuilder().Table<DiskInfo>("T", t => t.Column(d => d.Server).Column(d => d.SizeBytes, "Size"));
            var view = builder.Data.Formats.Single().Views.Single();

            Assert.Equal(new[] { "Server", "SizeBytes" }, view.Columns.Select(c => c.Property));
            Assert.Equal("Size", view.Columns[1].Label);
        }

        [Fact]
        public void NestedPathsBecomeScriptColumns()
        {
            var view = new FormatBuilder().Table<Outer>("T", t => t.Column(o => o.Inner.Value)).Data.Formats.Single().Views.Single();

            var column = Assert.Single(view.Columns);
            Assert.Null(column.Property);
            Assert.Equal("$_.Inner.Value", column.Script);
            Assert.Equal("Inner.Value", column.Label);
        }

        [Fact]
        public void NonPropertyLambdaIsRejectedWithGuidance()
        {
            var e = Assert.Throws<ArgumentException>(() => new FormatBuilder().Table<DiskInfo>("T", t => t.Column(d => d.SizeBytes * 2)));
            Assert.Contains("PowerShell expression", e.Message);
        }

        [Fact]
        public void CalculatedColumnScriptIsParsedImmediately()
        {
            Assert.ThrowsAny<ParseException>(() => new FormatBuilder().Table<DiskInfo>("T", t => t.Calculated("X", "1 +")));
        }

        [Fact]
        public void TypeNameViewsTargetPSTypeNames()
        {
            var data = new FormatBuilder().Table("My.Thing", "Default", t => t.Column("A")).Data;
            Assert.Equal("My.Thing", data.Formats.Single().TypeName);
        }

        [Fact]
        public void BuilderOptionsReachTheEngineObjects()
        {
            var definition = new FormatBuilder()
                .Table<DiskInfo>("T", t => t.Column(d => d.Server).GroupBy(d => d.Mount, "Mount point").AutoSize().Wrap())
                .Data.ToExtendedTypeDefinitions().Single();

            var table = Assert.IsType<TableControl>(definition.FormatViewDefinition.Single().Control);
            Assert.True(table.AutoSize);
            Assert.True(table.Rows[0].Wrap);
            Assert.Equal("Mount", table.GroupBy.Expression.Value);
        }

        [Fact]
        public void HiddenHeadersGoThroughFormatXml()
        {
            // The engine's object loader drops HideTableHeaders (typeDataXmlLoader.cs), so the view
            // is routed to generated format.ps1xml instead of the object path.
            var data = new FormatBuilder().Table<DiskInfo>("T", t => t.Column(d => d.Server).HideHeaders()).Data;
            Assert.Empty(data.ToExtendedTypeDefinitions());
            Assert.Contains("<HideTableHeaders>true</HideTableHeaders>", data.ToFormatXml());
        }

        [Fact]
        public void ListAndWideViewsBuild()
        {
            var definition = new FormatBuilder()
                .List<DiskInfo>("L", l => l.Item(d => d.Server).Calculated("Free", "$_.FreeBytes"))
                .Wide<DiskInfo>("W", w => w.Property(d => d.Mount).Columns(3))
                .Data.ToExtendedTypeDefinitions().Single();

            var list = Assert.IsType<ListControl>(definition.FormatViewDefinition.Single(v => v.Name == "L").Control);
            Assert.Equal(new[] { "Server", "Free" }, list.Entries[0].Items.Select(i => i.Label));
            var wide = Assert.IsType<WideControl>(definition.FormatViewDefinition.Single(v => v.Name == "W").Control);
            Assert.Equal(3u, wide.Columns);
        }

        [Fact]
        public void ModuleDefinitionMergesAttributesAndBuilder()
        {
            var data = new ServerToolsModule().Build();

            Assert.Equal(
                new[] { "ServerTools.PingResult", "ServerTools.DiskInfo", "ServerTools.ServerInfo", "System.Diagnostics.Process" }.OrderBy(x => x, StringComparer.Ordinal),
                data.Formats.Select(f => f.TypeName).OrderBy(x => x, StringComparer.Ordinal));

            var serverType = data.Types.Single(t => t.TypeName == "ServerTools.ServerInfo");
            Assert.True(serverType.Members.ContainsKey("Host"));          // from [PSAliasProperty]
            Assert.True(serverType.Members.ContainsKey("UptimeDays"));    // from ConfigureTypes
            Assert.NotNull(serverType.DefaultDisplayPropertySet);
        }

        [Fact]
        public void TypeBuilderMembers()
        {
            var data = new ModuleFormatData();
            var types = (TypeBuilder)Activator.CreateInstance(typeof(TypeBuilder), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new object[] { data }, null)!;
            types.For("My.Thing").AliasProperty("N", "Name").NoteProperty("Kind", 1).ScriptProperty("Twice", "$this.Value * 2").DefaultDisplayProperties("N");

            var typeData = data.Types.Single();
            Assert.IsType<AliasPropertyData>(typeData.Members["N"]);
            Assert.IsType<NotePropertyData>(typeData.Members["Kind"]);
            Assert.IsType<ScriptPropertyData>(typeData.Members["Twice"]);
            Assert.Equal(new[] { "N" }, typeData.DefaultDisplayPropertySet.ReferencedProperties);
        }

        public class Outer
        {
            public InnerType Inner { get; set; } = new();
        }

        public class InnerType
        {
            public int Value { get; set; }
        }
    }
}
