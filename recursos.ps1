# Panel de equipos - sonda de Windows. Se ejecuta en cada equipo con
# powershell -EncodedCommand y escribe UN objeto JSON en stdout:
# CPU, RAM, GPU, disco C: (espacio y actividad), red, temperaturas, tiempo encendido,
# nodo de salida de Tailscale y si la distro de WSL esta en marcha. Solo lectura; no arranca WSL.
# Una metrica que no se puede leer sale como null (nunca como 0 falso).
# El recolector antepone «$Distro = '<nombre>'», «$ZonaTemp = '<zona>'» (vacia si el equipo
# no la tiene en equipos.json) y colgados.ps1; por defecto, Ubuntu y sin zona.
$ProgressPreference = 'SilentlyContinue'
$ErrorActionPreference = 'SilentlyContinue'
if (-not $Distro) { $Distro = 'Ubuntu' }

function Redondo($v, [int]$dec = 1) { if ($null -eq $v) { $null } else { [math]::Round([double]$v, $dec) } }

$o = Get-CimInstance Win32_OperatingSystem
# Contador de rendimiento _Total: rapido y fiable en todos los equipos (Win32_Processor.LoadPercentage
# devolvia 0% fijo en algunos portatiles y duerme ~1 s por consulta); respaldo en Win32_Processor.
$cpuPerf = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'"
$cpuMedia = if ($cpuPerf -and $null -ne $cpuPerf.PercentProcessorTime) {
  [math]::Min(100, [int]$cpuPerf.PercentProcessorTime)
} else {
  (Get-CimInstance Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average
}
# Modelo, nucleos e hilos (sumados si hay varios zocalos). Con -Property no se calcula
# LoadPercentage: ~25 ms en lugar de 1 s.
$proc = @(Get-CimInstance Win32_Processor -Property Name, NumberOfCores, NumberOfLogicalProcessors)
$cpuHilos = ($proc | Measure-Object NumberOfLogicalProcessors -Sum).Sum
$cpuNucleos = ($proc | Measure-Object NumberOfCores -Sum).Sum
$d = Get-CimInstance Win32_LogicalDisk | Where-Object DeviceID -eq 'C:'

# Actividad de disco y red (clases CIM: no dependen del idioma de Windows)
$dk = Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk -Filter "Name='_Total'"
# La primera muestra de un proceso nuevo puede venir a cero (PercentIdleTime 0
# sin lecturas ni escrituras): seria un falso «E/S 100 %», se descarta.
$esActivo = $null; $discoLee = $null; $discoEsc = $null
if ($dk -and -not ($dk.PercentIdleTime -eq 0 -and $dk.DiskReadBytesPersec -eq 0 -and $dk.DiskWriteBytesPersec -eq 0)) {
  $esActivo = [int](100 - [math]::Min(100, $dk.PercentIdleTime))
  $discoLee = [long]$dk.DiskReadBytesPersec
  $discoEsc = [long]$dk.DiskWriteBytesPersec
}
$nics = @(Get-CimInstance Win32_PerfFormattedData_Tcpip_NetworkInterface |
  Where-Object { $_.Name -notmatch 'Tailscale|WireGuard|vEthernet|Loopback|isatap|Teredo' })
$rx = $null; $tx = $null; $bw = $null
if ($nics.Count -gt 0) {
  $rx = [long]($nics | Measure-Object BytesReceivedPersec -Sum).Sum
  $tx = [long]($nics | Measure-Object BytesSentPersec -Sum).Sum
  $max = ($nics | Where-Object { $_.BytesReceivedPersec + $_.BytesSentPersec -gt 0 } | Measure-Object CurrentBandwidth -Maximum).Maximum
  # Sin trafico en ese instante, la tarjeta mas rapida de las que tienen enlace.
  if (-not $max) { $max = ($nics | Measure-Object CurrentBandwidth -Maximum).Maximum }
  if ($max -gt 0) { $bw = [long]$max }
}

# GPU: nvidia-smi si hay NVIDIA (rapido, con VRAM y temperatura): dedicada.
# Si no, suma de motores 3D del contador generico: puede ser integrada.
# Vatios: el tope de la tarjeta (power.max_limit); enforced.power.limit cambia solo en portatiles.
# Margen de temperatura: grados hasta el maximo de trabajo. Los controladores nuevos dan el margen
# (T.Limit) y los antiguos el maximo.
function Vatios($s) { if ($s -match '^[\d.]+$') { [math]::Round([double]$s) } else { $null } }
$gpu = $null
$nv = (Get-Command nvidia-smi -ErrorAction SilentlyContinue).Source
if ($nv) {
  $l = (& $nv --query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw,power.max_limit --format=csv,noheader,nounits 2>$null | Select-Object -First 1)
  if ($l) {
    $p = $l -split ',\s*'
    $vt = [math]::Round([double]$p[3] / 1024, 1)
    $margen = $null
    $q = & $nv -q -d TEMPERATURE 2>$null | Out-String
    if ($q -match 'GPU T\.Limit Temp\s*:\s*(-?\d+)') { $margen = [int]$Matches[1] }
    elseif ($q -match 'GPU Max Operating Temp\s*:\s*(\d+)') { $margen = [int]$Matches[1] - [int]$p[4] }
    $gpu = [pscustomobject]@{ nombre = $p[0]; pct = [int]$p[1]; vram_usada = [math]::Round([double]$p[2] / 1024, 1); vram_tot = $vt; temp = [int]$p[4]; temp_margen = $margen; vatios = Vatios $p[5]; vatios_max = Vatios $p[6]; dedicada = $true }
  }
}
if (-not $gpu) {
  $eng = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Filter "Name LIKE '%engtype_3D'"
  if ($eng) {
    $vc = Get-CimInstance Win32_VideoController | Select-Object -First 1
    $gpu = [pscustomobject]@{ nombre = $vc.Name; pct = [int][math]::Min(100, ($eng | Measure-Object UtilizationPercentage -Sum).Sum); vram_usada = $null; vram_tot = $null; temp = $null; dedicada = $false }
  }
}

# Temperaturas: solo fuentes comprobadas. Lo que no sea fiable sale como null.
# - Procesador, por orden: sensor «CPU Temperature» de la BIOS de HP; interfaz ATKACPI de ASUS
#   (la que usa Armoury Crate; DSTS es una consulta de solo lectura); o la zona termica ACPI que
#   equipos.json marca como comprobada para ese equipo (temp_zona). Muchas placas exponen zonas
#   ACPI con valores fijos (27,9 o 29,9 °C) que no miden nada: sin marca no se usan.
# - Disco: temperatura SMART del disco fisico que contiene C: (pide administrador; 0 = sin dato,
#   como los volumenes RAID de Intel).
$cpuT = $null; $cpuF = $null
$fab = [string](Get-CimInstance Win32_ComputerSystem).Manufacturer
if ($fab -match '^(HP|Hewlett)') {
  $hs = Get-CimInstance -Namespace root/HP/InstrumentedBIOS HP_BIOSNumericSensor -Filter "Name='CPU Temperature'" -OperationTimeoutSec 5 | Select-Object -First 1
  if ($hs -and $hs.BaseUnits -eq 2 -and $null -ne $hs.CurrentReading) {
    # UnitModifier es un exponente decimal (0 en los equipos vistos).
    $th = [math]::Round([double]$hs.CurrentReading * [math]::Pow(10, [int]$hs.UnitModifier))
    if ($th -gt 0 -and $th -lt 125) { $cpuT = [int]$th; $cpuF = 'hp' }
  }
} elseif ($fab -match 'ASUS') {
  try {
    if (-not ('PanelAtkAcpi' -as [type])) {
      Add-Type -ErrorAction Stop -TypeDefinition @'
using System; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles;
public static class PanelAtkAcpi {
  [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
  static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
  [DllImport("kernel32.dll", SetLastError = true)]
  static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] i, uint il, byte[] o, uint ol, out uint r, IntPtr ov);
  // Consulta DSTS de un dispositivo ASUS: devuelve el valor sin el bit de presencia, o null.
  public static int? Leer(uint dispositivo) {
    using (var h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
      if (h.IsInvalid) return null;
      byte[] e = new byte[16], s = new byte[16]; uint r;
      BitConverter.GetBytes(0x53545344u).CopyTo(e, 0); BitConverter.GetBytes(8).CopyTo(e, 4); BitConverter.GetBytes(dispositivo).CopyTo(e, 8);
      if (!DeviceIoControl(h, 0x0022240C, e, (uint)e.Length, s, (uint)s.Length, out r, IntPtr.Zero) || r < 4) return null;
      return BitConverter.ToInt32(s, 0) - 0x10000;
    }
  }
}
'@
    }
    $v = [PanelAtkAcpi]::Leer(0x00120094)
    if ($null -ne $v -and $v -gt 0 -and $v -lt 125) { $cpuT = [int]$v; $cpuF = 'asus' }
  } catch {}
}
if ($null -eq $cpuT -and $ZonaTemp) {
  $zt = Get-CimInstance Win32_PerfFormattedData_Counters_ThermalZoneInformation -OperationTimeoutSec 5 |
    Where-Object { $_.Name -eq "\_TZ.$ZonaTemp" -or $_.Name -eq $ZonaTemp } | Select-Object -First 1
  if ($zt -and $zt.HighPrecisionTemperature -gt 2732) {
    $tz = [math]::Round($zt.HighPrecisionTemperature / 10 - 273.15)
    if ($tz -gt 0 -and $tz -lt 125) { $cpuT = [int]$tz; $cpuF = 'zona' }
  }
}
# Por CIM directo: el modulo Storage (Get-PhysicalDisk) tarda hasta 4 s en cargarse en cada sonda.
# Particion C: -> su MSFT_Disk -> contador asociado, que resuelve Windows (sin cruzar numeros de
# disco con DeviceId de discos fisicos, que no coinciden en pools o discos virtuales).
# De paso, el modelo del disco y su conexion: el limite de la conexion es el unico maximo de E/S que
# da el sistema. PCIe se lee en la controladora (el padre del disco); con -ClientOnly no se recorren
# todos los dispositivos (~25 ms en lugar de 2-4 s). Un volumen RAID de Intel no la da: queda en null.
function Get-Pnp($id, [string[]]$claves) {
  $e = New-CimInstance -ClientOnly -Namespace root/cimv2 -ClassName Win32_PnPEntity -Key DeviceID -Property @{ DeviceID = $id }
  @((Invoke-CimMethod -InputObject $e -MethodName GetDeviceProperties -Arguments @{ devicePropertyKeys = $claves } -OperationTimeoutSec 5).deviceProperties)
}
$discoT = $null; $discoInfo = $null
$nsSt = 'root/Microsoft/Windows/Storage'
$pa = Get-CimInstance -Namespace $nsSt MSFT_Partition -Filter "DriveLetter='C'" -OperationTimeoutSec 5 | Select-Object -First 1
if ($pa -and $null -ne $pa.DiskNumber) {
  $discoSt = @(Get-CimInstance -Namespace $nsSt MSFT_Disk -Filter "Number=$([int]$pa.DiskNumber)" -OperationTimeoutSec 5)
  if ($discoSt.Count -eq 1) {
    $bus = switch ([int]$discoSt[0].BusType) { 17 { 'nvme' } 11 { 'sata' } 8 { 'raid' } default { $null } }
    $gen = $null; $carriles = $null
    if ($bus -eq 'nvme') {
      $pnp = (Get-CimInstance Win32_DiskDrive -Filter "Index=$([int]$pa.DiskNumber)" -Property PNPDeviceID -OperationTimeoutSec 5).PNPDeviceID
      $padre = if ($pnp) { (Get-Pnp $pnp 'DEVPKEY_Device_Parent')[0].Data }
      if ($padre) {
        $enlace = Get-Pnp $padre 'DEVPKEY_PciDevice_CurrentLinkSpeed', 'DEVPKEY_PciDevice_CurrentLinkWidth'
        if ($enlace.Count -eq 2 -and $enlace[0].Data -gt 0 -and $enlace[1].Data -gt 0) { $gen = [int]$enlace[0].Data; $carriles = [int]$enlace[1].Data }
      }
    }
    $discoInfo = [pscustomobject]@{ nombre = ([string]$discoSt[0].FriendlyName).Trim(); bus = $bus; gen = $gen; carriles = $carriles; unidades = 1 }
    $rc = @(Get-CimAssociatedInstance -InputObject $discoSt[0] -ResultClassName MSFT_StorageReliabilityCounter -OperationTimeoutSec 5)
    if ($rc.Count -eq 1 -and $rc[0].Temperature -gt 0 -and $rc[0].Temperature -lt 100) { $discoT = [int]$rc[0].Temperature }
  }
}
$temp = [pscustomobject]@{ cpu = $cpuT; cpu_fuente = $cpuF; disco = $discoT }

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
# El filtro (Get-Colgados) vive en colgados.ps1, que el recolector antepone; accion.sh usa el mismo.
$colgados = $null
try {
  $limite = (Get-Date).AddMinutes(-10)
  $procs = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name, SessionId, CreationDate -ErrorAction Stop)
  $colgados = [int]@(Get-Colgados -Procesos $procs -Limite $limite).Count
} catch {}

