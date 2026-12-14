// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using ServerTools;
using Xunit;

namespace PSCodeFirst.Tests
{
    public class AttributeReaderTests
    {
        [Fact]
        public void ReadsAllViewsWithDefaultFirst()
        {
            var spec = AttributeReader.ReadViews(typeof(ServerInfo))!;

            Assert.Equal("ServerTools.ServerInfo", spec.TypeName);
            Assert.Equal(
                new[] { "Table:Default", "Table:ByRegion", "List:Detail", "Wide:Names" },
                spec.OrderedViews.Select(v => $"{v.Kind}:{v.Name}"));
        }

        [Fact]
        public void TableColumnsFollowOrderLabelsAndOptions()
        {
            var table = View(typeof(ServerInfo), ViewKind.Table, "Default");

            Assert.Equal(new[] { "Name", "State", "CPU %", "Uptime" }, table.Columns.Select(c => c.Label));
            var cpu = table.Columns[2];
            Assert.Equal("CpuPercent", cpu.Property);
            Assert.Equal(6, cpu.Width);
            Assert.Equal(Alignment.Right, cpu.Alignment);
            Assert.Equal("N1", cpu.Format);

            var uptime = table.Columns[3];
            Assert.Null(uptime.Property);
            Assert.Contains("$_.Uptime.Days", uptime.Script);
        }

        [Fact]
        public void ViewSpecificColumnsOnlyAppearInTheirView()
        {
            var table = View(typeof(ServerInfo), ViewKind.Table, "Default");
            var detail = View(typeof(ServerInfo), ViewKind.List, "Detail");

            Assert.DoesNotContain(table.Columns, c => c.Property == "Region");
            Assert.Contains(detail.Columns, c => c.Property == "Region");
            Assert.Contains(detail.Columns, c => c.Label == "Last checked" && c.Format == "yyyy-MM-dd HH:mm");
        }

        [Fact]
        public void HiddenColumnsAreNeverShown()
        {
            var spec = AttributeReader.ReadViews(typeof(ServerInfo))!;
            Assert.DoesNotContain(spec.Views.SelectMany(v => v.Columns), c => c.Property == "ApiToken");

            var auto = AttributeReader.ReadViews(typeof(AutoColumns))!;
            Assert.Equal(new[] { "Id", "Name" }, auto.Views.Single().Columns.Select(c => c.Property));
        }

        [Fact]
        public void WithoutColumnsTheDefaultDisplaySetDrivesTheView()
        {
            var spec = AttributeReader.ReadViews(typeof(DisplaySetOnly))!;
            Assert.Equal(new[] { "B", "A" }, spec.Views.Single().Columns.Select(c => c.Property));
        }

        [Fact]
        public void InheritedPropertiesComeFirst()
        {
            var spec = AttributeReader.ReadViews(typeof(Derived))!;
            Assert.Equal(new[] { "BaseId", "Extra" }, spec.Views.Single().Columns.Select(c => c.Property));
        }

        [Fact]
        public void WideViewUsesNamedProperty()
        {
            var wide = View(typeof(ServerInfo), ViewKind.Wide, "Names");
            Assert.Equal("Name", Assert.Single(wide.Columns).Property);
            Assert.Equal(4, wide.WideColumns);
        }

        [Fact]
        public void TypeWithoutViewAttributesIsIgnored()
        {
            Assert.Null(AttributeReader.ReadViews(typeof(DiskInfo)));
            Assert.Null(AttributeReader.ReadTypeData(typeof(DiskInfo)));
        }

        [Fact]
        public void ReadsDefaultDisplaySetAndAliases()
        {
            var typeData = AttributeReader.ReadTypeData(typeof(ServerInfo))!;

            Assert.Equal(new[] { "Name", "Status" }, typeData.DefaultDisplayPropertySet.ReferencedProperties);
            var alias = Assert.IsType<AliasPropertyData>(typeData.Members["Host"]);
            Assert.Equal("Name", alias.ReferencedMemberName);
        }

