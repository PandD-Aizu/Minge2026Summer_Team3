$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Add-Type -Path @("$root/Assets/_Project/Scripts/Inventory/FishLampPlacementRules.cs", "$PSScriptRoot/FishLampPlacementChecks.cs")
[FishLampPlacementChecks]::Run()
Write-Output 'PASS: FishLamp placement rules'
