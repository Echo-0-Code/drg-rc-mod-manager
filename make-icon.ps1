# Draws icon.ico. Only needed after changing the drawing. -Preview <file> also writes all sizes next to each other.
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$dark = [Drawing.Color]::FromArgb(0x1B, 0x1D, 0x21)
$amber = [Drawing.Color]::FromArgb(0xF5, 0xA5, 0x24)

function New-Picture([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform($size / 256, $size / 256)

    # Hexagon with slightly rounded corners
    $hex = [Drawing.PointF[]]@(0..5 | ForEach-Object { $a = [Math]::PI / 3 * $_ + [Math]::PI / 6
        New-Object Drawing.PointF (128 + 112 * [Math]::Cos($a)), (128 + 112 * [Math]::Sin($a)) })
    $edge = New-Object Drawing.Pen $amber, 24
    $edge.LineJoin = 'Round'
    $fill = New-Object Drawing.SolidBrush $amber
    $g.FillPolygon($fill, $hex)
    $g.DrawPolygon($edge, $hex)

    # Pickaxe: drawn upright, then turned
    $g.TranslateTransform(128, 128)
    $g.RotateTransform(45)
    $ink = New-Object Drawing.SolidBrush $dark
    $handle = New-Object Drawing.Pen $dark, 24
    $handle.StartCap = 'Round'; $handle.EndCap = 'Round'
    $g.DrawLine($handle, 0, -50, 0, 88)
    $head = New-Object Drawing.Drawing2D.GraphicsPath
    $head.AddBezier(-92, -14, -62, -62, -30, -78, 0, -78)
    $head.AddBezier(0, -78, 30, -78, 62, -62, 92, -14)
    $head.AddBezier(92, -14, 58, -36, 30, -42, 0, -42)
    $head.AddBezier(0, -42, -30, -42, -58, -36, -92, -14)
    $head.CloseFigure()
    $g.FillPath($ink, $head)
    $g.Dispose()
    $bmp
}

$sizes = 256, 64, 48, 32, 24, 16
$images = @(foreach ($s in $sizes) {
    $b = New-Picture $s
    $m = New-Object IO.MemoryStream
    $b.Save($m, [Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    , $m.ToArray()
})
$out = New-Object IO.BinaryWriter ([IO.File]::Create("$PSScriptRoot\icon.ico"))
$out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]$sizes.Count)
$at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $edge = [byte]($sizes[$i] % 256)   # 0 means 256
    $out.Write($edge); $out.Write($edge); $out.Write([byte]0); $out.Write([byte]0)
    $out.Write([uint16]1); $out.Write([uint16]32); $out.Write([uint32]$images[$i].Length); $out.Write([uint32]$at)
    $at += $images[$i].Length
}
foreach ($image in $images) { $out.Write([byte[]]$image) }
$out.Close()

if ($Preview) {
    $sheet = New-Object Drawing.Bitmap 520, 300
    $g = [Drawing.Graphics]::FromImage($sheet)
    $g.Clear([Drawing.Color]::FromArgb(0x60, 0x66, 0x70))
    $x = 10
    foreach ($s in $sizes) { $b = New-Picture $s; $g.DrawImage($b, $x, 20, $s, $s); $x += $s + 10; $b.Dispose() }
    $g.Dispose()
    $sheet.Save($Preview, [Drawing.Imaging.ImageFormat]::Png)
}
