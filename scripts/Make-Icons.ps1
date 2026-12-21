$ErrorActionPreference = 'Stop'
# Draws the launcher's icon at every size Windows uses, into icons\icon.ico and ui\icons\launcher.png.
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot

function New-Rounded([double]$x, [double]$y, [double]$size, [double]$radius) {
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $radius
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $size - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $size - $d, $y + $size - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $size - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    , $path
}

# A blue tile holding three add-ins, with a download arrow where the fourth goes.
function Get-IconPng([int]$pixels) {
    $bitmap = New-Object Drawing.Bitmap $pixels, $pixels
    $canvas = [Drawing.Graphics]::FromImage($bitmap)
    $canvas.SmoothingMode = 'AntiAlias'
    $canvas.PixelOffsetMode = 'HighQuality'
    $canvas.ScaleTransform($pixels / 32, $pixels / 32)
    $canvas.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(31, 111, 181))), (New-Rounded 1 1 30 6))
    $white = New-Object Drawing.SolidBrush ([Drawing.Color]::White)
    foreach ($corner in @(7, 7), @(17, 7), @(7, 17)) { $canvas.FillPath($white, (New-Rounded $corner[0] $corner[1] 8 1.5)) }
    $canvas.FillRectangle($white, 20, 17, 2, 4)
    $arrow = [Drawing.PointF[]]@((New-Object Drawing.PointF 17, 20.5), (New-Object Drawing.PointF 25, 20.5), (New-Object Drawing.PointF 21, 25))
    $canvas.FillPolygon($white, $arrow)
    $stream = New-Object IO.MemoryStream
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    $canvas.Dispose(); $bitmap.Dispose()
    , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$pictures = @{}
foreach ($size in $sizes) { $pictures[$size] = Get-IconPng $size }
$file = New-Object IO.MemoryStream
$writer = New-Object IO.BinaryWriter $file
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($size in $sizes) {
    $writer.Write([byte]($size % 256)); $writer.Write([byte]($size % 256)); $writer.Write([uint16]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$pictures[$size].Length); $writer.Write([uint32]$offset)
    $offset += $pictures[$size].Length
}
foreach ($size in $sizes) { $writer.Write($pictures[$size]) }
[IO.File]::WriteAllBytes((Join-Path $root 'icons\icon.ico'), $file.ToArray())
[IO.File]::WriteAllBytes((Join-Path $root 'ui\icons\launcher.png'), $pictures[128])
