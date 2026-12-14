// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;

namespace PSCodeFirst
{
    /// <summary>A free-form layout (CustomControl in format.ps1xml): text, values, new lines and indented frames.</summary>
    public sealed class CustomSpec
    {
        public List<CustomEntrySpec> Entries { get; } = new();

        /// <summary>True when any entry, at any depth, is selected by a condition.</summary>
        internal bool HasConditionalEntries =>
            Entries.Any(e => (e.SelectedBy?.Conditions.Count ?? 0) > 0 || e.Items.Any(ItemHasConditionalEntries));

        private static bool ItemHasConditionalEntries(CustomItemSpec item) => item switch
        {
            CustomExpressionSpec { Custom: { } nested } => nested.HasConditionalEntries,
            CustomFrameSpec frame => frame.Items.Any(ItemHasConditionalEntries),
            _ => false,
        };

        internal CustomControl ToCustomControl(bool outOfBand)
        {
            var builder = CustomControl.Create(outOfBand);
            foreach (var entry in Entries)
            {
                var entryBuilder = entry.SelectedBy is null
                    ? builder.StartEntry()
                    : builder.StartEntry(entry.SelectedBy.TypeNamesOrNull, entry.SelectedBy.ConditionEntries);
                foreach (var item in entry.Items)
                {
                    item.AddTo(entryBuilder);
                }

                entryBuilder.EndEntry();
            }

            return builder.EndControl();
        }
    }

    /// <summary>One entry of a custom layout. Entries with <see cref="SelectedBy"/> apply only to matching objects.</summary>
    public sealed class CustomEntrySpec
    {
        public EntrySelection? SelectedBy { get; set; }

        public List<CustomItemSpec> Items { get; } = new();
    }

    /// <summary>Base class for the parts of a custom layout.</summary>
    public abstract class CustomItemSpec
    {
        internal abstract void AddTo(CustomEntryBuilder builder);
    }

    public sealed class CustomTextSpec : CustomItemSpec
    {
        public CustomTextSpec(string text)
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
        }

        public string Text { get; }

        internal override void AddTo(CustomEntryBuilder builder) => builder.AddText(Text);
    }

    public sealed class CustomNewLineSpec : CustomItemSpec
    {
        public CustomNewLineSpec(int count = 1)
        {
            if (count < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "Count must be at least 1.");
            }

            Count = count;
        }

        public int Count { get; }

        internal override void AddTo(CustomEntryBuilder builder) => builder.AddNewline(Count);
    }

    /// <summary>A property or expression value (ExpressionBinding), optionally laid out by a nested custom control.</summary>
    public sealed class CustomExpressionSpec : CustomItemSpec
    {
        private CustomExpressionSpec(string? property, string? script)
        {
            Property = property;
            Script = script;
        }

        public string? Property { get; }

        public string? Script { get; }

        /// <summary>Format each element of a collection value in turn.</summary>
        public bool EnumerateCollection { get; init; }

        /// <summary>Only show this value when the PowerShell condition is true.</summary>
        public string? Condition { get; init; }

        /// <summary>Lay out the value with this nested custom control.</summary>
        public CustomSpec? Custom { get; init; }

        /// <summary>Returns a copy with the given options.</summary>
        public CustomExpressionSpec With(bool enumerateCollection, string? condition, CustomSpec? custom) =>
            new(Property, Script) { EnumerateCollection = enumerateCollection, Condition = condition, Custom = custom };

        public static CustomExpressionSpec ForProperty(string property) =>
            string.IsNullOrWhiteSpace(property) ? throw new ArgumentException("A property name is required.", nameof(property)) : new(property, null);

        public static CustomExpressionSpec ForScript(string script)
        {
            Scripts.Validate(script, "An expression");
            return new(null, script);
        }

        internal override void AddTo(CustomEntryBuilder builder)
        {
            var nested = Custom?.ToCustomControl(false);
            if (Property is not null)
            {
                builder.AddPropertyExpressionBinding(Property, EnumerateCollection, selectedByType: null, selectedByScript: Condition, customControl: nested);
            }
            else
            {
                builder.AddScriptBlockExpressionBinding(Script!, EnumerateCollection, selectedByType: null, selectedByScript: Condition, customControl: nested);
            }
        }
    }

    /// <summary>An indented block (Frame).</summary>
    public sealed class CustomFrameSpec : CustomItemSpec
    {
        public uint LeftIndent { get; init; }

        public uint RightIndent { get; init; }

        public uint FirstLineHanging { get; init; }

        public uint FirstLineIndent { get; init; }

        public List<CustomItemSpec> Items { get; } = new();

        internal override void AddTo(CustomEntryBuilder builder)
        {
            builder.StartFrame(LeftIndent, RightIndent, FirstLineHanging, FirstLineIndent);
            foreach (var item in Items)
            {
                item.AddTo(builder);
            }

            builder.EndFrame();
        }
    }
}
