// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Management.Automation;
using System.Management.Automation.Runspaces;

namespace PSCodeFirst
{
    /// <summary>
    /// Defines views in code, for what attributes cannot express: views for types you don't own,
    /// calculated columns, several differently-shaped views, and objects identified only by a
    /// PSTypeName (such as <c>[pscustomobject]@{ PSTypeName = 'My.Thing' }</c>).
    /// </summary>
    public sealed class FormatBuilder
    {
        private readonly ModuleFormatData _data;

        internal FormatBuilder(ModuleFormatData data)
        {
            _data = data;
        }

        /// <summary>Creates a standalone builder, for tests or for exporting format data.</summary>
        public FormatBuilder() : this(new ModuleFormatData()) { }

        /// <summary>The data built so far.</summary>
        public ModuleFormatData Data => _data;

        public FormatBuilder Table<T>(string name, Action<TableViewBuilder<T>> configure) =>
            Add(AttributeReader.PowerShellTypeName(typeof(T)), new TableViewBuilder<T>(name), configure);

        public FormatBuilder Table(string typeName, string name, Action<TableViewBuilder<PSObject>> configure) =>
            Add(typeName, new TableViewBuilder<PSObject>(name), configure);

        public FormatBuilder List<T>(string name, Action<ListViewBuilder<T>> configure) =>
            Add(AttributeReader.PowerShellTypeName(typeof(T)), new ListViewBuilder<T>(name), configure);

        public FormatBuilder List(string typeName, string name, Action<ListViewBuilder<PSObject>> configure) =>
            Add(typeName, new ListViewBuilder<PSObject>(name), configure);

        public FormatBuilder Wide<T>(string name, Action<WideViewBuilder<T>> configure) =>
            Add(AttributeReader.PowerShellTypeName(typeof(T)), new WideViewBuilder<T>(name), configure);

        public FormatBuilder Wide(string typeName, string name, Action<WideViewBuilder<PSObject>> configure) =>
            Add(typeName, new WideViewBuilder<PSObject>(name), configure);

        public FormatBuilder Custom<T>(string name, Action<CustomViewBuilder<T>> configure) =>
            Add(AttributeReader.PowerShellTypeName(typeof(T)), new CustomViewBuilder<T>(name), configure);

        public FormatBuilder Custom(string typeName, string name, Action<CustomViewBuilder<PSObject>> configure) =>
            Add(typeName, new CustomViewBuilder<PSObject>(name), configure);

        /// <summary>Makes the views of <typeparamref name="T"/> also apply to other type names (several TypeName entries in ViewSelectedBy).</summary>
        public FormatBuilder AlsoApplyTo<T>(params string[] typeNames) => AlsoApplyTo(AttributeReader.PowerShellTypeName(typeof(T)), typeNames);

        public FormatBuilder AlsoApplyTo(string typeName, params string[] typeNames)
        {
            _data.FormatFor(typeName).AlsoAppliesTo.AddRange(typeNames ?? throw new ArgumentNullException(nameof(typeNames)));
            return this;
        }

        /// <summary>Sets how collections of this type are expanded (EnumerableExpansions in format.ps1xml).</summary>
        public FormatBuilder EnumerableExpansion<T>(PSEnumerableExpansion expand) => EnumerableExpansion(AttributeReader.PowerShellTypeName(typeof(T)), expand);

        public FormatBuilder EnumerableExpansion(string typeName, PSEnumerableExpansion expand)
        {
            _data.FormatFor(typeName).EnumerableExpansion = expand;
            return this;
        }

