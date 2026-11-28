param([string]$Out, [string]$Invoke = "", [int]$Wait = 3)
# Р—Р°РїСѓСЃРєР°РµС‚ РїСЂРёР»РѕР¶РµРЅРёРµ, РїСЂРё РЅРµРѕР±С…РѕРґРёРјРѕСЃС‚Рё РЅР°Р¶РёРјР°РµС‚ СЌР»РµРјРµРЅС‚ РїРѕ AutomationProperties.Name
# Рё СЃРЅРёРјР°РµС‚ СЃРѕРґРµСЂР¶РёРјРѕРµ РѕРєРЅР° С‡РµСЂРµР· PrintWindow (РЅРµ Р·Р°РІРёСЃРёС‚ РѕС‚ РїРѕР»РѕР¶РµРЅРёСЏ РѕРєРЅР° Рё РїРµСЂРµРєСЂС‹С‚РёР№).
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class W3 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
}
"@
[W3]::SetProcessDPIAware() | Out-Null
$exe = Join-Path $env:LOCALAPPDATA "FrontDoorDesigner\artifacts\bin\FrontDoorDesigner\debug\FrontDoorDesigner.exe"
$p = Start-Process $exe -PassThru
$deadline = (Get-Date).AddSeconds(20)
while ($p.MainWindowHandle -eq 0 -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300; $p.Refresh() }
Start-Sleep -Seconds $Wait
$h = $p.MainWindowHandle
if ($Invoke) {
  $root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
  $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Invoke)
  $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
  if ($null -eq $el) { Write-Output "NOT FOUND: $Invoke" } else {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pat.Invoke()
  }
  Start-Sleep -Milliseconds 900
}
$r = New-Object W3+RECT
[W3]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.R - $r.L; $hh = $r.B - $r.T
$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
[W3]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 3) | Out-Null; Start-Sleep -Milliseconds 600; $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size $w, $hh))
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Stop-Process -Id $p.Id -Force
Write-Output "OK $w x $hh"


