// Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.

using System.Management.Automation;

namespace HybridNested
{
    [Cmdlet(VerbsDiagnostic.Test, "Nested")]
    [Alias("tnest")]
    public sealed class TestNestedCommand : PSCmdlet
    {
        protected override void ProcessRecord() => WriteObject("nested ok");
    }
}
