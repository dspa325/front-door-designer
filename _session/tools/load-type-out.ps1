param([string]$Type = "2 ПК 63 мм", [string]$Out, [int]$W = 1440, [int]$H = 900)
# Открывает приложение позади других окон, переходит на шаг «Тип», выбирает тип и снимает окно (PrintWindow).
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class W5 {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
"@
[W5]::SetProcessDPIAware() | Out-Null
$exe = Join-Path $env:LOCALAPPDATA "FrontDoorDesigner\artifacts\bin\FrontDoorDesigner\debug\FrontDoorDesigner.exe"
$p = Start-Process $exe -PassThru
while ($p.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 200; $p.Refresh() }
$hwnd = $p.MainWindowHandle
Start-Sleep -Seconds 2; [W5]::ShowWindow($hwnd, 4) | Out-Null; [W5]::SetWindowPos($hwnd, [IntPtr]1, 40, 40, $W, $H, 0x10) | Out-Null
$root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
function Find-ByName($name) { $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name))) }
function Texts($pattern) { $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match $pattern } }
# ждём подключения и списка типов
$deadline = (Get-Date).AddSeconds(40)
do { Start-Sleep -Seconds 2; $back = Find-ByName "Предыдущий шаг" } while (-not $back -and (Get-Date) -lt $deadline)
$back.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
do { Start-Sleep -Seconds 2; $card = Find-ByName $Type } while (-not $card -and (Get-Date) -lt $deadline)
"Типы: " + ((Texts "ПК") | Select-Object -Unique) -join " | "
if (-not $card) { "Тип «$Type» не найден"; Stop-Process -Id $p.Id -Force; return }
$walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
$item = $card
while ($item -and $item.Current.ControlType -ne [System.Windows.Automation.ControlType]::ListItem) { $item = $walker.GetParent($item) }
$item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
$deadline = (Get-Date).AddSeconds(90)
do { Start-Sleep -Seconds 2; $st = Texts "в сцене|пусто|ошибка|нет связи" } while (-not $st -and (Get-Date) -lt $deadline)
"Статус: " + ($st -join " | "); $o = Find-ByName "Вид снаружи"; if ($o) { $o.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
Start-Sleep -Seconds 8
if ($Out) {
  $bmp = New-Object System.Drawing.Bitmap $W, $H
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc(); [W5]::PrintWindow($hwnd, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc)
  $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
}
Stop-Process -Id $p.Id -Force
