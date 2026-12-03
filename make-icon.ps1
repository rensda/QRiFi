<#
  QRiFi – erzeugt QRiFi.ico (16–256 px) per System.Drawing.
  Copyright © 2026 René Leitner
  SPDX-License-Identifier: Apache-2.0 OR MIT
  Motiv: weiße Karte mit QR-Suchmustern und WLAN-Symbol auf Blau-Violett-Verlauf.
#>
param([string]$PreviewPath = '')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

function New-IconBitmap([int]$size, [bool]$mac = $false) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $size / 256.0
    $g.ScaleTransform($k, $k)

    $c1 = [System.Drawing.Color]::FromArgb(255, 59, 130, 246)   # Blau
    $c2 = [System.Drawing.Color]::FromArgb(255, 109, 40, 217)   # Violett
    $dot = [System.Drawing.Color]::FromArgb(255, 79, 70, 229)   # Indigo

    # Hintergrund mit Verlauf
    # macOS: Inhalt im Apple-Raster (824/1024) mit weichem Schatten
    $pad = if ($mac) { 25 } elseif ($size -le 24) { 4 } else { 10 }
    $rad = if ($mac) { 46 } else { 56 }
    if ($mac -and $size -ge 32) {
        for ($i = 6; $i -ge 1; $i--) {
            $sp = New-RoundRect ($pad - $i / 2) ($pad + 2 + $i / 2) (256 - 2 * $pad + $i) (256 - 2 * $pad + $i / 2) ($rad + $i / 2)
            $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(12, 0, 0, 0))), $sp)
        }
    }
    $bg = New-RoundRect $pad $pad (256 - 2 * $pad) (256 - 2 * $pad) $rad
    $br = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 256, 256), $c1, $c2
    $g.FillPath($br, $bg)

    # Glanz oben
    if ($size -ge 32) {
        $hl = New-RoundRect ($pad + 2) ($pad + 2) (252 - 2 * $pad) 110 ($rad - 2)
        $hb = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, ($pad + 1)), (New-Object System.Drawing.PointF 0, ($pad + 113)), ([System.Drawing.Color]::FromArgb(60, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255))
        $g.FillPath($hb, $hl)
    }

    $white = [System.Drawing.Color]::White
    if ($mac) {   # Motiv proportional in die kleinere macOS-Fläche skalieren
        $f = (256 - 2 * $pad) / 236.0
        $g.TranslateTransform(128, 128); $g.ScaleTransform($f, $f); $g.TranslateTransform(-128, -128)
    }
    $ink = New-Object System.Drawing.SolidBrush $dot
    if ($size -le 24) {
        # Sehr klein: nur das WLAN-Symbol in Weiß
        $pen = New-Object System.Drawing.Pen $white, 30
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawArc($pen, 38, 70, 180, 180, 225, 90)
        $g.DrawArc($pen, 83, 115, 90, 90, 225, 90)
        $g.FillEllipse((New-Object System.Drawing.SolidBrush $white), 108, 168, 40, 40)
    } else {
        # Schatten unter der Karte
        if ($size -ge 48) {
            $sh = New-RoundRect 50 56 156 156 24
            $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(55, 30, 20, 90))), $sh)
        }
        # Weiße Karte mit drei QR-Suchmustern und WLAN-Symbol
        $card = New-RoundRect 48 48 160 160 24
        $g.FillPath((New-Object System.Drawing.SolidBrush $white), $card)
        foreach ($p in @(@(64, 64), @(144, 64), @(64, 144))) {
            $g.FillPath($ink, (New-RoundRect $p[0] $p[1] 48 48 9))
            $g.FillPath((New-Object System.Drawing.SolidBrush $white), (New-RoundRect ($p[0] + 8) ($p[1] + 8) 32 32 5))
            $g.FillPath($ink, (New-RoundRect ($p[0] + 15) ($p[1] + 15) 18 18 4))
        }
        $pen = New-Object System.Drawing.Pen $dot, 9
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawArc($pen, 136, 142, 64, 64, 225, 90)
        $g.DrawArc($pen, 151, 157, 34, 34, 225, 90)
        $g.FillEllipse($ink, 161, 177, 14, 14)
    }
    $g.Dispose()
    $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    if ($s -eq 256) {
        $ms = New-Object IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $data = $ms.ToArray()
    } else {
        # 32-Bit-DIB (BGRA, unten nach oben) + leere AND-Maske – kompatibel mit .NET Framework
        $rect = New-Object System.Drawing.Rectangle 0, 0, $s, $s
        $bd = $bmp.LockBits($rect, 'ReadOnly', ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb))
        $pix = New-Object byte[] ($s * $s * 4)
        [Runtime.InteropServices.Marshal]::Copy($bd.Scan0, $pix, 0, $pix.Length)
        $bmp.UnlockBits($bd)
        $maskRow = [int]([math]::Floor(($s + 31) / 32) * 4)
        $ms = New-Object IO.MemoryStream
        $w = New-Object IO.BinaryWriter $ms
        $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2)); $w.Write([int16]1); $w.Write([int16]32)
        $w.Write([int]0); $w.Write([int]($pix.Length + $maskRow * $s)); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
        for ($y = $s - 1; $y -ge 0; $y--) { $w.Write($pix, $y * $s * 4, $s * 4) }
        $w.Write((New-Object byte[] ($maskRow * $s)))
        $w.Flush()
        $data = $ms.ToArray()
    }
    $images += , @($s, $data)
    if ($PreviewPath -and $s -eq 256) { $bmp.Save($PreviewPath, [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
}

$out = Join-Path $PSScriptRoot 'QRiFi.ico'
$fs = [IO.File]::Create($out)
$w = New-Object IO.BinaryWriter $fs
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $s = $img[0]; $len = $img[1].Length
    $b = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$len); $w.Write([int]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img[1]) }
