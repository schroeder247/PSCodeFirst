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

        public bool IsEmpty => _formats.Count == 0 && _types.Count == 0;

        public void Add(TypeFormatSpec format)
        {
            if (format is null)
            {
                throw new ArgumentNullException(nameof(format));
            }

            if (_formats.TryGetValue(format.TypeName, out var existing))
            {
                existing.Views.AddRange(format.Views);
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
        public IReadOnlyList<ExtendedTypeDefinition> ToExtendedTypeDefinitions() =>
            _formats.Values.OrderBy(f => f.TypeName, StringComparer.Ordinal)
                           .Select(f => f.ToExtendedTypeDefinition())
                           .ToList();
    }
}
