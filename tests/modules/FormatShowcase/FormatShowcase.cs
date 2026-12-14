// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

// Every format.ps1xml feature, declared in C#: table, list, wide and custom views; grouping by
// property and by script, with a custom group header; out-of-band views; views shared by several
// type names; alternative rows and entries per type or condition; list item conditions; hidden
// table headers; enumerable expansion; format strings, widths, alignment; localized labels.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Management.Automation;
using PSCodeFirst;

[assembly: PSModule(Guid = "6b0f7c55-2f6e-4a39-9a43-3b1c8e0d4a21", Author = "PSCodeFirst tests", Description = "Exercises every format.ps1xml feature.")]

namespace FormatShowcase
{
    /// <summary>Stands in for a .resx resource class: the label is resolved for the UI culture at import.</summary>
    public static class Labels
    {
        public static string OrderTotal => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "Summe" : "Order total";
    }

    [PSTableView(IsDefault = true, GroupByScript = "$_.Placed.ToString('yyyy-MM')", GroupByLabel = "Month")]
    [PSListView("Detail")]
    [PSViewAlsoAppliesTo("FormatShowcase.ArchivedOrder")]
    public sealed class Order
    {
        [PSColumn(Width = 6, Alignment = Alignment.Right)]
        [PSColumn(View = "Detail")]
        public int Id { get; set; }

        [PSColumn(Width = 12)]
        [PSColumn(View = "Detail")]
        public string Customer { get; set; } = "";

        [PSColumn(Label = nameof(Labels.OrderTotal), LabelResourceType = typeof(Labels), Format = "N2", Alignment = Alignment.Right, Width = 12)]
        [PSColumn(View = "Detail", Label = nameof(Labels.OrderTotal), LabelResourceType = typeof(Labels), Format = "N2")]
        public decimal Total { get; set; }

        [PSColumn(View = "Detail", Format = "yyyy-MM-dd")]
        public DateTime Placed { get; set; }

        // Shown in the Detail list only when there is a note.
        [PSColumn(View = "Detail", Condition = "$_.Note")]
        public string? Note { get; set; }

        public List<OrderLine> Lines { get; } = new();
    }

    public sealed class OrderLine
    {
        public string Sku { get; set; } = "";

        public int Quantity { get; set; }
    }

    /// <summary>Out-of-band: shown as a list even in the middle of a table of other objects.</summary>
    [PSListView(OutOfBand = true)]
    public sealed class Alert
    {
        public string Level { get; set; } = "";

        public string Message { get; set; } = "";
    }

    /// <summary>A collection that formats as itself, not as its elements (EnumerableExpansion CoreOnly).</summary>
    [PSEnumerableExpansion(PSEnumerableExpansion.CoreOnly)]
    [PSTableView]
    public sealed class Batch : IEnumerable<Order>
    {
        private readonly List<Order> _orders = new();

        [PSColumn]
        public string Name { get; set; } = "";

        [PSColumn(Label = "Orders")]
        public int Count => _orders.Count;

        public void Add(Order order) => _orders.Add(order);

        public IEnumerator<Order> GetEnumerator() => _orders.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Cmdlet(VerbsCommon.Get, "Order")]
    [OutputType(typeof(Order))]
    public sealed class GetOrderCommand : PSCmdlet
    {
        protected override void ProcessRecord()
        {
            foreach (var order in Sample.Orders())
            {
                WriteObject(order);
            }
        }
    }

    [Cmdlet(VerbsCommon.Get, "Shape")]
    public sealed class GetShapeCommand : PSCmdlet
    {
        protected override void ProcessRecord()
        {
            WriteObject(Shape("Circle", 2.0, "FormatShowcase.Circle"));
            WriteObject(Shape("Square", 3.0, "FormatShowcase.Square"));
        }

