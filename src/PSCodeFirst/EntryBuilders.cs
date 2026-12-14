// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Management.Automation;

namespace PSCodeFirst
{
    /// <summary>Chooses which objects an alternative row or entry applies to (EntrySelectedBy).</summary>
    public sealed class EntrySelectionBuilder
    {
        internal EntrySelection Selection { get; } = new();

        /// <summary>Objects of this .NET type, or with it in their PSTypeNames.</summary>
        public EntrySelectionBuilder Type<TObject>() => Type(AttributeReader.PowerShellTypeName(typeof(TObject)));

        public EntrySelectionBuilder Type(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                throw new ArgumentException("A type name is required.", nameof(typeName));
            }

            Selection.TypeNames.Add(typeName);
            return this;
        }

        /// <summary>Objects for which this PowerShell condition is true, with <c>$_</c> as the object.</summary>
        public EntrySelectionBuilder When(string condition)
        {
            Scripts.Validate(condition, "A selection condition");
            Selection.Conditions.Add(condition);
            return this;
        }
    }

    /// <summary>The columns of an alternative table row.</summary>
    public sealed class TableRowBuilder
    {
        private readonly List<ColumnSpec> _columns;

        internal TableRowBuilder(List<ColumnSpec> columns)
        {
            _columns = columns;
        }

        public TableRowBuilder Column(string property, Alignment alignment = Alignment.Undefined, string? format = null)
        {
            _columns.Add(ColumnSpec.ForProperty(property).With(0, alignment, format));
            return this;
        }

        public TableRowBuilder Calculated(string script, Alignment alignment = Alignment.Undefined, string? format = null)
        {
            _columns.Add(ColumnSpec.ForScript("Value", script).With(0, alignment, format));
            return this;
        }
    }

    /// <summary>The items of an alternative list entry.</summary>
    public sealed class ListEntryBuilder
    {
        private readonly List<ColumnSpec> _columns;

        internal ListEntryBuilder(List<ColumnSpec> columns)
        {
            _columns = columns;
        }

        public ListEntryBuilder Item(string property, string? label = null, string? format = null, string? condition = null)
        {
            _columns.Add(ColumnSpec.ForProperty(property, label).With(0, Alignment.Undefined, format, condition));
            return this;
        }

        public ListEntryBuilder Calculated(string label, string script, string? format = null, string? condition = null)
        {
            _columns.Add(ColumnSpec.ForScript(label, script).With(0, Alignment.Undefined, format, condition));
            return this;
        }
    }

    /// <summary>A custom view (CustomControl): free-form text, values, new lines and indented frames.</summary>
    public sealed class CustomViewBuilder<T> : ViewBuilderBase
    {
        private readonly CustomLayoutBuilder _layout = new();

        internal CustomViewBuilder(string name) : base(ViewKind.Custom, name)
        {
            Spec.Custom = _layout.Spec;
        }

        /// <summary>The layout used for every object, unless an <see cref="EntryFor"/> matches.</summary>
        public CustomViewBuilder<T> Layout(Action<CustomItemsBuilder> items)
        {
            _layout.Entry(items);
            return this;
        }

        public CustomViewBuilder<T> EntryFor(Action<EntrySelectionBuilder> select, Action<CustomItemsBuilder> items)
        {
            _layout.EntryFor(select, items);
            return this;
        }

        public CustomViewBuilder<T> GroupBy(string property, string? label = null, Action<CustomLayoutBuilder>? header = null)
        {
            SetGroupBy(property, null, label, header);
            return this;
        }

        public CustomViewBuilder<T> GroupByScript(string script, string? label = null, Action<CustomLayoutBuilder>? header = null)
        {
            SetGroupBy(null, script, label, header);
            return this;
        }

        public CustomViewBuilder<T> OutOfBand(bool value = true)
        {
            Spec.OutOfBand = value;
            return this;
        }

        public CustomViewBuilder<T> AsDefault(bool value = true)
        {
            Spec.IsDefault = value;
            return this;
        }
    }

    /// <summary>The entries of a custom layout: a default entry plus entries for particular objects.</summary>
    public sealed class CustomLayoutBuilder
    {
        internal CustomSpec Spec { get; } = new();

        internal static CustomSpec Build(Action<CustomLayoutBuilder> configure)
        {
            var builder = new CustomLayoutBuilder();
            configure(builder);
            return builder.Spec;
        }

        public CustomLayoutBuilder Entry(Action<CustomItemsBuilder> items)
        {
            var entry = new CustomEntrySpec();
            items(new CustomItemsBuilder(entry.Items));
            Spec.Entries.Add(entry);
            return this;
        }

        public CustomLayoutBuilder EntryFor(Action<EntrySelectionBuilder> select, Action<CustomItemsBuilder> items)
        {
            var selection = new EntrySelectionBuilder();
            select(selection);
            var entry = new CustomEntrySpec { SelectedBy = selection.Selection };
            items(new CustomItemsBuilder(entry.Items));
            Spec.Entries.Add(entry);
            return this;
        }
    }

    /// <summary>The parts of a custom layout entry, in order.</summary>
    public sealed class CustomItemsBuilder
    {
        private readonly List<CustomItemSpec> _items;

        internal CustomItemsBuilder(List<CustomItemSpec> items)
        {
            _items = items;
        }

        public CustomItemsBuilder Text(string text)
        {
            _items.Add(new CustomTextSpec(text));
            return this;
        }

        public CustomItemsBuilder NewLine(int count = 1)
        {
            _items.Add(new CustomNewLineSpec(count));
            return this;
        }

        /// <summary>A property value. <paramref name="layout"/> formats the value with a nested custom layout.</summary>
        public CustomItemsBuilder Property(string property, bool enumerateCollection = false, string? condition = null, Action<CustomLayoutBuilder>? layout = null)
        {
            ValidateCondition(condition);
            _items.Add(CustomExpressionSpec.ForProperty(property).With(enumerateCollection, condition, layout is null ? null : CustomLayoutBuilder.Build(layout)));
            return this;
        }

        /// <summary>The value of a PowerShell expression, with <c>$_</c> as the object.</summary>
        public CustomItemsBuilder Script(string script, bool enumerateCollection = false, string? condition = null, Action<CustomLayoutBuilder>? layout = null)
        {
            ValidateCondition(condition);
            _items.Add(CustomExpressionSpec.ForScript(script).With(enumerateCollection, condition, layout is null ? null : CustomLayoutBuilder.Build(layout)));
            return this;
        }

        /// <summary>An indented block.</summary>
        public CustomItemsBuilder Frame(Action<CustomItemsBuilder> items, uint leftIndent = 0, uint rightIndent = 0, uint firstLineHanging = 0, uint firstLineIndent = 0)
        {
            if (firstLineHanging != 0 && firstLineIndent != 0)
            {
                throw new ArgumentException("A frame can have a first-line hanging indent or a first-line indent, not both.");
            }

            var frame = new CustomFrameSpec { LeftIndent = leftIndent, RightIndent = rightIndent, FirstLineHanging = firstLineHanging, FirstLineIndent = firstLineIndent };
            items(new CustomItemsBuilder(frame.Items));
            _items.Add(frame);
            return this;
        }

        private static void ValidateCondition(string? condition)
        {
            if (condition is not null)
            {
                Scripts.Validate(condition, "An item condition");
            }
        }
    }
}
