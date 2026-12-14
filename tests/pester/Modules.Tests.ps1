# Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.
#
# Four real modules built with PSCodeFirst (tests/modules), each imported into this pwsh:
#   MinimalModule  - no [PSModule], no module class, attributes only
#   FormatShowcase - every format.ps1xml feature
#   TypeShowcase   - every types.ps1xml feature
#   HybridModule   - script + binary, every module manifest key, compared with New-ModuleManifest
# Set PSCODEFIRST_CONFIGURATION to the build configuration (default Release).

BeforeAll {
    $configuration = if ($env:PSCODEFIRST_CONFIGURATION) { $env:PSCODEFIRST_CONFIGURATION } else { 'Release' }
    $script:ModulesRoot = Join-Path $PSScriptRoot '../modules'
    function script:ModulePath([string] $Name) {
        Join-Path $script:ModulesRoot "$Name/bin/$configuration/net8.0/$Name.psd1"
    }

    function script:Render($InputObject, [int] $Width = 120) {
        # Out-String needs an explicit width in a headless host.
        ($InputObject | Out-String -Width $Width)
    }

    # HybridModule requires MinimalModule 0.3.0 from PSModulePath.
    $script:ModuleStore = Join-Path ([IO.Path]::GetTempPath()) "pscodefirst-pester-$PID"
    $minimalTarget = Join-Path $script:ModuleStore 'MinimalModule/0.3.0'
    New-Item -ItemType Directory $minimalTarget -Force | Out-Null
    Copy-Item (Join-Path (Split-Path (ModulePath MinimalModule)) '*') $minimalTarget -Recurse -Force
    $script:OldModulePath = $env:PSModulePath
    $env:PSModulePath = $script:ModuleStore + [IO.Path]::PathSeparator + $env:PSModulePath
}

AfterAll {
    $env:PSModulePath = $script:OldModulePath
    Get-Module MinimalModule, FormatShowcase, TypeShowcase, HybridModule | Remove-Module -Force -ErrorAction SilentlyContinue
    Remove-Item $script:ModuleStore -Recurse -Force -ErrorAction SilentlyContinue
}

Describe 'Every generated manifest' {
    It '<_> passes Test-ModuleManifest' -ForEach 'MinimalModule', 'FormatShowcase', 'TypeShowcase', 'HybridModule' {
        { Test-ModuleManifest (ModulePath $_) -ErrorAction Stop } | Should -Not -Throw
    }
}

Describe 'MinimalModule: attributes only, no module class, no [PSModule]' {
    BeforeAll { Import-Module (ModulePath MinimalModule) -Force }
    AfterAll { Remove-Module MinimalModule -ErrorAction SilentlyContinue }

    It 'formats with the attribute view through the generated module class' {
        $text = Render (Get-Greeting Ada)
        $text | Should -Match 'Name\s+Message'
        $text | Should -Match 'Ada\s+Hello, Ada'
        $text | Should -Not -Match 'Secret'
    }

    It 'gets a stable GUID derived from the module name' {
        (Import-PowerShellDataFile (ModulePath MinimalModule)).GUID | Should -Be '9958f4f1-4f71-5e1d-ac94-f0ab1871c8c3'
    }
}

