<#
  QRiFi – erzeugt das Hintergrundbild für das DMG-Fenster (600x400 + @2x für Retina).
  Copyright © 2026 René Leitner
  SPDX-License-Identifier: Apache-2.0 OR MIT
  Layout passend zu build-mac.sh: App-Symbol bei (160,190), "Programme" bei (440,190).
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-Background([int]$k, [string]$path) {
    $W = 600; $H = 400
    $bmp = New-Object System.Drawing.Bitmap ($W * $k), ($H * $k)
    # macOS erkennt 1x/2x am DPI-Wert: 72 dpi = 1x, 144 dpi = Retina (sonst Warnung von tiffutil)
    $bmp.SetResolution(72 * $k, 72 * $k)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.ScaleTransform($k, $k)

    # heller Verlauf
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $H), ([System.Drawing.Color]::FromArgb(255, 248, 249, 253)), ([System.Drawing.Color]::FromArgb(255, 234, 236, 248))
    $g.FillRectangle($bg, 0, 0, $W, $H)

    # Akzentlinie oben (Farben des App-Icons)
    $acc = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $W, 0), ([System.Drawing.Color]::FromArgb(255, 59, 130, 246)), ([System.Drawing.Color]::FromArgb(255, 109, 40, 217))
    $g.FillRectangle($acc, 0, 0, $W, 5)

    $indigo = [System.Drawing.Color]::FromArgb(255, 79, 70, 229)
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = 'Center'

    # Titel
    $title = New-Object System.Drawing.Font 'Segoe UI Semibold', 22, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawString('QRiFi', $title, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 40, 40, 60))), (New-Object System.Drawing.RectangleF 0, 30, $W, 34), $sf)
    $sub = New-Object System.Drawing.Font 'Segoe UI', 13, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawString('WiFi QR Code Generator', $sub, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 110, 110, 130))), (New-Object System.Drawing.RectangleF 0, 64, $W, 20), $sf)

    # Pfeil zwischen den Symbolen (gestrichelt + Spitze)
    $pen = New-Object System.Drawing.Pen $indigo, 5
    $pen.DashPattern = [single[]]@(2.2, 1.6)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawLine($pen, 248, 190, 340, 190)
    $head = New-Object System.Drawing.Drawing2D.GraphicsPath
    $head.AddPolygon([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF 336, 176), (New-Object System.Drawing.PointF 360, 190), (New-Object System.Drawing.PointF 336, 204)))
    $g.FillPath((New-Object System.Drawing.SolidBrush $indigo), $head)

    # Hinweis unten (Englisch + Deutsch)
    $hint = New-Object System.Drawing.Font 'Segoe UI', 13, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $hintBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 70, 70, 90))
    $g.DrawString('Drag QRiFi to Applications to install', $hint, $hintBrush, (New-Object System.Drawing.RectangleF 0, 300, $W, 20), $sf)
    $g.DrawString('Zum Installieren QRiFi auf „Programme“ ziehen', $hint, $hintBrush, (New-Object System.Drawing.RectangleF 0, 322, $W, 20), $sf)

    $small = New-Object System.Drawing.Font 'Segoe UI', 10, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawString('Copyright © 2026 René Leitner', $small, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 150, 150, 165))), (New-Object System.Drawing.RectangleF 0, 370, $W, 16), $sf)

    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

New-Background 1 (Join-Path $PSScriptRoot 'dmg-background.png')
New-Background 2 (Join-Path $PSScriptRoot 'dmg-background@2x.png')
Write-Host "DMG-Hintergrund erstellt: dmg-background.png, dmg-background@2x.png"
