$ErrorActionPreference = 'Stop'
$path = Join-Path (Split-Path $PSScriptRoot -Parent) 'Assets/_Project/Audio/EndingWhistle.wav'
$rate = 44100
$samples = [int]($rate * 2.4)
$random = [System.Random]::new(42)
$stream = [System.IO.File]::Create($path)
$writer = [System.IO.BinaryWriter]::new($stream)

try {
    $writer.Write([System.Text.Encoding]::ASCII.GetBytes('RIFF'))
    $writer.Write([int](36 + $samples * 2))
    $writer.Write([System.Text.Encoding]::ASCII.GetBytes('WAVEfmt '))
    $writer.Write([int]16)
    $writer.Write([int16]1)
    $writer.Write([int16]1)
    $writer.Write([int]$rate)
    $writer.Write([int]($rate * 2))
    $writer.Write([int16]2)
    $writer.Write([int16]16)
    $writer.Write([System.Text.Encoding]::ASCII.GetBytes('data'))
    $writer.Write([int]($samples * 2))
    $phase = 0.0
    for ($i = 0; $i -lt $samples; $i++) {
        $t = $i / $rate
        $attack = [Math]::Min(1.0, $t / 0.28)
        $release = [Math]::Min(1.0, (2.4 - $t) / 0.75)
        $envelope = $attack * $release
        $frequency = 155.0 + 13.0 * [Math]::Exp(-8.0 * $t) + 0.8 * [Math]::Sin(2.0 * [Math]::PI * 3.1 * $t)
        $phase += 2.0 * [Math]::PI * $frequency / $rate
        $tone = 0.55 * [Math]::Sin($phase) + 0.23 * [Math]::Sin(2 * $phase)
        $tone += 0.12 * [Math]::Sin(3 * $phase) + 0.05 * [Math]::Sin(4 * $phase)
        $tone += 0.025 * ($random.NextDouble() * 2.0 - 1.0)
        $writer.Write([int16]([Math]::Round(25000 * $envelope * $tone)))
    }
}
finally {
    $writer.Dispose()
    $stream.Dispose()
}