Describe 'FormatShowcase: every format.ps1xml feature' {
    BeforeAll { Import-Module (ModulePath FormatShowcase) -Force }
    AfterAll { Remove-Module FormatShowcase -ErrorAction SilentlyContinue }

    It 'groups the default table by a script, with a localized, formatted column' {
        $text = Render (Get-Order)
        $text | Should -Match 'Month: 2026-11'
        $text | Should -Match 'Month: 2026-12'
        $text | Should -Match 'Order total'
        $text | Should -Match '1,234\.50'
    }

    It 'shows a list item only when its condition holds' {
        $text = Render (Get-Order | Format-List -View Detail)
        ([regex]::Matches($text, 'Note\s+:')).Count | Should -Be 1
        $text | Should -Match 'Placed\s+: 2026-11-03'
    }

    It 'renders a custom view with text, a frame and a nested layout per collection element' {
        $text = Render (Get-Order | Select-Object -First 1 | Format-Custom -View Invoice)
        $text | Should -Match 'Invoice #1 for Contoso'
        $text | Should -Match '(?m)^    2 x A-100'
        $text | Should -Match '(?m)^    1 x B-200'
        $text | Should -Match 'Note: Rush delivery'
    }

    It 'uses a custom group header and conditional list items' {
        $text = Render (Get-Order | Format-List -View Conditional)
        $text | Should -Match '== customer Contoso =='
        ([regex]::Matches($text, 'Big spender')).Count | Should -Be 1
    }

    It 'picks a custom entry by condition' {
        $text = Render (Get-Order | Format-Custom -View Badge)
        $text | Should -Match '\*\*\* Contoso \*\*\*'
        $text | Should -Match '\[Fabrikam\]'
    }

    It 'uses a different table row per type, with headers hidden' {
        $text = Render (Get-Shape)
        $text | Should -Not -Match 'Kind'
        $text | Should -Match 'Circle\s+12\.6'
        $text | Should -Match 'Square\s+3\.0'
    }

    It 'uses a different wide entry per type' {
        $archived = [pscustomobject]@{ PSTypeName = 'FormatShowcase.ArchivedOrder'; Id = 9; Customer = 'Old'; Total = 5; Placed = [datetime]'2025-01-01' }
        $text = Render (@(Get-Order) + $archived | Format-Wide -View Customers)
        $text | Should -Match 'Contoso\s+Fabrikam\s+Northwind'
        $text | Should -Match '\(Old\)'
    }

    It 'applies the views to a second type name' {
        $archived = [pscustomobject]@{ PSTypeName = 'FormatShowcase.ArchivedOrder'; Id = 9; Customer = 'Old'; Total = 5; Placed = [datetime]'2025-01-01' }
        Render $archived | Should -Match 'Month: 2025-01'
    }

    It 'shows an out-of-band view inside another table' {
        $text = Render (@(Get-Order | Select-Object -First 1) + @(Get-Alert))
        $text | Should -Match 'Level\s+: Warning'
    }

    It 'formats an enumerable as itself with EnumerableExpansion CoreOnly' {
        $text = Get-Batch | Out-String -Width 120
        $text | Should -Match 'Name\s+Orders'
        $text | Should -Match 'Morning\s+3'
    }

    It 'loads the XML-only views from a generated file and deletes it on Remove-Module' {
        $file = [runspace]::DefaultRunspace.InitialSessionState.Formats.FileName | Where-Object { $_ -like '*FormatShowcase*' }
        $file | Should -HaveCount 1
        Test-Path $file | Should -BeTrue
        Remove-Module FormatShowcase
        Test-Path $file | Should -BeFalse
        [runspace]::DefaultRunspace.InitialSessionState.Formats.FileName | Where-Object { $_ -like '*FormatShowcase*' } | Should -BeNullOrEmpty
        Import-Module (ModulePath FormatShowcase) -Force
        @(Get-FormatData FormatShowcase.Order).Count | Should -Be 1
    }
}

