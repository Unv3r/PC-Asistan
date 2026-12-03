# PC Asistan simgesini (app.ico) üretir: mavi-mor degrade kare üzerinde hız göstergesi.
# Kullanım: powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0

    # Yuvarlatılmış kare arka plan
    $pad = 8 * $s; $w = $size - 2 * $pad; $r = 56 * $s
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, 2*$r, 2*$r, 180, 90)
    $path.AddArc($pad + $w - 2*$r, $pad, 2*$r, 2*$r, 270, 90)
    $path.AddArc($pad + $w - 2*$r, $pad + $w - 2*$r, 2*$r, 2*$r, 0, 90)
    $path.AddArc($pad, $pad + $w - 2*$r, 2*$r, 2*$r, 90, 90)
    $path.CloseFigure()
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $size, $size), ([System.Drawing.Color]::FromArgb(255, 0x3B, 0x82, 0xFF)), ([System.Drawing.Color]::FromArgb(255, 0x7C, 0x4D, 0xFF))
    $g.FillPath($grad, $path)

    # Gösterge yayı
    $cx = 128 * $s; $cy = 148 * $s; $rad = 78 * $s
    $rect = New-Object System.Drawing.RectangleF ($cx - $rad), ($cy - $rad), (2 * $rad), (2 * $rad)
    $thick = [Math]::Max(2, 22 * $s)
    $track = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(90, 255, 255, 255)), $thick
    $track.StartCap = 'Round'; $track.EndCap = 'Round'
    $g.DrawArc($track, $rect, 150, 240)
    $arc = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), $thick
    $arc.StartCap = 'Round'; $arc.EndCap = 'Round'
    $g.DrawArc($arc, $rect, 150, 165)

    # İbre
    $ang = (315 - 360) * [Math]::PI / 180
    $len = 58 * $s
    $needle = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([Math]::Max(2, 14 * $s))
    $needle.StartCap = 'Round'; $needle.EndCap = 'Round'
    $g.DrawLine($needle, $cx, $cy, $cx + $len * [Math]::Cos($ang), $cy + $len * [Math]::Sin($ang))
    $dot = 18 * $s
    $g.FillEllipse([System.Drawing.Brushes]::White, $cx - $dot, $cy - $dot, 2 * $dot, 2 * $dot)

    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($sz in $sizes) {
    $b = New-IconBitmap $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($sz -eq 256) { $b.Save((Join-Path $root 'app.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
    ,$ms.ToArray()
}

# ICO dosyası (PNG gömülü girişler)
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $d = $pngs[$i]
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$d.Length); $bw.Write([UInt32]$offset)
    $offset += $d.Length
}
foreach ($d in $pngs) { $bw.Write($d) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $root 'app.ico'), $out.ToArray())
"app.ico oluşturuldu"
