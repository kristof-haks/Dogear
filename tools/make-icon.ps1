# Regenerates Assets\StickyNotes.ico: a yellow sticky note with a header band, text lines and a folded corner.
# Usage: powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Split-Path $PSScriptRoot) 'Assets\StickyNotes.ico'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $m = [Math]::Max(1, [int]($s * 0.08))          # margin
    $w = $s - 2 * $m; $fold = [int]($w * 0.28); $r = [Math]::Max(1, [int]($s * 0.08))
    $x0 = $m; $y0 = $m; $x1 = $m + $w; $y1 = $m + $w

    # Body outline: rounded top corners and bottom-left, a diagonal cut at bottom-right.
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x0, $y0, 2*$r, 2*$r, 180, 90)
    $p.AddArc($x1 - 2*$r, $y0, 2*$r, 2*$r, 270, 90)
    $p.AddLine($x1, $y0 + $r, $x1, $y1 - $fold)
    $p.AddLine($x1, $y1 - $fold, $x1 - $fold, $y1)
    $p.AddArc($x0, $y1 - 2*$r, 2*$r, 2*$r, 90, 90)
    $p.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xFF, 0xE0, 0x66))), $p)

    # Header band.
    $g.SetClip($p)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xE0, 0xC2, 0x0C))), $x0, $y0, $w, [int]($w * 0.2))
    $g.ResetClip()

    # Text lines (skip at the smallest sizes).
    if ($s -ge 32) {
        $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(150, 0x6B, 0x5A, 0x10)), ([Math]::Max(1.0, $s * 0.045))
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        foreach ($f in 0.42, 0.58, 0.74) {
            $y = $y0 + $w * $f; $len = if ($f -eq 0.74) { 0.45 } else { 0.68 }
            $g.DrawLine($pen, $x0 + $w * 0.16, $y, $x0 + $w * (0.16 + $len), $y)
        }
    }

    # Folded corner flap.
    $flap = New-Object System.Drawing.Drawing2D.GraphicsPath
    $flap.AddPolygon([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($x1, ($y1 - $fold))),
        (New-Object System.Drawing.PointF (($x1 - $fold), $y1)),
        (New-Object System.Drawing.PointF (($x1 - $fold), ($y1 - $fold)))))
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xC9, 0xA8, 0x0A))), $flap)

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 48, 64, 256
$images = foreach ($s in $sizes) { , (New-IconPng $s) }

# ICO container with PNG-compressed entries (supported since Windows Vista).
$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $images[$i].Length
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset); $offset += $len
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Close()
"wrote $out"
