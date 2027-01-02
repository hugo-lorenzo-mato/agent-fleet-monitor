"""Lectura sin privilegios de un equipo Linux nativo para Agent Fleet Monitor."""
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import time

def read(path):
    try:
        return Path(path).read_text().strip()
    except OSError:
        return ""

def sample():
    cpu = list(map(int, read("/proc/stat").splitlines()[0].split()[1:9]))
    values = {"total": sum(cpu), "idle": cpu[3] + cpu[4]}
    for key, file in paths.items():
        value = read(file)
        if value.isdigit():
            values[key] = int(value)
    if block is not None:
        disk = read(block / "stat").split()
        if len(disk) >= 10:
            values.update(disco_lee=int(disk[2])*512, disco_esc=int(disk[6])*512,
                          disco_activo=int(disk[9]))
    return time.monotonic(), values

def flotante(texto):
    """Parsea un numero o devuelve None (nvidia-smi escribe [N/A] si falta)."""
    try:
        v = float(texto.strip())
        return v if v == v else None
    except (ValueError, AttributeError):
        return None

def vatios(texto):
    v = flotante(texto)
    return round(v) if v is not None else None

def margen_gpu(temp, gpu_id=None):
    """Grados hasta el maximo de trabajo: los controladores nuevos dan el margen y los antiguos el maximo."""
    if temp is None:
        return None
    try:
        cmd = ["nvidia-smi"] + (["-i", gpu_id] if gpu_id else []) + ["-q", "-d", "TEMPERATURE"]
        q = subprocess.check_output(cmd, stderr=subprocess.DEVNULL, text=True, timeout=3)
    except (OSError, subprocess.SubprocessError):
        return None
    if margen := re.search(r"GPU T\.Limit Temp\s*:\s*(-?\d+)", q):
        return int(margen[1])
    tope = re.search(r"GPU Max Operating Temp\s*:\s*(\d+)", q)
    return int(tope[1]) - round(temp) if tope else None

def gpu():
    try:
        query = "uuid,name,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw,power.max_limit"
        raw = subprocess.check_output(["nvidia-smi", "--query-gpu="+query,
            "--format=csv,noheader,nounits"], stderr=subprocess.DEVNULL, text=True, timeout=3)
        line = next((l for l in raw.splitlines() if l.strip()), "")
        parts = [p.strip() for p in line.split(",")]
        if len(parts) < 8:
            return None
        gid, name, load_s, used_s, total_s, temp_s, power_s, power_max_s = parts[:8]
        load = flotante(load_s)
        used = flotante(used_s)
        total = flotante(total_s)
        temp = flotante(temp_s)
        if load is None and used is None and total is None and temp is None:
            return None
        return dict(
            nombre=name or None,
            pct=round(load) if load is not None else None,
            vram_usada=round(used / 1024, 3) if used is not None else None,
            vram_tot=round(total / 1024, 3) if total is not None else None,
            temp=round(temp) if temp is not None else None,
            temp_margen=margen_gpu(temp, gid or None),
            vatios=vatios(power_s),
            vatios_max=vatios(power_max_s),
            dedicada=True,
        )
    except (OSError, ValueError, IndexError, subprocess.SubprocessError):
        return None

def procesador():
    """Modelo, núcleos físicos e hilos en línea según /proc/cpuinfo."""
    cpus = [dict((k.strip(), v.strip()) for k, _, v in (s.partition(":") for s in b.splitlines()))
            for b in read("/proc/cpuinfo").split("\n\n")]
    cpus = [c for c in cpus if "processor" in c]
    nucleos = {(c["physical id"], c["core id"]) for c in cpus if "physical id" in c and "core id" in c}
    return dict(cpu_nombre=(cpus[0].get("model name") if cpus else None) or None,
                cpu_nucleos=len(nucleos) or None, cpu_hilos=len(cpus) or None)

