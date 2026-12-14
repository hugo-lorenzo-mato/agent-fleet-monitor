# Panel de equipos - filtro comun de powershell.exe colgados. Lo usan la sonda
# (recursos.ps1, para contarlos) y accion.sh (para cerrarlos), asi los dos ven
# exactamente los mismos procesos. El recolector y accion.sh lo anteponen al
# guion que envian por stdin; no se ejecuta solo.
#
# Colgado: powershell.exe de la sesion 0 con mas de 10 min cuyo cmd.exe padre ya
# no tiene padre vivo (sondas por SSH cortadas antes de tiempo).

# Devuelve los powershell.exe colgados de la lista de procesos (Win32_Process).
function Get-Colgados {
  param([object[]]$Procesos, [datetime]$Limite)
  $porId = @{}; foreach ($q in $Procesos) { $porId[[int]$q.ProcessId] = $q }
  @($Procesos | Where-Object {
      $_.Name -eq 'powershell.exe' -and $_.SessionId -eq 0 -and $_.CreationDate -lt $Limite -and
      ($padre = $porId[[int]$_.ParentProcessId]) -and $padre.Name -eq 'cmd.exe' -and
      -not $porId.ContainsKey([int]$padre.ParentProcessId) })
}

# Procesos a cerrar: cada powershell.exe colgado, su cmd.exe padre y los
# conhost.exe hijos de uno u otro. Nunca otros procesos.
function Get-ArbolColgados {
  param([object[]]$Procesos, [datetime]$Limite)
  $colgados = @(Get-Colgados -Procesos $Procesos -Limite $Limite)
  $porId = @{}; foreach ($q in $Procesos) { $porId[[int]$q.ProcessId] = $q }
  $ids = New-Object 'System.Collections.Generic.HashSet[int]'
  foreach ($c in $colgados) { [void]$ids.Add([int]$c.ProcessId); [void]$ids.Add([int]$c.ParentProcessId) }
  $padres = @($ids)
  foreach ($q in $Procesos) {
    if ($q.Name -eq 'conhost.exe' -and $padres -contains [int]$q.ParentProcessId) { [void]$ids.Add([int]$q.ProcessId) }
  }
  [pscustomobject]@{ colgados = $colgados.Count; procesos = @($ids | ForEach-Object { $porId[$_] } | Where-Object { $_ }) }
}
