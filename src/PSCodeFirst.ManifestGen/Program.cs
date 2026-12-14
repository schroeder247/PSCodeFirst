// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PSCodeFirst.ManifestGen
{
    /// <summary>
    /// Usage: PSCodeFirst.ManifestGen --assembly &lt;module.dll&gt; --output &lt;module.psd1&gt; [--references &lt;file&gt;]
    /// Messages use MSBuild's canonical format so they show up as build warnings and errors.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            try
            {
                var options = ParseArgs(args);
                var references = options.TryGetValue("references", out var refFile) && File.Exists(refFile)
                    ? File.ReadAllLines(refFile).Where(l => l.Length > 0)
                    : Enumerable.Empty<string>();

                var model = ManifestReader.Read(options["assembly"], references);
                if (model.GuidWasGenerated)
                {
                    Console.WriteLine($"PSCodeFirst : warning PSCF001: No [assembly: PSModule(Guid = \"...\")] found, so the manifest uses a GUID derived from the module name ({model.Guid}). Add it explicitly to keep it stable if the module is renamed.");
                }

                if (model.CmdletsToExport.Count == 0 && model.FunctionsToExport.Count == 0 && model.NestedModules.Count == 0)
                {
                    Console.WriteLine($"PSCodeFirst : warning PSCF003: {model.RootModule} has no public [Cmdlet] classes, so the module exports no commands.");
                }

                var output = options["output"];
                var content = ManifestWriter.Write(model);
                if (!File.Exists(output) || File.ReadAllText(output) != content)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
                    File.WriteAllText(output, content, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                }

                Console.WriteLine($"PSCodeFirst: wrote {output} ({model.CmdletsToExport.Count} cmdlets, {model.AliasesToExport.Count} aliases, version {model.ModuleVersion}{(model.Prerelease is null ? "" : "-" + model.Prerelease)})");
                return 0;
            }
            catch (Exception e) when (e is ArgumentException or KeyNotFoundException or InvalidDataException or IOException or BadImageFormatException)
            {
                Console.WriteLine($"PSCodeFirst : error PSCF002: {e.Message}");
                return 1;
            }
        }

        private static Dictionary<string, string> ParseArgs(string[] args)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
                {
                    throw new ArgumentException($"Unexpected argument '{args[i]}'. Usage: --assembly <dll> --output <psd1> [--references <file>]");
                }

                result[args[i][2..]] = args[++i];
            }

            foreach (var required in new[] { "assembly", "output" })
            {
                if (!result.ContainsKey(required))
                {
                    throw new ArgumentException($"Missing --{required}. Usage: --assembly <dll> --output <psd1> [--references <file>]");
                }
            }

            return result;
        }
    }
}
