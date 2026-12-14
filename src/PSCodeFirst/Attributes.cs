// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Management.Automation;

namespace PSCodeFirst
{
    /// <summary>Base class for the view attributes placed on an output type.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
    public abstract class PSViewAttribute : Attribute
    {
        protected PSViewAttribute(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("A view needs a name.", nameof(name));
            }

            Name = name;
        }

        /// <summary>The view name, as used by <c>Format-Table -View &lt;Name&gt;</c>.</summary>
        public string Name { get; }

        /// <summary>
        /// Makes this the type's default view. PowerShell uses the first view registered for a type
        /// when it formats output, so the default view is registered first.
        /// </summary>
        public bool IsDefault { get; set; }

        /// <summary>Optional property to group rows by. Output must arrive sorted by it, as in format.ps1xml.</summary>
        public string? GroupBy { get; set; }

        /// <summary>Optional label for the group header. Defaults to the property name.</summary>
        public string? GroupByLabel { get; set; }
    }

    /// <summary>Declares a table view for the type. Columns come from <see cref="PSColumnAttribute"/>.</summary>
    public sealed class PSTableViewAttribute : PSViewAttribute
    {
        public PSTableViewAttribute(string name = "Default") : base(name) { }

        /// <summary>Size columns to their content, like <c>Format-Table -AutoSize</c>.</summary>
        public bool AutoSize { get; set; }

        /// <summary>Hide the header row.</summary>
        public bool HideTableHeaders { get; set; }

        /// <summary>Wrap long cell values instead of truncating them.</summary>
        public bool Wrap { get; set; }
    }

    /// <summary>Declares a list view for the type. Items come from <see cref="PSColumnAttribute"/>.</summary>
    public sealed class PSListViewAttribute : PSViewAttribute
    {
        public PSListViewAttribute(string name = "Default") : base(name) { }
    }

    /// <summary>Declares a wide view, which shows one property per item in several columns.</summary>
    public sealed class PSWideViewAttribute : PSViewAttribute
    {
        public PSWideViewAttribute(string name = "Default") : base(name) { }

        /// <summary>The property shown. Defaults to the first column of the type.</summary>
        public string? Property { get; set; }

        /// <summary>Fixed column count. 0 lets PowerShell decide.</summary>
        public int Columns { get; set; }

        public bool AutoSize { get; set; }
    }

    /// <summary>
    /// Puts a property in the type's views. Add it more than once with different <see cref="View"/>
    /// values to configure the property per view.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = true, Inherited = true)]
    public sealed class PSColumnAttribute : Attribute
    {
        /// <summary>Restricts the column to the named view. Null means every view of the type.</summary>
        public string? View { get; set; }

        /// <summary>Header text. Defaults to the property name.</summary>
        public string? Label { get; set; }

        /// <summary>Sort position. Columns without an order follow, in declaration order.</summary>
        public int Order { get; set; } = int.MaxValue;

        /// <summary>Column width in characters. 0 lets PowerShell decide.</summary>
        public int Width { get; set; }

        public Alignment Alignment { get; set; } = Alignment.Undefined;

        /// <summary>A .NET format string such as <c>N2</c> or <c>yyyy-MM-dd</c>.</summary>
        public string? Format { get; set; }

        /// <summary>
        /// A PowerShell expression used instead of the property value, with <c>$_</c> as the object.
        /// For example <c>"{0:N1} GB" -f ($_.Bytes / 1GB)</c>.
        /// </summary>
        public string? Expression { get; set; }
    }

    /// <summary>Keeps a property out of automatically generated views.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class PSHiddenColumnAttribute : Attribute { }

    /// <summary>
    /// Sets the type's DefaultDisplayPropertySet: the properties shown when no view applies,
    /// for example by <c>Format-List</c> without <c>-Property</c>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class PSDefaultDisplayPropertyAttribute : Attribute
    {
        public PSDefaultDisplayPropertyAttribute(params string[] properties)
        {
            Properties = properties ?? Array.Empty<string>();
        }

        public string[] Properties { get; }
    }

    /// <summary>Adds an alias property to the type, the same as an AliasProperty in types.ps1xml.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = true, Inherited = true)]
    public sealed class PSAliasPropertyAttribute : Attribute
    {
        public PSAliasPropertyAttribute(string alias)
        {
            Alias = alias;
        }

        public string Alias { get; }
    }

    /// <summary>
    /// Module metadata for the generated .psd1 manifest. Read at build time by PSCodeFirst.Build;
    /// it has no effect at runtime.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
    public sealed class PSModuleAttribute : Attribute
    {
        /// <summary>The module GUID. Keep it stable across releases.</summary>
        public string? Guid { get; set; }

        public string? Author { get; set; }

        public string? CompanyName { get; set; }

        public string? Copyright { get; set; }

        public string? Description { get; set; }

        /// <summary>Minimum PowerShell version. Defaults to 7.4.</summary>
        public string? PowerShellVersion { get; set; }

        /// <summary>Defaults to Core.</summary>
        public string[]? CompatiblePSEditions { get; set; }

        public string[]? Tags { get; set; }

        public string? ProjectUri { get; set; }

        public string? LicenseUri { get; set; }

        public string? IconUri { get; set; }

        public string? ReleaseNotes { get; set; }

        /// <summary>Modules to load first, as names.</summary>
        public string[]? RequiredModules { get; set; }
    }
}
