"""Lectura sin privilegios de un equipo Linux nativo para Agent Fleet Monitor."""
import json
import os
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
    disk = read(block / "stat").split()
    if len(disk) >= 10:
        values.update(disco_lee=int(disk[2])*512, disco_esc=int(disk[6])*512,
                      disco_activo=int(disk[9]))
    return time.monotonic(), values

def gpu():
    try:
        query = "name,utilization.gpu,memory.used,memory.total,temperature.gpu"
        raw = subprocess.check_output(["nvidia-smi", "--query-gpu="+query,
            "--format=csv,noheader,nounits"], stderr=subprocess.DEVNULL, text=True, timeout=3)
        name, load, used, total, temp = raw.splitlines()[0].split(", ")
        return dict(nombre=name, pct=int(load), vram_usada=round(float(used)/1024, 1),
                    vram_tot=round(float(total)/1024, 1), temp=int(temp), dedicada=True)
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

dev = os.stat("/").st_dev
block = Path(f"/sys/dev/block/{os.major(dev)}:{os.minor(dev)}")
paths = {}
result = dict(ubuntu=True, distro="Ubuntu", distro_activa="Ubuntu")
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
temps = {}
for sensor in Path("/sys/class/hwmon").glob("hwmon*"):
    kind, label = read(sensor/"name"), read(sensor/"temp1_label")
    raw = read(sensor/"temp1_input")
    if not raw.isdigit() or not 0 < int(raw) < 150000:
        continue
    c = round(int(raw)/1000, 1)
    if kind == "k10temp" and label == "Tctl":
        temps.update(cpu=c, cpu_fuente="k10temp Tctl")
    if kind == "nvme" and label == "Composite":
        temps["disco"] = max(c, temps.get("disco", 0))
result["temp"] = temps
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

