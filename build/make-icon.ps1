# Generates DesktopSort/app.ico (PNG-compressed entries, 16-256 px): a 2x2 grid of coloured tiles.
param([string]$Out = (Join-Path $PSScriptRoot '..\DesktopSort\app.ico'))
Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$colors = @([Drawing.Color]::FromArgb(46,125,50), [Drawing.Color]::FromArgb(192,138,0),
            [Drawing.Color]::FromArgb(21,101,192), [Drawing.Color]::FromArgb(198,40,40))
$pngs = foreach ($s in $sizes) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([Drawing.Color]::Transparent)
    $gap = [Math]::Max(1, $s / 16); $tile = ($s - 3 * $gap) / 2; $r = [Math]::Max(1, $tile / 4)
    for ($i = 0; $i -lt 4; $i++) {
        $x = $gap + ($i % 2) * ($tile + $gap); $y = $gap + [Math]::Floor($i / 2) * ($tile + $gap)
        $p = New-Object Drawing.Drawing2D.GraphicsPath
        $d = $r * 2
        $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $tile - $d, $y, $d, $d, 270, 90)
        $p.AddArc($x + $tile - $d, $y + $tile - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $tile - $d, $d, $d, 90, 90)
        $p.CloseFigure()
        $g.FillPath((New-Object Drawing.SolidBrush $colors[$i]), $p)
        $barH = [Math]::Max(1, $tile / 7)
        $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(235,255,255,255))), $x + $tile * 0.22, $y + ($tile - $barH) / 2, $tile * 0.56, $barH)
    }
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    ,$ms.ToArray()
}
$fs = [IO.File]::Create([IO.Path]::GetFullPath($Out))
$w = New-Object IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
Write-Output "Wrote $Out"
