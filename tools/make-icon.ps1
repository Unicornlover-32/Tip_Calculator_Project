# Draws the Tip Calculator icon (a white euro sign on a teal rounded square) and saves it as a
# multi-size .ico file. Run from the repository root:  powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
param(
    [string]$OutFile = "src\TipCalculator.App\Assets\TipCalculator.ico",
    [string]$PngFile = "src\TipCalculator.App\Assets\TipCalculator.png"
)

Add-Type -AssemblyName System.Drawing

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # Rounded square with a soft vertical gradient.
    $inset = [Math]::Max(0.5, $size * 0.03)
    $rect = New-Object System.Drawing.RectangleF $inset, $inset, ($size - 2 * $inset), ($size - 2 * $inset)
    $radius = $size * 0.22
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $top = [System.Drawing.Color]::FromArgb(255, 20, 150, 138)
    $bottom = [System.Drawing.Color]::FromArgb(255, 11, 89, 82)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $top, $bottom, 90
    $g.FillPath($brush, $path)

    # The euro sign, centred using its outline bounds.
    $family = New-Object System.Drawing.FontFamily "Segoe UI"
    $glyph = New-Object System.Drawing.Drawing2D.GraphicsPath
    $emSize = $size * 0.78
    $glyph.AddString([string][char]0x20AC, $family, [int][System.Drawing.FontStyle]::Bold, $emSize, (New-Object System.Drawing.PointF 0, 0), [System.Drawing.StringFormat]::GenericTypographic)
    $bounds = $glyph.GetBounds()
    $target = $size * 0.56
    $scale = $target / [Math]::Max($bounds.Width, $bounds.Height)
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.Translate($size / 2, $size / 2)
    $m.Scale($scale, $scale)
    $m.Translate(-($bounds.X + $bounds.Width / 2), -($bounds.Y + $bounds.Height / 2))
    $glyph.Transform($m)
    $g.FillPath([System.Drawing.Brushes]::White, $glyph)

    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256) { $bmp.Save((Join-Path (Get-Location) $PngFile), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , $ms.ToArray()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $data = $images[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($data in $images) { $w.Write($data) }
$w.Flush()
New-Item -ItemType Directory -Force (Split-Path $OutFile) | Out-Null
[System.IO.File]::WriteAllBytes((Join-Path (Get-Location) $OutFile), $out.ToArray())
Write-Output "Wrote $OutFile and $PngFile"
