// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System.Management.Automation;
using PSCodeFirst;

[assembly: PSModule(Guid = "9d7c2f30-1111-4e6a-8f5e-2a3b4c5d6e7f", Description = "Package consumer test")]

namespace Consumer
{
    [PSTableView]
    public sealed class Widget
    {
        [PSColumn(Label = "WIDGET", Width = 10)]
        public string Name { get; init; } = "";

        [PSHiddenColumn]
        public int Internal { get; init; }
    }

    [Cmdlet(VerbsCommon.Get, "Widget")]
    public sealed class GetWidgetCommand : PSCmdlet
    {
        protected override void ProcessRecord() => WriteObject(new Widget { Name = "w1", Internal = 42 });
    }

    public sealed class ConsumerModule : PSModuleDefinition { }
}
