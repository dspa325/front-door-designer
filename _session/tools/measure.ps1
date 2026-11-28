param([int]$W = 1180, [int]$H = 720, [string]$Out = "", [string]$Invoke = "")
# Открывает приложение позади других окон без фокуса, задаёт размер, проверяет пересечения
# ключевых элементов через UI Automation и (опционально) снимает окно через PrintWindow.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class W4 {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
}
"@
[W4]::SetProcessDPIAware() | Out-Null
$exe = Join-Path $env:LOCALAPPDATA "FrontDoorDesigner\artifacts\bin\FrontDoorDesigner\debug\FrontDoorDesigner.exe"
$p = Start-Process $exe -PassThru
while ($p.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 200; $p.Refresh() }
$hwnd = $p.MainWindowHandle
Start-Sleep -Seconds 2; [W4]::ShowWindow($hwnd, 4) | Out-Null; Start-Sleep -Milliseconds 300; [W4]::SetWindowPos($hwnd, [IntPtr]1, 40, 40, $W, $H, 0x10) | Out-Null   # HWND_BOTTOM, SWP_NOACTIVATE
Start-Sleep -Seconds 8
$root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
function Get-Rect($name) {
  $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
  $e = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
  if ($null -eq $e) { return $null }
  return $e.Current.BoundingRectangle
}
if ($Invoke) { $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Invoke))); if ($el) { $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Seconds 2 } }
$names = "Назад к предыдущему шагу", "FRONT DOOR DESIGNER", "Live Sync с SolidWorks", "Открыть меню", "Свернуть",
         "Вид снаружи", "Размерные линии", "Отдалить", "Приблизить",
         "Посмотреть конфигурацию", "Сохранить и продолжить позже", "Изменить модель", "ГАБАРИТ · МАССА"
$rects = @{}
foreach ($n in $names) { $r = Get-Rect $n; if ($r) { $rects[$n] = $r; "{0,-32} x={1,5:0} y={2,4:0} w={3,4:0} h={4,3:0}" -f $n, $r.X, $r.Y, $r.Width, $r.Height } else { "{0,-32} (скрыт)" -f $n } }
$overlaps = 0
$keys = @($rects.Keys)
for ($i = 0; $i -lt $keys.Count; $i++) { for ($j = $i + 1; $j -lt $keys.Count; $j++) {
  $a = $rects[$keys[$i]]; $b = $rects[$keys[$j]]
  if ($a.IntersectsWith($b)) { $x = [System.Windows.Rect]::Intersect($a, $b); if ($x.Width -gt 1 -and $x.Height -gt 1) { "ПЕРЕСЕЧЕНИЕ: {0} × {1}" -f $keys[$i], $keys[$j]; $overlaps++ } }
} }
"Пересечений: $overlaps"
if ($Out) {
  $wr = New-Object W4+RECT; [W4]::GetWindowRect($hwnd, [ref]$wr) | Out-Null; $bmp = New-Object System.Drawing.Bitmap ($wr.R - $wr.L), ($wr.B - $wr.T)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc(); [W4]::PrintWindow($hwnd, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc)
  $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
}
Stop-Process -Id $p.Id -Force