        [Fact]
        public void BuildsEngineObjectsWithTheBuilderApi()
        {
            var definition = AttributeReader.ReadViews(typeof(ServerInfo))!.ToExtendedTypeDefinition();

            Assert.Equal("ServerTools.ServerInfo", definition.TypeName);
            var table = Assert.IsType<TableControl>(definition.FormatViewDefinition[0].Control);
            Assert.Equal(new[] { "Name", "State", "CPU %", "Uptime" }, table.Headers.Select(h => h.Label));
            Assert.Equal(12, table.Headers[0].Width);
            Assert.Equal(DisplayEntryValueType.ScriptBlock, table.Rows[0].Columns[3].DisplayEntry.ValueType);

            var grouped = Assert.IsType<TableControl>(definition.FormatViewDefinition[1].Control);
            Assert.Equal("Region", grouped.GroupBy.Expression.Value);
            Assert.Equal("Region", grouped.GroupBy.Label);
        }

        [Fact]
        public void UnknownGroupByPropertyIsReported()
        {
            var e = Assert.Throws<InvalidOperationException>(() => AttributeReader.ReadViews(typeof(BadGroupBy)));
            Assert.Contains("'Nope'", e.Message);
        }

        [Fact]
        public void UnknownWidePropertyIsReported()
        {
            var e = Assert.Throws<InvalidOperationException>(() => AttributeReader.ReadViews(typeof(BadWide)));
            Assert.Contains("'Missing'", e.Message);
        }

        [Fact]
        public void UnknownDisplayPropertyIsReported()
        {
            var e = Assert.Throws<InvalidOperationException>(() => AttributeReader.ReadTypeData(typeof(BadDisplaySet)));
            Assert.Contains("'Ghost'", e.Message);
        }

        [Fact]
        public void SameNameIsAllowedAcrossKindsButNotWithinOne()
        {
            AttributeReader.ReadViews(typeof(TableAndListSameName))!.ToExtendedTypeDefinition();

            var e = Assert.Throws<InvalidOperationException>(() => AttributeReader.ReadViews(typeof(DuplicateTable))!.ToExtendedTypeDefinition());
            Assert.Contains("Table 'Default'", e.Message);
        }

        [Fact]
        public void OnlyOneDefaultViewIsAllowed()
        {
            Assert.Throws<InvalidOperationException>(() => AttributeReader.ReadViews(typeof(TwoDefaults))!.ToExtendedTypeDefinition());
        }

        [Fact]
        public void InvalidColumnExpressionFailsEarly()
        {
            Assert.ThrowsAny<ParseException>(() => AttributeReader.ReadViews(typeof(BadExpression)));
        }

        [Fact]
        public void ReadAssemblyFindsEveryAnnotatedType()
        {
            var data = AttributeReader.ReadAssembly(typeof(ServerInfo).Assembly);
            Assert.Equal(new[] { "ServerTools.ServerInfo" }, data.Formats.Select(f => f.TypeName));
            Assert.Equal(new[] { "ServerTools.ServerInfo" }, data.Types.Select(t => t.TypeName));
        }

        private static ViewSpec View(Type type, ViewKind kind, string name) =>
            AttributeReader.ReadViews(type)!.Views.Single(v => v.Kind == kind && v.Name == name);

        [PSTableView]
        public class AutoColumns
        {
            public int Id { get; set; }

            public string Name { get; set; } = "";

            [PSHiddenColumn]
            public string Secret { get; set; } = "";

            public string this[int i] => "";
        }

        [PSTableView]
        [PSDefaultDisplayProperty("B", "A")]
        public class DisplaySetOnly
        {
            public int A { get; set; }

            public int B { get; set; }

            public int C { get; set; }
        }

        public class Base
        {
            public int BaseId { get; set; }
        }

        [PSListView]
        public class Derived : Base
        {
            public int Extra { get; set; }
        }

        [PSTableView(GroupBy = "Nope")]
        public class BadGroupBy
        {
            public int A { get; set; }
        }

        [PSWideView(Property = "Missing")]
        public class BadWide
        {
            public int A { get; set; }
        }

        [PSDefaultDisplayProperty("Ghost")]
        public class BadDisplaySet
        {
            public int A { get; set; }
        }

        [PSTableView]
        [PSListView]
        public class TableAndListSameName
        {
            public int A { get; set; }
        }

        [PSTableView]
        [PSTableView("default")]
        public class DuplicateTable
        {
            public int A { get; set; }
        }

        [PSTableView("One", IsDefault = true)]
        [PSListView("Two", IsDefault = true)]
        public class TwoDefaults
        {
            public int A { get; set; }
        }

        [PSTableView]
        public class BadExpression
        {
            [PSColumn(Expression = "$_.A +")]
            public int A { get; set; }
        }
    }
}
