using System.Text.Json;
using System.Text.Json.Serialization;

namespace PanelEquipos;

/// Columna de ordenacion del inspector de procesos.
public enum OrdenProcesos { Cpu, Ram, Vram, Gpu, Io, Tcp, Nombre, Pid }

/// Clave unica de una instantanea en memoria (equipo + ambito + distro efectiva).
public readonly record struct ClaveInstantanea(string Equipo, string Origen, string Distro)
{
    public static ClaveInstantanea De(string equipo, string origen, string? distro = null) =>
        new(equipo.Trim().ToLowerInvariant(), origen.Trim().ToLowerInvariant(), (distro ?? "").Trim().ToLowerInvariant());
}

/// Instantanea de procesos devuelta bajo demanda por procesos.sh.
public sealed class InstantaneaProcesos
{
    List<ProcesoInfo> _procesos = new();

    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("codigo")] public string? Codigo { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("equipo")] public string Equipo { get; set; } = "";
    /// "windows", "wsl" o "linux".
    [JsonPropertyName("origen")] public string Origen { get; set; } = "";
    [JsonPropertyName("distro")] public string? Distro { get; set; }
    [JsonPropertyName("capturado")] public long Capturado { get; set; }
    [JsonPropertyName("muestra_ms")] public int MuestraMs { get; set; }
    [JsonPropertyName("cpu_logicas")] public int CpuLogicas { get; set; }
    [JsonPropertyName("parcial")] public bool Parcial { get; set; }
    [JsonPropertyName("sin_permiso_io")] public int SinPermisoIo { get; set; }
    [JsonPropertyName("capacidades"), JsonConverter(typeof(ObjetoTolerante<CapacidadesProcesos>))]
    public CapacidadesProcesos? Capacidades { get; set; }
    [JsonPropertyName("procesos"), JsonConverter(typeof(ListaTolerante<ProcesoInfo>))]
    public List<ProcesoInfo> Procesos { get => _procesos; set => _procesos = value ?? new(); }

    public static InstantaneaProcesos? Leer(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        return JsonSerializer.Deserialize<InstantaneaProcesos>(json, Json.Opciones);
    }

    [JsonIgnore] public ClaveInstantanea Clave => ClaveInstantanea.De(Equipo, Origen, Distro);
}

public sealed class CapacidadesProcesos
{
    [JsonPropertyName("cpu")] public bool Cpu { get; set; }
    /// "working_set_private", "working_set" o "vm_rss".
    [JsonPropertyName("ram")] public string? Ram { get; set; }
    /// "wddm", "nvml", "drm_fdinfo" o null.
    [JsonPropertyName("vram")] public string? Vram { get; set; }
    [JsonPropertyName("gpu")] public bool Gpu { get; set; }
    /// "process_total" (Windows: ficheros, red y dispositivos) o "proc_io" (Linux: disco /proc/pid/io).
    [JsonPropertyName("io")] public string? Io { get; set; }
    /// "tcp_connections" o null.
    [JsonPropertyName("red")] public string? Red { get; set; }
}

public sealed class ProcesoInfo
{
    [JsonPropertyName("pid")] public int Pid { get; set; }
    [JsonPropertyName("inicio")] public string Inicio { get; set; } = "";
    [JsonPropertyName("nombre")] public string Nombre { get; set; } = "";
    [JsonPropertyName("cpu_pct")] public double? CpuPct { get; set; }
    [JsonPropertyName("ram_bytes")] public long? RamBytes { get; set; }
    [JsonPropertyName("vram_bytes")] public long? VramBytes { get; set; }
    [JsonPropertyName("vram_compartida_bytes")] public long? VramCompartidaBytes { get; set; }
    [JsonPropertyName("gpu_pct")] public double? GpuPct { get; set; }
    [JsonPropertyName("io_lectura_bps")] public long? IoLecturaBps { get; set; }
    [JsonPropertyName("io_escritura_bps")] public long? IoEscrituraBps { get; set; }
    [JsonPropertyName("tcp_establecidas")] public int? TcpEstablecidas { get; set; }

    /// Suma de E/S si al menos una direccion tiene lectura valida; null si ambas faltan.
    [JsonIgnore] public long? IoTotalBps =>
        IoLecturaBps is null && IoEscrituraBps is null ? null : (IoLecturaBps ?? 0) + (IoEscrituraBps ?? 0);

    /// Identidad estable del proceso dentro de un equipo y ambito.
    [JsonIgnore] public string Identidad => $"{Pid}|{Inicio}|{Nombre}";
}
