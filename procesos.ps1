# Agent Fleet Monitor - sonda bajo demanda de procesos en Windows.
# Solo lectura: nunca lee lineas de ordenes, variables de entorno ni destinos de red.
# Toma dos muestras de Win32_Process separadas ~500 ms (CPU% y E/S) mientras consulta
# en paralelo WorkingSetPrivate, memoria/motores GPU y conexiones TCP establecidas.
$ProgressPreference = 'SilentlyContinue'
$ErrorActionPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

$hilos = [int][Environment]::ProcessorCount
if ($hilos -lt 1) { $hilos = 1 }

# Lanzamos los proveedores auxiliares en runspaces paralelos durante la ventana de 500 ms.
$tPriv = [PowerShell]::Create().AddScript({
  $ErrorActionPreference = 'SilentlyContinue'
  $m = @{}
  foreach ($x in @(Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Property IDProcess, WorkingSetPrivate -OperationTimeoutSec 4)) {
    if ($null -ne $x.IDProcess -and $x.IDProcess -gt 0 -and $null -ne $x.WorkingSetPrivate) {
      $m[[int]$x.IDProcess] = [long]$x.WorkingSetPrivate
    }
  }
  $m
})
$hPriv = $tPriv.BeginInvoke()

$tGpu = [PowerShell]::Create().AddScript({
  $ErrorActionPreference = 'SilentlyContinue'
  $ded = @{}; $shr = @{}; $eng = @{}
  $hayMem = $false; $hayEng = $false
  foreach ($x in @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -Property Name, DedicatedUsage, SharedUsage -OperationTimeoutSec 4)) {
    if ($x.Name -match 'pid_(\d+)_') {
      $hayMem = $true
      $k = [int]$Matches[1]
      $ded[$k] = [long]($ded[$k] + [long]$x.DedicatedUsage)
      $shr[$k] = [long]($shr[$k] + [long]$x.SharedUsage)
    }
  }
  $porMotor = @{}
  foreach ($x in @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Property Name, UtilizationPercentage -OperationTimeoutSec 4)) {
    if ($x.Name -match 'pid_(\d+)_.*engtype_([^_]+)') {
      $hayEng = $true
      $k = [int]$Matches[1]; $mt = $Matches[2]
      $mk = "$k|$mt"
      $porMotor[$mk] = [double]($porMotor[$mk] + [double]$x.UtilizationPercentage)
    }
  }
  foreach ($kv in $porMotor.GetEnumerator()) {
    $k = [int]($kv.Key -split '\|')[0]
    $v = [math]::Min(100.0, [double]$kv.Value)
    if (-not $eng.ContainsKey($k) -or $v -gt $eng[$k]) { $eng[$k] = $v }
  }
  @{ ded = $ded; shr = $shr; eng = $eng; hayMem = $hayMem; hayEng = $hayEng }
})
$hGpu = $tGpu.BeginInvoke()

$tTcp = [PowerShell]::Create().AddScript({
  $ErrorActionPreference = 'SilentlyContinue'
  $m = @{}; $ok = $false
  try {
    $conns = @(Get-CimInstance -Namespace root/StandardCimv2 MSFT_NetTCPConnection -Filter 'State=5' -Property OwningProcess -OperationTimeoutSec 4 -ErrorAction Stop)
    $ok = $true
    foreach ($c in $conns) {
      if ($null -ne $c.OwningProcess -and $c.OwningProcess -gt 0) {
        $k = [int]$c.OwningProcess
        $m[$k] = [int]($m[$k] + 1)
      }
    }
  } catch {}
  @{ mapa = $m; ok = $ok }
})
$hTcp = $tTcp.BeginInvoke()

# Muestra 1 y muestra 2 de Win32_Process con reloj monotonico.
$props = 'ProcessId', 'Name', 'CreationDate', 'KernelModeTime', 'UserModeTime', 'ReadTransferCount', 'WriteTransferCount', 'WorkingSetSize'
$sw = [Diagnostics.Stopwatch]::StartNew()
$m1 = @{}
try {
  foreach ($q in @(Get-CimInstance Win32_Process -Property $props -OperationTimeoutSec 4 -ErrorAction Stop)) {
    $id = [int]$q.ProcessId
    if ($id -le 0) { continue }
    $m1[$id] = $q
  }
} catch {}
$espera = [int](520 - $sw.ElapsedMilliseconds)
if ($espera -gt 30) { Start-Sleep -Milliseconds $espera }
$t2 = $sw.Elapsed.TotalSeconds
$lista2 = $null
try {
  $lista2 = @(Get-CimInstance Win32_Process -Property $props -OperationTimeoutSec 4 -ErrorAction Stop)
} catch { $lista2 = @() }
$sw.Stop()
if (-not $lista2 -or $lista2.Count -eq 0) {
  try { $tPriv.Dispose() } catch {}; try { $tGpu.Dispose() } catch {}; try { $tTcp.Dispose() } catch {}
  [pscustomobject]@{ ok = $false; codigo = 'cim_error'; error = 'No se pudo leer Win32_Process' } | ConvertTo-Json -Compress
  return
}
$dt = [math]::Max(0.1, $t2)

