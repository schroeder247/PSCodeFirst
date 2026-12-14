// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

// The smallest PSCodeFirst module: no [assembly: PSModule], no PSModuleDefinition, no files to
// write by hand. The manifest is generated from the assembly and the view loads from attributes
// alone, through the generated initializer in PSCodeFirst (see AutoModuleInitializer).

using System.Management.Automation;
using PSCodeFirst;

namespace MinimalModule
{
    [PSTableView]
    public sealed class Greeting
    {
        [PSColumn(Width = 10)]
        public string Name { get; set; } = "";

        [PSColumn(Label = "Message")]
        public string Text { get; set; } = "";

        public int Secret { get; set; }
    }

    [Cmdlet(VerbsCommon.Get, "Greeting")]
    [OutputType(typeof(Greeting))]
    public sealed class GetGreetingCommand : PSCmdlet
    {
        [Parameter(Position = 0)]
        public string Name { get; set; } = "World";

        protected override void ProcessRecord() => WriteObject(new Greeting { Name = Name, Text = "Hello, " + Name, Secret = 42 });
    }
}
