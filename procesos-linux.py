#!/usr/bin/env python3
"""Sonda bajo demanda de procesos para Linux nativo y WSL2 (sin privilegios).

Solo lectura: nunca expone lineas de ordenes, variables de entorno, rutas ni IPs.
Mide CPU y E/S por proceso mediante dos lecturas de /proc separadas ~0,5 s,
RAM desde /proc/<pid>/status, VRAM/GPU via nvidia-smi o DRM fdinfo, y conexiones
TCP establecidas via ss (si esta disponible).
"""
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time

PROC = Path(os.environ.get("PANEL_PROC", "/proc"))
ORIGEN = sys.argv[1] if len(sys.argv) > 1 and sys.argv[1] in ("linux", "wsl") else "linux"
DISTRO = sys.argv[2] if len(sys.argv) > 2 and sys.argv[2] else None
CLK_TCK = os.sysconf("SC_CLK_TCK") if hasattr(os, "sysconf") else 100
try:
    CPU_LOGICAS = len(os.sched_getaffinity(0))
except (AttributeError, OSError):
    CPU_LOGICAS = os.cpu_count() or 1
CPU_LOGICAS = max(1, CPU_LOGICAS)


def leer_texto(ruta):
    try:
        return ruta.read_text(errors="replace")
    except OSError:
        return None


def leer_stat(pid_dir):
    txt = leer_texto(pid_dir / "stat")
    if not txt:
        return None
    i = txt.find("(")
    j = txt.rfind(")")
    if i < 0 or j <= i:
        return None
    nombre = txt[i + 1 : j].strip()
    rest = txt[j + 2 :].split()
    if len(rest) < 20:
        return None
    try:
        utime = int(rest[11])
        stime = int(rest[12])
        inicio = rest[19]
    except ValueError:
        return None
    return nombre, inicio, utime + stime


def leer_io(pid_dir):
    txt = leer_texto(pid_dir / "io")
    if not txt:
        return None
    r_b = w_b = None
    for linea in txt.splitlines():
        if linea.startswith("read_bytes:"):
            try:
                r_b = int(linea.split(":", 1)[1].strip())
            except ValueError:
                pass
        elif linea.startswith("write_bytes:"):
            try:
                w_b = int(linea.split(":", 1)[1].strip())
            except ValueError:
                pass
    if r_b is None or w_b is None:
        return None
    return r_b, w_b


def leer_ram(pid_dir):
    txt = leer_texto(pid_dir / "status")
    if not txt:
        return None, None
    rss = anon = None
    for linea in txt.splitlines():
        if linea.startswith("VmRSS:"):
            partes = linea.split()
            if len(partes) >= 2 and partes[1].isdigit():
                rss = int(partes[1]) * 1024
        elif linea.startswith("RssAnon:"):
            partes = linea.split()
            if len(partes) >= 2 and partes[1].isdigit():
                anon = int(partes[1]) * 1024
    return rss, anon


def muestra():
    datos = {}
    for entry in PROC.iterdir():
        if not entry.name.isdigit():
            continue
        pid = int(entry.name)
        st = leer_stat(entry)
        if st is None:
            continue
        io = leer_io(entry)
        datos[pid] = (st[0], st[1], st[2], io)
    return time.monotonic(), datos


def gpu_nvidia():
    nv = shutil.which("nvidia-smi")
    if not nv:
        return None, None
    vram = {}
    gpu_pct = {}
    hay_vram = False
    try:
        raw = subprocess.check_output(
            [nv, "--query-compute-apps=pid,used_gpu_memory", "--format=csv,noheader,nounits"],
            stderr=subprocess.DEVNULL, text=True, timeout=2.5,
        )
        hay_vram = True
        for linea in raw.splitlines():
            partes = [p.strip() for p in linea.split(",")]
            if len(partes) >= 2 and partes[0].isdigit():
                try:
                    mb = float(partes[1])
                except ValueError:
                    continue
                pid = int(partes[0])
                vram[pid] = vram.get(pid, 0) + round(mb * 1024 * 1024)
    except (OSError, subprocess.SubprocessError):
        return None, None
    if ORIGEN != "wsl":
        try:
            raw_p = subprocess.check_output(
                [nv, "pmon", "-c", "1", "-s", "um"],
                stderr=subprocess.DEVNULL, text=True, timeout=2.5,
            )
            for linea in raw_p.splitlines():
                s = linea.strip()
                if not s or s.startswith("#"):
                    continue
                cols = s.split()
                if len(cols) >= 4 and cols[1].isdigit():
                    pid = int(cols[1])
                    if cols[3].isdigit():
                        v = float(cols[3])
                        gpu_pct[pid] = max(gpu_pct.get(pid, 0.0), v)
        except (OSError, subprocess.SubprocessError):
            pass
    return (vram if hay_vram else None), (gpu_pct if gpu_pct else None)


