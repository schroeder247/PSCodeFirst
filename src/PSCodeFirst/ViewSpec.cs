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
        Custom = 3,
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

        /// <summary>List items only: show the item only when this PowerShell condition is true.</summary>
        public string? Condition { get; init; }

        /// <summary>Returns a copy with the given display options.</summary>
        public ColumnSpec With(int width, Alignment alignment, string? format, string? condition = null)
        {
            if (condition is not null)
            {
                Scripts.Validate(condition, "An item condition");
            }

            return new ColumnSpec(Property, Script, Label) { Width = width, Alignment = alignment, Format = format, Condition = condition ?? Condition };
        }

        /// <summary>Returns a copy with a different label.</summary>
        public ColumnSpec WithLabel(string label) =>
            new ColumnSpec(Property, Script, label) { Width = Width, Alignment = Alignment, Format = Format, Condition = Condition };

        public static ColumnSpec ForProperty(string property, string? label = null)
        {
            ValidateName(property, nameof(property));
            return new ColumnSpec(property, null, label ?? property);
        }

        public static ColumnSpec ForScript(string label, string script)
        {
            ValidateName(label, nameof(label));
            Scripts.Validate(script, "A calculated column");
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

    /// <summary>Which objects an alternative row or entry applies to, like EntrySelectedBy in format.ps1xml.</summary>
    public sealed class EntrySelection
    {
        public List<string> TypeNames { get; } = new();

        /// <summary>PowerShell conditions; the entry applies when any is true.</summary>
        public List<string> Conditions { get; } = new();

        public bool IsEmpty => TypeNames.Count == 0 && Conditions.Count == 0;

        internal IEnumerable<DisplayEntry>? ConditionEntries =>
            Conditions.Count == 0 ? null : Conditions.Select(c => new DisplayEntry(c, DisplayEntryValueType.ScriptBlock)).ToList();

        internal IEnumerable<string>? TypeNamesOrNull => TypeNames.Count == 0 ? null : TypeNames;
    }

    /// <summary>An alternative table row or list/wide entry for some objects.</summary>
    public sealed class EntrySpec
    {
        public EntrySpec(EntrySelection selectedBy)
        {
            if (selectedBy is null || selectedBy.IsEmpty)
            {
                throw new ArgumentException("An alternative entry needs at least one type name or condition.", nameof(selectedBy));
            }

            SelectedBy = selectedBy;
        }

        public EntrySelection SelectedBy { get; }

        public List<ColumnSpec> Columns { get; } = new();

        /// <summary>Tables only.</summary>
        public bool Wrap { get; set; }
    }

    /// <summary>A view before it is turned into the engine's format objects or format.ps1xml.</summary>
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

        public bool OutOfBand { get; set; }

        /// <summary>Group by this property...</summary>
        public string? GroupBy { get; set; }

        /// <summary>...or by this PowerShell expression.</summary>
        public string? GroupByScript { get; set; }

        public string? GroupByLabel { get; set; }

        /// <summary>Optional custom layout for the group header.</summary>
        public CustomSpec? GroupByCustom { get; set; }

        public bool AutoSize { get; set; }

        public bool HideTableHeaders { get; set; }

        public bool Wrap { get; set; }

        /// <summary>Wide views only: fixed column count, 0 for automatic.</summary>
        public int WideColumns { get; set; }

        /// <summary>The default row (table), entry (list) or item (wide, first column).</summary>
        public List<ColumnSpec> Columns { get; } = new();

        /// <summary>Alternative rows or entries for particular types or conditions.</summary>
        public List<EntrySpec> AlternateEntries { get; } = new();

        /// <summary>Custom views only.</summary>
        public CustomSpec? Custom { get; set; }

        internal bool HasGrouping => GroupBy is not null || GroupByScript is not null;

        /// <summary>
        /// True when the engine's object loader can't represent this view, so it must be loaded
        /// from format.ps1xml instead. As of PowerShell 7.7 the object loader ignores
        /// HideTableHeaders, rejects tables with more than one row definition, and drops entry
        /// conditions (LoadAppliesToSectionFromObjectModel has a TODO there: a condition-only entry
        /// is never used, a type plus condition entry is used for every object of the type). The
        /// object model also has no way to set a list item's condition.
        /// </summary>
        public bool RequiresXml =>
            (Kind == ViewKind.Table && (HideTableHeaders || AlternateEntries.Count > 0)) ||
            AlternateEntries.Any(e => e.SelectedBy.Conditions.Count > 0) ||
            (Custom?.HasConditionalEntries ?? false) || (GroupByCustom?.HasConditionalEntries ?? false) ||
            (Kind == ViewKind.List && (Columns.Any(c => c.Condition is not null) || AlternateEntries.Any(e => e.Columns.Any(c => c.Condition is not null))));

        internal void Validate(string typeName)
        {
            if (Kind == ViewKind.Custom)
            {
                if (Custom is null || Custom.Entries.Count == 0)
                {
                    throw new InvalidOperationException($"{typeName}: custom view '{Name}' has no entries.");
                }
            }
            else if (Columns.Count == 0)
            {
                throw new InvalidOperationException($"{typeName}: view '{Name}' ({Kind}) has no columns.");
            }

            if (GroupBy is not null && GroupByScript is not null)
            {
                throw new InvalidOperationException($"{typeName}: view '{Name}' groups by both a property and a script.");
            }

            if (OutOfBand && HasGrouping)
            {
                throw new InvalidOperationException($"{typeName}: view '{Name}' is out-of-band, which PowerShell doesn't allow with grouping.");
            }

            if (OutOfBand && Kind is ViewKind.Table or ViewKind.Wide)
            {
                throw new InvalidOperationException($"{typeName}: view '{Name}' is out-of-band; PowerShell only allows that for list and custom views.");
            }

            if (Kind == ViewKind.Table)
            {
                var mismatch = AlternateEntries.FirstOrDefault(e => e.Columns.Count != Columns.Count);
                if (mismatch is not null)
                {
                    throw new InvalidOperationException($"{typeName}: an alternative row in table '{Name}' has {mismatch.Columns.Count} columns; the headers have {Columns.Count}.");
                }
            }

            if (Kind != ViewKind.List && (Columns.Any(c => c.Condition is not null) || AlternateEntries.Any(e => e.Columns.Any(c => c.Condition is not null))))
            {
                throw new InvalidOperationException($"{typeName}: view '{Name}' has item conditions, which only list views support.");
            }

            if (Kind is ViewKind.Table or ViewKind.Wide && AlternateEntries.Any(e => e.SelectedBy.Conditions.Count > 0))
            {
                // FormatViewGenerator_Table.cs and FormatViewGenerator_Wide.cs build TypeMatchItem
                // without the object, so PowerShell evaluates the condition against $null: the entry
                // is used for every object or for none, and a PropertyName condition throws a
                // NullReferenceException. Only list and custom views honor it.
                throw new InvalidOperationException(
                    $"{typeName}: {Kind.ToString().ToLowerInvariant()} view '{Name}' selects an entry by condition. PowerShell (through 7.7) evaluates conditions on table rows and wide entries against $null, not the object, so the entry would apply to every object or to none; select by type name instead, or use a list or custom view.");
            }

            if (Kind is ViewKind.Wide && AlternateEntries.Any(e => e.Columns.Count != 1))
            {
                throw new InvalidOperationException($"{typeName}: each alternative entry of wide view '{Name}' needs exactly one item.");
            }
        }

        /// <summary>Builds the engine view definition. Views where <see cref="RequiresXml"/> is true are rejected.</summary>
        public FormatViewDefinition ToFormatViewDefinition()
        {
            if (RequiresXml)
            {
                throw new InvalidOperationException($"View '{Name}' uses features the engine's object loader doesn't support; it has to be loaded from format.ps1xml (see FormatXmlWriter).");
            }

            PSControl control = Kind switch
            {
                ViewKind.Table => BuildTable(),
                ViewKind.List => BuildList(),
                ViewKind.Wide => BuildWide(),
                ViewKind.Custom => Custom!.ToCustomControl(OutOfBand),
                _ => throw new InvalidOperationException($"Unknown view kind {Kind}."),
            };

            control.OutOfBand = OutOfBand;
            if (HasGrouping)
            {
                control.GroupBy = new PSControlGroupBy
                {
                    Expression = GroupBy is not null
                        ? new DisplayEntry(GroupBy, DisplayEntryValueType.Property)
                        : new DisplayEntry(GroupByScript!, DisplayEntryValueType.ScriptBlock),
                    Label = GroupByLabel ?? GroupBy,
                    CustomControl = GroupByCustom?.ToCustomControl(false),
                };
            }

            return new FormatViewDefinition(Name, control);
        }

        private TableControl BuildTable()
        {
            var table = TableControl.Create(outOfBand: OutOfBand, autoSize: AutoSize, hideTableHeaders: HideTableHeaders);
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
            var list = ListControl.Create(outOfBand: OutOfBand);
            AddListEntry(list, null, Columns);
            foreach (var entry in AlternateEntries)
            {
                AddListEntry(list, entry.SelectedBy, entry.Columns);
            }

            return list.EndList();
        }

        private static void AddListEntry(ListControlBuilder list, EntrySelection? selectedBy, List<ColumnSpec> columns)
        {
            var entry = selectedBy is null ? list.StartEntry() : list.StartEntry(selectedBy.TypeNamesOrNull, selectedBy.ConditionEntries);
            foreach (var column in columns)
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

            entry.EndEntry();
        }

        private WideControl BuildWide()
        {
            var wide = WideControl.Create(outOfBand: OutOfBand, autoSize: AutoSize, columns: (uint)Math.Max(0, WideColumns));
            AddWideEntry(wide, Columns[0], null);
            foreach (var entry in AlternateEntries)
            {
                AddWideEntry(wide, entry.Columns[0], entry.SelectedBy);
            }

            return wide.EndWideControl();
        }

        private static void AddWideEntry(WideControlBuilder wide, ColumnSpec column, EntrySelection? selectedBy)
        {
            if (column.Property is not null)
            {
                wide.AddPropertyEntry(column.Property, column.Format, selectedBy?.TypeNamesOrNull, selectedBy?.ConditionEntries);
            }
            else
            {
                wide.AddScriptBlockEntry(column.Script!, column.Format, selectedBy?.TypeNamesOrNull, selectedBy?.ConditionEntries);
            }
        }
    }

    /// <summary>All views and formatting settings for one PowerShell type name.</summary>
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

        /// <summary>Other type names the views also apply to (ViewSelectedBy with several TypeName entries).</summary>
        public List<string> AlsoAppliesTo { get; } = new();

        public List<ViewSpec> Views { get; } = new();

        /// <summary>Collection expansion for this type. Always loaded through format.ps1xml.</summary>
        public PSEnumerableExpansion? EnumerableExpansion { get; set; }

        public IReadOnlyList<string> AllTypeNames => new[] { TypeName }.Concat(AlsoAppliesTo).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// Views in registration order: the default view first, then tables, lists, wide and custom
        /// views, each in the order they were declared.
        /// </summary>
        public IEnumerable<ViewSpec> OrderedViews =>
            Views.Select((view, index) => (view, index))
                 .OrderBy(x => x.view.IsDefault ? 0 : 1)
                 .ThenBy(x => (int)x.view.Kind)
                 .ThenBy(x => x.index)
                 .Select(x => x.view);

        /// <summary>True when any part of this type's formatting must be loaded from format.ps1xml.</summary>
        public bool RequiresXml => EnumerableExpansion is not null || Views.Any(v => v.RequiresXml);

        public void Validate()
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

            foreach (var view in Views)
            {
                view.Validate(TypeName);
            }
        }

        /// <summary>The engine object for this type. Only valid when <see cref="RequiresXml"/> is false.</summary>
        public ExtendedTypeDefinition ToExtendedTypeDefinition()
        {
            Validate();
            var definition = new ExtendedTypeDefinition(TypeName, OrderedViews.Select(v => v.ToFormatViewDefinition()).ToList());
            foreach (var other in AllTypeNames.Skip(1))
            {
                definition.TypeNames.Add(other);
            }

            return definition;
        }
    }

    internal static class Scripts
    {
        /// <summary>Parses now so a typo fails at registration, not the first time output is formatted.</summary>
        public static void Validate(string script, string what)
        {
            if (string.IsNullOrWhiteSpace(script))
            {
                throw new ArgumentException($"{what} needs a script.", nameof(script));
            }

            ScriptBlock.Create(script);
        }
    }
}