        private static PSObject Shape(string kind, double size, string typeName)
        {
            var o = new PSObject();
            o.TypeNames.Insert(0, "FormatShowcase.Shape");
            o.TypeNames.Insert(0, typeName);
            o.Properties.Add(new PSNoteProperty("Kind", kind));
            o.Properties.Add(new PSNoteProperty("Size", size));
            return o;
        }
    }

    [Cmdlet(VerbsCommon.Get, "Alert")]
    public sealed class GetAlertCommand : PSCmdlet
    {
        protected override void ProcessRecord() => WriteObject(new Alert { Level = "Warning", Message = "Disk almost full" });
    }

    [Cmdlet(VerbsCommon.Get, "Batch")]
    public sealed class GetBatchCommand : PSCmdlet
    {
        protected override void ProcessRecord()
        {
            var batch = new Batch { Name = "Morning" };
            foreach (var order in Sample.Orders())
            {
                batch.Add(order);
            }

            WriteObject(batch, enumerateCollection: false);
        }
    }

    internal static class Sample
    {
        public static IEnumerable<Order> Orders()
        {
            var first = new Order { Id = 1, Customer = "Contoso", Total = 1234.5m, Placed = new DateTime(2026, 11, 3), Note = "Rush delivery" };
            first.Lines.Add(new OrderLine { Sku = "A-100", Quantity = 2 });
            first.Lines.Add(new OrderLine { Sku = "B-200", Quantity = 1 });
            yield return first;
            yield return new Order { Id = 2, Customer = "Fabrikam", Total = 99m, Placed = new DateTime(2026, 11, 20) };
            yield return new Order { Id = 3, Customer = "Northwind", Total = 10m, Placed = new DateTime(2026, 12, 1) };
        }
    }

    /// <summary>Views attributes can't express, built in code.</summary>
    public sealed class FormatShowcaseModule : PSModuleDefinition
    {
        protected override void ConfigureFormats(FormatBuilder formats)
        {
            // Custom view: free text, values, new lines, an indented frame, and a nested layout
            // applied to each element of a collection.
            formats.Custom<Order>("Invoice", c => c.Layout(i => i
                .Text("Invoice #").Property("Id").Text(" for ").Property("Customer").NewLine()
                .Frame(f => f
                    .Property("Lines", enumerateCollection: true, layout: l => l.Entry(line => line
                        .Script("$_.Quantity").Text(" x ").Property("Sku").NewLine())), leftIndent: 4)
                .Text("Note: ").Property("Note", condition: "$_.Note").NewLine()));

            // A list view whose items appear only when a condition holds, grouped by a property
            // with a custom group header.
            formats.List<Order>("Conditional", l => l
                .Item("Id").Item("Customer")
                .ItemIf("$_.Total -gt 1000", "Total", "Big spender")
                .GroupBy("Customer", header: h => h.Entry(e => e.Text("== customer ").Property("Customer").Text(" =="))));

            // One table for two type names, with a different row for circles and no header.
            formats.Table("FormatShowcase.Shape", "Shapes", t => t
                .Column("Kind", width: 8).Column("Size", alignment: Alignment.Right, format: "N1")
                .RowFor(s => s.Type("FormatShowcase.Circle"), r => r.Column("Kind").Calculated("[math]::Round([math]::PI * $_.Size * $_.Size, 1)"))
                .HideHeaders()
                .AsDefault());

            // Wide view with a different entry for archived orders. (PowerShell evaluates conditions against $null
            // on wide entries, so PSCodeFirst only allows selecting them by type.)
            formats.Wide<Order>("Customers", w => w
                .Property("Customer")
                .EntryForScript(s => s.Type("FormatShowcase.ArchivedOrder"), "'(' + $_.Customer + ')'")
                .Columns(3));

            // A custom view whose entry is chosen by condition, which custom views do honor.
            formats.Custom<Order>("Badge", c => c
                .Layout(i => i.Text("[").Property("Customer").Text("]").NewLine())
                .EntryFor(s => s.When("$_.Total -gt 1000"), i => i.Text("*** ").Property("Customer").Text(" ***").NewLine()));
        }
    }
}
