param(
    [string]$OutDir = "$PSScriptRoot\..\src\VolumeGuard.App\Assets"
)

Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function New-IconPng([int]$size) {
    $w = [double]$size
    $bmp = New-Object System.Drawing.Bitmap -ArgumentList @([int]$size, [int]$size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = $w * 0.02
    $rectSize = $w - (2.0 * $pad)
    $rect = New-Object System.Drawing.RectangleF -ArgumentList @([single]$pad, [single]$pad, [single]$rectSize, [single]$rectSize)
    $radius = $w * 0.22
    $d = $radius * 2.0
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc([single]$rect.X, [single]$rect.Y, [single]$d, [single]$d, [single]180, [single]90)
    $path.AddArc([single]($rect.Right - $d), [single]$rect.Y, [single]$d, [single]$d, [single]270, [single]90)
    $path.AddArc([single]($rect.Right - $d), [single]($rect.Bottom - $d), [single]$d, [single]$d, [single]0, [single]90)
    $path.AddArc([single]$rect.X, [single]($rect.Bottom - $d), [single]$d, [single]$d, [single]90, [single]90)
    $path.CloseFigure()

    $c1 = [System.Drawing.Color]::FromArgb(255, 22, 27, 38)
    $c2 = [System.Drawing.Color]::FromArgb(255, 13, 16, 22)
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush -ArgumentList @($rect, $c1, $c2, [single]90)
    $g.FillPath($bg, $path)

    $borderW = [single]([Math]::Max(1.0, $w * 0.012))
    $borderColor = [System.Drawing.Color]::FromArgb(255, 46, 56, 74)
    $border = New-Object System.Drawing.Pen -ArgumentList @($borderColor, $borderW)
    $g.DrawPath($border, $path)

    $barW = $w * 0.105
    $gap = $w * 0.075
    $total = (3.0 * $barW) + (2.0 * $gap)
    $x0 = ($w - $total) / 2.0
    $centerY = $w * 0.5

    $heights = @(($w * 0.26), ($w * 0.44), ($w * 0.34))
    $colors = @(
        [System.Drawing.Color]::FromArgb(255, 45, 160, 148),
        [System.Drawing.Color]::FromArgb(255, 94, 234, 212),
        [System.Drawing.Color]::FromArgb(255, 94, 234, 212)
    )

    for ($i = 0; $i -lt 3; $i++) {
        $h = $heights[$i]
        $x = $x0 + ($i * ($barW + $gap))
        $y = $centerY - ($h / 2.0)
        $barRect = New-Object System.Drawing.RectangleF -ArgumentList @([single]$x, [single]$y, [single]$barW, [single]$h)
        $bp = New-Object System.Drawing.Drawing2D.GraphicsPath
        $bp.AddArc([single]$barRect.X, [single]$barRect.Y, [single]$barW, [single]$barW, [single]180, [single]180)
        $bp.AddArc([single]$barRect.X, [single]($barRect.Bottom - $barW), [single]$barW, [single]$barW, [single]0, [single]180)
        $bp.CloseFigure()
        $brush = New-Object System.Drawing.SolidBrush -ArgumentList @($colors[$i])
        $g.FillPath($brush, $bp)
        $brush.Dispose()
        $bp.Dispose()
    }

    $file = Join-Path $OutDir ("icon_{0}.png" -f $size)
    $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose()
    $bmp.Dispose()
    $path.Dispose()
    $bg.Dispose()
    $border.Dispose()
    return $file
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngs = @()
foreach ($s in $sizes) { $pngs += New-IconPng $s }

$icoPath = Join-Path $OutDir "VolumeGuard.ico"
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter -ArgumentList @($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $bytes = [System.IO.File]::ReadAllBytes($pngs[$i])
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $bytes.Length
}
foreach ($p in $pngs) { $bw.Write([System.IO.File]::ReadAllBytes($p)) }
$bw.Flush()
$bw.Close()
$fs.Close()

Write-Host "created $icoPath"
