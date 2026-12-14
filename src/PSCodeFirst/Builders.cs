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

        public ListViewBuilder<T> GroupBy(string property, string? label = null)
        {
            Spec.GroupBy = property;
            Spec.GroupByLabel = label;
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

        public TypeDataBuilder<T> For<T>() => new TypeDataBuilder<T>(_data.TypeDataFor(AttributeReader.PowerShellTypeName(typeof(T))));

        public TypeDataBuilder<PSObject> For(string typeName) => new TypeDataBuilder<PSObject>(_data.TypeDataFor(typeName));
    }

    public sealed class TypeDataBuilder<T>
    {
        private readonly TypeData _typeData;

        internal TypeDataBuilder(TypeData typeData)
        {
            _typeData = typeData;
        }

        public TypeDataBuilder<T> DefaultDisplayProperties(params string[] properties)
        {
            _typeData.DefaultDisplayPropertySet = new PropertySetData(properties);
            return this;
        }

        public TypeDataBuilder<T> AliasProperty(string alias, string target)
        {
            _typeData.Members[alias] = new AliasPropertyData(alias, target);
            return this;
        }

        /// <summary>Adds a read-only script property, such as <c>ScriptProperty("SizeGB", "$this.Bytes / 1GB")</c>.</summary>
        public TypeDataBuilder<T> ScriptProperty(string name, string getter)
        {
            _typeData.Members[name] = new ScriptPropertyData(name, ScriptBlock.Create(getter));
            return this;
        }

        public TypeDataBuilder<T> NoteProperty(string name, object? value)
        {
            _typeData.Members[name] = new NotePropertyData(name, value);
            return this;
        }
    }
}
