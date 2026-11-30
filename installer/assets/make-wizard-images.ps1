# Generates the Inno Setup wizard images from the existing application icon (same palette as tools/make-icon.ps1).
# Original, neutral design: no Microsoft/OneDrive artwork. Output is committed; rerun only when the branding changes.
# Usage: pwsh -File installer/assets/make-wizard-images.ps1
#Requires -Version 7
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$icoPath = Join-Path $PSScriptRoot '..\..\src\OneDriveMonitor\Assets\app.ico'
$background = [System.Drawing.Color]::FromArgb(31, 41, 55)
$accent = [System.Drawing.Color]::FromArgb(46, 160, 67)

function Save-Bmp([System.Drawing.Bitmap]$bmp, [string]$name) {
    # Inno Setup expects 24-bit BMP files.
    $out = New-Object System.Drawing.Bitmap $bmp.Width, $bmp.Height, ([System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($out)
    $g.DrawImage($bmp, 0, 0, $bmp.Width, $bmp.Height)
    $g.Dispose()
    $out.Save((Join-Path $PSScriptRoot $name), [System.Drawing.Imaging.ImageFormat]::Bmp)
    $out.Dispose()
}

function Get-IconBitmap([int]$size) {
    $icon = New-Object System.Drawing.Icon $icoPath, $size, $size
    try { return $icon.ToBitmap() } finally { $icon.Dispose() }
}

# Large image (left side of Welcome/Finished pages): 164x314 at 100%, plus a 200% variant.
foreach ($scale in 1, 2) {
    $w = 164 * $scale; $h = 314 * $scale
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear($background)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush $accent), 0, $h - 6 * $scale, $w, 6 * $scale)

    $iconSize = 96 * $scale
    $icon = Get-IconBitmap 256
    $g.DrawImage($icon, [int](($w - $iconSize) / 2), [int](70 * $scale), $iconSize, $iconSize)
    $icon.Dispose()

    $format = New-Object System.Drawing.StringFormat
    $format.Alignment = 'Center'
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $muted = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(200, 210, 220))
    $title = New-Object System.Drawing.Font 'Segoe UI Semibold', (13 * $scale), ([System.Drawing.GraphicsUnit]::Pixel)
    $brand = New-Object System.Drawing.Font 'Segoe UI', (11 * $scale), ([System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawString("Meridian`nOneDrive Monitor", $title, $white, (New-Object System.Drawing.RectangleF 0, (182 * $scale), $w, (40 * $scale)), $format)
    $g.DrawString('Meridian-ITC', $brand, $muted, (New-Object System.Drawing.RectangleF 0, ($h - 34 * $scale), $w, (18 * $scale)), $format)
    $g.Dispose()

    Save-Bmp $bmp ($scale -eq 1 ? 'WizardImage.bmp' : 'WizardImage@2x.bmp')
    $bmp.Dispose()
}

# Small image (top right of inner pages): 55x55 at 100%, plus a 200% variant.
foreach ($scale in 1, 2) {
    $s = 55 * $scale
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::White)
    $icon = Get-IconBitmap 256
    $g.DrawImage($icon, 0, 0, $s, $s)
    $icon.Dispose(); $g.Dispose()

    Save-Bmp $bmp ($scale -eq 1 ? 'WizardSmallImage.bmp' : 'WizardSmallImage@2x.bmp')
    $bmp.Dispose()
}

Write-Host "Wizard images written to $PSScriptRoot"
