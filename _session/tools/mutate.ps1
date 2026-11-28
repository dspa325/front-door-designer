$ErrorActionPreference = "Continue"
$root = "I:\Мой диск\Front Door Designer"
$src = "$root\src\FrontDoorDesigner"
# Каждая мутация — реалистичная ошибка; после прогона файл восстанавливается из копии
$mutations = @(
  @{ Name = "Ширина: забыт импост боковой вставки"; File = "$src\Model\DoorLayout.cs"; From = "SideCountOf(t) * (SideWidth + Profile)"; To = "SideCountOf(t) * SideWidth" },
  @{ Name = "Высота: забыт порог"; File = "$src\Model\DoorLayout.cs"; From = "Profile + Threshold + (t =="; To = "Profile + (t ==" },
  @{ Name = "Уравнение снова с суффиксом mm"; File = "$src\ViewModels\Items.cs"; From = "Value.ToString(System.Globalization.CultureInfo.InvariantCulture);"; To = '$"{Value}mm";' },
  @{ Name = "Год версии сдвинут"; File = "$src\Services\SolidWorksService.cs"; From = "1992 + major"; To = "1993 + major" },
  @{ Name = "Не разворачивается обёртка исключения"; File = "$src\Services\SolidWorksService.cs"; From = "var e = ex is TargetInvocationException { InnerException: not null } t ? t.InnerException! : ex;"; To = "var e = ex;" }
)
foreach ($m in $mutations) {
  $orig = [IO.File]::ReadAllText($m.File, [Text.Encoding]::UTF8)
  if (-not $orig.Contains($m.From)) { "SKIP (не найдено): $($m.Name)"; continue }
  try {
    [IO.File]::WriteAllText($m.File, $orig.Replace($m.From, $m.To), (New-Object Text.UTF8Encoding $true))
    $out = dotnet test "$root\FrontDoorDesigner.sln" -nologo -v q 2>&1 | Out-String
    $summary = ($out -split "`n" | Where-Object { $_ -match "пройдено|error CS|Failed|Passed" } | Select-Object -First 1); if (-not $summary) { $summary = "вывод: " + ($out -split "`n" | Select-Object -Last 3) -join " " }
    "{0,-42} → {1}" -f $m.Name, $summary.Trim()
  } finally {
    [IO.File]::WriteAllText($m.File, $orig, (New-Object Text.UTF8Encoding $true))
  }
}
"--- исходный код восстановлен, контрольный прогон:"
(dotnet test "$root\FrontDoorDesigner.sln" -nologo -v q 2>&1 | Out-String) -split "`n" | Where-Object { $_ -match "пройдено" } | Select-Object -First 1
