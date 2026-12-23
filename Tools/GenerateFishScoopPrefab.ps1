param([switch]$Overwrite)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$path = Join-Path $root 'Assets/_Project/Prefab/FishScoopModel.prefab'
if ((Test-Path -LiteralPath $path) -and -not $Overwrite) { throw 'Existing prefab is preserved' }
Add-Type -AssemblyName System.Numerics.Vectors
$culture = [Globalization.CultureInfo]::InvariantCulture
function Format-Number([double]$value) { $value.ToString('0.######', $culture) }
function Format-Vector($v) { "{x: $(Format-Number $v.X), y: $(Format-Number $v.Y), z: $(Format-Number $v.Z)}" }
function Format-Rotation($q) { "{x: $(Format-Number $q.X), y: $(Format-Number $q.Y), z: $(Format-Number $q.Z), w: $(Format-Number $q.W)}" }
$segments = [Collections.Generic.List[object]]::new()
function Add-Segment($a, $b, $radius, $material) {
    $segments.Add(@{ A=$a; B=$b; Radius=$radius; Material=$material })
}
$v = [System.Numerics.Vector3]
Add-Segment ($v::Zero) ($v::new(0,0,1)) 0.035 'e8d8821e226bfc44b9f78e3dc5ecfed8'
$center = $v::new(0,0,1.2)
function Get-RingPoint($i) {
    $angle = $i * 2 * [Math]::PI / 16
    $center + $v::new([Math]::Cos($angle)*0.27, [Math]::Sin($angle)*0.27, 0)
}
for ($i=0; $i -lt 16; $i++) {
    $a = Get-RingPoint $i
    Add-Segment $a (Get-RingPoint ($i+1)) 0.018 'e8d8821e226bfc44b9f78e3dc5ecfed8'
    if ($i % 2 -eq 0) { Add-Segment $a ($center + $v::new(0,0,0.3)) 0.007 'mesh' }
}
# 既存の集魚灯発光材のGUIDを取得する
$glow = (Get-Content (Join-Path $root 'Assets/_Project/Prefab/FishLampGlow.mat.meta') | Select-String '^guid: ').ToString().Substring(6)
$text = [Text.StringBuilder]::new()
[void]$text.Append("%YAML 1.1`n%TAG !u! tag:unity3d.com,2011:`n")
function Add-Object($id, $name, $parent, $children, $position, $rotation, $scale, $material) {
    $transform = $id + 1
    $components = "  - component: {fileID: $transform}`n"
    if ($material) { $components += "  - component: {fileID: $($id+2)}`n  - component: {fileID: $($id+3)}`n" }
    [void]$text.Append("--- !u!1 &$id`nGameObject:`n  m_ObjectHideFlags: 0`n  m_Component:`n$components  m_Layer: 0`n  m_Name: $name`n  m_TagString: Untagged`n  serializedVersion: 6`n  m_IsActive: 1`n")
    $childText = if ($children.Count) { "`n" + (($children | ForEach-Object { "  - {fileID: $_}" }) -join "`n") } else { ' []' }
    [void]$text.Append("--- !u!4 &$transform`nTransform:`n  m_ObjectHideFlags: 0`n  m_GameObject: {fileID: $id}`n  serializedVersion: 2`n  m_LocalRotation: $(Format-Rotation $rotation)`n  m_LocalPosition: $(Format-Vector $position)`n  m_LocalScale: $(Format-Vector $scale)`n  m_Children:${childText}`n  m_Father: {fileID: $parent}`n")
    if ($material) {
        [void]$text.Append("--- !u!33 &$(($id+2))`nMeshFilter:`n  m_ObjectHideFlags: 0`n  m_GameObject: {fileID: $id}`n  m_Mesh: {fileID: 10206, guid: 0000000000000000e000000000000000, type: 0}`n")
        [void]$text.Append("--- !u!23 &$(($id+3))`nMeshRenderer:`n  m_ObjectHideFlags: 0`n  m_GameObject: {fileID: $id}`n  m_Enabled: 1`n  m_CastShadows: 0`n  m_ReceiveShadows: 1`n  m_LightProbeUsage: 1`n  m_ReflectionProbeUsage: 1`n  m_RenderingLayerMask: 1`n  m_Materials:`n  - {fileID: 2100000, guid: $material, type: 2}`n")
    }
}
$q = [System.Numerics.Quaternion]
$identity = $q::Identity
Add-Object 100000 'FishScoopModel' 0 @(100011) ($v::Zero) $identity ($v::One) ''
$children = @(for ($i=0; $i -lt $segments.Count; $i++) { 100021 + 10*$i })
Add-Object 100010 'Model' 100001 $children ($v::Zero) $identity ($v::One) ''
for ($i=0; $i -lt $segments.Count; $i++) {
    $s = $segments[$i]
    $direction = $s.B - $s.A
    $unit = $v::Normalize($direction)
    $axis = $v::Cross($v::UnitY, $unit)
    $dot = $v::Dot($v::UnitY, $unit)
    $rotation = if ($dot -lt -0.99999) { $q::CreateFromAxisAngle($v::UnitX, [Math]::PI) } else { $q::Normalize($q::new($axis, 1 + $dot)) }
    $material = if ($s.Material -eq 'e8d8821e226bfc44b9f78e3dc5ecfed8') { $s.Material } else { $glow }
    Add-Object (100020 + 10*$i) "Segment$i" 100011 (($null)) (($s.A + $s.B) * 0.5) $rotation ($v::new($s.Radius*2, $direction.Length()*0.5, $s.Radius*2)) $material
}
[IO.File]::WriteAllText($path, $text.ToString(), [Text.UTF8Encoding]::new($false))
Write-Output $path
