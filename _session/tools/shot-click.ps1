param([string]$Theme = "light", [string]$Out, [int]$Clicks = 1, [int]$X = 1401, [int]$Y = 463)
# РљР°Рє shot.ps1, РЅРѕ РїРµСЂРµРґ СЃРЅРёРјРєРѕРј РЅР°Р¶РёРјР°РµС‚ В«Р”Р°Р»РµРµВ» (РєСЂСѓРіР»Р°СЏ СЃС‚СЂРµР»РєР° СЃРїСЂР°РІР°) Р·Р°РґР°РЅРЅРѕРµ С‡РёСЃР»Рѕ СЂР°Р·
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class W2 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, int e);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
"@
[W2]::SetProcessDPIAware() | Out-Null
$settingsDir = Join-Path $env:APPDATA "FrontDoorDesigner"
# Set-Content -Path (Join-Path $settingsDir "settings.json") -Value ("{""Theme"":""$Theme""}") -Encoding ascii
$exe = Join-Path $env:LOCALAPPDATA "FrontDoorDesigner\artifacts\bin\FrontDoorDesigner\debug\FrontDoorDesigner.exe"
$p = Start-Process $exe -PassThru
$deadline = (Get-Date).AddSeconds(20)
while ($p.MainWindowHandle -eq 0 -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300; $p.Refresh() }
Start-Sleep -Seconds 3
$h = $p.MainWindowHandle
[W2]::SetForegroundWindow($h) | Out-Null
$r = New-Object W2+RECT
[W2]::GetWindowRect($h, [ref]$r) | Out-Null
for ($i = 0; $i -lt $Clicks; $i++) {
  [W2]::SetCursorPos($r.L + $X, $r.T + $Y) | Out-Null
  [W2]::mouse_event(2, 0, 0, 0, 0); [W2]::mouse_event(4, 0, 0, 0, 0)
  Start-Sleep -Milliseconds 700
}
[W2]::SetCursorPos($r.L + 5, $r.T + 880) | Out-Null
Start-Sleep -Milliseconds 800
$w = $r.R - $r.L; $hh = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size $w, $hh))
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Stop-Process -Id $p.Id -Force
Write-Output "OK"

