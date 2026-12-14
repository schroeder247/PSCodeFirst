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
    /// <summary>What goes into the generated .psd1.</summary>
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
        public List<string> CompatiblePSEditions { get; } = new() { "Core" };
        public List<string> CmdletsToExport { get; } = new();
        public List<string> AliasesToExport { get; } = new();
        public List<string> RequiredModules { get; } = new();
        public List<string> Tags { get; } = new();
        public string? ProjectUri { get; set; }
        public string? LicenseUri { get; set; }
        public string? IconUri { get; set; }
        public string? ReleaseNotes { get; set; }
        public string? Prerelease { get; set; }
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

            ReadModuleAttribute(assembly, model);
            ReadPrerelease(assembly, model);

            if (string.IsNullOrWhiteSpace(model.Guid))
            {
                model.Guid = StableGuid(name.Name ?? model.RootModule).ToString();
                model.GuidWasGenerated = true;
            }
            else if (!System.Guid.TryParse(model.Guid, out _))
            {
                throw new InvalidDataException($"[assembly: PSModule(Guid = \"{model.Guid}\")] is not a valid GUID.");
            }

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

            model.CmdletsToExport.Sort(StringComparer.OrdinalIgnoreCase);
            model.AliasesToExport.Sort(StringComparer.OrdinalIgnoreCase);
            return model;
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
                switch (named.MemberName)
                {
                    case "Guid": model.Guid = (string)named.TypedValue.Value!; break;
                    case "Author": model.Author = (string?)named.TypedValue.Value; break;
                    case "CompanyName": model.CompanyName = (string?)named.TypedValue.Value; break;
                    case "Copyright": model.Copyright = (string?)named.TypedValue.Value; break;
                    case "Description": model.Description = (string?)named.TypedValue.Value; break;
                    case "PowerShellVersion": model.PowerShellVersion = (string)named.TypedValue.Value!; break;
                    case "ProjectUri": model.ProjectUri = (string?)named.TypedValue.Value; break;
                    case "LicenseUri": model.LicenseUri = (string?)named.TypedValue.Value; break;
                    case "IconUri": model.IconUri = (string?)named.TypedValue.Value; break;
                    case "ReleaseNotes": model.ReleaseNotes = (string?)named.TypedValue.Value; break;
                    case "CompatiblePSEditions":
                        model.CompatiblePSEditions.Clear();
                        model.CompatiblePSEditions.AddRange(StringValues(named.TypedValue));
                        break;
                    case "Tags": model.Tags.AddRange(StringValues(named.TypedValue)); break;
                    case "RequiredModules": model.RequiredModules.AddRange(StringValues(named.TypedValue)); break;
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
            Line(sb, "GUID", model.Guid);
            Line(sb, "Author", model.Author);
            Line(sb, "CompanyName", model.CompanyName);
            Line(sb, "Copyright", model.Copyright);
            Line(sb, "Description", model.Description);
            Line(sb, "PowerShellVersion", model.PowerShellVersion);
            Array(sb, "CompatiblePSEditions", model.CompatiblePSEditions);
            if (model.RequiredModules.Count > 0)
            {
                Array(sb, "RequiredModules", model.RequiredModules);
            }

            Array(sb, "CmdletsToExport", model.CmdletsToExport);
            Array(sb, "AliasesToExport", model.AliasesToExport);
            Array(sb, "FunctionsToExport", Enumerable.Empty<string>());
            Array(sb, "VariablesToExport", Enumerable.Empty<string>());
            sb.AppendLine("    PrivateData = @{");
            sb.AppendLine("        PSData = @{");
            Array(sb, "Tags", model.Tags, "            ");
            Line(sb, "ProjectUri", model.ProjectUri, "            ");
            Line(sb, "LicenseUri", model.LicenseUri, "            ");
            Line(sb, "IconUri", model.IconUri, "            ");
            Line(sb, "ReleaseNotes", model.ReleaseNotes, "            ");
            Line(sb, "Prerelease", model.Prerelease, "            ");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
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
