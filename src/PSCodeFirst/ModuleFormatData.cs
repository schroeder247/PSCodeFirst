// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;

namespace PSCodeFirst
{
    /// <summary>
    /// Everything a module contributes to the session's formatting and type system: views per type
    /// name and type extensions (<see cref="TypeData"/>). Views and members for the same type name
    /// are merged, whether they came from attributes or from the builder.
    /// </summary>
    public sealed class ModuleFormatData
    {
        private readonly Dictionary<string, TypeFormatSpec> _formats = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TypeData> _types = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyCollection<TypeFormatSpec> Formats => _formats.Values;

        public IReadOnlyCollection<TypeData> Types => _types.Values;

        private readonly List<PropertySetSpec> _propertySets = new();

        /// <summary>Named property sets, which only load from types.ps1xml.</summary>
        public IReadOnlyList<PropertySetSpec> PropertySets => _propertySets;

        public bool IsEmpty => _formats.Count == 0 && _types.Count == 0 && _propertySets.Count == 0;

        public void AddPropertySet(string typeName, string name, IEnumerable<string> properties)
        {
            _propertySets.RemoveAll(p => p.TypeName.Equals(typeName, StringComparison.OrdinalIgnoreCase) && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            _propertySets.Add(new PropertySetSpec(typeName, name, properties.ToList()));
        }

        /// <summary>The types.ps1xml text for the named property sets, or null when there are none.</summary>
        public string? ToTypesXml()
        {
            if (_propertySets.Count == 0)
            {
                return null;
            }

            var types = new System.Xml.Linq.XElement("Types");
            foreach (var group in _propertySets.GroupBy(p => p.TypeName, StringComparer.OrdinalIgnoreCase))
            {
                types.Add(new System.Xml.Linq.XElement("Type",
                    new System.Xml.Linq.XElement("Name", group.Key),
                    new System.Xml.Linq.XElement("Members", group.Select(set =>
                        new System.Xml.Linq.XElement("PropertySet",
                            new System.Xml.Linq.XElement("Name", set.Name),
                            new System.Xml.Linq.XElement("ReferencedProperties", set.Properties.Select(p => new System.Xml.Linq.XElement("Name", p))))))));
            }

            return new System.Xml.Linq.XDocument(new System.Xml.Linq.XDeclaration("1.0", "utf-8", null), types).ToString();
        }

        public void Add(TypeFormatSpec format)
        {
            if (format is null)
            {
                throw new ArgumentNullException(nameof(format));
            }

            if (_formats.TryGetValue(format.TypeName, out var existing))
            {
                existing.Views.AddRange(format.Views);
                existing.AlsoAppliesTo.AddRange(format.AlsoAppliesTo);
                existing.EnumerableExpansion = format.EnumerableExpansion ?? existing.EnumerableExpansion;
            }
            else
            {
                _formats.Add(format.TypeName, format);
            }
        }

        public void Add(TypeData typeData)
        {
            if (typeData is null)
            {
                throw new ArgumentNullException(nameof(typeData));
            }

            if (!_types.TryGetValue(typeData.TypeName, out var existing))
            {
                _types.Add(typeData.TypeName, typeData);
                return;
            }

            foreach (var member in typeData.Members)
            {
                existing.Members[member.Key] = member.Value;
            }

            if (typeData.DefaultDisplayPropertySet is not null)
            {
                existing.DefaultDisplayPropertySet = typeData.DefaultDisplayPropertySet;
            }

            if (typeData.DefaultDisplayProperty is not null)
            {
                existing.DefaultDisplayProperty = typeData.DefaultDisplayProperty;
            }

            if (typeData.DefaultKeyPropertySet is not null)
            {
                existing.DefaultKeyPropertySet = typeData.DefaultKeyPropertySet;
            }

            if (typeData.PropertySerializationSet is not null)
            {
                existing.PropertySerializationSet = typeData.PropertySerializationSet;
            }

            if (typeData.SerializationMethod is not null)
            {
                existing.SerializationMethod = typeData.SerializationMethod;
            }

            if (typeData.StringSerializationSource is not null)
            {
                existing.StringSerializationSource = typeData.StringSerializationSource;
            }

            if (typeData.TargetTypeForDeserialization is not null)
            {
                existing.TargetTypeForDeserialization = typeData.TargetTypeForDeserialization;
            }

            if (typeData.TypeConverter is not null)
            {
                existing.TypeConverter = typeData.TypeConverter;
            }

            if (typeData.TypeAdapter is not null)
            {
                existing.TypeAdapter = typeData.TypeAdapter;
            }

            // Setting these adds a standard member even when the value is the default, and
            // PowerShell rejects settings that don't fit the serialization method, so copy only what is set.
            if (typeData.SerializationDepth != 0)
            {
                existing.SerializationDepth = typeData.SerializationDepth;
            }

            if (typeData.InheritPropertySerializationSet)
            {
                existing.InheritPropertySerializationSet = true;
            }

            existing.IsOverride |= typeData.IsOverride;
        }

        /// <summary>Gets or creates the format spec for a type name.</summary>
        internal TypeFormatSpec FormatFor(string typeName)
        {
            if (!_formats.TryGetValue(typeName, out var spec))
            {
                spec = new TypeFormatSpec(typeName);
                _formats.Add(typeName, spec);
            }

            return spec;
        }

        /// <summary>Gets or creates the type data for a type name.</summary>
        internal TypeData TypeDataFor(string typeName)
        {
            if (!_types.TryGetValue(typeName, out var data))
            {
                data = new TypeData(typeName);
                _types.Add(typeName, data);
            }

            return data;
        }

        /// <summary>
        /// Builds the engine's format objects, one per type name. These are the same objects
        /// <c>Get-FormatData</c> returns, so they can be piped to <c>Export-FormatData</c> to produce a
        /// signed format.ps1xml for environments that need one.
        /// </summary>
        /// <remarks>Types whose formatting needs format.ps1xml (<see cref="TypeFormatSpec.RequiresXml"/>) are left out; see <see cref="ToFormatXml"/>.</remarks>
        public IReadOnlyList<ExtendedTypeDefinition> ToExtendedTypeDefinitions() =>
            _formats.Values.Where(f => !f.RequiresXml && f.Views.Count > 0)
                           .OrderBy(f => f.TypeName, StringComparer.Ordinal)
                           .Select(f => f.ToExtendedTypeDefinition())
                           .ToList();

        /// <summary>True when some formatting can only be loaded from format.ps1xml.</summary>
        public bool RequiresFormatXml => _formats.Values.Any(f => f.RequiresXml);

        /// <summary>
        /// The format.ps1xml text for the types the engine's object loader can't represent, or null
        /// when there are none. Pass <paramref name="all"/> to get every type, for example to ship a
        /// signed format file.
        /// </summary>
        public string? ToFormatXml(bool all = false)
        {
            var specs = _formats.Values.Where(f => all || f.RequiresXml).OrderBy(f => f.TypeName, StringComparer.Ordinal).ToList();
            foreach (var spec in specs)
            {
                spec.Validate();
            }

            return specs.Count == 0 ? null : FormatXmlWriter.Write(specs);
        }
    }
}

namespace PSCodeFirst
{
    /// <summary>A named property set on a type (PropertySet in types.ps1xml).</summary>
    public sealed record PropertySetSpec(string TypeName, string Name, IReadOnlyList<string> Properties);
}
