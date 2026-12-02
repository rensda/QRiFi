$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Join-Path $PSScriptRoot "QRiFi.cs"
$ico = Join-Path $PSScriptRoot "QRiFi.ico"
$out = Join-Path $PSScriptRoot "QRiFi.exe"
if (-not (Test-Path $ico)) { & (Join-Path $PSScriptRoot "make-icon.ps1") }
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /out:$out /win32icon:$ico "/resource:$ico,QRiFi.ico" /r:System.Windows.Forms.dll /r:System.Drawing.dll $src
