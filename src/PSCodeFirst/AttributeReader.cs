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

                ReadCodeMembers(type, data);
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
            var expansion = type.GetCustomAttribute<PSEnumerableExpansionAttribute>(inherit: false);
            if (viewAttributes.Count == 0 && expansion is null)
            {
                return null;
            }

            var members = GetDisplayMembers(type);
            var defaultDisplay = type.GetCustomAttribute<PSDefaultDisplayPropertyAttribute>(inherit: false);
            var spec = new TypeFormatSpec(PowerShellTypeName(type)) { EnumerableExpansion = expansion?.Expand };
            var alsoAppliesTo = type.GetCustomAttribute<PSViewAlsoAppliesToAttribute>(inherit: false);
            if (alsoAppliesTo is not null)
            {
                spec.AlsoAppliesTo.AddRange(alsoAppliesTo.TypeNames);
            }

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
                    GroupByScript = attribute.GroupByScript,
                    OutOfBand = attribute.OutOfBand,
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

            spec.Validate();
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

            var keys = type.GetCustomAttribute<PSDefaultKeyPropertyAttribute>(inherit: false);
            if (keys is not null)
            {
                foreach (var name in keys.Properties.Where(n => !members.Any(m => m.Name.Equals(n, StringComparison.OrdinalIgnoreCase))))
                {
                    throw new InvalidOperationException($"{type.FullName}: [PSDefaultKeyProperty] names '{name}', which is not a public property.");
                }

                typeData ??= new TypeData(PowerShellTypeName(type));
                typeData.DefaultKeyPropertySet = new PropertySetData(keys.Properties);
            }

            var converter = type.GetCustomAttribute<PSTypeConverterAttribute>(inherit: false);
            if (converter is not null)
            {
                typeData ??= new TypeData(PowerShellTypeName(type));
                typeData.TypeConverter = converter.ConverterType;
            }

            return typeData;
        }

        /// <summary>
        /// Reads [PSCodeProperty] and [PSCodeMethod] on public static methods of a type and adds the
        /// members to the type data of their target types.
        /// </summary>
        public static void ReadCodeMembers(Type type, ModuleFormatData data)
        {
            if (type is null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            if (data is null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                foreach (var property in method.GetCustomAttributes<PSCodePropertyAttribute>(inherit: false))
                {
                    RequireFirstParameterPSObject(method, "[PSCodeProperty]");
                    if (method.GetParameters().Length != 1 || method.ReturnType == typeof(void))
                    {
                        throw new InvalidOperationException($"{type.FullName}.{method.Name}: a [PSCodeProperty] getter must take one PSObject and return a value.");
                    }

                    MethodInfo? setter = null;
                    if (property.SetterMethod is not null)
                    {
                        setter = type.GetMethod(property.SetterMethod, BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(PSObject), typeof(object) }, null)
                            ?? throw new InvalidOperationException($"{type.FullName}: setter '{property.SetterMethod}' for code property '{property.Name}' must be public static void {property.SetterMethod}(PSObject, object).");
                    }

                    var typeData = data.TypeDataFor(PowerShellTypeName(property.TargetType));
                    typeData.Members[property.Name] = new CodePropertyData(property.Name, method, setter) { IsHidden = property.IsHidden };
                }

                foreach (var codeMethod in method.GetCustomAttributes<PSCodeMethodAttribute>(inherit: false))
                {
                    RequireFirstParameterPSObject(method, "[PSCodeMethod]");
                    var typeData = data.TypeDataFor(PowerShellTypeName(codeMethod.TargetType));
                    typeData.Members[codeMethod.Name] = new CodeMethodData(codeMethod.Name, method);
                }
            }
        }

        private static void RequireFirstParameterPSObject(MethodInfo method, string what)
        {
            var parameters = method.GetParameters();
            if (parameters.Length == 0 || parameters[0].ParameterType != typeof(PSObject))
            {
                throw new InvalidOperationException($"{method.DeclaringType?.FullName}.{method.Name}: {what} methods must take a PSObject as their first parameter.");
            }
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

                    candidates.Add((attribute.Order, i, ToColumn(type, members[i].Name, attribute)));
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

        private static ColumnSpec ToColumn(Type type, string memberName, PSColumnAttribute attribute)
        {
            var label = attribute.Label;
            if (attribute.LabelResourceType is not null)
            {
                if (label is null)
                {
                    throw new InvalidOperationException($"{type.FullName}.{memberName}: LabelResourceType needs Label set to the name of a resource string.");
                }

                var resource = attribute.LabelResourceType.GetProperty(label, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (resource is null || resource.PropertyType != typeof(string))
                {
                    throw new InvalidOperationException($"{type.FullName}.{memberName}: {attribute.LabelResourceType.FullName} has no static string property '{label}'.");
                }

                // Resolved for the current UI culture when the module is imported, which is when
                // format.ps1xml resources are resolved too.
                label = (string?)resource.GetValue(null) ?? label;
            }

            var column = attribute.Expression is null
                ? ColumnSpec.ForProperty(memberName, label)
                : ColumnSpec.ForScript(label ?? memberName, attribute.Expression);

            return column.With(attribute.Width, attribute.Alignment, attribute.Format, attribute.Condition);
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
