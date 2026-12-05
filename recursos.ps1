# Panel de equipos - sonda de Windows. Se ejecuta en cada equipo con
# powershell -EncodedCommand y escribe UN objeto JSON en stdout:
# CPU, RAM, GPU, disco C: (espacio y actividad), red, tiempo encendido, nodo
# de salida de Tailscale y si el Ubuntu (WSL) esta en marcha. Solo lectura; no arranca WSL.
$ProgressPreference = 'SilentlyContinue'
$ErrorActionPreference = 'SilentlyContinue'
$o = Get-CimInstance Win32_OperatingSystem
$cpu = (Get-CimInstance Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average
$d = Get-CimInstance Win32_LogicalDisk | Where-Object DeviceID -eq 'C:'

# Actividad de disco y red (clases CIM: no dependen del idioma de Windows)
$dk = Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk -Filter "Name='_Total'"
$nics = @(Get-CimInstance Win32_PerfFormattedData_Tcpip_NetworkInterface |
  Where-Object { $_.Name -notmatch 'Tailscale|WireGuard|vEthernet|Loopback|isatap|Teredo' })
$rx = ($nics | Measure-Object BytesReceivedPersec -Sum).Sum
$tx = ($nics | Measure-Object BytesSentPersec -Sum).Sum
$bw = ($nics | Where-Object { $_.BytesReceivedPersec + $_.BytesSentPersec -gt 0 } | Measure-Object CurrentBandwidth -Maximum).Maximum

# GPU: nvidia-smi si hay NVIDIA (rapido, con VRAM y temperatura)
$gpu = $null
$nv = (Get-Command nvidia-smi -ErrorAction SilentlyContinue).Source
if ($nv) {
  $l = (& $nv --query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits 2>$null | Select-Object -First 1)
  if ($l) {
    $p = $l -split ',\s*'
    $gpu = [pscustomobject]@{ nombre = $p[0]; pct = [int]$p[1]; vram_usada = [math]::Round([double]$p[2] / 1024, 1); vram_tot = [math]::Round([double]$p[3] / 1024, 1); temp = [int]$p[4] }
  }
}
if (-not $gpu) {
  $eng = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Filter "Name LIKE '%engtype_3D'"
  if ($eng) {
    $vc = Get-CimInstance Win32_VideoController | Select-Object -First 1
    $gpu = [pscustomobject]@{ nombre = $vc.Name; pct = [int][math]::Min(100, ($eng | Measure-Object UtilizationPercentage -Sum).Sum); vram_usada = $null; vram_tot = $null; temp = $null }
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
$wsl = [bool]($running -contains 'Ubuntu')

[pscustomobject]@{
  cpu        = [int]$cpu
  ram_tot    = [math]::Round($o.TotalVisibleMemorySize / 1MB, 1)
  ram_libre  = [math]::Round($o.FreePhysicalMemory / 1MB, 1)
  disco_tot  = [math]::Round($d.Size / 1GB)
  disco_libre= [math]::Round($d.FreeSpace / 1GB)
  encendido_s= [int]((Get-Date) - $o.LastBootUpTime).TotalSeconds
  disco_activo = if ($dk) { [int](100 - [math]::Min(100, $dk.PercentIdleTime)) } else { $null }
  disco_lee  = if ($dk) { [long]$dk.DiskReadBytesPersec } else { $null }
  disco_esc  = if ($dk) { [long]$dk.DiskWriteBytesPersec } else { $null }
  red_rx     = [long]$rx
  red_tx     = [long]$tx
  red_bw     = [long]$bw
  gpu        = $gpu
  salida     = $exit
  ubuntu     = $wsl
} | ConvertTo-Json -Compress
