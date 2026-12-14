// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Reflection;

namespace PSCodeFirst
{
    /// <summary>Turns the PSCodeFirst attributes on .NET types into view and type specifications.</summary>
    public static class AttributeReader
    {
        /// <summary>Reads every public type in the assembly that carries view or type attributes.</summary>
        public static ModuleFormatData ReadAssembly(Assembly assembly)
        {
            if (assembly is null)
            {
                throw new ArgumentNullException(nameof(assembly));
            }

            var data = new ModuleFormatData();
            foreach (var type in GetLoadableTypes(assembly).Where(t => t.IsPublic || t.IsNestedPublic).OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                var format = ReadViews(type);
                if (format is not null)
                {
                    data.Add(format);
                }

                var typeData = ReadTypeData(type);
                if (typeData is not null)
                {
                    data.Add(typeData);
                }
            }

            return data;
        }

        /// <summary>Reads the view attributes on one type. Returns null when it has none.</summary>
        public static TypeFormatSpec? ReadViews(Type type)
        {
            if (type is null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            var viewAttributes = type.GetCustomAttributes<PSViewAttribute>(inherit: false).ToList();
            if (viewAttributes.Count == 0)
            {
                return null;
            }

            var members = GetDisplayMembers(type);
            var defaultDisplay = type.GetCustomAttribute<PSDefaultDisplayPropertyAttribute>(inherit: false);
            var spec = new TypeFormatSpec(PowerShellTypeName(type));

            foreach (var attribute in viewAttributes)
            {
                var kind = attribute switch
                {
                    PSTableViewAttribute => ViewKind.Table,
                    PSListViewAttribute => ViewKind.List,
                    PSWideViewAttribute => ViewKind.Wide,
                    _ => throw new InvalidOperationException($"Unsupported view attribute {attribute.GetType().Name}."),
                };

                var view = new ViewSpec(kind, attribute.Name)
                {
                    IsDefault = attribute.IsDefault,
                    GroupBy = attribute.GroupBy,
                    GroupByLabel = attribute.GroupByLabel,
                };

                if (attribute.GroupBy is not null && !members.Any(m => m.Name.Equals(attribute.GroupBy, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException($"{type.FullName}: view '{attribute.Name}' groups by '{attribute.GroupBy}', which is not a public property.");
                }

                var columns = ResolveColumns(type, members, defaultDisplay, attribute.Name);

                switch (attribute)
                {
                    case PSTableViewAttribute table:
                        view.AutoSize = table.AutoSize;
                        view.HideTableHeaders = table.HideTableHeaders;
                        view.Wrap = table.Wrap;
                        view.Columns.AddRange(columns);
                        break;

                    case PSListViewAttribute:
                        view.Columns.AddRange(columns);
                        break;

                    case PSWideViewAttribute wide:
                        view.AutoSize = wide.AutoSize;
                        view.WideColumns = wide.Columns;
                        if (wide.Property is not null)
                        {
                            var member = members.FirstOrDefault(m => m.Name.Equals(wide.Property, StringComparison.OrdinalIgnoreCase))
                                ?? throw new InvalidOperationException($"{type.FullName}: wide view '{wide.Name}' shows '{wide.Property}', which is not a public property.");
                            view.Columns.Add(columns.FirstOrDefault(c => member.Name.Equals(c.Property, StringComparison.OrdinalIgnoreCase))
                                ?? ColumnSpec.ForProperty(member.Name));
                        }
                        else
                        {
                            view.Columns.AddRange(columns.Take(1));
                        }

                        break;
                }

                if (view.Columns.Count == 0)
                {
                    throw new InvalidOperationException($"{type.FullName}: view '{attribute.Name}' has no columns. Add [PSColumn] to at least one property.");
                }

                spec.Views.Add(view);
            }

            return spec;
        }

        /// <summary>Reads the type-extension attributes on one type. Returns null when it has none.</summary>
        public static TypeData? ReadTypeData(Type type)
        {
            if (type is null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            TypeData? typeData = null;
            var members = GetDisplayMembers(type);

            var defaultDisplay = type.GetCustomAttribute<PSDefaultDisplayPropertyAttribute>(inherit: false);
            if (defaultDisplay is not null)
            {
                foreach (var name in defaultDisplay.Properties)
                {
                    if (!members.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new InvalidOperationException($"{type.FullName}: [PSDefaultDisplayProperty] names '{name}', which is not a public property.");
                    }
                }

                typeData ??= new TypeData(PowerShellTypeName(type));
                typeData.DefaultDisplayPropertySet = new PropertySetData(defaultDisplay.Properties);
            }

            foreach (var member in members)
            {
                foreach (var alias in member.GetCustomAttributes<PSAliasPropertyAttribute>(inherit: true))
                {
                    typeData ??= new TypeData(PowerShellTypeName(type));
                    typeData.Members[alias.Alias] = new AliasPropertyData(alias.Alias, member.Name);
                }
            }

            return typeData;
        }

        /// <summary>The name PowerShell uses to match format data to a .NET type.</summary>
        public static string PowerShellTypeName(Type type) => type.FullName ?? type.Name;

        private static List<ColumnSpec> ResolveColumns(
            Type type,
            IReadOnlyList<MemberInfo> members,
            PSDefaultDisplayPropertyAttribute? defaultDisplay,
            string viewName)
        {
            bool anyExplicit = members.Any(m => m.IsDefined(typeof(PSColumnAttribute), inherit: true));
            var candidates = new List<(int Order, int Index, ColumnSpec Column)>();

            if (anyExplicit)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    var attributes = members[i].GetCustomAttributes<PSColumnAttribute>(inherit: true).ToList();
                    var attribute = attributes.FirstOrDefault(a => viewName.Equals(a.View, StringComparison.OrdinalIgnoreCase))
                                 ?? attributes.FirstOrDefault(a => a.View is null);
                    if (attribute is null)
                    {
                        continue;
                    }

                    candidates.Add((attribute.Order, i, ToColumn(members[i].Name, attribute)));
                }
            }
            else if (defaultDisplay is not null && defaultDisplay.Properties.Length > 0)
            {
                for (int i = 0; i < defaultDisplay.Properties.Length; i++)
                {
                    var member = members.First(m => m.Name.Equals(defaultDisplay.Properties[i], StringComparison.OrdinalIgnoreCase));
                    candidates.Add((int.MaxValue, i, ColumnSpec.ForProperty(member.Name)));
                }
            }
            else
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if (!members[i].IsDefined(typeof(PSHiddenColumnAttribute), inherit: true))
                    {
                        candidates.Add((int.MaxValue, i, ColumnSpec.ForProperty(members[i].Name)));
                    }
                }
            }

            return candidates.OrderBy(c => c.Order).ThenBy(c => c.Index).Select(c => c.Column).ToList();
        }