def discos(bloque):
    """Discos físicos bajo un dispositivo de bloque (particiones, RAID por software o LVM)."""
    bloque = bloque.resolve()
    if (bloque/"partition").exists():
        bloque = bloque.parent
    miembros = sorted((bloque/"slaves").glob("*"))
    return {d for m in miembros for d in discos(m)} if miembros else {bloque}

def info_disco(bloque):
    """Modelo y conexión del disco de /. Con varios, la conexión más lenta."""
    fisicos = sorted(d for d in discos(bloque) if (d/"device").exists())
    if not fisicos:
        return None
    modelos = [read(d/"device/model") for d in fisicos]
    nombres = [f"{modelos.count(m)} × {m}" if modelos.count(m) > 1 else m for m in dict.fromkeys(modelos) if m]
    info = dict(nombre=" + ".join(nombres) or None, bus=None, gen=None, carriles=None, unidades=len(fisicos))
    if all(d.name.startswith("nvme") for d in fisicos):
        info["bus"] = "nvme"
        gts = {"2.5": 1, "5.0": 2, "8.0": 3, "16.0": 4, "32.0": 5, "64.0": 6}
        enlaces = [(gts.get(read(d/"device/device/current_link_speed").split(" ")[0]),
                    read(d/"device/device/current_link_width")) for d in fisicos]
        if all(g and c.isdigit() and int(c) > 0 for g, c in enlaces):
            info["gen"], info["carriles"] = min(((g, int(c)) for g, c in enlaces), key=lambda e: 2**e[0]*e[1])
    elif all("/ata" in str(d) for d in fisicos):
        info["bus"] = "sata"
    return info

def bloque_raiz():
    """Dispositivo de bloque de /: directo por st_dev o por /proc/self/mountinfo si st_dev es anonimo (p. ej. Btrfs)."""
    dev = os.stat("/").st_dev
    if os.major(dev) > 0:
        b = Path(f"/sys/dev/block/{os.major(dev)}:{os.minor(dev)}")
        if b.exists():
            return b
    for line in read("/proc/self/mountinfo").splitlines():
        partes = line.split(" - ", 1)
        if len(partes) != 2:
            continue
        izq = partes[0].split()
        if len(izq) >= 5 and izq[4] == "/":
            der = partes[1].split()
            if len(der) >= 2 and der[1].startswith("/dev/"):
                try:
                    st = os.stat(der[1])
                    if os.major(st.st_rdev) > 0:
                        b = Path(f"/sys/dev/block/{os.major(st.st_rdev)}:{os.minor(st.st_rdev)}")
                        if b.exists():
                            return b
                except OSError:
                    pass
    return None

def salida_tailscale():
    """Nodo de salida de Tailscale si esta instalado; (salida, conocida)."""
    ts = shutil.which("tailscale")
    if not ts:
        return None, False
    try:
        raw = subprocess.check_output([ts, "status", "--json"], stderr=subprocess.DEVNULL, text=True, timeout=3)
        st = json.loads(raw)
        ex = st.get("ExitNodeStatus")
        if not ex:
            return None, True
        eid = ex.get("ID")
        for peer in (st.get("Peer") or {}).values():
            if peer.get("ID") == eid:
                return peer.get("HostName") or (ex.get("TailscaleIPs") or [None])[0], True
        return (ex.get("TailscaleIPs") or [None])[0], True
    except (OSError, ValueError, subprocess.SubprocessError):
        return None, False