function Recoger($ps, $ar, [int]$ms) {
  try {
    if ($ar.AsyncWaitHandle.WaitOne($ms)) { return $ps.EndInvoke($ar) | Select-Object -First 1 }
  } catch {}
  finally { try { $ps.Dispose() } catch {} }
  return $null
}

$privMap = Recoger $tPriv $hPriv 2500
$gpuRes = Recoger $tGpu $hGpu 2500
$tcpRes = Recoger $tTcp $hTcp 2500

$usaPriv = ($privMap -is [hashtable] -and $privMap.Count -gt 0)
$hayVram = ($gpuRes -is [hashtable] -and $gpuRes.hayMem)
$hayGpu = ($gpuRes -is [hashtable] -and $gpuRes.hayEng)
$hayTcp = ($tcpRes -is [hashtable] -and $tcpRes.ok)

$parcial = (-not $usaPriv) -or (-not $hayTcp)
$salida = New-Object System.Collections.ArrayList
foreach ($q in $lista2) {
  $id = [int]$q.ProcessId
  if ($id -le 0) { continue }
  $nom = [string]$q.Name
  if ([string]::IsNullOrWhiteSpace($nom)) { continue }
  $ini = if ($q.CreationDate) { $q.CreationDate.ToUniversalTime().ToString('o') } else { '' }
  $cpuPct = $null; $ioLee = $null; $ioEsc = $null
  if ($m1.ContainsKey($id)) {
    $a = $m1[$id]
    $mismo = ($a.Name -eq $q.Name) -and (
      ($null -eq $a.CreationDate -and $null -eq $q.CreationDate) -or
      ($null -ne $a.CreationDate -and $null -ne $q.CreationDate -and [math]::Abs(($q.CreationDate - $a.CreationDate).TotalSeconds) -le 1)
    )
    if ($mismo) {
      if ($null -ne $a.KernelModeTime -and $null -ne $q.KernelModeTime -and $null -ne $a.UserModeTime -and $null -ne $q.UserModeTime) {
        $dCpu = ([double]$q.KernelModeTime + [double]$q.UserModeTime) - ([double]$a.KernelModeTime + [double]$a.UserModeTime)
        if ($dCpu -ge 0) {
          $cpuPct = [math]::Round([math]::Min(100.0, 100.0 * $dCpu / (10000000.0 * $dt * $hilos)), 1)
        }
      }
      if ($null -ne $a.ReadTransferCount -and $null -ne $q.ReadTransferCount) {
        $dR = [double]$q.ReadTransferCount - [double]$a.ReadTransferCount
        if ($dR -ge 0) { $ioLee = [long][math]::Round($dR / $dt) }
      }
      if ($null -ne $a.WriteTransferCount -and $null -ne $q.WriteTransferCount) {
        $dW = [double]$q.WriteTransferCount - [double]$a.WriteTransferCount
        if ($dW -ge 0) { $ioEsc = [long][math]::Round($dW / $dt) }
      }
    }
  }
  $ramB = if ($usaPriv) {
            if ($privMap.ContainsKey($id)) { [long]$privMap[$id] } else { $parcial = $true; $null }
          } elseif ($null -ne $q.WorkingSetSize) { [long]$q.WorkingSetSize }
          else { $null }
  $vramB = if ($hayVram -and $gpuRes.ded.ContainsKey($id)) { [long]$gpuRes.ded[$id] } else { $null }
  $vramCompB = if ($hayVram -and $gpuRes.shr.ContainsKey($id)) { [long]$gpuRes.shr[$id] } else { $null }
  $gpuPct = if ($hayGpu -and $gpuRes.eng.ContainsKey($id)) { [math]::Round([double]$gpuRes.eng[$id], 1) } else { $null }
  $tcpN = if ($hayTcp) { if ($tcpRes.mapa.ContainsKey($id)) { [int]$tcpRes.mapa[$id] } else { 0 } } else { $null }
  [void]$salida.Add([pscustomobject]@{
    pid = $id
    inicio = $ini
    nombre = $nom
    cpu_pct = $cpuPct
    ram_bytes = $ramB
    vram_bytes = $vramB
    vram_compartida_bytes = $vramCompB
    gpu_pct = $gpuPct
    io_lectura_bps = $ioLee
    io_escritura_bps = $ioEsc
    tcp_establecidas = $tcpN
  })
}

$epoch = [long][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
[pscustomobject]@{
  ok = $true
  version = 1
  origen = 'windows'
  capturado = $epoch
  muestra_ms = [int][math]::Round($dt * 1000)
  cpu_logicas = $hilos
  parcial = $parcial
  capacidades = [pscustomobject]@{
    cpu = $true
    ram = if ($usaPriv) { 'working_set_private' } else { 'working_set' }
    vram = if ($hayVram) { 'wddm' } else { $null }
    gpu = $hayGpu
    io = 'process_total'
    red = if ($hayTcp) { 'tcp_connections' } else { $null }
  }
  procesos = @($salida)
} | ConvertTo-Json -Compress -Depth 4
