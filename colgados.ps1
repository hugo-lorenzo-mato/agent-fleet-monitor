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

# Procesos a cerrar (accion.sh). Ademas del filtro de Get-Colgados se exige que
# cada candidato tenga pruebas de ser una sonda del monitor y que su arbol no
# sea ambiguo; ante la duda, se omite:
#   - su linea de ordenes es la de la sonda (-NoProfile -NonInteractive -EncodedCommand);
#   - su cmd.exe padre es de la sesion 0 y no es posterior a el (identificador no reutilizado);
#   - como mucho $Maximo, los mas antiguos primero (lo que el usuario confirmo).
# Se cierran cada powershell.exe elegido, sus conhost.exe y su cmd.exe solo si
# todos los hijos de ese cmd.exe estan tambien elegidos (o son su conhost.exe).
function Get-ArbolColgados {
  param([object[]]$Procesos, [datetime]$Limite, [int]$Maximo = 0)
  $colgados = @(Get-Colgados -Procesos $Procesos -Limite $Limite)
  $porId = @{}; foreach ($q in $Procesos) { $porId[[int]$q.ProcessId] = $q }
  $hijos = @{}
  foreach ($q in $Procesos) {
    $k = [int]$q.ParentProcessId
    if (-not $hijos.ContainsKey($k)) { $hijos[$k] = New-Object System.Collections.ArrayList }
    [void]$hijos[$k].Add($q)
  }
  $firma = '-NoProfile\s+-NonInteractive\s+(?:-EncodedCommand\s|-Command\s+.*GZipStream)'
  $validos = @($colgados | Where-Object {
      $padre = $porId[[int]$_.ParentProcessId]
      [string]$_.CommandLine -match $firma -and $padre.SessionId -eq 0 -and
      $padre.CreationDate -and $_.CreationDate -and $padre.CreationDate -le $_.CreationDate } |
    Sort-Object CreationDate)
  if ($Maximo -gt 0) { $validos = @($validos | Select-Object -First $Maximo) }
  $ids = New-Object 'System.Collections.Generic.HashSet[int]'
  foreach ($c in $validos) { [void]$ids.Add([int]$c.ProcessId) }
  $conhost = { param($padreId, $desde) @($hijos[[int]$padreId] | Where-Object {
      $_ -and $_.Name -eq 'conhost.exe' -and $_.SessionId -eq 0 -and $_.CreationDate -ge $desde }) }
  foreach ($c in $validos) {
    foreach ($h in (& $conhost $c.ProcessId $c.CreationDate)) { [void]$ids.Add([int]$h.ProcessId) }
  }
  foreach ($cmdId in @($validos | ForEach-Object { [int]$_.ParentProcessId } | Select-Object -Unique)) {
    $cmd = $porId[$cmdId]
    $suyos = @(& $conhost $cmdId $cmd.CreationDate | ForEach-Object { [int]$_.ProcessId })
    $resto = @($hijos[$cmdId] | Where-Object { $_ -and -not $ids.Contains([int]$_.ProcessId) -and $suyos -notcontains [int]$_.ProcessId })
    if ($resto.Count -eq 0) {
      [void]$ids.Add($cmdId)
      foreach ($h in $suyos) { [void]$ids.Add($h) }
    }
  }
  [pscustomobject]@{
    colgados = $colgados.Count; elegidos = $validos.Count; omitidos = $colgados.Count - @($colgados | Where-Object { $validos -contains $_ }).Count
    procesos = @($ids | ForEach-Object { $porId[$_] } | Where-Object { $_ })
  }
}
