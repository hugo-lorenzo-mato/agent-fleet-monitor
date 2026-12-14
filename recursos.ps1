# Panel de equipos - sonda de Windows. Se ejecuta en cada equipo con
# powershell -EncodedCommand y escribe UN objeto JSON en stdout:
# CPU, RAM, GPU, disco C: (espacio y actividad), red, tiempo encendido, nodo
# de salida de Tailscale y si la distro de WSL esta en marcha. Solo lectura; no arranca WSL.
# Una metrica que no se puede leer sale como null (nunca como 0 falso).
# El recolector antepone «$Distro = '<nombre>'»; por defecto, Ubuntu.
$ProgressPreference = 'SilentlyContinue'
$ErrorActionPreference = 'SilentlyContinue'
if (-not $Distro) { $Distro = 'Ubuntu' }

function Redondo($v, [int]$dec = 1) { if ($null -eq $v) { $null } else { [math]::Round([double]$v, $dec) } }

$o = Get-CimInstance Win32_OperatingSystem
$cpuMedia = (Get-CimInstance Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average
$d = Get-CimInstance Win32_LogicalDisk | Where-Object DeviceID -eq 'C:'

# Actividad de disco y red (clases CIM: no dependen del idioma de Windows)
$dk = Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk -Filter "Name='_Total'"
# La primera muestra de un proceso nuevo puede venir a cero (PercentIdleTime 0
# sin lecturas ni escrituras): seria un falso «E/S 100 %», se descarta.
$esActivo = $null
if ($dk -and -not ($dk.PercentIdleTime -eq 0 -and $dk.DiskReadBytesPersec -eq 0 -and $dk.DiskWriteBytesPersec -eq 0)) {
  $esActivo = [int](100 - [math]::Min(100, $dk.PercentIdleTime))
}
$nics = @(Get-CimInstance Win32_PerfFormattedData_Tcpip_NetworkInterface |
  Where-Object { $_.Name -notmatch 'Tailscale|WireGuard|vEthernet|Loopback|isatap|Teredo' })
$rx = $null; $tx = $null; $bw = $null
if ($nics.Count -gt 0) {
  $rx = [long]($nics | Measure-Object BytesReceivedPersec -Sum).Sum
  $tx = [long]($nics | Measure-Object BytesSentPersec -Sum).Sum
  $max = ($nics | Where-Object { $_.BytesReceivedPersec + $_.BytesSentPersec -gt 0 } | Measure-Object CurrentBandwidth -Maximum).Maximum
  if ($null -ne $max) { $bw = [long]$max }
}

# GPU: nvidia-smi si hay NVIDIA (rapido, con VRAM y temperatura): dedicada.
# Si no, suma de motores 3D del contador generico: puede ser integrada.
$gpu = $null
$nv = (Get-Command nvidia-smi -ErrorAction SilentlyContinue).Source
if ($nv) {
  $l = (& $nv --query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits 2>$null | Select-Object -First 1)
  if ($l) {
    $p = $l -split ',\s*'
    $vt = [math]::Round([double]$p[3] / 1024, 1)
    $gpu = [pscustomobject]@{ nombre = $p[0]; pct = [int]$p[1]; vram_usada = [math]::Round([double]$p[2] / 1024, 1); vram_tot = $vt; temp = [int]$p[4]; dedicada = $true }
  }
}
if (-not $gpu) {
  $eng = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Filter "Name LIKE '%engtype_3D'"
  if ($eng) {
    $vc = Get-CimInstance Win32_VideoController | Select-Object -First 1
    $gpu = [pscustomobject]@{ nombre = $vc.Name; pct = [int][math]::Min(100, ($eng | Measure-Object UtilizationPercentage -Sum).Sum); vram_usada = $null; vram_tot = $null; temp = $null; dedicada = $false }
  }
}

$exit = $null
$ts = (Get-Command tailscale -ErrorAction SilentlyContinue).Source
if (-not $ts) { $ts = Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe' }
if (Test-Path $ts) {
  $st = & $ts status --json 2>$null | Out-String | ConvertFrom-Json
  if ($st.ExitNodeStatus) {
    $id = $st.ExitNodeStatus.ID
    $peer = $st.Peer.PSObject.Properties.Value | Where-Object { $_.ID -eq $id } | Select-Object -First 1
    $exit = if ($peer) { $peer.HostName } else { ($st.ExitNodeStatus.TailscaleIPs | Select-Object -First 1) }
  }
}

$env:WSL_UTF8 = '1'
$running = @(& wsl.exe -l --running -q 2>$null) | ForEach-Object { $_.Trim([char]0, ' ') }
# Si la distro configurada no esta en marcha, vale la primera en marcha cuyo nombre empiece igual
# (p. ej. Ubuntu -> Ubuntu-Recuperado tras restaurar un disco): asi no se pierde la lectura.
# Siempre texto o $null: un pipeline vacio daria AutomationNull, que ConvertTo-Json escribe como {}.
$activa = $null
if ($running -contains $Distro) { $activa = [string]$Distro }
else { $cand = @($running | Where-Object { $_ -like "$Distro*" }); if ($cand.Count -gt 0) { $activa = [string]$cand[0] } }
$wsl = [bool]$activa

# powershell.exe colgados en la sesion 0: mas de 10 min y su cmd.exe padre ya sin padre vivo (sondas
# por SSH cortadas antes de tiempo). Uno o dos son normales; cientos agotan la memoria del equipo.
$colgados = $null
try {
  $limite = (Get-Date).AddMinutes(-10)
  $procs = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name, SessionId, CreationDate -ErrorAction Stop)
  $porId = @{}; foreach ($q in $procs) { $porId[[int]$q.ProcessId] = $q }
  $colgados = @($procs | Where-Object {
      $_.Name -eq 'powershell.exe' -and $_.SessionId -eq 0 -and $_.CreationDate -lt $limite -and
      ($padre = $porId[[int]$_.ParentProcessId]) -and $padre.Name -eq 'cmd.exe' -and
      -not $porId.ContainsKey([int]$padre.ParentProcessId) }).Count
} catch {}

[pscustomobject]@{
  cpu        = if ($null -ne $cpuMedia) { [int]$cpuMedia } else { $null }
  ram_tot    = if ($o) { Redondo ($o.TotalVisibleMemorySize / 1MB) } else { $null }
  ram_libre  = if ($o) { Redondo ($o.FreePhysicalMemory / 1MB) } else { $null }
  disco_tot  = if ($d -and $d.Size) { Redondo ($d.Size / 1GB) } else { $null }
  disco_libre= if ($d -and $d.Size) { Redondo ($d.FreeSpace / 1GB) } else { $null }
  encendido_s= if ($o) { [int]((Get-Date) - $o.LastBootUpTime).TotalSeconds } else { $null }
  disco_activo = $esActivo
  disco_lee  = if ($dk) { [long]$dk.DiskReadBytesPersec } else { $null }
  disco_esc  = if ($dk) { [long]$dk.DiskWriteBytesPersec } else { $null }
  red_rx     = $rx
  red_tx     = $tx
  red_bw     = $bw
  gpu        = $gpu
  salida     = $exit
  distro     = $Distro
  distro_activa = $activa
  ubuntu     = $wsl
  colgados   = $colgados
} | ConvertTo-Json -Compress
