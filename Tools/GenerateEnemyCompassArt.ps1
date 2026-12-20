$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$directory = Join-Path (Split-Path $PSScriptRoot -Parent) 'Assets/_Project/Resources/Compass'
[IO.Directory]::CreateDirectory($directory) | Out-Null
$size = 768
function New-CompassColor([int]$r, [int]$g, [int]$b) { [Drawing.Color]::FromArgb($r,$g,$b) }
function Save-CompassImage([Drawing.Bitmap]$bitmap, [string]$name) {
    $bitmap.Save((Join-Path $directory $name), [Drawing.Imaging.ImageFormat]::Png)
}
$body = [Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
$graphics = [Drawing.Graphics]::FromImage($body)
$graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([Drawing.Color]::Transparent)
$center = $size / 2
function Draw-CompassDisc([float]$radius, [Drawing.Color]$light, [Drawing.Color]$dark) {
    $rect = [Drawing.RectangleF]::new($center-$radius,$center-$radius,2*$radius,2*$radius)
    $brush = [Drawing.Drawing2D.LinearGradientBrush]::new($rect,$light,$dark,65.0)
    $graphics.FillEllipse($brush,$rect)
    $brush.Dispose()
}
function Draw-CompassRing([float]$radius, [float]$width, [Drawing.Color]$color) {
    $pen = [Drawing.Pen]::new($color,$width)
    $graphics.DrawEllipse($pen,$center-$radius,$center-$radius,2*$radius,2*$radius)
    $pen.Dispose()
}
Draw-CompassDisc 372 (New-CompassColor 74 42 20) (New-CompassColor 39 22 13)
Draw-CompassDisc 366 (New-CompassColor 242 198 119) (New-CompassColor 111 62 26)
Draw-CompassDisc 359 (New-CompassColor 175 118 57) (New-CompassColor 93 51 24)
Draw-CompassRing 350 2 (New-CompassColor 229 179 96)
Draw-CompassRing 326 3 (New-CompassColor 68 39 20)
Draw-CompassDisc 318 (New-CompassColor 248 207 144) (New-CompassColor 178 116 58)
Draw-CompassRing 311 3 (New-CompassColor 255 222 160)
Draw-CompassRing 298 2 (New-CompassColor 118 75 37)
Draw-CompassRing 235 2 (New-CompassColor 133 85 43)
$random = [Random]::new(41)
for ($i=0; $i -lt 1900; $i++) {
    $angle = $random.NextDouble()*2*[Math]::PI
    $radius = 240 + $random.NextDouble()*69
    $x = $center + [Math]::Cos($angle)*$radius
    $y = $center + [Math]::Sin($angle)*$radius
    $brush = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(24,91,52,22))
    $graphics.FillEllipse($brush,[float]$x,[float]$y,1.5,1.5)
    $brush.Dispose()
}
for ($i=0; $i -lt 60; $i++) {
    $angle = ($i*6-90)*[Math]::PI/180
    $inner = if ($i%15 -eq 0) { 240 } elseif ($i%5 -eq 0) { 250 } else { 272 }
    $pen = [Drawing.Pen]::new((New-CompassColor 103 64 33), $(if ($i%5 -eq 0) { 4.0 } else { 2.0 }))
    $graphics.DrawLine($pen,[float]($center+[Math]::Cos($angle)*$inner),[float]($center+[Math]::Sin($angle)*$inner),[float]($center+[Math]::Cos($angle)*295),[float]($center+[Math]::Sin($angle)*295))
    $pen.Dispose()
}
$font = [Drawing.Font]::new('Georgia',47,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
$ink = [Drawing.SolidBrush]::new((New-CompassColor 89 53 29))
$format = [Drawing.StringFormat]::new()
$format.Alignment = [Drawing.StringAlignment]::Center
$format.LineAlignment = [Drawing.StringAlignment]::Center
foreach ($entry in @(@('N',384,185),@('E',583,384),@('S',384,583),@('W',185,384))) {
    $rect = [Drawing.RectangleF]::new(([float]$entry[1]-32),([float]$entry[2]-32),64,64)
    $graphics.DrawString([string]$entry[0],$font,$ink,$rect,$format)
}
$format.Dispose(); $ink.Dispose(); $font.Dispose(); $graphics.Dispose()
Save-CompassImage $body 'CompassBody.png'
$body.Dispose()

$needle = [Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
$graphics = [Drawing.Graphics]::FromImage($needle)
$graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([Drawing.Color]::Transparent)
function Fill-NeedlePart([Drawing.PointF[]]$points, [Drawing.Color]$color) {
    $brush = [Drawing.SolidBrush]::new($color)
    $graphics.FillPolygon($brush,$points)
    $brush.Dispose()
}
function New-NeedlePoint([float]$x,[float]$y) { [Drawing.PointF]::new($x,$y) }
$top = New-NeedlePoint 384 120
$left = New-NeedlePoint 341 384
$right = New-NeedlePoint 427 384
$bottom = New-NeedlePoint 384 648
$middle = New-NeedlePoint 384 384
Fill-NeedlePart @($top,$left,$bottom,$right) (New-CompassColor 72 43 27)
Fill-NeedlePart @((New-NeedlePoint 384 128),(New-NeedlePoint 345 382),$middle) (New-CompassColor 255 103 65)
Fill-NeedlePart @((New-NeedlePoint 384 128),$middle,(New-NeedlePoint 423 382)) (New-CompassColor 187 42 28)
Fill-NeedlePart @((New-NeedlePoint 345 386),$middle,(New-NeedlePoint 384 639)) (New-CompassColor 242 225 192)
Fill-NeedlePart @($middle,(New-NeedlePoint 423 386),(New-NeedlePoint 384 639)) (New-CompassColor 148 137 118)
$pin = [Drawing.SolidBrush]::new((New-CompassColor 75 43 22))
$graphics.FillEllipse($pin,363,363,42,42)
$pin.Dispose()
$pin = [Drawing.SolidBrush]::new((New-CompassColor 235 190 99))
$graphics.FillEllipse($pin,369,369,30,30)
$pin.Dispose(); $graphics.Dispose()
Save-CompassImage $needle 'CompassNeedle.png'
$needle.Dispose()

# 商品一覧では本体と針を重ねた画像を使う
$icon = [Drawing.Bitmap]::new(256,256,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
$graphics = [Drawing.Graphics]::FromImage($icon)
$graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$body = [Drawing.Image]::FromFile((Join-Path $directory 'CompassBody.png'))
$needle = [Drawing.Image]::FromFile((Join-Path $directory 'CompassNeedle.png'))
$graphics.DrawImage($body,0,0,256,256)
$graphics.DrawImage($needle,0,0,256,256)
$iconPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'Assets/_Project/AddressableAssets/Economy/EnemyCompassIcon.png'
$icon.Save($iconPath,[Drawing.Imaging.ImageFormat]::Png)
$body.Dispose(); $needle.Dispose(); $graphics.Dispose(); $icon.Dispose()