def gpu_drm_fdinfo(pids):
    """Fallback DRM fdinfo (AMD/Intel): drm-resident-vram o drm-memory-vram sin duplicar cliente."""
    vram = {}
    encontrado = False
    for pid in pids:
        fdinfo_dir = PROC / str(pid) / "fdinfo"
        try:
            archivos = list(fdinfo_dir.iterdir())
        except OSError:
            continue
        vistos = set()
        total = 0
        for f in archivos:
            txt = leer_texto(f)
            if not txt or "drm-driver:" not in txt:
                continue
            cid = None
            val = None
            for linea in txt.splitlines():
                if linea.startswith("drm-client-id:"):
                    cid = linea.split(":", 1)[1].strip()
                elif linea.startswith("drm-resident-vram:") or (val is None and linea.startswith("drm-memory-vram:")):
                    m = re.search(r":\s*(\d+)\s*(KiB|MiB|GiB|B)?", linea)
                    if m:
                        n = int(m.group(1))
                        u = m.group(2) or "B"
                        mult = {"B": 1, "KiB": 1024, "MiB": 1024**2, "GiB": 1024**3}[u]
                        val = n * mult
            if val is not None:
                encontrado = True
                if cid is None or cid not in vistos:
                    if cid is not None:
                        vistos.add(cid)
                    total += val
        if total > 0:
            vram[pid] = total
    return vram if encontrado else None


def tcp_conexiones():
    ss = shutil.which("ss")
    if not ss:
        return None
    try:
        raw = subprocess.check_output(
            [ss, "-Htnp", "state", "established"],
            stderr=subprocess.DEVNULL, text=True, timeout=2.5,
        )
    except (OSError, subprocess.SubprocessError):
        return None
    conteo = {}
    for linea in raw.splitlines():
        pids_linea = set(int(x) for x in re.findall(r"pid=(\d+)", linea))
        for pid in pids_linea:
            conteo[pid] = conteo.get(pid, 0) + 1
    return conteo


def main():
    t1, m1 = muestra()
    vram_map, gpu_map = gpu_nvidia()
    vram_fuente = "nvml" if vram_map is not None else None
    tcp_map = tcp_conexiones()
    restante = 0.5 - (time.monotonic() - t1)
    if restante > 0.02:
        time.sleep(restante)
    t2, m2 = muestra()
    dt = max(0.05, t2 - t1)

    if vram_map is None and ORIGEN == "linux":
        drm = gpu_drm_fdinfo(m2.keys())
        if drm is not None:
            vram_map = drm
            vram_fuente = "drm_fdinfo"

    sin_io = 0
    procesos = []
    for pid, (nombre, inicio, ticks2, io2) in m2.items():
        if not nombre:
            continue
        cpu_pct = io_lee = io_esc = None
        if pid in m1:
            n1, ini1, ticks1, io1 = m1[pid]
            if n1 == nombre and ini1 == inicio:
                d_ticks = ticks2 - ticks1
                if d_ticks >= 0:
                    cpu_pct = round(min(100.0, 100.0 * (d_ticks / CLK_TCK) / (dt * CPU_LOGICAS)), 1)
                if io1 is not None and io2 is not None:
                    dr = io2[0] - io1[0]
                    dw = io2[1] - io1[1]
                    if dr >= 0:
                        io_lee = round(dr / dt)
                    if dw >= 0:
                        io_esc = round(dw / dt)
        if io2 is None:
            sin_io += 1
        rss, _anon = leer_ram(PROC / str(pid))
        try:
            uid_proc = (PROC / str(pid)).stat().st_uid
        except OSError:
            uid_proc = -1
        tcp_val = None
        if tcp_map is not None:
            if pid in tcp_map:
                tcp_val = tcp_map[pid]
            elif os.geteuid() == 0 or uid_proc == os.geteuid():
                tcp_val = 0
        procesos.append({
            "pid": pid,
            "inicio": inicio,
            "nombre": nombre,
            "cpu_pct": cpu_pct,
            "ram_bytes": rss,
            "vram_bytes": vram_map.get(pid) if vram_map is not None else None,
            "vram_compartida_bytes": None,
            "gpu_pct": round(gpu_map[pid], 1) if (gpu_map is not None and pid in gpu_map) else None,
            "io_lectura_bps": io_lee,
            "io_escritura_bps": io_esc,
            "tcp_establecidas": tcp_val,
        })

    parcial = sin_io > 0 or tcp_map is None
    res = {
        "ok": True,
        "version": 1,
        "origen": ORIGEN,
        "distro": DISTRO,
        "capturado": int(time.time()),
        "muestra_ms": int(round(dt * 1000)),
        "cpu_logicas": CPU_LOGICAS,
        "parcial": parcial,
        "sin_permiso_io": sin_io,
        "capacidades": {
            "cpu": True,
            "ram": "vm_rss",
            "vram": vram_fuente,
            "gpu": gpu_map is not None,
            "io": "proc_io",
            "red": "tcp_connections" if tcp_map is not None else None,
        },
        "procesos": procesos,
    }
    print(json.dumps(res, separators=(",", ":")))


if __name__ == "__main__":
    main()