Describe 'TypeShowcase: every types.ps1xml feature' {
    BeforeAll {
        Import-Module (ModulePath TypeShowcase) -Force
        $script:item = New-ShowcaseItem a -Size 4096
    }
    AfterAll { Remove-Module TypeShowcase -ErrorAction SilentlyContinue }

    It 'adds note, alias and script properties' {
        $item.Kind | Should -Be 'file'
        $item.Title | Should -Be 'a'
        $item.Bytes | Should -Be 4096
        $item.SizeMB | Should -Be (4096 / 1MB)
    }

    It 'adds writable script and code properties' {
        $i = New-ShowcaseItem b
        $i.SizeKB = 8
        $i.Size | Should -Be 8192
        $i.SizeMB = 1
        $i.Size | Should -Be 1MB
        $i.OwnerUpper | Should -Be 'OPS'
    }

    It 'adds script and code methods' {
        $i = New-ShowcaseItem c -Size 10
        $i.Grow(5) | Should -Be 15
        $i.Scale(2) | Should -Be 30
        $i.Describe('>') | Should -Be '>c'
    }

    It 'hides hidden members unless -Force' {
        $item | Get-Member InternalId | Should -BeNullOrEmpty
        $item | Get-Member InternalId -Force | Should -Not -BeNullOrEmpty
        $item.InternalId | Should -Be 7
    }

    It 'adds a named property set and a member set' {
        ($item | Select-Object Basic).PSObject.Properties.Name | Should -Be @('Name', 'Size')
        $item.Audit.CreatedBy | Should -Be 'PSCodeFirst'
        $item.Audit.NameLength | Should -Be 1
    }

    It 'sets the default display, key and display properties' {
        $item.PSStandardMembers.DefaultDisplayPropertySet.ReferencedPropertyNames | Should -Be @('Name', 'Size')
        $item.PSStandardMembers.DefaultKeyPropertySet.ReferencedPropertyNames | Should -Be @('Name')
        $item.PSStandardMembers.DefaultDisplayProperty | Should -Be 'Name'
        Render $item | Should -Not -Match 'Owner'
    }

    It 'registers a type converter and a type adapter' {
        $p = [TypeShowcase.Point]'3,4'
        $p.X | Should -Be 3
        $p.Y | Should -Be 4
        $bag = New-ShowcaseBag
        $bag.Color | Should -Be 'red'
        $bag.Count | Should -Be 3
    }

    It 'applies the serialization settings' {
        $xml = [System.Management.Automation.PSSerializer]::Serialize($item)
        $xml | Should -Match '>a<'
        $xml | Should -Not -Match 'Owner'
        $token = [pscustomobject]@{ PSTypeName = 'TypeShowcase.Token'; Value = 'abc'; Other = 1 }
        $back = [System.Management.Automation.PSSerializer]::Deserialize([System.Management.Automation.PSSerializer]::Serialize($token))
        $back | Should -BeOfType [string]
        $back | Should -Be 'abc'
    }

    It 'removes every member, including property sets, on Remove-Module and restores them on import' {
        Remove-Module TypeShowcase
        $bare = [TypeShowcase.Item]::new()
        $bare.PSObject.Members['Kind'] | Should -BeNullOrEmpty
        $bare.PSObject.Members['Basic'] | Should -BeNullOrEmpty
        $bare.PSObject.Members['SizeKB'] | Should -BeNullOrEmpty
        Import-Module (ModulePath TypeShowcase) -Force
        (New-ShowcaseItem z).Kind | Should -Be 'file'
    }
}

