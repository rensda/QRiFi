<#
  QRiFi – Build-Skript für EXE + MSI inkl. Code-Signatur
  Copyright © 2026 René Leitner
  SPDX-License-Identifier: Apache-2.0 OR MIT

  Erzeugt ein MSI-Paket – ohne WiX, nur mit der in Windows eingebauten
  Windows-Installer-API und makecab.exe. EXE und MSI werden mit dem
  Code-Signing-Zertifikat aus new-cert.ps1 signiert.

  Aufruf:   .\build-msi.ps1 [-Platform x64,arm64] [-Manufacturer "..."] [-CertThumbprint ...] [-TimestampServer ""] [-NoSign]
  Ergebnis: .\dist\QRiFi-<Version>-x64.msi und .\dist\QRiFi-<Version>-arm64.msi

  Die EXE ist AnyCPU: nativ auf x64 und Windows 11 on Arm (.NET 4.8.1), emuliert auf Windows 10 on Arm; die beiden MSIs unterscheiden sich
  nur in der Zielplattform (das Arm64-MSI braucht Windows Installer 5.0 = Windows 10/11 on Arm).
  Beide nutzen denselben UpgradeCode: ein Wechsel x64 <-> Arm64 ersetzt die Installation.

  Neue Version ausrollen: AssemblyVersion/AssemblyFileVersion in QRiFi.cs
  erhöhen und neu bauen. Das MSI ersetzt die alte Version automatisch.
#>
param(
    [ValidateSet('x64', 'arm64')][string[]]$Platform = @('x64', 'arm64'),
    [string]$Manufacturer = 'René Leitner',
    [string]$CertThumbprint = '',
    [string]$TimestampServer = 'http://timestamp.digicert.com',
    [switch]$NoSign
)
$ErrorActionPreference = 'Stop'

# Feste IDs – NIEMALS ändern, sonst funktionieren Updates nicht mehr
$UpgradeCode = '{897A3B8C-4EF0-4D2F-88F0-9C9D09684E45}'
$ComponentId = '{8C659344-AB4B-4134-8516-9AFACFF1531D}'
$Copyright   = 'Copyright © 2026 René Leitner'

# --- Signatur -----------------------------------------------------------------
$cert = $null
if (-not $NoSign) {
    if ($CertThumbprint) {
        $cert = Get-Item "Cert:\CurrentUser\My\$CertThumbprint"
    } else {
        $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
            Where-Object { $_.FriendlyName -eq 'QRiFi Code Signing' -and $_.NotAfter -gt (Get-Date) } |
            Sort-Object NotAfter -Descending | Select-Object -First 1
    }
    if (-not $cert) { throw "Kein Code-Signing-Zertifikat gefunden. Erst .\new-cert.ps1 ausführen oder -NoSign angeben." }
    Write-Host "Signiere mit: $($cert.Subject) ($($cert.Thumbprint))"
}
function Set-QRiFiSignature([string]$path) {
    if (-not $cert) { return }
    $p = @{ FilePath = $path; Certificate = $cert; HashAlgorithm = 'SHA256' }
    if ($TimestampServer) { $p.TimestampServer = $TimestampServer }
    $r = Set-AuthenticodeSignature @p
    # Bei selbst ausgestellten Zertifikaten ist Status 'UnknownError' (Stamm nicht vertraut) normal.
    if (-not $r.SignerCertificate -or $r.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
        throw "Signieren von $path fehlgeschlagen: $($r.StatusMessage)"
    }
    Write-Host ("Signiert: {0}{1}" -f (Split-Path $path -Leaf), $(if ($r.TimeStamperCertificate) { ' (mit Zeitstempel)' } else { '' }))
}

# 1) EXE bauen und signieren
& (Join-Path $PSScriptRoot 'build.ps1')
$exe = Join-Path $PSScriptRoot 'QRiFi.exe'
if (-not (Test-Path $exe)) { throw "EXE wurde nicht erzeugt." }
Set-QRiFiSignature $exe

$fileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion   # z. B. 1.2.0.0
$v = [version]$fileVersion
$ProductVersion = "{0}.{1}.{2}" -f $v.Major, $v.Minor, $v.Build
foreach ($plat in $Platform) {
$ProductCode = '{' + [guid]::NewGuid().ToString().ToUpper() + '}'
$PackageCode = '{' + [guid]::NewGuid().ToString().ToUpper() + '}'

# 2) Cabinet erzeugen
$stage = Join-Path ([IO.Path]::GetTempPath()) ("qrifi-msi-" + [guid]::NewGuid())
New-Item -ItemType Directory $stage | Out-Null
$cab = Join-Path $stage 'product.cab'
& makecab.exe /D CompressionType=LZX /D CompressionMemory=21 $exe $cab | Out-Null
if (-not (Test-Path $cab)) { throw "makecab ist fehlgeschlagen." }

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$msi = Join-Path $dist "QRiFi-$ProductVersion-$plat.msi"
if (Test-Path $msi) { Remove-Item $msi -Force }

# --- COM-Hilfsfunktionen -----------------------------------------------------
function Invoke-Com($obj, [string]$name, [object[]]$params = @(), [string]$kind = 'InvokeMethod') {
    # PowerShell-Wrapper (PSObject) entfernen, sonst DISP_E_TYPEMISMATCH
    $clean = New-Object object[] $params.Count
    for ($i = 0; $i -lt $params.Count; $i++) {
        $p = $params[$i]
        if ($p -is [Management.Automation.PSObject]) { $p = $p.PSObject.BaseObject }
        $clean[$i] = $p
    }
    $obj.GetType().InvokeMember($name, [Reflection.BindingFlags]::$kind, $null, $obj, $clean)
}
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = Invoke-Com $installer 'OpenDatabase' @($msi, 3)   # 3 = msiOpenDatabaseModeCreate

# Datenbank-Codepage 1252, damit é und © korrekt gespeichert werden
$idt = Join-Path $stage 'codepage.idt'
[IO.File]::WriteAllText($idt, "`r`n`r`n1252`t_ForceCodepage`r`n", [Text.Encoding]::ASCII)
Invoke-Com $db 'Import' @($stage, 'codepage.idt') | Out-Null

function Invoke-Sql([string]$sql) {
    $view = Invoke-Com $db 'OpenView' @($sql)
    Invoke-Com $view 'Execute' | Out-Null
    Invoke-Com $view 'Close' | Out-Null
}
function Add-Row([string]$table, [object[]]$values) {
    $view = Invoke-Com $db 'OpenView' @("SELECT * FROM ``$table``")
    Invoke-Com $view 'Execute' | Out-Null
    $rec = Invoke-Com $installer 'CreateRecord' @($values.Count)
    for ($i = 0; $i -lt $values.Count; $i++) {
        $val = $values[$i]
        if ($null -eq $val) { continue }
        if ($val -is [int]) { Invoke-Com $rec 'IntegerData' @(($i + 1), $val) 'SetProperty' | Out-Null }
        else { Invoke-Com $rec 'StringData' @(($i + 1), [string]$val) 'SetProperty' | Out-Null }
    }
    Invoke-Com $view 'Modify' @(1, $rec) | Out-Null       # 1 = msiViewModifyInsert
    Invoke-Com $view 'Close' | Out-Null
}

# 3) Tabellen anlegen
$tables = @(
 'CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)'
 'CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Directory`)'
 'CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)'
 'CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL, `Feature_Parent` CHAR(38), `Title` CHAR(64) LOCALIZABLE, `Description` CHAR(255) LOCALIZABLE, `Display` SHORT, `Level` SHORT NOT NULL, `Directory_` CHAR(72), `Attributes` SHORT NOT NULL PRIMARY KEY `Feature`)'
 'CREATE TABLE `FeatureComponents` (`Feature_` CHAR(38) NOT NULL, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Feature_`, `Component_`)'
 'CREATE TABLE `File` (`File` CHAR(72) NOT NULL, `Component_` CHAR(72) NOT NULL, `FileName` CHAR(255) NOT NULL LOCALIZABLE, `FileSize` LONG NOT NULL, `Version` CHAR(72), `Language` CHAR(20), `Attributes` SHORT, `Sequence` LONG NOT NULL PRIMARY KEY `File`)'
 'CREATE TABLE `Media` (`DiskId` SHORT NOT NULL, `LastSequence` LONG NOT NULL, `DiskPrompt` CHAR(64) LOCALIZABLE, `Cabinet` CHAR(255), `VolumeLabel` CHAR(32), `Source` CHAR(72) PRIMARY KEY `DiskId`)'
 'CREATE TABLE `Shortcut` (`Shortcut` CHAR(72) NOT NULL, `Directory_` CHAR(72) NOT NULL, `Name` CHAR(128) NOT NULL LOCALIZABLE, `Component_` CHAR(72) NOT NULL, `Target` CHAR(72) NOT NULL, `Arguments` CHAR(255), `Description` CHAR(255) LOCALIZABLE, `Hotkey` SHORT, `Icon_` CHAR(72), `IconIndex` SHORT, `ShowCmd` SHORT, `WkDir` CHAR(72) PRIMARY KEY `Shortcut`)'
 'CREATE TABLE `Upgrade` (`UpgradeCode` CHAR(38) NOT NULL, `VersionMin` CHAR(20), `VersionMax` CHAR(20), `Language` CHAR(255), `Attributes` LONG NOT NULL, `Remove` CHAR(255), `ActionProperty` CHAR(72) NOT NULL PRIMARY KEY `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`)'
 'CREATE TABLE `LaunchCondition` (`Condition` CHAR(255) NOT NULL, `Description` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Condition`)'
 'CREATE TABLE `InstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
 'CREATE TABLE `InstallUISequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
 'CREATE TABLE `AdminExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
 'CREATE TABLE `AdminUISequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
 'CREATE TABLE `Icon` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)'
)
foreach ($t in $tables) { Invoke-Sql $t }

# 4) Daten
$props = [ordered]@{
    ProductName            = 'QRiFi'
    ProductVersion         = $ProductVersion
    ProductCode            = $ProductCode
    UpgradeCode            = $UpgradeCode
    ProductLanguage        = '1031'
    Manufacturer           = $Manufacturer
    ALLUSERS               = '1'
    ARPNOMODIFY            = '1'
    ARPCOMMENTS            = "QRiFi - WLAN-QR-Code. $Copyright"
    ARPPRODUCTICON         = 'QRiFi.ico'
    SecureCustomProperties = 'OLDERFOUND;NEWERFOUND'
}
foreach ($k in $props.Keys) { Add-Row 'Property' @($k, $props[$k]) }

# Icon für "Apps & Features"
$iconView = Invoke-Com $db 'OpenView' @('SELECT `Name`, `Data` FROM `Icon`')
Invoke-Com $iconView 'Execute' | Out-Null
$iconRec = Invoke-Com $installer 'CreateRecord' @(2)
Invoke-Com $iconRec 'StringData' @(1, 'QRiFi.ico') 'SetProperty' | Out-Null
Invoke-Com $iconRec 'SetStream' @(2, (Join-Path $PSScriptRoot 'QRiFi.ico')) | Out-Null
Invoke-Com $iconView 'Modify' @(1, $iconRec) | Out-Null
Invoke-Com $iconView 'Close' | Out-Null

Add-Row 'Directory' @('TARGETDIR', $null, 'SourceDir')
Add-Row 'Directory' @('ProgramFiles64Folder', 'TARGETDIR', '.')
Add-Row 'Directory' @('INSTALLDIR', 'ProgramFiles64Folder', 'QRiFi')
Add-Row 'Directory' @('ProgramMenuFolder', 'TARGETDIR', '.')

Add-Row 'Component' @('MainExe', $ComponentId, 'INSTALLDIR', 256, $null, 'QRiFi.exe')  # 256 = 64-Bit
Add-Row 'Feature' @('Main', $null, 'QRiFi', $null, 1, 1, 'INSTALLDIR', 8)               # 8 = nicht advertisen
Add-Row 'FeatureComponents' @('Main', 'MainExe')
Add-Row 'File' @('QRiFi.exe', 'MainExe', 'QRiFi.exe', [int](Get-Item $exe).Length, $fileVersion, '0', 0, 1)
Add-Row 'Media' @(1, 1, $null, '#product.cab', $null, $null)
Add-Row 'Shortcut' @('StartMenu', 'ProgramMenuFolder', 'QRiFi', 'MainExe',
                     '[#QRiFi.exe]', $null, 'QRiFi - WLAN-QR-Code', $null, $null, $null, $null, 'INSTALLDIR')

# Major Upgrade: ältere/gleiche Version entfernen, Downgrade verhindern
Add-Row 'Upgrade' @($UpgradeCode, $null, $ProductVersion, $null, 512, $null, 'OLDERFOUND')   # 512 = Max inklusive
Add-Row 'Upgrade' @($UpgradeCode, $ProductVersion, $null, $null, 2, $null, 'NEWERFOUND')     # 2 = nur erkennen
Add-Row 'LaunchCondition' @('NOT NEWERFOUND', 'Eine neuere Version von QRiFi ist bereits installiert.')
Add-Row 'LaunchCondition' @('VersionNT64', 'Dieses Paket erfordert ein 64-Bit-Windows.')

$exec = [ordered]@{
    FindRelatedProducts = 25; LaunchConditions = 100; ValidateProductID = 700
    CostInitialize = 800; FileCost = 900; CostFinalize = 1000; InstallValidate = 1400
    RemoveExistingProducts = 1401; InstallInitialize = 1500; ProcessComponents = 1600
    UnpublishFeatures = 1800; RemoveShortcuts = 3200; RemoveFiles = 3500; InstallFiles = 4000
    CreateShortcuts = 4500; RegisterUser = 6000; RegisterProduct = 6100
    PublishFeatures = 6300; PublishProduct = 6400; InstallFinalize = 6600
}
foreach ($a in $exec.Keys) { Add-Row 'InstallExecuteSequence' @($a, $null, $exec[$a]) }

$ui = [ordered]@{ FindRelatedProducts = 25; LaunchConditions = 100; ValidateProductID = 700
    CostInitialize = 800; FileCost = 900; CostFinalize = 1000; ExecuteAction = 1300 }
foreach ($a in $ui.Keys) { Add-Row 'InstallUISequence' @($a, $null, $ui[$a]) }

$adminExec = [ordered]@{ CostInitialize = 800; FileCost = 900; CostFinalize = 1000; InstallValidate = 1400
    InstallInitialize = 1500; InstallAdminPackage = 3900; InstallFiles = 4000; InstallFinalize = 6600 }
foreach ($a in $adminExec.Keys) { Add-Row 'AdminExecuteSequence' @($a, $null, $adminExec[$a]) }
$adminUi = [ordered]@{ CostInitialize = 800; FileCost = 900; CostFinalize = 1000; ExecuteAction = 1300 }
foreach ($a in $adminUi.Keys) { Add-Row 'AdminUISequence' @($a, $null, $adminUi[$a]) }

# 5) Cabinet einbetten
$view = Invoke-Com $db 'OpenView' @('SELECT `Name`, `Data` FROM `_Streams`')
Invoke-Com $view 'Execute' | Out-Null
$rec = Invoke-Com $installer 'CreateRecord' @(2)
Invoke-Com $rec 'StringData' @(1, 'product.cab') 'SetProperty' | Out-Null
Invoke-Com $rec 'SetStream' @(2, $cab) | Out-Null
Invoke-Com $view 'Modify' @(1, $rec) | Out-Null
Invoke-Com $view 'Close' | Out-Null

# 6) Summary Information
$si = Invoke-Com $db 'SummaryInformation' @(20) 'GetProperty'
$summary = [ordered]@{
    1  = [int16]1252                    # Codepage
    2  = 'Installation Database'
    3  = 'QRiFi'
    4  = $Manufacturer
    5  = 'Installer, MSI, WLAN, QR, QRiFi'
    6  = $Copyright
    7  = $(if ($plat -eq 'arm64') { 'Arm64;1031' } else { 'x64;1031' })   # Plattform;Sprache
    9  = $PackageCode
    12 = [DateTime]::Now
    13 = [DateTime]::Now
    14 = $(if ($plat -eq 'arm64') { 500 } else { 200 })   # Arm64 braucht Windows Installer 5.0
    15 = 2                              # komprimierte Dateien
    18 = 'QRiFi build-msi.ps1'
    19 = 2
}
foreach ($e in $summary.GetEnumerator()) {   # Enumerator, da $ordered[int] per Position indiziert
    try { Invoke-Com $si 'Property' @([int]$e.Key, $e.Value) 'SetProperty' | Out-Null }
    catch { throw "Summary-Eigenschaft $($e.Key): $($_.Exception.InnerException.Message)" }
}
Invoke-Com $si 'Persist' | Out-Null
Invoke-Com $db 'Commit' | Out-Null

foreach ($o in $si, $view, $rec, $iconView, $iconRec, $db, $installer) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($o) }
[GC]::Collect(); [GC]::WaitForPendingFinalizers()
Remove-Item $stage -Recurse -Force

# 7) MSI signieren
Set-QRiFiSignature $msi

Write-Host "MSI erstellt ($plat): $msi"
Write-Host "Version: $ProductVersion  ProductCode: $ProductCode  UpgradeCode: $UpgradeCode"
}
