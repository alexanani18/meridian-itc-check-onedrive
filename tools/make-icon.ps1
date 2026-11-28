# Genereaza iconita aplicatiei (design original, neutru: patrat rotunjit inchis, inel si linie de puls).
# Nu foloseste elemente grafice Microsoft/OneDrive si nu pretinde a fi un logo oficial Meridian-ITC.
# Utilizare: powershell -File tools\make-icon.ps1   (rezultat: src\OneDriveMonitor\Assets\app.ico)
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\src\OneDriveMonitor\Assets\app.ico'
$sizes = 16, 24, 32, 48, 64, 128, 256

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
    $r = [single]($s * 0.22); $d = $r * 2; $w = $s - 1
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($w - $d, 0, $d, $d, 270, 90)
    $path.AddArc($w - $d, $w - $d, $d, $d, 0, 90); $path.AddArc(0, $w - $d, $d, $d, 90, 90); $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(31, 41, 55))), $path)
    $pw = [single][Math]::Max(1.5, $s * 0.07)
    $ring = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(235, 255, 255, 255)), $pw
    $m = $s * 0.18; $g.DrawEllipse($ring, $m, $m, $s - 2 * $m, $s - 2 * $m)
    $pulse = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(46, 160, 67)), $pw
    $pulse.LineJoin = 'Round'; $pulse.StartCap = 'Round'; $pulse.EndCap = 'Round'
    $pts = @(
        (New-Object System.Drawing.PointF ($s * 0.27), ($s * 0.52)), (New-Object System.Drawing.PointF ($s * 0.40), ($s * 0.52)),
        (New-Object System.Drawing.PointF ($s * 0.47), ($s * 0.36)), (New-Object System.Drawing.PointF ($s * 0.55), ($s * 0.66)),
        (New-Object System.Drawing.PointF ($s * 0.62), ($s * 0.52)), (New-Object System.Drawing.PointF ($s * 0.73), ($s * 0.52)))
    $g.DrawLines($pulse, [System.Drawing.PointF[]]$pts)
    $g.Dispose(); return $bmp
}

$frames = foreach ($s in $sizes) {
    $bmp = New-Frame $s; $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    , @($s, $ms.ToArray())
}
$fs = [System.IO.File]::Create((Resolve-Path (Split-Path $out)).Path + '\app.ico'); $bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $s = $f[0]; $b = $f[1]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$b.Length); $bw.Write([uint32]$offset); $offset += $b.Length
}
foreach ($f in $frames) { $bw.Write([byte[]]$f[1]) }
$bw.Dispose(); $fs.Dispose()
"Iconita generata: $out"
