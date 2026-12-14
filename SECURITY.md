# Security policy

## Reporting a vulnerability

Please **do not** open a public issue for security problems.

Report them privately through GitHub: on the repository's **Security** tab, choose
**Report a vulnerability**. Include the affected version, the steps to reproduce the problem,
and its impact. You can expect an acknowledgement within 7 days.

## Scope

PSCodeFirst runs inside your module when PowerShell imports it, and at build time through the
manifest generator. Reports about either are in scope. Vulnerabilities in PowerShell itself
belong with the PowerShell team: see
[PowerShell's security policy](https://github.com/PowerShell/PowerShell/blob/master/.github/SECURITY.md).

## Supported versions

Only the latest release gets security fixes.