Describe 'HybridModule: script + binary module with every manifest key' {
    BeforeAll {
        $script:Psd1 = ModulePath HybridModule
        Import-Module $script:Psd1 -Force
    }
    AfterAll { Remove-Module HybridModule, MinimalModule -ErrorAction SilentlyContinue }

    It 'writes every key the engine reads from a manifest' {
        # The engine's own list of manifest keys (ModuleCmdletBase.ModuleManifestMembers).
        $field = [Microsoft.PowerShell.Commands.ModuleCmdletBase].GetField('ModuleManifestMembers', [Reflection.BindingFlags]'NonPublic,Static')
        $engineKeys = $field.GetValue($null) | Where-Object { $_ -ne 'ModuleToProcess' }   # the old name for RootModule
        $engineKeys.Count | Should -BeGreaterOrEqual 30
        $data = Import-PowerShellDataFile $script:Psd1
        $missing = $engineKeys | Where-Object { -not $data.ContainsKey($_) }
        $missing | Should -BeNullOrEmpty -Because "every manifest key should be expressible in C#"
    }

    It 'matches what New-ModuleManifest writes for the same values' {
        $generated = Import-PowerShellDataFile $script:Psd1
        $reference = Join-Path $TestDrive 'HybridModule.psd1'
        $params = @{
            Path = $reference
            RootModule = 'HybridModule.dll'; ModuleVersion = '3.1.0'; Guid = 'a3c9e2d4-71b8-4f5e-9d06-2b8f4e1c7a93'
            Author = 'PSCodeFirst tests'; CompanyName = 'PSCodeFirst contributors'; Copyright = '(c) PSCodeFirst contributors. MIT License.'
            Description = "Script + binary module covering every manifest key; it's here to check quotes (') too."
            PowerShellVersion = '7.4'; PowerShellHostName = 'ConsoleHost'; PowerShellHostVersion = '7.0'
            DotNetFrameworkVersion = '4.7.2'; ClrVersion = '4.0'; ProcessorArchitecture = 'None'
            CompatiblePSEditions = 'Core', 'Desktop'
            RequiredModules = @(@{ ModuleName = 'MinimalModule'; ModuleVersion = '0.3.0' })
            RequiredAssemblies = 'HybridNested.dll'; ScriptsToProcess = 'Scripts/Init.ps1'
            TypesToProcess = 'Legacy.types.ps1xml'; FormatsToProcess = 'Legacy.format.ps1xml'
            NestedModules = 'HybridNested.dll', 'Scripts/Helpers.psm1'
            FunctionsToExport = 'Get-Status', 'Set-Status'; CmdletsToExport = 'Get-Widget', 'Test-Nested'
            VariablesToExport = 'HybridGreeting'; AliasesToExport = 'gst', 'gwid', 'tnest'; DscResourcesToExport = 'HybridResource'
            ModuleList = 'Scripts/Helpers.psm1'; FileList = $generated.FileList
            HelpInfoUri = 'https://github.com/schroeder247/PSCodeFirst'; DefaultCommandPrefix = 'Hy'
            PrivateData = @{ Theme = 'dark' }
            Tags = 'PSCodeFirst', 'Test'; ProjectUri = 'https://github.com/schroeder247/PSCodeFirst'
            LicenseUri = 'https://github.com/schroeder247/PSCodeFirst/blob/main/LICENSE'; IconUri = 'https://github.com/schroeder247.png'
            ReleaseNotes = 'First release.'; Prerelease = 'rc1'; RequireLicenseAcceptance = $true
            ExternalModuleDependencies = 'SomeExternalModule'
        }
        New-ModuleManifest @params
        $expected = Import-PowerShellDataFile $reference

        # New-ModuleManifest has no parameter for ExperimentalFeatures; compare it on its own.
        $features = $generated.PrivateData.PSData.ExperimentalFeatures
        $features.Name | Should -Be 'HybridModule.FastMode'
        $features.Description | Should -Be 'Uses the fast code path.'
        $generated.PrivateData.PSData.Remove('ExperimentalFeatures')

        function Normalize($value) {
            if ($value -is [System.Collections.IDictionary]) {
                $sorted = [ordered]@{}
                foreach ($key in $value.Keys | Sort-Object) { $sorted[$key] = Normalize $value[$key] }
                return $sorted
            }
            # A one-element list and a scalar mean the same thing in a manifest.
            , @(@($value) | ForEach-Object { if ($_ -is [System.Collections.IDictionary]) { Normalize $_ } else { "$_" } })
        }

        $a = Normalize $generated | ConvertTo-Json -Depth 10
        $b = Normalize $expected | ConvertTo-Json -Depth 10
        $a | Should -Be $b
    }

    It 'runs ScriptsToProcess, loads RequiredModules and exports the nested script module' {
        $global:HybridInitRan | Should -BeTrue
        Get-Module MinimalModule | Should -Not -BeNullOrEmpty
        $HybridGreeting | Should -Be 'hello from hybrid'
        Set-HyStatus busy
        Get-HyStatus | Should -Be 'busy'
        Hygst | Should -Be 'busy'
        Get-Command Hidden-Helper -ErrorAction SilentlyContinue | Should -BeNullOrEmpty
    }

    It 'exports cmdlets from the nested binary module, with the command prefix' {
        Test-HyNested | Should -Be 'nested ok'
        (Get-Command -Module HybridModule).Name | Sort-Object | Should -Be @('Get-HyStatus', 'Get-HyWidget', 'Set-HyStatus', 'Test-HyNested')
    }

    It 'supports dynamic parameters and argument completers' {
        (Get-HyWidget g -Color Blue -Shade dark).Color | Should -Be 'Blue-dark'
        (TabExpansion2 'Get-HyWidget ga' 15).CompletionMatches.CompletionText | Should -Be 'gadget'
    }

    It 'registers its provider' {
        Get-Item Hy:thing | Should -Be 'item:thing'
    }

    It 'keeps hand-written ps1xml files working next to code-first data' {
        (Get-HyWidget).Shout | Should -Be 'GEAR'
        Render (Get-HyWidget | Format-List -View Legacy) | Should -Match 'Legacy name : gear'
        Render (Get-HyWidget | Format-Table -View Default) | Should -Match 'Name\s+Color'
    }

    It 'exposes PrivateData' {
        (Get-Module HybridModule).PrivateData.Theme | Should -Be 'dark'
        (Get-Module HybridModule).PrivateData.PSData.Prerelease | Should -Be 'rc1'
    }
}
