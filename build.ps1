#!/usr/bin/env pwsh
# Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.
#
# Builds, tests and packs PSCodeFirst. Needs the .NET 8 SDK (or later) and PowerShell 7.4+.
#   ./build.ps1                 # everything
#   ./build.ps1 -SkipPester     # when Pester 5 isn't installed
[CmdletBinding()]
param(
    [string] $Configuration = 'Release',
    [switch] $SkipPester
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Step([string] $Name, [scriptblock] $Action) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE) { throw "$Name failed (exit code $LASTEXITCODE)." }
}

Step 'Build the library, samples and the four test modules' {
    dotnet build PSCodeFirst.sln -c $Configuration
}

Step 'Unit and integration tests (in-process PowerShell 7.4)' {
    dotnet test tests/PSCodeFirst.Tests -c $Configuration --no-build
}

Step 'Pack' {
    Remove-Item artifacts/packages -Recurse -Force -ErrorAction SilentlyContinue
    dotnet pack src/PSCodeFirst -c $Configuration -o artifacts/packages
}

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
Step "Package consumer: a module that only references PSCodeFirst $version" {
    Remove-Item tests/package-consumer/bin, tests/package-consumer/obj -Recurse -Force -ErrorAction SilentlyContinue
    dotnet publish tests/package-consumer -c $Configuration -o artifacts/consumer -p:PSCodeFirstPackageVersion=$version
}

Step 'Package consumer: import and format in this pwsh' {
    $out = pwsh -NoProfile -Command "Import-Module '$PSScriptRoot/artifacts/consumer/Consumer.psd1'; Get-Widget | Out-String -Width 80"
    if (($out -join "`n") -notmatch 'WIDGET') { throw "Consumer module output was not formatted:`n$out" }
    $global:LASTEXITCODE = 0
}

if (-not $SkipPester) {
    Step "End-to-end Pester tests in pwsh $($PSVersionTable.PSVersion)" {
        $env:PSCODEFIRST_MODULE_DIR = Join-Path $PSScriptRoot "samples/ServerTools/bin/$Configuration/net8.0"
        $env:PSCODEFIRST_CONFIGURATION = $Configuration
        $config = New-PesterConfiguration
        $config.Run.Path = 'tests/pester'
        $config.Output.Verbosity = 'Detailed'
        $config.Run.PassThru = $true
        $result = Invoke-Pester -Configuration $config
        $global:LASTEXITCODE = $result.FailedCount
    }
}

Write-Host "All steps passed." -ForegroundColor Green
