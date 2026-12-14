// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System;
using System.Linq;
using System.Management.Automation;
using System.Reflection;

namespace PSCodeFirst
{
    /// <summary>
    /// Derive one public class from this in your module assembly, or let PSCodeFirst.targets
    /// generate an empty one (set PSCodeFirstGenerateModuleClass to false to turn that off). PowerShell finds it on
    /// <c>Import-Module</c> (it implements <see cref="IModuleAssemblyInitializer"/>), reads the
    /// PSCodeFirst attributes in your assembly, runs <see cref="ConfigureFormats"/> and
    /// <see cref="ConfigureTypes"/>, and registers the result. <c>Remove-Module</c> takes it out again.
    /// </summary>
    /// <example>
    /// <code>
    /// public sealed class ServerToolsModule : PSModuleDefinition { }   // attributes only
    /// </code>
    /// </example>
    public abstract class PSModuleDefinition : IModuleAssemblyInitializer, IModuleAssemblyCleanup
    {
        /// <summary>Override to add views the attributes can't express.</summary>
        protected virtual void ConfigureFormats(FormatBuilder formats) { }

        /// <summary>Override to add type extensions (alias, script and note properties).</summary>
        protected virtual void ConfigureTypes(TypeBuilder types) { }

        /// <summary>
        /// The assembly scanned for attributes. Defaults to the assembly that declares the derived class.
        /// </summary>
        protected virtual Assembly ModuleAssembly => GetType().Assembly;

        /// <summary>Collects everything this module contributes, without touching any session.</summary>
        public ModuleFormatData Build()
        {
            var data = AttributeReader.ReadAssembly(ModuleAssembly);
            ConfigureFormats(new FormatBuilder(data));
            ConfigureTypes(new TypeBuilder(data));
            return data;
        }

        /// <summary>
        /// True only for the class PSCodeFirst.targets generates when a module declares none. It
        /// steps aside when the assembly has a hand-written definition, so there is never a double registration.
        /// </summary>
        protected virtual bool IsGeneratedDefault => false;

        private bool StepsAside =>
            IsGeneratedDefault &&
            GetType().Assembly.GetExportedTypes().Any(t => !t.IsAbstract && t != GetType() && typeof(PSModuleDefinition).IsAssignableFrom(t));

        /// <summary>Called by PowerShell when the module is imported.</summary>
        public void OnImport()
        {
            if (StepsAside)
            {
                return;
            }

            var runspace = System.Management.Automation.Runspaces.Runspace.DefaultRunspace
                ?? throw new InvalidOperationException("PSCodeFirst: no current runspace, so views cannot be registered.");
            SessionRegistrar.Register(runspace, ModuleKey, Build());
        }

        /// <summary>Called by PowerShell when the module is removed.</summary>
        public void OnRemove(PSModuleInfo psModuleInfo)
        {
            var runspace = System.Management.Automation.Runspaces.Runspace.DefaultRunspace;
            if (runspace is not null && !StepsAside)
            {
                SessionRegistrar.Unregister(runspace, ModuleKey);
            }
        }

        private string ModuleKey => ModuleAssembly.FullName ?? ModuleAssembly.GetName().Name ?? GetType().FullName!;
    }
}
