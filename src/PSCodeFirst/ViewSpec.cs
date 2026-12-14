// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;

namespace PSCodeFirst
{
    /// <summary>The kinds of view PSCodeFirst can produce.</summary>
    public enum ViewKind
    {
        Table = 0,
        List = 1,
        Wide = 2,
    }

    /// <summary>One column of a table view, or one item of a list or wide view.</summary>
    public sealed class ColumnSpec
    {
        private ColumnSpec(string? property, string? script, string label)
        {
            Property = property;
            Script = script;
            Label = label;
        }

        /// <summary>The property shown, or null when <see cref="Script"/> is used.</summary>
        public string? Property { get; }

        /// <summary>A PowerShell expression evaluated with <c>$_</c> as the object.</summary>
        public string? Script { get; }

        public string Label { get; }

        public int Width { get; init; }

        public Alignment Alignment { get; init; } = Alignment.Undefined;

        public string? Format { get; init; }

        /// <summary>Returns a copy with the given display options.</summary>
        public ColumnSpec With(int width, Alignment alignment, string? format) =>
            new ColumnSpec(Property, Script, Label) { Width = width, Alignment = alignment, Format = format };

        public static ColumnSpec ForProperty(string property, string? label = null)
        {
            ValidateName(property, nameof(property));
            return new ColumnSpec(property, null, label ?? property);
        }

        public static ColumnSpec ForScript(string label, string script)
        {
            ValidateName(label, nameof(label));
            if (string.IsNullOrWhiteSpace(script))
            {
                throw new ArgumentException("A calculated column needs a script.", nameof(script));
            }

            // Parse now so a typo fails at registration, not the first time output is formatted.
            ScriptBlock.Create(script);
            return new ColumnSpec(null, script, label);
        }

        private static void ValidateName(string value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("Value cannot be empty.", paramName);
            }
        }
    }

    /// <summary>A view before it is turned into the engine's <see cref="FormatViewDefinition"/>.</summary>
    public sealed class ViewSpec
    {
        public ViewSpec(ViewKind kind, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("A view needs a name.", nameof(name));
            }

            Kind = kind;
            Name = name;
        }

        public ViewKind Kind { get; }

        public string Name { get; }

        public bool IsDefault { get; set; }

        public string? GroupBy { get; set; }

        public string? GroupByLabel { get; set; }

        public bool AutoSize { get; set; }

        public bool HideTableHeaders { get; set; }

        public bool Wrap { get; set; }

        /// <summary>Wide views only: fixed column count, 0 for automatic.</summary>
        public int WideColumns { get; set; }

        public List<ColumnSpec> Columns { get; } = new List<ColumnSpec>();

        /// <summary>Builds the engine view definition.</summary>
        public FormatViewDefinition ToFormatViewDefinition()
        {
            if (Columns.Count == 0)
            {
                throw new InvalidOperationException($"View '{Name}' ({Kind}) has no columns.");
            }

            PSControl control = Kind switch
            {
                ViewKind.Table => BuildTable(),
                ViewKind.List => BuildList(),
                ViewKind.Wide => BuildWide(),
                _ => throw new InvalidOperationException($"Unknown view kind {Kind}."),
            };

            return new FormatViewDefinition(Name, control);
        }

        private TableControl BuildTable()
        {
            var table = TableControl.Create(outOfBand: false, autoSize: AutoSize, hideTableHeaders: HideTableHeaders);
            if (GroupBy is not null)
            {
                table.GroupByProperty(GroupBy, customControl: null, label: GroupByLabel ?? GroupBy);
            }

            foreach (var column in Columns)
            {
                table.AddHeader(column.Alignment, column.Width, column.Label);
            }

            var row = table.StartRowDefinition(wrap: Wrap);
            foreach (var column in Columns)
            {
                if (column.Property is not null)
                {
                    row.AddPropertyColumn(column.Property, column.Alignment, column.Format);
                }
                else
                {
                    row.AddScriptBlockColumn(column.Script!, column.Alignment, column.Format);
                }
            }

            return row.EndRowDefinition().EndTable();
        }

        private ListControl BuildList()
        {
            var list = ListControl.Create();
            if (GroupBy is not null)
            {
                list.GroupByProperty(GroupBy, customControl: null, label: GroupByLabel ?? GroupBy);
            }

            var entry = list.StartEntry();
            foreach (var column in Columns)
            {
                if (column.Property is not null)
                {
                    entry.AddItemProperty(column.Property, column.Label, column.Format);
                }
                else
                {
                    entry.AddItemScriptBlock(column.Script!, column.Label, column.Format);
                }
            }

            return entry.EndEntry().EndList();
        }

        private WideControl BuildWide()
        {
            var wide = WideControl.Create(outOfBand: false, autoSize: AutoSize, columns: (uint)Math.Max(0, WideColumns));
            if (GroupBy is not null)
            {
                wide.GroupByProperty(GroupBy, customControl: null, label: GroupByLabel ?? GroupBy);
            }

            var column = Columns[0];
            if (column.Property is not null)
            {
                wide.AddPropertyEntry(column.Property, column.Format);
            }
            else
            {
                wide.AddScriptBlockEntry(column.Script!, column.Format);
            }

            return wide.EndWideControl();
        }
    }

    /// <summary>All views and type extensions for one PowerShell type name.</summary>
    public sealed class TypeFormatSpec
    {
        public TypeFormatSpec(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                throw new ArgumentException("A type name is required.", nameof(typeName));
            }

            TypeName = typeName;
        }

        public string TypeName { get; }

        public List<ViewSpec> Views { get; } = new List<ViewSpec>();

        /// <summary>
        /// Views in registration order: the default view first, then tables, lists and wide views,
        /// each in the order they were declared.
        /// </summary>
        public IEnumerable<ViewSpec> OrderedViews =>
            Views.Select((view, index) => (view, index))
                 .OrderBy(x => x.view.IsDefault ? 0 : 1)
                 .ThenBy(x => (int)x.view.Kind)
                 .ThenBy(x => x.index)
                 .Select(x => x.view);

        public ExtendedTypeDefinition ToExtendedTypeDefinition()
        {
            // PowerShell allows a table and a list view with the same name (Format-Table -View and
            // Format-List -View pick by kind), so names only need to be unique within a kind.
            var duplicates = Views.GroupBy(v => (v.Kind, Name: v.Name.ToUpperInvariant()))
                                  .Where(g => g.Count() > 1)
                                  .Select(g => $"{g.Key.Kind} '{g.First().Name}'")
                                  .ToList();
            if (duplicates.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Type '{TypeName}' declares the same view more than once: {string.Join(", ", duplicates)}.");
            }

            if (Views.Count(v => v.IsDefault) > 1)
            {
                throw new InvalidOperationException($"Type '{TypeName}' marks more than one view as IsDefault.");
            }

            return new ExtendedTypeDefinition(TypeName, OrderedViews.Select(v => v.ToFormatViewDefinition()).ToList());
        }
    }
}