        private FormatBuilder Add<TBuilder>(string typeName, TBuilder builder, Action<TBuilder> configure)
            where TBuilder : ViewBuilderBase
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            configure(builder);
            _data.FormatFor(typeName).Views.Add(builder.Spec);
            return this;
        }
    }

    /// <summary>Shared options for every kind of view builder.</summary>
    public abstract class ViewBuilderBase
    {
        private protected ViewBuilderBase(ViewKind kind, string name)
        {
            Spec = new ViewSpec(kind, name);
        }

        internal ViewSpec Spec { get; }

        private protected void SetGroupBy(string? property, string? script, string? label, Action<CustomLayoutBuilder>? header)
        {
            if (script is not null)
            {
                Scripts.Validate(script, "A group-by expression");
            }

            Spec.GroupBy = property;
            Spec.GroupByScript = script;
            Spec.GroupByLabel = label;
            Spec.GroupByCustom = header is null ? null : CustomLayoutBuilder.Build(header);
        }

        private protected static EntrySelection Selection(Action<EntrySelectionBuilder> select)
        {
            if (select is null)
            {
                throw new ArgumentNullException(nameof(select));
            }

            var builder = new EntrySelectionBuilder();
            select(builder);
            return builder.Selection;
        }

        private protected static string PropertyPath<T>(Expression<Func<T, object?>> selector)
        {
            if (selector is null)
            {
                throw new ArgumentNullException(nameof(selector));
            }

            var names = new List<string>();
            Expression? body = selector.Body;

            // Value-type properties arrive boxed: x => (object)x.Count.
            if (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert)
            {
                body = convert.Operand;
            }

            while (body is MemberExpression member)
            {
                names.Insert(0, member.Member.Name);
                body = member.Expression;
            }

            if (body is not ParameterExpression || names.Count == 0)
            {
                throw new ArgumentException(
                    $"'{selector}' is not a property access such as x => x.Name or x => x.Parent.Name. " +
                    "PowerShell format data cannot run compiled .NET code, so use the overload that takes a PowerShell expression instead.",
                    nameof(selector));
            }

            return string.Join(".", names);
        }

        /// <summary>A nested path such as Parent.Name has no property column, so it becomes $_.Parent.Name.</summary>
        private protected static ColumnSpec ColumnForPath(string path, string? label) =>
            path.Contains('.')
                ? ColumnSpec.ForScript(label ?? path, "$_." + path)
                : ColumnSpec.ForProperty(path, label);
    }

    public sealed class TableViewBuilder<T> : ViewBuilderBase
    {
        internal TableViewBuilder(string name) : base(ViewKind.Table, name) { }

        /// <summary>Adds a column for a property: <c>t.Column(p =&gt; p.Name, width: 20)</c>.</summary>
        public TableViewBuilder<T> Column(Expression<Func<T, object?>> property, string? label = null, int width = 0, Alignment alignment = Alignment.Undefined, string? format = null)
        {
            Spec.Columns.Add(ColumnForPath(PropertyPath(property), label).With(width, alignment, format));
            return this;
        }

        /// <summary>Adds a column for a property by name. Use it for PSTypeName-only objects.</summary>
        public TableViewBuilder<T> Column(string property, string? label = null, int width = 0, Alignment alignment = Alignment.Undefined, string? format = null)
        {
            Spec.Columns.Add(ColumnSpec.ForProperty(property, label).With(width, alignment, format));
            return this;
        }

        /// <summary>Adds a calculated column from a PowerShell expression, with <c>$_</c> as the object.</summary>
        public TableViewBuilder<T> Calculated(string label, string script, int width = 0, Alignment alignment = Alignment.Undefined, string? format = null)
        {
            Spec.Columns.Add(ColumnSpec.ForScript(label, script).With(width, alignment, format));
            return this;
        }

        public TableViewBuilder<T> GroupBy(Expression<Func<T, object?>> property, string? label = null) => GroupBy(PropertyPath(property), label);

        public TableViewBuilder<T> GroupBy(string property, string? label = null)
        {
            Spec.GroupBy = property;
            Spec.GroupByLabel = label;
            return this;
        }

        /// <summary>Groups by a PowerShell expression, optionally with a custom layout for the group header.</summary>
        public TableViewBuilder<T> GroupByScript(string script, string? label = null, Action<CustomLayoutBuilder>? header = null)
        {
            SetGroupBy(null, script, label, header);
            return this;
        }

        /// <summary>
        /// Adds a different row for some objects (EntrySelectedBy). It must have as many columns as the
        /// headers. Loaded from generated format.ps1xml because the engine's object loader rejects it.
        /// </summary>
        public TableViewBuilder<T> RowFor(Action<EntrySelectionBuilder> select, Action<TableRowBuilder> row, bool wrap = false)
        {
            var entry = new EntrySpec(Selection(select)) { Wrap = wrap };
            row(new TableRowBuilder(entry.Columns));
            Spec.AlternateEntries.Add(entry);
            return this;
        }

        public TableViewBuilder<T> AutoSize(bool value = true)
        {
            Spec.AutoSize = value;
            return this;
        }

        public TableViewBuilder<T> HideHeaders(bool value = true)
        {
            Spec.HideTableHeaders = value;
            return this;
        }

        public TableViewBuilder<T> Wrap(bool value = true)
        {
            Spec.Wrap = value;
            return this;
        }

        public TableViewBuilder<T> AsDefault(bool value = true)
        {
            Spec.IsDefault = value;
            return this;
        }
    }

    public sealed class ListViewBuilder<T> : ViewBuilderBase
    {
        internal ListViewBuilder(string name) : base(ViewKind.List, name) { }

        public ListViewBuilder<T> Item(Expression<Func<T, object?>> property, string? label = null, string? format = null)
        {
            Spec.Columns.Add(ColumnForPath(PropertyPath(property), label).With(0, Alignment.Undefined, format));
            return this;
        }

        public ListViewBuilder<T> Item(string property, string? label = null, string? format = null)
        {
            Spec.Columns.Add(ColumnSpec.ForProperty(property, label).With(0, Alignment.Undefined, format));
            return this;
        }

        public ListViewBuilder<T> Calculated(string label, string script, string? format = null)
        {
            Spec.Columns.Add(ColumnSpec.ForScript(label, script).With(0, Alignment.Undefined, format));
            return this;
        }

        /// <summary>Adds an item shown only when a PowerShell condition is true (ItemSelectionCondition).</summary>
        public ListViewBuilder<T> ItemIf(string condition, string property, string? label = null, string? format = null)
        {
            Spec.Columns.Add(ColumnSpec.ForProperty(property, label).With(0, Alignment.Undefined, format, condition));
            return this;
        }

        public ListViewBuilder<T> CalculatedIf(string condition, string label, string script, string? format = null)
        {
            Spec.Columns.Add(ColumnSpec.ForScript(label, script).With(0, Alignment.Undefined, format, condition));
            return this;
        }

        public ListViewBuilder<T> GroupBy(Expression<Func<T, object?>> property, string? label = null) => GroupBy(PropertyPath(property), label);

        public ListViewBuilder<T> GroupBy(string property, string? label = null, Action<CustomLayoutBuilder>? header = null)
        {
            SetGroupBy(property, null, label, header);
            return this;
        }

        public ListViewBuilder<T> GroupByScript(string script, string? label = null, Action<CustomLayoutBuilder>? header = null)
        {
            SetGroupBy(null, script, label, header);
            return this;
        }

        /// <summary>Adds a different list entry for some objects (EntrySelectedBy).</summary>
        public ListViewBuilder<T> EntryFor(Action<EntrySelectionBuilder> select, Action<ListEntryBuilder> entry)
        {
            var spec = new EntrySpec(Selection(select));
            entry(new ListEntryBuilder(spec.Columns));
            Spec.AlternateEntries.Add(spec);
            return this;
        }

        /// <summary>Use this view even inside other formatting, such as a table of mixed objects.</summary>
        public ListViewBuilder<T> OutOfBand(bool value = true)
        {
            Spec.OutOfBand = value;
            return this;
        }

        public ListViewBuilder<T> AsDefault(bool value = true)
        {
            Spec.IsDefault = value;
            return this;
        }
    }

    public sealed class WideViewBuilder<T> : ViewBuilderBase
    {
        internal WideViewBuilder(string name) : base(ViewKind.Wide, name) { }

        public WideViewBuilder<T> Property(Expression<Func<T, object?>> property, string? format = null) => Set(ColumnForPath(PropertyPath(property), null), format);

        public WideViewBuilder<T> Property(string property, string? format = null) => Set(ColumnSpec.ForProperty(property), format);

        public WideViewBuilder<T> Calculated(string script, string? format = null) => Set(ColumnSpec.ForScript("Value", script), format);

        public WideViewBuilder<T> Columns(int count)
        {
            Spec.WideColumns = count;
            return this;
        }

        public WideViewBuilder<T> AutoSize(bool value = true)
        {
            Spec.AutoSize = value;
            return this;
        }

        public WideViewBuilder<T> GroupBy(string property, string? label = null, Action<CustomLayoutBuilder>? header = null)
        {
            SetGroupBy(property, null, label, header);
            return this;
        }

        public WideViewBuilder<T> GroupByScript(string script, string? label = null, Action<CustomLayoutBuilder>? header = null)
        {
            SetGroupBy(null, script, label, header);
            return this;
        }

        /// <summary>Shows a different property for some objects (EntrySelectedBy).</summary>
        public WideViewBuilder<T> EntryFor(Action<EntrySelectionBuilder> select, string property, string? format = null)
        {
            var spec = new EntrySpec(Selection(select));
            spec.Columns.Add(ColumnSpec.ForProperty(property).With(0, Alignment.Undefined, format));
            Spec.AlternateEntries.Add(spec);
            return this;
        }

        public WideViewBuilder<T> EntryForScript(Action<EntrySelectionBuilder> select, string script, string? format = null)
        {
            var spec = new EntrySpec(Selection(select));
            spec.Columns.Add(ColumnSpec.ForScript("Value", script).With(0, Alignment.Undefined, format));
            Spec.AlternateEntries.Add(spec);
            return this;
        }

        public WideViewBuilder<T> AsDefault(bool value = true)
        {
            Spec.IsDefault = value;
            return this;
        }

        private WideViewBuilder<T> Set(ColumnSpec column, string? format)
        {
            Spec.Columns.Clear();
            Spec.Columns.Add(column.With(0, Alignment.Undefined, format));
            return this;
        }
    }

    /// <summary>Defines type extensions in code: the same things a types.ps1xml file holds.</summary>
    public sealed class TypeBuilder
    {
        private readonly ModuleFormatData _data;

        internal TypeBuilder(ModuleFormatData data)
        {
            _data = data;
        }

        public TypeDataBuilder<T> For<T>() => new TypeDataBuilder<T>(_data.TypeDataFor(AttributeReader.PowerShellTypeName(typeof(T))), _data);

        public TypeDataBuilder<PSObject> For(string typeName) => new TypeDataBuilder<PSObject>(_data.TypeDataFor(typeName), _data);
    }

    public sealed class TypeDataBuilder<T>
    {
        private readonly TypeData _typeData;
        private readonly ModuleFormatData _data;

        internal TypeDataBuilder(TypeData typeData, ModuleFormatData data)
        {
            _typeData = typeData;
            _data = data;
        }

        /// <summary>The engine object being built, for settings this builder doesn't wrap.</summary>
        public TypeData TypeData => _typeData;

        public TypeDataBuilder<T> DefaultDisplayProperties(params string[] properties)
        {
            _typeData.DefaultDisplayPropertySet = new PropertySetData(properties);
            return this;
        }

        /// <summary>The property shown when the object is displayed as a single value, such as in a wide view or a collection.</summary>
        public TypeDataBuilder<T> DefaultDisplayProperty(string property)
        {
            _typeData.DefaultDisplayProperty = property;
            return this;
        }

        /// <summary>The properties that identify an object, used by Group-Object and Sort-Object -Unique.</summary>
        public TypeDataBuilder<T> DefaultKeyProperties(params string[] properties)
        {
            _typeData.DefaultKeyPropertySet = new PropertySetData(properties);
            return this;
        }

        public TypeDataBuilder<T> AliasProperty(string alias, string target, Type? memberType = null, bool hidden = false)
        {
            _typeData.Members[alias] = new AliasPropertyData(alias, target, memberType) { IsHidden = hidden };
            return this;
        }

        /// <summary>Adds a script property, such as <c>ScriptProperty("SizeGB", "$this.Bytes / 1GB")</c>. Pass a setter to make it writable (<c>$args[0]</c> is the value).</summary>
        public TypeDataBuilder<T> ScriptProperty(string name, string getter, string? setter = null, bool hidden = false)
        {
            _typeData.Members[name] = new ScriptPropertyData(name, ScriptBlock.Create(getter), setter is null ? null : ScriptBlock.Create(setter)) { IsHidden = hidden };
            return this;
        }

        public TypeDataBuilder<T> NoteProperty(string name, object? value, bool hidden = false)
        {
            _typeData.Members[name] = new NotePropertyData(name, value) { IsHidden = hidden };
            return this;
        }

        /// <summary>Adds a method written in PowerShell, with <c>$this</c> as the object and <c>$args</c> as the arguments.</summary>
        public TypeDataBuilder<T> ScriptMethod(string name, string script)
        {
            _typeData.Members[name] = new ScriptMethodData(name, ScriptBlock.Create(script));
            return this;
        }

        /// <summary>Adds a property backed by public static C# methods: <c>object Get(PSObject)</c> and optionally <c>void Set(PSObject, object)</c>.</summary>
        public TypeDataBuilder<T> CodeProperty(string name, Func<PSObject, object?> getter, Action<PSObject, object?>? setter = null, bool hidden = false)
        {
            var get = RequireStatic(getter?.Method, nameof(getter));
            var set = setter is null ? null : RequireStatic(setter.Method, nameof(setter));
            _typeData.Members[name] = new CodePropertyData(name, get, set) { IsHidden = hidden };
            return this;
        }

        /// <summary>Adds a method backed by a public static C# method whose first parameter is the PSObject.</summary>
        public TypeDataBuilder<T> CodeMethod(string name, Delegate method)
        {
            var info = RequireStatic(method?.Method, nameof(method));
            var parameters = info.GetParameters();
            if (parameters.Length == 0 || parameters[0].ParameterType != typeof(PSObject))
            {
                throw new ArgumentException("A code method's first parameter must be PSObject.", nameof(method));
            }

            _typeData.Members[name] = new CodeMethodData(name, info);
            return this;
        }

        /// <summary>
        /// Adds a named property set, such as <c>PropertySet("Basic", "Name", "Id")</c>, usable as
        /// <c>Select-Object Basic</c>. Loaded from a generated types.ps1xml because the engine's
        /// <see cref="PropertySetData"/> has no public way to set a name.
        /// </summary>
        public TypeDataBuilder<T> PropertySet(string name, params string[] properties)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("A property set needs a name.", nameof(name));
            }

            if (properties is null || properties.Length == 0)
            {
                throw new ArgumentException("A property set needs at least one property.", nameof(properties));
            }

            _data.AddPropertySet(_typeData.TypeName, name, properties);
            return this;
        }

        /// <summary>Adds a member set: a named group of members reached as <c>$obj.Name.Member</c>.</summary>
        public TypeDataBuilder<T> MemberSet(string name, Action<TypeDataBuilder<PSObject>> members, bool inheritMembers = true, bool hidden = false)
        {
            var inner = new TypeData(_typeData.TypeName);
            members(new TypeDataBuilder<PSObject>(inner, _data));
            var collection = new System.Collections.ObjectModel.Collection<TypeMemberData>();
            foreach (var member in inner.Members.Values)
            {
                collection.Add(member);
            }

            _typeData.Members[name] = new MemberSetData(name, collection) { InheritMembers = inheritMembers, IsHidden = hidden };
            return this;
        }

        public TypeDataBuilder<T> TypeConverter(Type converter)
        {
            _typeData.TypeConverter = converter;
            return this;
        }

        public TypeDataBuilder<T> TypeAdapter(Type adapter)
        {
            _typeData.TypeAdapter = adapter;
            return this;
        }

        /// <summary>Replaces members other modules or types.ps1xml files already added for this type.</summary>
        public TypeDataBuilder<T> Override(bool value = true)
        {
            _typeData.IsOverride = value;
            return this;
        }

        /// <summary>
        /// How remoting and Export-Clixml serialize the object: "AllPublicProperties", "String" or
        /// "SpecificProperties". Only the settings you pass are written: PowerShell rejects
        /// settings that don't apply to the method, such as a property list with "String".
        /// </summary>
        public TypeDataBuilder<T> Serialization(
            string method,
            uint depth = 0,
            string[]? properties = null,
            bool? inheritPropertySet = null,
            string? stringSource = null,
            Type? deserializeAs = null)
        {
            _typeData.SerializationMethod = method ?? throw new ArgumentNullException(nameof(method));
            if (depth != 0)
            {
                _typeData.SerializationDepth = depth;
            }

            if (properties is not null)
            {
                _typeData.PropertySerializationSet = new PropertySetData(properties);
            }

            if (inheritPropertySet is { } inherit)
            {
                _typeData.InheritPropertySerializationSet = inherit;
            }

            if (stringSource is not null)
            {
                _typeData.StringSerializationSource = stringSource;
            }

            if (deserializeAs is not null)
            {
                _typeData.TargetTypeForDeserialization = deserializeAs;
            }

            return this;
        }

        private static System.Reflection.MethodInfo RequireStatic(System.Reflection.MethodInfo? method, string paramName)
        {
            if (method is null || !method.IsStatic || !method.IsPublic)
            {
                throw new ArgumentException("PowerShell calls code members through public static methods; pass a method group such as MyType.GetSize, not a lambda.", paramName);
            }

            return method;
        }
    }
}
