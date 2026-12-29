# Draws assets\icons\anchor.ico: a sage-green note with a turned corner and a tick. Run only when the design changes.
. "$PSScriptRoot\common.ps1"
Add-Type -AssemblyName System.Drawing

function New-Picture([int]$n) {
    $b = New-Object Drawing.Bitmap $n, $n, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $m = $n * 0.06; $far = $n - $m; $r = $n * 0.16; $fold = $n * 0.30
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc($m, $m, 2*$r, 2*$r, 180, 90)
    $p.AddArc($far - 2*$r, $m, 2*$r, 2*$r, 270, 90)
    $p.AddLine($far, $far - $fold, $far - $fold, $far)
    $p.AddArc($m, $far - 2*$r, 2*$r, 2*$r, 90, 90)
    $p.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#5F7F72'))), $p)
    $corner = [Drawing.PointF[]]@((New-Object Drawing.PointF $far, ($far-$fold)), (New-Object Drawing.PointF ($far-$fold), ($far-$fold)), (New-Object Drawing.PointF ($far-$fold), $far))
    $g.FillPolygon((New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#BFD3C9'))), $corner)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::White), ([single]($n * 0.105))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.DrawLines($pen, [Drawing.PointF[]]@((New-Object Drawing.PointF ($n*0.27), ($n*0.45)), (New-Object Drawing.PointF ($n*0.42), ($n*0.60)), (New-Object Drawing.PointF ($n*0.70), ($n*0.30))))
    $g.Dispose(); $b
}

function Get-Frame([Drawing.Bitmap]$b) {
    $s = New-Object IO.MemoryStream
    if ($b.Width -ge 256) { $b.Save($s, [Drawing.Imaging.ImageFormat]::Png); return ,$s.ToArray() }
    # Smaller sizes use the classic uncompressed layout, which every program can read.
    $n = $b.Width; $w = New-Object IO.BinaryWriter $s
    $w.Write([int]40); $w.Write($n); $w.Write(2*$n); $w.Write([int16]1); $w.Write([int16]32); 1..6 | ForEach-Object { $w.Write([int]0) }
    for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $w.Write($b.GetPixel($x, $y).ToArgb()) } }
    $w.Write((New-Object byte[] ([int]([Math]::Ceiling($n / 32.0)) * 4 * $n)))
    ,$s.ToArray()
}

$folder = Join-Path $Root 'assets\icons'
$frames = foreach ($n in 16, 20, 24, 32, 40, 48, 64, 256) { $b = New-Picture $n; [pscustomobject]@{ Size = $n; Data = (Get-Frame $b) }; if ($n -eq 256) { $b.Save((Join-Path $folder 'anchor-256.png')) }; $b.Dispose() }
$large = New-Picture 1024; $large.Save((Join-Path $folder 'anchor-1024.png')); $large.Dispose() # the Store package's pictures are made from this one
$out = New-Object IO.BinaryWriter ([IO.File]::Create((Join-Path $folder 'anchor.ico')))
$out.Write([int16]0); $out.Write([int16]1); $out.Write([int16]$frames.Count)
$at = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $out.Write([byte]($f.Size % 256)); $out.Write([byte]($f.Size % 256)); $out.Write([int16]0); $out.Write([int16]1); $out.Write([int16]32)
    $out.Write([int]$f.Data.Length); $out.Write([int]$at); $at += $f.Data.Length
}
foreach ($f in $frames) { $out.Write([byte[]]$f.Data) }
$out.Close()
Write-Host "Wrote $folder\anchor.ico"
