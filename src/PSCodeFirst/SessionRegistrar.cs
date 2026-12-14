// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;

namespace PSCodeFirst
{
    /// <summary>
    /// Adds and removes a module's views and type data in a live session.
    /// </summary>
    /// <remarks>
    /// PowerShell has no documented API for loading format objects into a running session:
    /// <c>Update-FormatData</c> takes only file paths. This class uses public members only, but in an
    /// undocumented combination. It adds <see cref="SessionStateFormatEntry"/> objects built from
    /// <see cref="ExtendedTypeDefinition"/> to <see cref="Runspace.InitialSessionState"/>, then runs
    /// <c>Update-FormatData</c> with no arguments, which rebuilds the format table and keeps entries
    /// that have no file name. The engine's own <c>Remove-Module</c> cleanup matches format entries by
    /// file name, so it cannot remove these: <see cref="Unregister"/> does it instead.
    /// </remarks>
    public static class SessionRegistrar
    {
        private static readonly object s_lock = new();
        private static readonly Dictionary<(Guid Runspace, string Module), Registration> s_registrations = new();

        /// <summary>Registers the data for a module, replacing any earlier registration of the same module.</summary>
        public static void Register(Runspace runspace, string moduleKey, ModuleFormatData data)
        {
            if (runspace is null)
            {
                throw new ArgumentNullException(nameof(runspace));
            }

            if (data is null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            // Build the engine objects first, so a bad declaration fails before the session changes.
            var definitions = data.ToExtendedTypeDefinitions();
            var xml = data.ToFormatXml();
            var types = data.Types.Where(HasContent).ToList();
            var typesXml = data.ToTypesXml();

            lock (s_lock)
            {
                Unregister(runspace, moduleKey);

                var iss = runspace.InitialSessionState
                    ?? throw new InvalidOperationException("PSCodeFirst: this runspace has no InitialSessionState, so views cannot be registered.");
                var registration = new Registration();

                if (definitions.Count > 0 || xml is not null)
                {
                    if (iss.DisableFormatUpdates)
                    {
                        throw new InvalidOperationException(
                            "PSCodeFirst: this session disables format updates (InitialSessionState.DisableFormatUpdates), so the module's views cannot be registered.");
                    }

                    foreach (var definition in definitions)
                    {
                        var entry = new SessionStateFormatEntry(definition);
                        iss.Formats.Add(entry);
                        registration.FormatEntries.Add(entry);
                    }

                    if (xml is not null)
                    {
                        // Some features (hidden table headers, per-type table rows, list item
                        // conditions, enumerable expansion) only load from format.ps1xml, so those
                        // types go through a generated file that is deleted on unregister.
                        registration.XmlFile = WriteFile(moduleKey, xml, "format.ps1xml");
                        var entry = new SessionStateFormatEntry(registration.XmlFile);
                        iss.Formats.Add(entry);
                        registration.FormatEntries.Add(entry);
                    }

                    var errors = Invoke(runspace, "Update-FormatData", null);
                    if (errors.Count > 0)
                    {
                        RemoveEntries(iss, registration.FormatEntries);
                        Invoke(runspace, "Update-FormatData", null);
                        DeleteFile(registration.XmlFile);
                        throw new InvalidOperationException("PSCodeFirst: PowerShell rejected the module's views: " + string.Join("; ", errors));
                    }
                }

                if (types.Count > 0)
                {
                    var errors = Invoke(runspace, "Update-TypeData", new Dictionary<string, object>
                    {
                        ["TypeData"] = types.ToArray(),
                        ["Force"] = true,
                    });

                    registration.TypeNames.AddRange(types.Select(t => t.TypeName));
                    if (errors.Count > 0)
                    {
                        s_registrations[(runspace.InstanceId, moduleKey)] = registration;
                        Unregister(runspace, moduleKey);
                        throw new InvalidOperationException("PSCodeFirst: PowerShell rejected the module's type data: " + string.Join("; ", errors));
                    }
                }

                if (typesXml is not null)
                {
                    registration.TypesXmlFile = WriteFile(moduleKey, typesXml, "types.ps1xml");
                    registration.TypeEntry = new SessionStateTypeEntry(registration.TypesXmlFile);
                    iss.Types.Add(registration.TypeEntry);
                    registration.TypeNames.AddRange(data.PropertySets.Select(p => p.TypeName));
                    var errors = Invoke(runspace, "Update-TypeData", null);
                    if (errors.Count > 0)
                    {
                        s_registrations[(runspace.InstanceId, moduleKey)] = registration;
                        Unregister(runspace, moduleKey);
                        throw new InvalidOperationException("PSCodeFirst: PowerShell rejected the module's property sets: " + string.Join("; ", errors));
                    }
                }

                s_registrations[(runspace.InstanceId, moduleKey)] = registration;
            }
        }

        private static bool HasContent(TypeData t) =>
            t.Members.Count > 0 || t.TypeConverter is not null || t.TypeAdapter is not null || t.SerializationMethod is not null ||
            t.TargetTypeForDeserialization is not null || t.SerializationDepth != 0 || t.DefaultDisplayProperty is not null ||
            t.InheritPropertySerializationSet || t.StringSerializationSource is not null || t.DefaultDisplayPropertySet is not null ||
            t.DefaultKeyPropertySet is not null || t.PropertySerializationSet is not null;

        /// <summary>Removes everything <see cref="Register"/> added for the module. Safe to call twice.</summary>
        public static void Unregister(Runspace runspace, string moduleKey)
        {
            if (runspace is null)
            {
                throw new ArgumentNullException(nameof(runspace));
            }

            lock (s_lock)
            {
                if (!s_registrations.Remove((runspace.InstanceId, moduleKey), out var registration))
                {
                    return;
                }

                if (registration.FormatEntries.Count > 0 && runspace.InitialSessionState is { } iss && RemoveEntries(iss, registration.FormatEntries) > 0)
                {
                    Invoke(runspace, "Update-FormatData", null);
                }

                DeleteFile(registration.XmlFile);

                if (registration.TypeEntry is not null && runspace.InitialSessionState is { } typesIss)
                {
                    var typeEntries = typesIss.Types;
                    for (int i = typeEntries.Count - 1; i >= 0; i--)
                    {
                        if (ReferenceEquals(typeEntries[i], registration.TypeEntry))
                        {
                            typeEntries.RemoveItem(i);
                        }
                    }
                }

                DeleteFile(registration.TypesXmlFile);

                foreach (var typeName in registration.TypeNames.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    // Remove-TypeData removes all type data for the name, so a module should only
                    // extend types it owns or that no other module extends.
                    Invoke(runspace, "Remove-TypeData", new Dictionary<string, object> { ["TypeName"] = typeName });
                }
            }
        }

        /// <summary>The number of format entries currently registered for the module in this runspace.</summary>
        public static int GetRegisteredFormatCount(Runspace runspace, string moduleKey)
        {
            lock (s_lock)
            {
                return s_registrations.TryGetValue((runspace.InstanceId, moduleKey), out var registration)
                    ? registration.FormatEntries.Count
                    : 0;
            }
        }

        private static string WriteFile(string moduleKey, string xml, string extension)
        {
            var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PSCodeFirst", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            System.IO.Directory.CreateDirectory(directory);
            var safeName = new string(moduleKey.Split(',')[0].Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_').ToArray());
            var path = System.IO.Path.Combine(directory, $"{safeName}.{Guid.NewGuid():N}.{extension}");
            System.IO.File.WriteAllText(path, xml, new System.Text.UTF8Encoding(false));
            return path;
        }

        private static void DeleteFile(string? path)
        {
            if (path is null)
            {
                return;
            }

            try
            {
                System.IO.File.Delete(path);
            }
            catch (System.IO.IOException)
            {
                // Best effort: the file lives in the temp folder.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static int RemoveEntries(InitialSessionState iss, List<SessionStateFormatEntry> entries)
        {
            int removed = 0;
            var formats = iss.Formats;
            for (int i = formats.Count - 1; i >= 0; i--)
            {
                if (entries.Any(e => ReferenceEquals(e, formats[i])))
                {
                    formats.RemoveItem(i);
                    removed++;
                }
            }

            return removed;
        }

        /// <summary>Runs a command in the given runspace and returns its error messages.</summary>
        private static List<string> Invoke(Runspace runspace, string command, IDictionary<string, object>? parameters)
        {
            // On the runspace's own thread (Import-Module and Remove-Module call us from inside their
            // pipeline) only a nested pipeline can run. RunspaceAvailability is not a reliable signal
            // here: it reads Available again after the first nested command finishes. So try nested
            // first whenever this is the current runspace, and fall back to a top-level pipeline.
            if (ReferenceEquals(Runspace.DefaultRunspace, runspace))
            {
                try
                {
                    return InvokeCore(runspace, nested: true, command, parameters);
                }
                catch (PSInvalidOperationException)
                {
                    // No pipeline is running on this thread, so a nested one is not allowed.
                }
            }

            return InvokeCore(runspace, nested: false, command, parameters);
        }

        private static List<string> InvokeCore(Runspace runspace, bool nested, string command, IDictionary<string, object>? parameters)
        {
            using var ps = nested ? PowerShell.Create(RunspaceMode.CurrentRunspace) : PowerShell.Create();
            if (!nested)
            {
                ps.Runspace = runspace;
            }

            ps.AddCommand(command);
            if (parameters is not null)
            {
                ps.AddParameters((System.Collections.IDictionary)new Dictionary<string, object>(parameters));
            }

            try
            {
                ps.Invoke();
            }
            catch (RuntimeException e)
            {
                return new List<string> { e.Message };
            }

            return ps.Streams.Error.Select(e => e.ToString()).ToList();
        }

        private sealed class Registration
        {
            public List<SessionStateFormatEntry> FormatEntries { get; } = new();

            public List<string> TypeNames { get; } = new();

            public string? XmlFile { get; set; }

            public string? TypesXmlFile { get; set; }

            public SessionStateTypeEntry? TypeEntry { get; set; }
        }
    }
}
