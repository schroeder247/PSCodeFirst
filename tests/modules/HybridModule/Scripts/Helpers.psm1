# Copyright (c) Thomas (schroeder247) and PSCodeFirst contributors. Licensed under the MIT License.
$script:Status = 'idle'
$HybridGreeting = 'hello from hybrid'

function Get-Status { $script:Status }
function Set-Status([string] $Value) { $script:Status = $Value }
function Hidden-Helper { 'not exported' }
Set-Alias gst Get-Status

Export-ModuleMember -Function Get-Status, Set-Status, Hidden-Helper -Alias gst -Variable HybridGreeting
