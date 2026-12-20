$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Add-Type -Path @("$root/Assets/_Project/Scripts/Fishing/FishScoopRules.cs", "$PSScriptRoot/FishScoopChecks.cs")
[FishScoopChecks]::Run()

$actions = Get-Content "$root/Assets/_Project/Scripts/Input/PlayerInputAction.inputactions" -Raw | ConvertFrom-Json
$player = $actions.maps | Where-Object name -eq 'Player'
if (@($player.actions | Where-Object name -eq 'Scoop').Count -ne 1) { throw 'Scoop action missing or duplicated' }
if (@($player.bindings | Where-Object { $_.action -eq 'Scoop' -and $_.path -eq '<Keyboard>/k' }).Count -ne 1) { throw 'K binding missing or duplicated' }
if (@($player.bindings | Where-Object { $_.action -eq 'Interact' -and $_.path -eq '<Keyboard>/j' }).Count -ne 1) { throw 'J binding missing or duplicated' }
$wrapper = Get-Content "$root/Assets/_Project/Scripts/Input/PlayerInputAction.cs" -Raw
$embedded = [regex]::Match($wrapper, '(?s)InputActionAsset\.FromJson\(@"(.*?)"\);')
if (-not $embedded.Success) { throw 'Generated input JSON missing' }
$embeddedPlayer = ($embedded.Groups[1].Value.Replace('""', '"') | ConvertFrom-Json).maps | Where-Object name -eq 'Player'
if (@($embeddedPlayer.bindings | Where-Object { $_.action -eq 'Scoop' -and $_.path -eq '<Keyboard>/k' }).Count -ne 1) { throw 'Generated K binding missing' }
if (@($embeddedPlayer.bindings | Where-Object { $_.action -eq 'Interact' -and $_.path -eq '<Keyboard>/j' }).Count -ne 1) { throw 'Generated J binding missing' }
$upgrade = Get-Content "$root/Assets/_Project/AddressableAssets/Economy/Upgrades/FishScoop.asset" -Raw
$economy = Get-Content "$root/Assets/_Project/AddressableAssets/Economy/EconomyAssets.asset" -Raw
if ($upgrade -notmatch '_id: 8' -or $upgrade -notmatch '_maxLevel: 1' -or $economy -notmatch '92b8c915e9434c6a94c6d93a4b71a108') { throw 'Scoop upgrade registration missing' }
$prefab = Get-Content "$root/Assets/_Project/Prefab/FishScoopModel.prefab" -Raw
$ids = @([regex]::Matches($prefab, '(?m)^--- !u!\d+ &(\d+)') | ForEach-Object { $_.Groups[1].Value })
if (@($ids | Select-Object -Unique).Count -ne $ids.Count -or $ids -notcontains '100000') { throw 'Invalid prefab object IDs' }
foreach ($match in [regex]::Matches($prefab, '\{fileID: (\d+)\}')) {
    $id = $match.Groups[1].Value
    if ($id -ne '0' -and $ids -notcontains $id) { throw "Broken prefab reference $id" }
}
$modelMeta = Get-Content "$root/Assets/_Project/Models/CoastalFishing/NetGame.prefab.meta" -Raw
$modelGuid = [regex]::Match($modelMeta, '(?m)^guid: (\w+)').Groups[1].Value
if (!$modelGuid -or $economy -notmatch "_fishScoopModel:.*guid: $modelGuid") { throw 'Current scoop prefab not registered' }
Write-Output 'PASS: FishScoop rules, session, J/K bindings'
