// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

// Every types.ps1xml feature, declared in C#: NoteProperty, AliasProperty, ScriptProperty (get and
// set), CodeProperty (get and set), ScriptMethod, CodeMethod, PropertySet, MemberSet, hidden
// members, DefaultDisplayProperty, DefaultDisplayPropertySet, DefaultKeyPropertySet,
// TypeConverter, TypeAdapter, IsOverride and the serialization settings.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Management.Automation;
using PSCodeFirst;

[assembly: PSModule(Guid = "0d6c1f3e-9a57-4f0a-8f43-5c3a2d7e9b10", Description = "Exercises every types.ps1xml feature.")]

namespace TypeShowcase
{
    [PSDefaultDisplayProperty("Name", "Size")]
    [PSDefaultKeyProperty("Name")]
    public sealed class Item
    {
        [PSAliasProperty("Title")]
        public string Name { get; set; } = "";

        public long Size { get; set; }

        public string Owner { get; set; } = "";

        public string Secret { get; set; } = "hidden";

        // Code members declared with attributes on static methods.
        [PSCodeProperty(typeof(Item), "SizeKB", SetterMethod = nameof(SetSizeKB))]
        public static object GetSizeKB(PSObject instance) => ((Item)instance.BaseObject).Size / 1024.0;

        public static void SetSizeKB(PSObject instance, object value) => ((Item)instance.BaseObject).Size = (long)(Convert.ToDouble(value, CultureInfo.InvariantCulture) * 1024);

        [PSCodeMethod(typeof(Item), "Describe")]
        public static string Describe(PSObject instance, string prefix) => prefix + ((Item)instance.BaseObject).Name;
    }

    /// <summary>Converted from "x,y" strings by a PSTypeConverter.</summary>
    [PSTypeConverter(typeof(PointConverter))]
    public sealed class Point
    {
        public int X { get; set; }

        public int Y { get; set; }
    }

    public sealed class PointConverter : PSTypeConverter
    {
        public override bool CanConvertFrom(object sourceValue, Type destinationType) => sourceValue is string s && s.Contains(',');

        public override object ConvertFrom(object sourceValue, Type destinationType, IFormatProvider formatProvider, bool ignoreCase)
        {
            var parts = ((string)sourceValue).Split(',');
            return new Point { X = int.Parse(parts[0], CultureInfo.InvariantCulture), Y = int.Parse(parts[1], CultureInfo.InvariantCulture) };
        }

        public override bool CanConvertTo(object sourceValue, Type destinationType) => destinationType == typeof(string);

        public override object ConvertTo(object sourceValue, Type destinationType, IFormatProvider formatProvider, bool ignoreCase)
        {
            var p = (Point)sourceValue;
            return $"{p.X},{p.Y}";
        }
    }

    /// <summary>A property bag that PowerShell sees through a type adapter: each key is a property.</summary>
    public sealed class Bag
    {
        public Dictionary<string, object?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class BagAdapter : PSPropertyAdapter
    {
        public override Collection<PSAdaptedProperty> GetProperties(object baseObject) =>
            new(((Bag)baseObject).Values.Keys.Select(k => new PSAdaptedProperty(k, null)).ToList());

        public override PSAdaptedProperty? GetProperty(object baseObject, string propertyName) =>
            ((Bag)baseObject).Values.ContainsKey(propertyName) ? new PSAdaptedProperty(propertyName, null) : null;

        public override bool IsSettable(PSAdaptedProperty adaptedProperty) => true;

        public override bool IsGettable(PSAdaptedProperty adaptedProperty) => true;

        public override object? GetPropertyValue(PSAdaptedProperty adaptedProperty) => ((Bag)adaptedProperty.BaseObject).Values[adaptedProperty.Name];

        public override void SetPropertyValue(PSAdaptedProperty adaptedProperty, object value) => ((Bag)adaptedProperty.BaseObject).Values[adaptedProperty.Name] = value;

        public override string GetPropertyTypeName(PSAdaptedProperty adaptedProperty) => typeof(object).FullName!;
    }

    [Cmdlet(VerbsCommon.New, "ShowcaseItem")]
    [OutputType(typeof(Item))]
    public sealed class NewShowcaseItemCommand : PSCmdlet
    {
        [Parameter(Mandatory = true, Position = 0)]
        public string Name { get; set; } = "";

        [Parameter]
        public long Size { get; set; } = 2048;

        protected override void ProcessRecord() => WriteObject(new Item { Name = Name, Size = Size, Owner = "ops" });
    }

    [Cmdlet(VerbsCommon.New, "ShowcaseBag")]
    public sealed class NewShowcaseBagCommand : PSCmdlet
    {
        protected override void ProcessRecord()
        {
            var bag = new Bag();
            bag.Values["Color"] = "red";
            bag.Values["Count"] = 3;
            WriteObject(bag);
        }
    }

    public static class Members
    {
        public static object GetOwnerUpper(PSObject instance) => ((Item)instance.BaseObject).Owner.ToUpperInvariant();

        public static int Scale(PSObject instance, int factor) => (int)((Item)instance.BaseObject).Size * factor;
    }

    public sealed class TypeShowcaseModule : PSModuleDefinition
    {
        protected override void ConfigureTypes(TypeBuilder types)
        {
            types.For<Item>()
                .NoteProperty("Kind", "file")
                .NoteProperty("InternalId", 7, hidden: true)
                .AliasProperty("Bytes", "Size", typeof(long))
                .ScriptProperty("SizeMB", "$this.Size / 1MB", setter: "$this.Size = [long]($args[0] * 1MB)")
                .CodeProperty("OwnerUpper", Members.GetOwnerUpper)
                .ScriptMethod("Grow", "$this.Size += $args[0]; $this.Size")
                .CodeMethod("Scale", (Func<PSObject, int, int>)Members.Scale)
                .PropertySet("Basic", "Name", "Size")
                .MemberSet("Audit", m => m.NoteProperty("CreatedBy", "PSCodeFirst").ScriptProperty("NameLength", "$this.Name.Length"))
                .DefaultDisplayProperty("Name")
                .Serialization("SpecificProperties", depth: 1, properties: new[] { "Name", "Size" }, deserializeAs: null)
                .Override(false);

            types.For<Bag>().TypeAdapter(typeof(BagAdapter));

            // A PSTypeName-only object: string serialization from a property.
            types.For("TypeShowcase.Token")
                .Serialization("String", stringSource: "Value");
        }
    }
}
