$ErrorActionPreference = "Continue"
$root = "I:\Мой диск\Front Door Designer"
$src = "$root\src\FrontDoorDesigner"
# Каждая мутация — реалистичная ошибка; после прогона файл восстанавливается из копии
$planner = "$src\Services\EquationPlanner.cs"
$mutations = @(
  @{ Name = "Нет проверки маркера Door_Width"; File = $planner; From = "if (!addMissing && !index.ContainsKey(Marker)) return Array.Empty<EquationAction>();"; To = "" },
  @{ Name = "Live Sync добавляет переменные"; File = $planner; From = "else if (addMissing)"; To = "else" },
  @{ Name = "Сравнение без нормализации пробелов"; File = $planner; From = "if (Normalize(current.Text) != Normalize(equation))"; To = "if (current.Text != equation)" },
  @{ Name = "Имена с учётом регистра"; File = $planner; From = "StringComparer.OrdinalIgnoreCase"; To = "StringComparer.Ordinal" },
  @{ Name = "Добавления раньше обновлений"; File = $planner; From = "updates.Concat(adds)"; To = "adds.Concat(updates)" }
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
