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

        /// <summary>Group by a PowerShell expression instead of a property (<c>$_</c> is the object).</summary>
        public string? GroupByScript { get; set; }

        /// <summary>
        /// Out-of-band view: the object is formatted on its own even in the middle of other output,
        /// like OutOfBand in format.ps1xml. Can't be combined with grouping.
        /// </summary>
        public bool OutOfBand { get; set; }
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

        /// <summary>
        /// Localizes the label: <see cref="Label"/> becomes the name of a public static string property
        /// on this type, such as a .resx designer class. Read in the current UI culture at import.
        /// </summary>
        public Type? LabelResourceType { get; set; }

        /// <summary>
        /// List views only: a PowerShell condition (<c>$_</c> is the object). The item is shown only
        /// when it's true, like ItemSelectionCondition in format.ps1xml.
        /// </summary>
        public string? Condition { get; set; }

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
    /// Module metadata for the generated .psd1 manifest. Read at build time by the PSCodeFirst
    /// build targets; it has no effect at runtime. Every key of a hand-written manifest has a
    /// property here, except the ones the compiler already knows (RootModule, CmdletsToExport,
    /// ModuleVersion from the assembly version) and the ones with their own attributes
    /// (<see cref="PSRequiredModuleAttribute"/>, <see cref="PSExperimentalFeatureAttribute"/>,
    /// <see cref="PSPrivateDataAttribute"/>).
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
    public sealed class PSModuleAttribute : Attribute
    {
        /// <summary>The module GUID. Keep it stable across releases.</summary>
        public string? Guid { get; set; }

        /// <summary>Overrides the version taken from the assembly version.</summary>
        public string? ModuleVersion { get; set; }

        public string? Author { get; set; }

        public string? CompanyName { get; set; }

        public string? Copyright { get; set; }

        public string? Description { get; set; }

        /// <summary>Minimum PowerShell version. Defaults to 7.4.</summary>
        public string? PowerShellVersion { get; set; }

        public string? PowerShellHostName { get; set; }

        public string? PowerShellHostVersion { get; set; }

        /// <summary>Windows PowerShell (Desktop) only.</summary>
        public string? DotNetFrameworkVersion { get; set; }

        /// <summary>Windows PowerShell (Desktop) only.</summary>
        public string? ClrVersion { get; set; }

        /// <summary>None, X86, Amd64, Arm or Arm64 (any value of System.Reflection.ProcessorArchitecture).</summary>
        public string? ProcessorArchitecture { get; set; }

        /// <summary>Defaults to Core.</summary>
        public string[]? CompatiblePSEditions { get; set; }

        public string[]? RequiredAssemblies { get; set; }

        public string[]? ScriptsToProcess { get; set; }

        /// <summary>Extra types.ps1xml files shipped with the module, loaded as usual.</summary>
        public string[]? TypesToProcess { get; set; }

        /// <summary>Extra format.ps1xml files shipped with the module, loaded as usual.</summary>
        public string[]? FormatsToProcess { get; set; }

        /// <summary>Nested modules. Cmdlets in nested .dll files are added to CmdletsToExport automatically.</summary>
        public string[]? NestedModules { get; set; }

        /// <summary>Functions from nested script modules. Defaults to none.</summary>
        public string[]? FunctionsToExport { get; set; }

        /// <summary>Defaults to none.</summary>
        public string[]? VariablesToExport { get; set; }

        /// <summary>Aliases beyond those declared with [Alias] on cmdlet classes, for example from script modules.</summary>
        public string[]? AliasesToExport { get; set; }

        /// <summary>Extra cmdlets, for example from a nested module that isn't a .dll next to this one.</summary>
        public string[]? CmdletsToExport { get; set; }

        public string[]? DscResourcesToExport { get; set; }

        public string[]? ModuleList { get; set; }

        public string[]? FileList { get; set; }

        /// <summary>Fill FileList with every file in the build output folder.</summary>
        public bool AutoFileList { get; set; }

        public string? HelpInfoUri { get; set; }

        public string? DefaultCommandPrefix { get; set; }

        // PrivateData.PSData

        public string[]? Tags { get; set; }

        public string? ProjectUri { get; set; }

        public string? LicenseUri { get; set; }

        public string? IconUri { get; set; }

        public string? ReleaseNotes { get; set; }

        /// <summary>Overrides the prerelease label taken from the informational version.</summary>
        public string? Prerelease { get; set; }

        public bool RequireLicenseAcceptance { get; set; }

        public string[]? ExternalModuleDependencies { get; set; }

        /// <summary>Simple RequiredModules entries by name. Use <see cref="PSRequiredModuleAttribute"/> for versions.</summary>
        public string[]? RequiredModules { get; set; }
    }

    /// <summary>A RequiredModules entry with version constraints, like @{ ModuleName = ...; ModuleVersion = ... }.</summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class PSRequiredModuleAttribute : Attribute
    {
        public PSRequiredModuleAttribute(string moduleName)
        {
            ModuleName = moduleName;
        }

        public string ModuleName { get; }

        /// <summary>Minimum version.</summary>
        public string? ModuleVersion { get; set; }

        /// <summary>Exact version. Can't be combined with ModuleVersion or MaximumVersion.</summary>
        public string? RequiredVersion { get; set; }

        public string? MaximumVersion { get; set; }

        public string? Guid { get; set; }
    }

    /// <summary>An entry in PrivateData.PSData.ExperimentalFeatures.</summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class PSExperimentalFeatureAttribute : Attribute
    {
        public PSExperimentalFeatureAttribute(string name, string description)
        {
            Name = name;
            Description = description;
        }

        public string Name { get; }

        public string Description { get; }
    }

    /// <summary>A custom PrivateData key (outside PSData), available to the module as $MyInvocation.MyCommand.Module.PrivateData.</summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class PSPrivateDataAttribute : Attribute
    {
        public PSPrivateDataAttribute(string key, string value)
        {
            Key = key;
            Value = value;
        }

        public string Key { get; }

        public string Value { get; }
    }

    /// <summary>How Format-* and Out-Default treat a collection type: like EnumerableExpansions in format.ps1xml.</summary>
    public enum PSEnumerableExpansion
    {
        /// <summary>Show the collection object itself, not its elements.</summary>
        CoreOnly,

        /// <summary>Show only the elements (the default for collections).</summary>
        EnumOnly,

        /// <summary>Show the collection object and then its elements.</summary>
        Both,
    }

    /// <summary>Sets how a collection type is expanded when formatted.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class PSEnumerableExpansionAttribute : Attribute
    {
        public PSEnumerableExpansionAttribute(PSEnumerableExpansion expand)
        {
            Expand = expand;
        }

        public PSEnumerableExpansion Expand { get; }
    }

    /// <summary>Also applies this type's views to other type names, like several TypeName entries in ViewSelectedBy.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class PSViewAlsoAppliesToAttribute : Attribute
    {
        public PSViewAlsoAppliesToAttribute(params string[] typeNames)
        {
            TypeNames = typeNames ?? Array.Empty<string>();
        }

        public string[] TypeNames { get; }
    }

    /// <summary>Sets the type's DefaultKeyPropertySet (used by Group-Object, Sort-Object and Compare-Object -Property defaults).</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class PSDefaultKeyPropertyAttribute : Attribute
    {
        public PSDefaultKeyPropertyAttribute(params string[] properties)
        {
            Properties = properties ?? Array.Empty<string>();
        }

        public string[] Properties { get; }
    }

    /// <summary>Registers a PSTypeConverter or TypeConverter for the type, like TypeConverter in types.ps1xml.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum, AllowMultiple = false, Inherited = false)]
    public sealed class PSTypeConverterAttribute : Attribute
    {
        public PSTypeConverterAttribute(Type converterType)
        {
            ConverterType = converterType;
        }

        public Type ConverterType { get; }
    }

    /// <summary>
    /// Adds a CodeProperty to <see cref="TargetType"/>. Put it on a public static method
    /// <c>object Name(PSObject instance)</c>; set <see cref="SetterMethod"/> to the name of a
    /// public static <c>void Name(PSObject instance, object value)</c> in the same class to make it writable.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class PSCodePropertyAttribute : Attribute
    {
        public PSCodePropertyAttribute(Type targetType, string name)
        {
            TargetType = targetType;
            Name = name;
        }

        public Type TargetType { get; }

        public string Name { get; }

        public string? SetterMethod { get; set; }

        public bool IsHidden { get; set; }
    }

    /// <summary>
    /// Adds a CodeMethod to <see cref="TargetType"/>. Put it on a public static method whose first
    /// parameter is <c>PSObject instance</c>; the rest become the method's arguments.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class PSCodeMethodAttribute : Attribute
    {
        public PSCodeMethodAttribute(Type targetType, string name)
        {
            TargetType = targetType;
            Name = name;
        }

        public Type TargetType { get; }

        public string Name { get; }
    }
}
