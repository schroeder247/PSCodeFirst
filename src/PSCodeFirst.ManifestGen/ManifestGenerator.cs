// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace PSCodeFirst.ManifestGen
{
    /// <summary>A RequiredModules entry: a bare name, or a module specification hashtable.</summary>
    public sealed record RequiredModuleSpec(string ModuleName, string? ModuleVersion = null, string? RequiredVersion = null, string? MaximumVersion = null, string? Guid = null)
    {
        public bool IsNameOnly => ModuleVersion is null && RequiredVersion is null && MaximumVersion is null && Guid is null;
    }

    /// <summary>What goes into the generated .psd1: every key New-ModuleManifest and Test-ModuleManifest know.</summary>
    public sealed class ManifestModel
    {
        public string RootModule { get; set; } = "";
        public string ModuleVersion { get; set; } = "0.0.0";
        public string Guid { get; set; } = "";
        public bool GuidWasGenerated { get; set; }
        public string? Author { get; set; }
        public string? CompanyName { get; set; }
        public string? Copyright { get; set; }
        public string? Description { get; set; }
        public string PowerShellVersion { get; set; } = "7.4";
        public string? PowerShellHostName { get; set; }
        public string? PowerShellHostVersion { get; set; }
        public string? DotNetFrameworkVersion { get; set; }
        public string? ClrVersion { get; set; }
        public string? ProcessorArchitecture { get; set; }
        public List<string> CompatiblePSEditions { get; } = new() { "Core" };
        public List<RequiredModuleSpec> RequiredModules { get; } = new();
        public List<string> RequiredAssemblies { get; } = new();
        public List<string> ScriptsToProcess { get; } = new();
        public List<string> TypesToProcess { get; } = new();
        public List<string> FormatsToProcess { get; } = new();
        public List<string> NestedModules { get; } = new();
        public List<string> FunctionsToExport { get; } = new();
        public List<string> CmdletsToExport { get; } = new();
        public List<string> VariablesToExport { get; } = new();
        public List<string> AliasesToExport { get; } = new();
        public List<string>? DscResourcesToExport { get; set; }
        public List<string> ModuleList { get; } = new();
        public List<string> FileList { get; } = new();
        public bool AutoFileList { get; set; }
        public string? HelpInfoUri { get; set; }
        public string? DefaultCommandPrefix { get; set; }

        // PrivateData and PrivateData.PSData
        public SortedDictionary<string, string> PrivateData { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Tags { get; } = new();
        public string? ProjectUri { get; set; }
        public string? LicenseUri { get; set; }
        public string? IconUri { get; set; }
        public string? ReleaseNotes { get; set; }
        public string? Prerelease { get; set; }
        public bool PrereleaseWasSet { get; set; }
        public bool RequireLicenseAcceptance { get; set; }
        public List<string> ExternalModuleDependencies { get; } = new();
        public List<(string Name, string Description)> ExperimentalFeatures { get; } = new();
    }

    /// <summary>
    /// Reads a compiled module assembly without loading it for execution (MetadataLoadContext), so
    /// it works at build time, for any target framework, and never runs module code.
    /// </summary>
    public static class ManifestReader
    {
        private const string CmdletAttribute = "System.Management.Automation.CmdletAttribute";
        private const string AliasAttribute = "System.Management.Automation.AliasAttribute";
        private const string PSModuleAttribute = "PSCodeFirst.PSModuleAttribute";
        private const string PSRequiredModuleAttribute = "PSCodeFirst.PSRequiredModuleAttribute";
        private const string PSExperimentalFeatureAttribute = "PSCodeFirst.PSExperimentalFeatureAttribute";
        private const string PSPrivateDataAttribute = "PSCodeFirst.PSPrivateDataAttribute";

        private static readonly string[] s_architectures = { "None", "MSIL", "X86", "IA64", "Amd64", "Arm" };

        public static ManifestModel Read(string assemblyPath, IEnumerable<string> referencePaths)
        {
            assemblyPath = Path.GetFullPath(assemblyPath);
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Later sources win: the runtime first, then compile references, then the module's own folder.
            var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
            foreach (var path in Directory.EnumerateFiles(runtimeDir, "*.dll")
                         .Concat(referencePaths.Where(File.Exists))
                         .Concat(Directory.EnumerateFiles(Path.GetDirectoryName(assemblyPath)!, "*.dll")))
            {
                paths[Path.GetFileNameWithoutExtension(path)] = path;
            }

            paths[Path.GetFileNameWithoutExtension(assemblyPath)] = assemblyPath;

            using var context = new MetadataLoadContext(new PathAssemblyResolver(paths.Values), "System.Private.CoreLib");
            var assembly = context.LoadFromAssemblyPath(assemblyPath);
            var name = assembly.GetName();

            var model = new ManifestModel
            {
                RootModule = Path.GetFileName(assemblyPath),
                ModuleVersion = FormatVersion(name.Version),
            };

            ReadPrerelease(assembly, model);
            ReadModuleAttribute(assembly, model);

            if (string.IsNullOrWhiteSpace(model.Guid))
            {
                model.Guid = StableGuid(name.Name ?? model.RootModule).ToString();
                model.GuidWasGenerated = true;
            }
            else if (!System.Guid.TryParse(model.Guid, out _))
            {
                throw new InvalidDataException($"[assembly: PSModule(Guid = \"{model.Guid}\")] is not a valid GUID.");
            }

            ReadListAttributes(assembly, model);
            Validate(model);

            var moduleDir = Path.GetDirectoryName(assemblyPath)!;
            ScanCmdlets(assembly, model);
            foreach (var nested in model.NestedModules.Where(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
            {
                var nestedPath = Path.GetFullPath(Path.Combine(moduleDir, nested));
                if (!File.Exists(nestedPath))
                {
                    throw new InvalidDataException($"NestedModules lists '{nested}', which is not in the module folder ({moduleDir}).");
                }

                ScanCmdlets(context.LoadFromAssemblyPath(nestedPath), model);
            }

            if (model.AutoFileList)
            {
                var manifestName = Path.GetFileNameWithoutExtension(assemblyPath) + ".psd1";
                model.FileList.AddRange(
                    Directory.EnumerateFiles(moduleDir, "*", SearchOption.AllDirectories)
                             .Select(f => Path.GetRelativePath(moduleDir, f))
                             .Append(manifestName)
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .Where(f => !model.FileList.Contains(f, StringComparer.OrdinalIgnoreCase))
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }

            Dedupe(model.CmdletsToExport);
            Dedupe(model.AliasesToExport);
            return model;
        }

        private static void Dedupe(List<string> values)
        {
            var distinct = values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();
            values.Clear();
            values.AddRange(distinct);
        }

        private static void Validate(ManifestModel model)
        {
            if (model.ProcessorArchitecture is not null && !s_architectures.Contains(model.ProcessorArchitecture, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"ProcessorArchitecture '{model.ProcessorArchitecture}' must be one of {string.Join(", ", s_architectures)}.");
            }

            foreach (var (key, value) in new[] { ("ModuleVersion", model.ModuleVersion), ("PowerShellVersion", model.PowerShellVersion), ("PowerShellHostVersion", model.PowerShellHostVersion), ("DotNetFrameworkVersion", model.DotNetFrameworkVersion), ("ClrVersion", model.ClrVersion) })
            {
                if (value is not null && !Version.TryParse(value, out _))
                {
                    throw new InvalidDataException($"{key} '{value}' is not a version such as 1.2.0.");
                }
            }

            foreach (var edition in model.CompatiblePSEditions.Where(e => e is not ("Core" or "Desktop")))
            {
                throw new InvalidDataException($"CompatiblePSEditions '{edition}' must be Core or Desktop.");
            }

            foreach (var required in model.RequiredModules.Where(r => r.ModuleVersion is not null && r.RequiredVersion is not null))
            {
                throw new InvalidDataException($"[PSRequiredModule(\"{required.ModuleName}\")] sets both ModuleVersion and RequiredVersion; PowerShell allows one.");
            }

            if (model.Prerelease is not null && !model.Prerelease.All(char.IsLetterOrDigit))
            {
                throw new InvalidDataException($"Prerelease '{model.Prerelease}' may contain only letters and digits.");
            }
        }

        private static void ScanCmdlets(Assembly assembly, ManifestModel model)
        {
            foreach (var type in SafeGetTypes(assembly).Where(t => t.IsPublic && !t.IsAbstract && t.IsClass).OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                var attributes = type.GetCustomAttributesData();
                var cmdlet = attributes.FirstOrDefault(a => a.AttributeType.FullName == CmdletAttribute);
                if (cmdlet is null)
                {
                    continue;
                }

                var verb = (string)cmdlet.ConstructorArguments[0].Value!;
                var noun = (string)cmdlet.ConstructorArguments[1].Value!;
                model.CmdletsToExport.Add($"{verb}-{noun}");

                foreach (var alias in attributes.Where(a => a.AttributeType.FullName == AliasAttribute))
                {
                    model.AliasesToExport.AddRange(StringValues(alias.ConstructorArguments[0]));
                }
            }

        }

        private static void ReadListAttributes(Assembly assembly, ManifestModel model)
        {
            foreach (var data in assembly.GetCustomAttributesData())
            {
                switch (data.AttributeType.FullName)
                {
                    case PSRequiredModuleAttribute:
                        string? Named(string n) => (string?)data.NamedArguments.FirstOrDefault(a => a.MemberName == n).TypedValue.Value;
                        model.RequiredModules.Add(new RequiredModuleSpec((string)data.ConstructorArguments[0].Value!, Named("ModuleVersion"), Named("RequiredVersion"), Named("MaximumVersion"), Named("Guid")));
                        break;
                    case PSExperimentalFeatureAttribute:
                        model.ExperimentalFeatures.Add(((string)data.ConstructorArguments[0].Value!, (string)data.ConstructorArguments[1].Value!));
                        break;
                    case PSPrivateDataAttribute:
                        var key = (string)data.ConstructorArguments[0].Value!;
                        if (key.Equals("PSData", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException("[PSPrivateData(\"PSData\", ...)] is reserved: set Gallery metadata on [assembly: PSModule] instead.");
                        }

                        model.PrivateData[key] = (string)data.ConstructorArguments[1].Value!;
                        break;
                }
            }
        }

        private static void ReadModuleAttribute(Assembly assembly, ManifestModel model)
        {
            var attribute = assembly.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.FullName == PSModuleAttribute);
            if (attribute is null)
            {
                return;
            }

            foreach (var named in attribute.NamedArguments)
            {
                var value = named.TypedValue;
                string? Text() => (string?)value.Value;
                void Fill(List<string> list)
                {
                    list.Clear();
                    list.AddRange(StringValues(value));
                }

                switch (named.MemberName)
                {
                    case "Guid": model.Guid = Text() ?? ""; break;
                    case "ModuleVersion": model.ModuleVersion = Text() ?? model.ModuleVersion; break;
                    case "Author": model.Author = Text(); break;
                    case "CompanyName": model.CompanyName = Text(); break;
                    case "Copyright": model.Copyright = Text(); break;
                    case "Description": model.Description = Text(); break;
                    case "PowerShellVersion": model.PowerShellVersion = Text() ?? model.PowerShellVersion; break;
                    case "PowerShellHostName": model.PowerShellHostName = Text(); break;
                    case "PowerShellHostVersion": model.PowerShellHostVersion = Text(); break;
                    case "DotNetFrameworkVersion": model.DotNetFrameworkVersion = Text(); break;
                    case "ClrVersion": model.ClrVersion = Text(); break;
                    case "ProcessorArchitecture": model.ProcessorArchitecture = Text(); break;
                    case "CompatiblePSEditions": Fill(model.CompatiblePSEditions); break;
                    case "RequiredAssemblies": Fill(model.RequiredAssemblies); break;
                    case "ScriptsToProcess": Fill(model.ScriptsToProcess); break;
                    case "TypesToProcess": Fill(model.TypesToProcess); break;
                    case "FormatsToProcess": Fill(model.FormatsToProcess); break;
                    case "NestedModules": Fill(model.NestedModules); break;
                    case "FunctionsToExport": Fill(model.FunctionsToExport); break;
                    case "VariablesToExport": Fill(model.VariablesToExport); break;
                    case "AliasesToExport": model.AliasesToExport.AddRange(StringValues(value)); break;
                    case "CmdletsToExport": model.CmdletsToExport.AddRange(StringValues(value)); break;
                    case "DscResourcesToExport": model.DscResourcesToExport = StringValues(value).ToList(); break;
                    case "ModuleList": Fill(model.ModuleList); break;
                    case "FileList": Fill(model.FileList); break;
                    case "AutoFileList": model.AutoFileList = (bool)value.Value!; break;
                    case "HelpInfoUri": model.HelpInfoUri = Text(); break;
                    case "DefaultCommandPrefix": model.DefaultCommandPrefix = Text(); break;
                    case "Tags": Fill(model.Tags); break;
                    case "ProjectUri": model.ProjectUri = Text(); break;
                    case "LicenseUri": model.LicenseUri = Text(); break;
                    case "IconUri": model.IconUri = Text(); break;
                    case "ReleaseNotes": model.ReleaseNotes = Text(); break;
                    case "Prerelease": model.Prerelease = string.IsNullOrEmpty(Text()) ? null : Text(); model.PrereleaseWasSet = true; break;
                    case "RequireLicenseAcceptance": model.RequireLicenseAcceptance = (bool)value.Value!; break;
                    case "ExternalModuleDependencies": Fill(model.ExternalModuleDependencies); break;
                    case "RequiredModules": model.RequiredModules.AddRange(StringValues(value).Select(n => new RequiredModuleSpec(n))); break;
                    default: throw new InvalidDataException($"PSModule.{named.MemberName} is not supported by this version of PSCodeFirst.ManifestGen.");
                }
            }
        }

        /// <summary>"1.2.0-beta.1+abc" becomes Prerelease "beta1": the Gallery allows letters and digits only.</summary>
        private static void ReadPrerelease(Assembly assembly, ManifestModel model)
        {
            var informational = assembly.GetCustomAttributesData()
                .FirstOrDefault(a => a.AttributeType.FullName == "System.Reflection.AssemblyInformationalVersionAttribute");
            if (informational?.ConstructorArguments[0].Value is not string version)
            {
                return;
            }

            version = version.Split('+')[0];
            int dash = version.IndexOf('-');
            if (dash < 0)
            {
                return;
            }

            var label = new string(version[(dash + 1)..].Where(char.IsLetterOrDigit).ToArray());
            model.Prerelease = label.Length > 0 ? label : null;
        }

        private static string FormatVersion(Version? version)
        {
            if (version is null)
            {
                return "0.0.0";
            }

            return $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        }

        private static IEnumerable<string> StringValues(CustomAttributeTypedArgument argument) =>
            argument.Value switch
            {
                IEnumerable<CustomAttributeTypedArgument> items => items.Select(i => (string)i.Value!),
                string single => new[] { single },
                _ => Array.Empty<string>(),
            };

        private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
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

        /// <summary>A GUID derived from the module name, so it stays the same from build to build.</summary>
        public static Guid StableGuid(string name)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes("PSCodeFirst:" + name));
            var bytes = hash.AsSpan(0, 16).ToArray();
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x50); // version 5 style
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 4122 variant
            return new Guid(bytes);
        }
    }

    /// <summary>Writes a ManifestModel as a .psd1 that Test-ModuleManifest accepts.</summary>
    public static class ManifestWriter
    {
        public static string Write(ManifestModel model)
        {
            var sb = new StringBuilder();
            sb.AppendLine("#");
            sb.AppendLine("# Generated by PSCodeFirst.Build from " + model.RootModule + ". Do not edit: change the");
            sb.AppendLine("# [assembly: PSModule] attribute or your cmdlet classes and rebuild instead.");
            sb.AppendLine("#");
            sb.AppendLine("@{");
            Line(sb, "RootModule", model.RootModule);
            Line(sb, "ModuleVersion", model.ModuleVersion);
            Array(sb, "CompatiblePSEditions", model.CompatiblePSEditions);
            Line(sb, "GUID", model.Guid);
            Line(sb, "Author", model.Author);
            Line(sb, "CompanyName", model.CompanyName);
            Line(sb, "Copyright", model.Copyright);
            Line(sb, "Description", model.Description);
            Line(sb, "PowerShellVersion", model.PowerShellVersion);
            Line(sb, "PowerShellHostName", model.PowerShellHostName);
            Line(sb, "PowerShellHostVersion", model.PowerShellHostVersion);
            Line(sb, "DotNetFrameworkVersion", model.DotNetFrameworkVersion);
            Line(sb, "ClrVersion", model.ClrVersion);
            Line(sb, "ProcessorArchitecture", model.ProcessorArchitecture);
            if (model.RequiredModules.Count > 0)
            {
                sb.Append("    RequiredModules = @(").Append(string.Join(", ", model.RequiredModules.Select(RequiredModule))).AppendLine(")");
            }

            OptionalArray(sb, "RequiredAssemblies", model.RequiredAssemblies);
            OptionalArray(sb, "ScriptsToProcess", model.ScriptsToProcess);
            OptionalArray(sb, "TypesToProcess", model.TypesToProcess);
            OptionalArray(sb, "FormatsToProcess", model.FormatsToProcess);
            OptionalArray(sb, "NestedModules", model.NestedModules);
            Array(sb, "FunctionsToExport", model.FunctionsToExport);
            Array(sb, "CmdletsToExport", model.CmdletsToExport);
            Array(sb, "VariablesToExport", model.VariablesToExport);
            Array(sb, "AliasesToExport", model.AliasesToExport);
            if (model.DscResourcesToExport is not null)
            {
                Array(sb, "DscResourcesToExport", model.DscResourcesToExport);
            }

            OptionalArray(sb, "ModuleList", model.ModuleList);
            OptionalArray(sb, "FileList", model.FileList);
            sb.AppendLine("    PrivateData = @{");
            foreach (var pair in model.PrivateData)
            {
                Line(sb, pair.Key, pair.Value, "        ");
            }

            sb.AppendLine("        PSData = @{");
            Array(sb, "Tags", model.Tags, "            ");
            Line(sb, "LicenseUri", model.LicenseUri, "            ");
            Line(sb, "ProjectUri", model.ProjectUri, "            ");
            Line(sb, "IconUri", model.IconUri, "            ");
            Line(sb, "ReleaseNotes", model.ReleaseNotes, "            ");
            Line(sb, "Prerelease", model.Prerelease, "            ");
            if (model.RequireLicenseAcceptance)
            {
                sb.AppendLine("            RequireLicenseAcceptance = $true");
            }

            OptionalArray(sb, "ExternalModuleDependencies", model.ExternalModuleDependencies, "            ");
            if (model.ExperimentalFeatures.Count > 0)
            {
                sb.Append("            ExperimentalFeatures = @(")
                  .Append(string.Join(", ", model.ExperimentalFeatures.Select(f => $"@{{ Name = {Quote(f.Name)}; Description = {Quote(f.Description)} }}")))
                  .AppendLine(")");
            }

            sb.AppendLine("        }");
            sb.AppendLine("    }");
            Line(sb, "HelpInfoURI", model.HelpInfoUri);
            Line(sb, "DefaultCommandPrefix", model.DefaultCommandPrefix);
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string RequiredModule(RequiredModuleSpec spec)
        {
            if (spec.IsNameOnly)
            {
                return Quote(spec.ModuleName);
            }

            var parts = new List<string> { "ModuleName = " + Quote(spec.ModuleName) };
            if (spec.ModuleVersion is not null) parts.Add("ModuleVersion = " + Quote(spec.ModuleVersion));
            if (spec.RequiredVersion is not null) parts.Add("RequiredVersion = " + Quote(spec.RequiredVersion));
            if (spec.MaximumVersion is not null) parts.Add("MaximumVersion = " + Quote(spec.MaximumVersion));
            if (spec.Guid is not null) parts.Add("GUID = " + Quote(spec.Guid));
            return "@{ " + string.Join("; ", parts) + " }";
        }

        private static void OptionalArray(StringBuilder sb, string key, List<string> values, string indent = "    ")
        {
            if (values.Count > 0)
            {
                Array(sb, key, values, indent);
            }
        }

        private static void Line(StringBuilder sb, string key, string? value, string indent = "    ")
        {
            if (value is not null)
            {
                sb.Append(indent).Append(key).Append(" = ").AppendLine(Quote(value));
            }
        }

        private static void Array(StringBuilder sb, string key, IEnumerable<string> values, string indent = "    ")
        {
            sb.Append(indent).Append(key).Append(" = @(").Append(string.Join(", ", values.Select(Quote))).AppendLine(")");
        }

        /// <summary>PowerShell single-quoted string: the only escape is a doubled quote (including typographic ones).</summary>
        public static string Quote(string value)
        {
            var escaped = new StringBuilder(value.Length + 2);
            foreach (var c in value)
            {
                escaped.Append(c);
                if (c is '\'' or '‘' or '’' or '‚' or '‛')
                {
                    escaped.Append(c);
                }
            }

            return "'" + escaped + "'";
        }
    }
}