[pscustomobject]@{
  cpu        = if ($null -ne $cpuMedia) { [int]$cpuMedia } else { $null }
  cpu_nombre = if ($proc.Count -gt 0 -and $proc[0].Name) { ([string]$proc[0].Name).Trim() } else { $null }
  cpu_nucleos= if ($cpuNucleos -gt 0) { [int]$cpuNucleos } else { $null }
  cpu_hilos  = if ($cpuHilos -gt 0) { [int]$cpuHilos } else { $null }
  ram_tot    = if ($o) { Redondo ($o.TotalVisibleMemorySize / 1MB) } else { $null }
  ram_libre  = if ($o) { Redondo ($o.FreePhysicalMemory / 1MB) } else { $null }
  disco_tot  = if ($d -and $d.Size) { Redondo ($d.Size / 1GB) } else { $null }
  disco_libre= if ($d -and $d.Size) { Redondo ($d.FreeSpace / 1GB) } else { $null }
  encendido_s= if ($o) { [int]((Get-Date) - $o.LastBootUpTime).TotalSeconds } else { $null }
  disco_activo = $esActivo
  disco_lee  = $discoLee
  disco_esc  = $discoEsc
  disco_info = $discoInfo
  red_rx     = $rx
  red_tx     = $tx
  red_bw     = $bw
  gpu        = $gpu
  temp       = $temp
  salida     = $exit
  distro     = $Distro
  distro_activa = $activa
  ubuntu     = $wsl
  colgados   = $colgados
} | ConvertTo-Json -Compress