def temperaturas(block):
    """Temperaturas fiables en Linux: k10temp (Tdie > Tctl), zenpower, coretemp (Package id),
    y temperatura de disco asociada a los discos fisicos de / (NVMe o drivetemp)."""
    temps = {}
    cpu_k10_tctl = None
    cpu_coretemp = []
    for sensor in Path("/sys/class/hwmon").glob("hwmon*"):
        kind = read(sensor / "name")
        for inp in sorted(sensor.glob("temp*_input")):
            raw = read(inp)
            if not raw.isdigit() or not 0 < int(raw) < 150000:
                continue
            c = round(int(raw) / 1000, 1)
            pref = inp.name[:-6]
            label = read(sensor / f"{pref}_label")
            if kind in ("k10temp", "zenpower"):
                if label == "Tdie":
                    temps.update(cpu=c, cpu_fuente=f"{kind} Tdie")
                elif label == "Tctl" and cpu_k10_tctl is None:
                    cpu_k10_tctl = (c, f"{kind} Tctl")
            elif kind == "coretemp" and label.startswith("Package id"):
                cpu_coretemp.append(c)
    if "cpu" not in temps:
        if cpu_k10_tctl is not None:
            temps.update(cpu=cpu_k10_tctl[0], cpu_fuente=cpu_k10_tctl[1])
        elif cpu_coretemp:
            temps.update(cpu=max(cpu_coretemp), cpu_fuente="coretemp")
    # Temperatura del disco fisico de / primero (asociacion exacta); respaldo solo si no hay bloque.
    fisicos = sorted(d for d in discos(block) if (d / "device").exists()) if block else []
    disco_t = []
    for d in fisicos:
        for hw in list((d / "device").glob("hwmon/hwmon*")) + list((d / "device/hwmon*").glob("*")):
            inp = hw / "temp1_input" if (hw / "temp1_input").exists() else None
            if inp:
                raw = read(inp)
                if raw.isdigit() and 0 < int(raw) < 100000:
                    disco_t.append(round(int(raw) / 1000, 1))
    if disco_t:
        temps["disco"] = max(disco_t)
    elif not fisicos:
        # Sin discos fisicos resueltos, buscamos drivetemp/nvme globales marcando ambito global.
        glob = []
        for sensor in Path("/sys/class/hwmon").glob("hwmon*"):
            kind = read(sensor / "name")
            if kind in ("nvme", "drivetemp"):
                raw = read(sensor / "temp1_input")
                if raw.isdigit() and 0 < int(raw) < 100000:
                    glob.append(round(int(raw) / 1000, 1))
        if glob:
            temps["disco"] = max(glob)
            temps["disco_ambito"] = "global"
    return temps

dev = os.stat("/").st_dev
block = bloque_raiz()
paths = {}
result = dict(ubuntu=True, distro="Linux", distro_activa="Linux", disco_es_ambito="sistema" if block else None, red_ambito="unica")
for line in read("/proc/net/route").splitlines()[1:]:
    fields = line.split()
    if len(fields) > 2 and fields[1] == "00000000":
        net = Path("/sys/class/net") / fields[0]
        paths = {"red_rx": net/"statistics/rx_bytes", "red_tx": net/"statistics/tx_bytes"}
        speed = read(net/"speed")
        if speed.isdigit() and int(speed) > 0:
            result["red_bw"] = int(speed) * 1000000
        break
start, a = sample()
result["gpu"] = gpu()
salida, salida_ok = salida_tailscale()
result["salida"] = salida
result["salida_conocida"] = salida_ok
result["temp"] = temperaturas(block)
result["disco_info"] = info_disco(block) if block else None
result.update(procesador())
mem = {s.split(":")[0]: int(s.split()[1]) for s in read("/proc/meminfo").splitlines()}
disk = shutil.disk_usage("/")
result.update(ram_tot=mem["MemTotal"]/1048576, ram_libre=mem["MemAvailable"]/1048576,
              disco_tot=disk.total/2**30, disco_libre=disk.free/2**30,
              encendido_s=int(float(read("/proc/uptime").split()[0])))
time.sleep(max(0, 0.6 - (time.monotonic()-start)))
end, b = sample()
if b["total"] > a["total"]:
    result["cpu"] = round(100*(1-(b["idle"]-a["idle"])/(b["total"]-a["total"])), 1)
for k in ("red_rx","red_tx","disco_lee","disco_esc","disco_activo"):
    if k in a and k in b and b[k] >= a[k]:
        rate = (b[k]-a[k])/(end-start)
        result[k] = min(100, round(rate/10, 1)) if k == "disco_activo" else round(rate)
print(json.dumps(result, separators=(",",":")))

