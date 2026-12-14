# Contributing to PSCodeFirst

Thanks for helping. Issues and pull requests are welcome.

## Before you start

- For anything bigger than a small fix, open an issue first so we can agree on the approach.
- Security problems go through [SECURITY.md](SECURITY.md), not public issues.
- By contributing, you agree that your contribution is licensed under the project's [MIT License](LICENSE).
  You must have the right to submit it, and it must not contain code you didn't write unless its license allows it.
- Everyone taking part follows the [Code of Conduct](CODE_OF_CONDUCT.md).

## Development

Requirements: the .NET 8 SDK or later, PowerShell 7.4 or later, and Pester 5 (`Install-Module Pester`).

```bash
pwsh ./build.ps1          # build, xUnit, pack, package-consumer check, Pester
pwsh ./build.ps1 -SkipPester
```

## Pull requests

- Keep each PR to one change, and add or update tests for it. `build.ps1` must pass.
- Write titles in the imperative mood: "Add wide view grouping", not "Added ...".
- New source files start with the project's copyright header:
  ```csharp
  // Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.
  ```
- Public API changes need XML doc comments and a README update.
- PSCodeFirst relies on an undocumented-but-public engine path (see the README's "How it works").
  Changes to `SessionRegistrar` need integration tests on both the in-process 7.4 host and a real `pwsh`.
