# Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.
#
# End-to-end tests in a real pwsh process: the sample module is installed into a temporary
# PSModulePath folder exactly as a user would get it (DLLs plus the generated .psd1).
# Run with: Invoke-Pester ./tests/pester -Output Detailed
# Set $env:PSCODEFIRST_MODULE_DIR to the built module folder (build.ps1 does this).

BeforeAll {
    $script:source = $env:PSCODEFIRST_MODULE_DIR
    if (-not $source -or -not (Test-Path (Join-Path $source 'ServerTools.psd1'))) {
        throw "Set PSCODEFIRST_MODULE_DIR to the folder holding ServerTools.dll and ServerTools.psd1."
    }

    $script:root = Join-Path ([IO.Path]::GetTempPath()) ("pscf-pester-" + [guid]::NewGuid().ToString('N'))
    $script:moduleDir = Join-Path $root 'ServerTools'
    New-Item -ItemType Directory -Path $moduleDir -Force | Out-Null
    Copy-Item (Join-Path $source '*') $moduleDir -Recurse

    $script:oldPath = $env:PSModulePath
    $env:PSModulePath = $root + [IO.Path]::PathSeparator + $env:PSModulePath

    # Out-String needs an explicit width when there is no console.
    function script:Render { param([Parameter(ValueFromPipeline)] $InputObject) end { $input | Out-String -Width 120 } }
    function script:CodeFormatEntryCount { @([runspace]::DefaultRunspace.InitialSessionState.Formats | Where-Object { -not $_.FileName }).Count }
}

AfterAll {
    Remove-Module ServerTools -ErrorAction SilentlyContinue
    $env:PSModulePath = $oldPath
    Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
}

Describe 'Generated manifest' {
    It 'passes Test-ModuleManifest' {
        $m = Test-ModuleManifest (Join-Path $moduleDir 'ServerTools.psd1')
        $m.Version | Should -Be ([version]'1.2.0')
        $m.PrivateData.PSData.Prerelease | Should -Be 'preview1'
        $m.ExportedCmdlets.Keys | Sort-Object | Should -Be @('Get-ServerDisk', 'Get-ServerInfo', 'Test-ServerPing')
        $m.ExportedAliases.Keys | Sort-Object | Should -Be @('gsi', 'tsp')
    }

    It 'makes the module discoverable without importing it' {
        $listed = Get-Module -ListAvailable ServerTools
        $listed.Version | Should -Be ([version]'1.2.0')
        $listed.ExportedCmdlets.Keys | Should -Contain 'Get-ServerInfo'
        Get-Module ServerTools | Should -BeNullOrEmpty
    }

    It 'lets PowerShell autoload the module from an alias' {
        $text = gsi | Render
        Get-Module ServerTools | Should -Not -BeNullOrEmpty
        $text | Should -Match 'CPU %'
    }
}

Describe 'Views from attributes' {
    BeforeAll { Import-Module ServerTools -Force }

    It 'uses the attribute table as the default view' {
        $text = Get-ServerInfo | Render
        $text | Should -Match 'Name\s+State\s+CPU %\s+Uptime'
        $text | Should -Match 'web-01\s+Up\s+23\.5\s+12d 04h'
        $text | Should -Not -Match 'secret'
    }

    It 'groups the ByRegion view' {
        $text = Get-ServerInfo | Format-Table -View ByRegion | Render
        $text | Should -Match 'Region: eu-west'
        $text | Should -Match 'Region: us-east'
    }

    It 'renders the Detail list with view-only properties' {
        $text = Get-ServerInfo web-01 | Format-List -View Detail | Render
        $text | Should -Match 'Region\s+: eu-west'
        $text | Should -Match 'Last checked : 2026-12-14 09:30'
    }

    It 'renders the wide view' {
        (Get-ServerInfo | Format-Wide -View Names | Render) | Should -Match 'web-01\s+web-02\s+db-01'
    }

    It 'adds type data from attributes and ConfigureTypes' {
        $s = Get-ServerInfo web-01
        $s.Host | Should -Be 'web-01'
        $s.UptimeDays | Should -Be 12
        $s.PSStandardMembers.DefaultDisplayPropertySet.ReferencedPropertyNames | Should -Be @('Name', 'Status')
    }
}

Describe 'Views from the builder' {
    BeforeAll { Import-Module ServerTools -Force }

    It 'formats a type with no attributes' {
        (Get-ServerDisk | Render) | Should -Match 'web-01\s+/\s+100\s+50'
    }

    It 'formats PSTypeName-only objects' {
        (Test-ServerPing | Render) | Should -Match 'db-01\s+-1\s+FAILED'
    }

    It 'adds an opt-in view to a type it does not own' {
        (Get-Process -Id $PID | Format-Table -View ServerTools | Render) | Should -Match 'WS \(MB\)'
        (Get-Process -Id $PID | Render) | Should -Match 'ProcessName'
    }
}

Describe 'Session lifecycle' {
    It 'cleans up on Remove-Module' {
        Import-Module ServerTools -Force
        Remove-Module ServerTools

        Get-FormatData ServerTools.ServerInfo | Should -BeNullOrEmpty
        Get-TypeData ServerTools.ServerInfo | Should -BeNullOrEmpty
        CodeFormatEntryCount | Should -Be 0
        (Get-FormatData System.Diagnostics.Process).FormatViewDefinition.Name | Should -Not -Contain 'ServerTools'
    }

    It 'does not duplicate views on Import-Module -Force' {
        Import-Module ServerTools -Force
        Import-Module ServerTools -Force
        Import-Module ServerTools -Force
        CodeFormatEntryCount | Should -Be 4
        @((Get-FormatData ServerTools.ServerInfo).FormatViewDefinition).Count | Should -Be 4
    }

    It 'lets an admin format.ps1xml override the code views' {
        Import-Module ServerTools -Force
        $xml = Join-Path $root 'override.format.ps1xml'
        @'
<Configuration><ViewDefinitions><View><Name>AdminOverride</Name>
<ViewSelectedBy><TypeName>ServerTools.ServerInfo</TypeName></ViewSelectedBy>
<TableControl><TableHeaders><TableColumnHeader><Label>ADMIN_NAME</Label></TableColumnHeader></TableHeaders>
<TableRowEntries><TableRowEntry><TableColumnItems><TableColumnItem><PropertyName>Name</PropertyName></TableColumnItem></TableColumnItems></TableRowEntry></TableRowEntries>
</TableControl></View></ViewDefinitions></Configuration>
'@ | Set-Content $xml
        Update-FormatData -PrependPath $xml
        (Get-ServerInfo | Render) | Should -Match 'ADMIN_NAME'

        # Survives a module reimport, because admin files are kept separately from code entries.
        Import-Module ServerTools -Force
        (Get-ServerInfo | Render) | Should -Match 'ADMIN_NAME'
    }

    It 'exports to format.ps1xml for signed or data-only deployments' {
        Import-Module ServerTools -Force
        $out = Join-Path $root 'ServerTools.format.ps1xml'
        Get-FormatData ServerTools.ServerInfo, ServerTools.DiskInfo | Export-FormatData -Path $out -IncludeScriptBlock -Force
        [xml](Get-Content $out -Raw) | Should -Not -BeNullOrEmpty
        Get-Content $out -Raw | Should -Match '<Label>CPU %</Label>'
    }
}
