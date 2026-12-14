# Third-party notices

PSCodeFirst is licensed under the MIT License (see [LICENSE](LICENSE)). The NuGet package
redistributes the component below. Everything else is referenced but not redistributed.

## Redistributed in the PSCodeFirst NuGet package

### System.Reflection.MetadataLoadContext

- Shipped in `tools/manifestgen/` and used at build time to read the module assembly.
- Source: https://github.com/dotnet/runtime
- License: MIT

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Referenced, not redistributed

| Component | Used for | License |
| --- | --- | --- |
| System.Management.Automation (PowerShell) | Compile-time reference; the host supplies it at runtime | MIT |
| Microsoft.PowerShell.SDK | Tests only (hosts PowerShell in-process) | MIT |
| xUnit, xunit.runner.visualstudio | Tests only | Apache-2.0 |
| Microsoft.NET.Test.Sdk | Tests only | MIT |
| Pester | Tests only, installed separately | Apache-2.0 |
