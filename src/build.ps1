# Builds ..\UsageMonitor.exe with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$out = Join-Path (Split-Path $src) 'UsageMonitor.exe'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"

# App icon: two columns, same as the tray icon.
Add-Type -AssemblyName System.Drawing
$bmp = New-Object Drawing.Bitmap 256, 256
$g = [Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'
$g.Clear([Drawing.Color]::FromArgb(255, 28, 29, 36))
$i = 0
foreach ($c in @(@(224,138,107,130), @(111,177,255,80))) {
    $x = 52 + 86 * $i
    $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255,52,53,64))), $x, 44, 64, 168)
    $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255,$c[0],$c[1],$c[2]))), $x, 212 - $c[3], 64, $c[3])
    $i++
}
$ms = New-Object IO.MemoryStream
$bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
$png = $ms.ToArray()
$w = New-Object IO.BinaryWriter ([IO.File]::Create("$src\app.ico"))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]1)
$w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0)
$w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$png.Length); $w.Write([uint32]22)
$w.Write($png); $w.Close()

@'
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2"><security><requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
    <requestedExecutionLevel level="asInvoker" uiAccess="false"/></requestedPrivileges></security></trustInfo>
  <application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings>
    <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true</dpiAware></windowsSettings></application>
</assembly>
'@ | Out-File "$src\app.manifest" -Encoding utf8

& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$out" "/win32icon:$src\app.ico" "/win32manifest:$src\app.manifest" `
    "/lib:$fw,$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:System.Core.dll `
    "$src\Sources.cs" "$src\App.cs" "$src\Glass.cs" "$src\Strip.cs" "$src\Layer.cs" "$src\Tests.cs"
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
Write-Output "built $out"