        private static ColumnSpec ToColumn(string memberName, PSColumnAttribute attribute)
        {
            var column = attribute.Expression is null
                ? ColumnSpec.ForProperty(memberName, attribute.Label)
                : ColumnSpec.ForScript(attribute.Label ?? memberName, attribute.Expression);

            return column.With(attribute.Width, attribute.Alignment, attribute.Format);
        }

        /// <summary>
        /// Public instance properties and fields, base class members first, each class in
        /// declaration order. Indexers are skipped.
        /// </summary>
        internal static IReadOnlyList<MemberInfo> GetDisplayMembers(Type type)
        {
            var hierarchy = new List<Type>();
            for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
            {
                hierarchy.Insert(0, current);
            }

            var result = new List<MemberInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

            // Walk derived classes first so an override or 'new' member wins, then restore base-first order.
            for (int level = hierarchy.Count - 1; level >= 0; level--)
            {
                var declared = hierarchy[level].GetProperties(flags)
                    .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                    .Cast<MemberInfo>()
                    .Concat(hierarchy[level].GetFields(flags))
                    .OrderBy(m => m.MetadataToken)
                    .ToList();

                var keep = declared.Where(m => seen.Add(m.Name)).ToList();
                result.InsertRange(0, keep);
            }

            return result;
        }

        private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                return e.Types.Where(t => t is not null)!;
            }
        }
    }
}
