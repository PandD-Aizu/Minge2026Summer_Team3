$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Add-Type -Path @("$root/Assets/_Project/Scripts/Movement/DodgeStepRules.cs", "$PSScriptRoot/DodgeStepChecks.cs")
[DodgeStepChecks]::Run()
Write-Output 'PASS: Dodge step rules'