$w.Close()
Write-Host "Icon erstellt: $out"

# --- macOS: QRiFi.icns (PNG-Einträge, Big-Endian) ---------------------------------
function Get-PngBytes([int]$s) {
    $bmp = New-IconBitmap $s $true
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($PreviewPath -and $s -eq 1024) { $bmp.Save(($PreviewPath -replace '\.png$', '-mac.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , $ms.ToArray()
}
function Get-BigEndian([int]$v) { $b = [BitConverter]::GetBytes($v); [Array]::Reverse($b); , $b }

$icnsTypes = [ordered]@{ icp4 = 16; icp5 = 32; icp6 = 64; ic07 = 128; ic08 = 256; ic09 = 512; ic10 = 1024; ic11 = 32; ic12 = 64; ic13 = 256; ic14 = 512 }
$pngCache = @{}
$body = New-Object IO.MemoryStream
foreach ($e in $icnsTypes.GetEnumerator()) {
    $s = [int]$e.Value
    if (-not $pngCache.ContainsKey($s)) { $pngCache[$s] = Get-PngBytes $s }
    $png = $pngCache[$s]
    $typeBytes = [Text.Encoding]::ASCII.GetBytes($e.Key)
    $body.Write($typeBytes, 0, 4)
    $len = Get-BigEndian ($png.Length + 8); $body.Write($len, 0, 4)
    $body.Write($png, 0, $png.Length)
}
$macDir = Join-Path $PSScriptRoot 'mac'
New-Item -ItemType Directory -Force $macDir | Out-Null
$icns = Join-Path $macDir 'QRiFi.icns'
$fs = [IO.File]::Create($icns)
$hdr = [Text.Encoding]::ASCII.GetBytes('icns'); $fs.Write($hdr, 0, 4)
$tot = Get-BigEndian ([int]$body.Length + 8); $fs.Write($tot, 0, 4)
$body.WriteTo($fs); $fs.Close()
Write-Host "macOS-Icon erstellt: $icns"
