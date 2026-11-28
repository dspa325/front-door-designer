# Диагностика: те же вызовы позднего связывания, что в SolidWorksService.LoadModelAsync, только чтение.
$app = [Runtime.InteropServices.Marshal]::GetActiveObject("SldWorks.Application")
$flags = [Reflection.BindingFlags]
function Step($label, $target, $name, $kind, [object[]]$args2 = @()) {
  try {
    $base = $target.psobject.BaseObject
    $r = $base.GetType().InvokeMember($name, $kind, $null, $base, $args2)
    $desc = if ($null -eq $r) { "null" } elseif ($r -is [Array]) { "$($r.GetType().Name)[$($r.Length)]" } else { "$r" }
    Write-Host ("OK   {0,-38} → {1}" -f $label, $desc)
    return $r
  } catch {
    $inner = if ($_.Exception.InnerException) { $_.Exception.InnerException.Message } else { $_.Exception.Message }
    Write-Host ("FAIL {0,-38} → {1}" -f $label, $inner)
    return $null
  }
}
$doc = Step "app.ActiveDoc" $app "ActiveDoc" $flags::GetProperty
$null = Step "doc.GetTitle" $doc "GetTitle" $flags::InvokeMethod
$mgr = Step "doc.ConfigurationManager" $doc "ConfigurationManager" $flags::GetProperty
$cfg = if ($mgr) { Step "mgr.ActiveConfiguration" $mgr "ActiveConfiguration" $flags::GetProperty }
if ($cfg) { $null = Step "cfg.Name" $cfg "Name" $flags::GetProperty }
$null = Step "doc.GetType" $doc "GetType" $flags::InvokeMethod
$comps = Step "doc.GetComponents(false)" $doc "GetComponents" $flags::InvokeMethod @($false)
if ($comps) {
  $i = 0
  foreach ($c in $comps) {
    if ($i -ge 4) { break }; $i++
    Write-Host "--- компонент $i"
    $null = Step "comp.Name2" $c "Name2" $flags::GetProperty
    $null = Step "comp.IsSuppressed" $c "IsSuppressed" $flags::InvokeMethod
    $null = Step "comp.Visible" $c "Visible" $flags::GetProperty
    $bodies = Step "comp.GetBodies2(0)" $c "GetBodies2" $flags::InvokeMethod @(0)
    $t = Step "comp.Transform2" $c "Transform2" $flags::GetProperty
    if ($t) { $null = Step "transform.ArrayData" $t "ArrayData" $flags::GetProperty }
    $null = Step "comp.MaterialPropertyValues" $c "MaterialPropertyValues" $flags::GetProperty
    $null = Step "comp.GetModelDoc2" $c "GetModelDoc2" $flags::InvokeMethod
    if ($bodies) { $null = Step "body.GetTessTriangles(true)" $bodies[0] "GetTessTriangles" $flags::InvokeMethod @($true) }
  }
}
