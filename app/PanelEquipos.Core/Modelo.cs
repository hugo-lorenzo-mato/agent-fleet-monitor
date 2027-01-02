using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PanelEquipos;

// Forma del JSON que escribe recolector.sh (ver ese fichero). La lectura es
// tolerante: un null o un numero en texto donde se espera un numero no rompe
// la deserializacion (se toma 0 en enteros de contadores y null en metricas).

public sealed class Estado
{
    List<Equipo> _equipos = new();

    [JsonPropertyName("generado")] public long Generado { get; set; }
    [JsonPropertyName("equipos")] public List<Equipo> Equipos { get => _equipos; set => _equipos = value ?? new(); }

    /// Lee el JSON del recolector. Devuelve null si el texto no es un objeto.
    public static Estado? Leer(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        var e = JsonSerializer.Deserialize<Estado>(json, Json.Opciones);
        if (e is null) return null;
        e.Equipos.RemoveAll(q => q is null);
        return e;
    }

    public string Escribir() => JsonSerializer.Serialize(this, Json.Opciones);
}

public sealed class Equipo
{
    [JsonPropertyName("nombre")] public string Nombre { get; set; } = "";
    [JsonPropertyName("acceso")] public string Acceso { get; set; } = "";
    [JsonPropertyName("ssh_alias")] public string? SshAlias { get; set; }
    /// "windows" (por defecto) o "linux" (Linux nativo sin WSL ni PowerShell).
    [JsonPropertyName("sistema")] public string? Sistema { get; set; }
    [JsonPropertyName("distro")] public string? Distro { get; set; }
    /// "ok", "fallo" (se intento y no respondio) u "omitida" (desconectado o sin acceso).
    [JsonPropertyName("sonda")] public string? Sonda { get; set; }
    [JsonPropertyName("tailscale")] public Tailscale? Tailscale { get; set; }
    [JsonPropertyName("recursos")] public Recursos? Recursos { get; set; }
    [JsonPropertyName("ubuntu_activo")] public bool? UbuntuActivo { get; set; }
    [JsonPropertyName("lectura")] public long? Lectura { get; set; }
    [JsonPropertyName("lectura_actual")] public bool? LecturaActual { get; set; }
    [JsonPropertyName("sesiones")] public Sesiones? Sesiones { get; set; }
    [JsonPropertyName("antigravity"), JsonConverter(typeof(ObjetoTolerante<CuentaAntigravity>))] public CuentaAntigravity? Antigravity { get; set; }
    [JsonPropertyName("claude")] public CuentaClaude? Claude { get; set; }
    [JsonPropertyName("codex")] public CuentaCodex? Codex { get; set; }
    /// <summary>Sesiones de tmux en su Ubuntu (y en un socket alternativo).</summary>
    [JsonPropertyName("tmux"), JsonConverter(typeof(ObjetoTolerante<Tmux>))] public Tmux? Tmux { get; set; }
    /// <summary>true si casa algun proceso con el patron «midiendo» de equipos.json; null sin patron.</summary>
    [JsonPropertyName("midiendo")] public bool? Midiendo { get; set; }
    /// <summary>Fichero de pendientes de la mision leido en su Ubuntu (opcional).</summary>
    [JsonPropertyName("pendientes"), JsonConverter(typeof(ObjetoTolerante<FuentePendientes>))] public FuentePendientes? Pendientes { get; set; }

    [JsonIgnore] public bool EsLinux => string.Equals(Sistema, "linux", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool TieneAntigravity => Antigravity?.Instalado == true || (Sesiones?.Agy ?? 0) > 0 || (Sesiones?.AgyProcesos ?? 0) > 0;
    [JsonIgnore] public bool TieneAgentes =>
        Claude != null || Codex != null || TieneAntigravity
        || (Sesiones?.Claude ?? 0) > 0 || (Sesiones?.ClaudeProcesos ?? 0) > 0
        || (Sesiones?.Codex ?? 0) > 0 || (Sesiones?.CodexProcesos ?? 0) > 0;
    /// True cuando llegaron recursos pero faltan metricas basicas (CPU, RAM o disco).
    [JsonIgnore] public bool DatosParciales =>
        Recursos is { } r && (r.Cpu is null || r.RamPct is null || r.DiscoPct is null);
    /// Midiendo segun la lectura de AHORA (una lectura en cache no cuenta).
    [JsonIgnore] public bool MidiendoAhora => Midiendo == true && LecturaActual == true;
    [JsonIgnore] public int SesionesTmux => Tmux?.Ubuntu ?? 0;
    /// La sonda de Windows por SSH no respondio y tampoco hubo lectura de WSL aunque Tailscale lo ve en linea.
    [JsonIgnore] public bool SshFallando => Acceso == "ssh" && Recursos == null && LecturaActual != true && Tailscale?.Online == true && Sonda != "omitida";
}

public sealed class Tailscale
{
    [JsonPropertyName("online")] public bool Online { get; set; }
    [JsonPropertyName("propio")] public bool Propio { get; set; }
    [JsonPropertyName("ip")] public string? Ip { get; set; }
    [JsonPropertyName("direccion")] public string? Direccion { get; set; }
    [JsonPropertyName("rele")] public string? Rele { get; set; }
    [JsonPropertyName("visto")] public string? Visto { get; set; }

    /// Ultima vez visto (epoch) si Tailscale lo informa con una fecha real.
    [JsonIgnore]
    public long? VistoEpoch =>
        Visto is string v && DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) && t.Year > 2000
            ? t.ToUnixTimeSeconds() : null;
}

public sealed class Recursos
{
    [JsonPropertyName("cpu")] public double? Cpu { get; set; }
    /// <summary>Modelo tal como lo da el sistema (ver <see cref="Texto.CpuCorta"/>), núcleos físicos e hilos.</summary>
    [JsonPropertyName("cpu_nombre")] public string? CpuNombre { get; set; }
    [JsonPropertyName("cpu_nucleos")] public int? CpuNucleos { get; set; }
    [JsonPropertyName("cpu_hilos")] public int? CpuHilos { get; set; }
    [JsonPropertyName("ram_tot")] public double? RamTot { get; set; }
    [JsonPropertyName("ram_libre")] public double? RamLibre { get; set; }
    [JsonPropertyName("disco_tot")] public double? DiscoTot { get; set; }
    [JsonPropertyName("disco_libre")] public double? DiscoLibre { get; set; }
    [JsonPropertyName("encendido_s")] public long? EncendidoS { get; set; }
    [JsonPropertyName("disco_activo")] public double? DiscoActivo { get; set; }
    [JsonPropertyName("disco_lee")] public long? DiscoLee { get; set; }
    [JsonPropertyName("disco_esc")] public long? DiscoEsc { get; set; }
    /// "sistema" (disco fisico que contiene C: o /) o "global" (_Total).
    [JsonPropertyName("disco_es_ambito")] public string? DiscoEsAmbito { get; set; }
    [JsonPropertyName("disco_info"), JsonConverter(typeof(ObjetoTolerante<DiscoInfo>))] public DiscoInfo? DiscoInfo { get; set; }
    [JsonPropertyName("red_rx")] public long? RedRx { get; set; }
    [JsonPropertyName("red_tx")] public long? RedTx { get; set; }
    /// <summary>Velocidad del enlace de red en bits/s (con Wi-Fi, la negociada en ese momento).</summary>
    [JsonPropertyName("red_bw")] public long? RedBw { get; set; }
    /// "unica" (una sola interfaz activa) o "varias" (trafico agregado de varias NIC).
    [JsonPropertyName("red_ambito")] public string? RedAmbito { get; set; }
    [JsonPropertyName("gpu")] public Gpu? Gpu { get; set; }
    /// <summary>Temperaturas de procesador y disco (solo de fuentes comprobadas; null si no hay).</summary>
    [JsonPropertyName("temp"), JsonConverter(typeof(ObjetoTolerante<Temperaturas>))] public Temperaturas? Temp { get; set; }
    [JsonPropertyName("salida")] public string? Salida { get; set; }
    /// true si la sonda pudo consultar Tailscale (null = desconocido / sonda antigua).
    [JsonPropertyName("salida_conocida")] public bool? SalidaConocida { get; set; }
    [JsonPropertyName("distro")] public string? Distro { get; set; }
    [JsonPropertyName("ubuntu")] public bool? Ubuntu { get; set; }
    /// <summary>Distro de WSL que la sonda encontró en marcha (puede diferir de <see cref="Distro"/>).</summary>
    [JsonPropertyName("distro_activa")] public string? DistroActiva { get; set; }
    /// <summary>powershell.exe colgados en la sesión 0 de Windows (sondas SSH cortadas).</summary>
    [JsonPropertyName("colgados")] public int? Colgados { get; set; }

    /// Sin total o sin libre no hay porcentaje (nunca un 0 % inventado).
    [JsonIgnore] public double? RamPct => RamTot is > 0 && RamLibre is double l ? (RamTot.Value - l) / RamTot.Value * 100 : null;
    [JsonIgnore] public double? RamUsada => RamTot is double t && RamLibre is double l ? t - l : null;
    [JsonIgnore] public double? DiscoPct => DiscoTot is > 0 && DiscoLibre is double l ? (DiscoTot.Value - l) / DiscoTot.Value * 100 : null;
    [JsonIgnore] public double? DiscoLibrePct => DiscoTot is > 0 && DiscoLibre is double l ? l / DiscoTot.Value * 100 : null;
}

public sealed class Sesiones
{
    [JsonPropertyName("claude")] public int Claude { get; set; }
    [JsonPropertyName("codex")] public int Codex { get; set; }
    [JsonPropertyName("agy")] public int Agy { get; set; }
    [JsonPropertyName("claude_activas")] public int ClaudeActivas { get; set; }
    [JsonPropertyName("claude_agentes")] public int ClaudeAgentes { get; set; }
    [JsonPropertyName("claude_procesos")] public int? ClaudeProcesos { get; set; }
    [JsonPropertyName("claude_workers")] public int ClaudeWorkers { get; set; }
    [JsonPropertyName("codex_activas")] public int CodexActivas { get; set; }
    [JsonPropertyName("codex_agentes")] public int CodexAgentes { get; set; }
    [JsonPropertyName("codex_procesos")] public int? CodexProcesos { get; set; }
    [JsonPropertyName("codex_workers")] public int CodexWorkers { get; set; }
    [JsonPropertyName("agy_activas")] public int AgyActivas { get; set; }
    [JsonPropertyName("agy_agentes")] public int AgyAgentes { get; set; }
    [JsonPropertyName("agy_procesos")] public int? AgyProcesos { get; set; }
    [JsonPropertyName("agy_workers")] public int AgyWorkers { get; set; }
    /// <summary>Sesiones en espera sin actividad desde hace mas de 24 h y antiguedad de la mas vieja (s).</summary>
    [JsonPropertyName("claude_olvidadas")] public int ClaudeOlvidadas { get; set; }
    [JsonPropertyName("claude_olvidada_s")] public long ClaudeOlvidadaS { get; set; }
    [JsonPropertyName("codex_olvidadas")] public int CodexOlvidadas { get; set; }
    [JsonPropertyName("codex_olvidada_s")] public long CodexOlvidadaS { get; set; }
    [JsonPropertyName("agy_olvidadas")] public int AgyOlvidadas { get; set; }
    [JsonPropertyName("agy_olvidada_s")] public long AgyOlvidadaS { get; set; }

    /// Total de procesos de cada agente: respeta el valor real incluso si es menor que
    /// el numero de sesiones (p. ej. un unico codex app-server con varias sesiones), y
    /// solo recurre a las sesiones cuando el campo falta en JSON antiguos.
    [JsonIgnore] public int ClaudeProcesosEfectivos => ClaudeProcesos ?? Claude;
    [JsonIgnore] public int CodexProcesosEfectivos => CodexProcesos ?? Codex;
    [JsonIgnore] public int AgyProcesosEfectivos => AgyProcesos ?? Agy;
}

public sealed class CuentaAntigravity
{
    [JsonPropertyName("instalado")] public bool Instalado { get; set; }
    /// false cuando hay sesiones agy pero no se pudo leer conversation_summaries.db (actividad desconocida).
    [JsonPropertyName("actividad")] public bool? Actividad { get; set; }
}

public sealed class Tmux
{
    [JsonPropertyName("ubuntu")] public int Ubuntu { get; set; }
    [JsonPropertyName("windows")] public int Windows { get; set; }
}

public sealed class Ventana
{
    long? _reset, _at;
    [JsonPropertyName("pct")] public double? Pct { get; set; }
    [JsonPropertyName("reset")] public long? Reset { get => _reset; set => _reset = Epoch.Normalizar(value); }
    [JsonPropertyName("at")] public long? At { get => _at; set => _at = Epoch.Normalizar(value); }
    [JsonPropertyName("fuente")] public string? Fuente { get; set; }
    [JsonPropertyName("ventana_min")] public int? VentanaMin { get; set; }
    /// Marca del recolector: el reinicio previsto ya paso (se conservan pct y reset).
    [JsonPropertyName("reinicio_cumplido")] public bool ReinicioCumplido { get; set; }
    /// Marca de versiones anteriores del recolector (pct ya puesto a 0).
    [JsonPropertyName("reiniciado")] public bool Reiniciado { get; set; }
}

public sealed class LimiteModelo
{
    long? _reset, _at;
    [JsonPropertyName("nombre")] public string Nombre { get; set; } = "";
    [JsonPropertyName("pct")] public double? Pct { get; set; }
    [JsonPropertyName("reset")] public long? Reset { get => _reset; set => _reset = Epoch.Normalizar(value); }
    [JsonPropertyName("at")] public long? At { get => _at; set => _at = Epoch.Normalizar(value); }
    [JsonPropertyName("reinicio_cumplido")] public bool ReinicioCumplido { get; set; }
    [JsonPropertyName("reiniciado")] public bool Reiniciado { get; set; }

    public Ventana ComoVentana() => new()
    {
        Pct = Pct, Reset = Reset, At = At, Fuente = "copia", ReinicioCumplido = ReinicioCumplido, Reiniciado = Reiniciado,
    };
}

public sealed class CuentaClaude
{
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("plan")] public string? Plan { get; set; }
    [JsonPropertyName("semanal")] public Ventana? Semanal { get; set; }
    [JsonPropertyName("cinco")] public Ventana? Cinco { get; set; }
    [JsonPropertyName("modelos")] public List<LimiteModelo>? Modelos { get; set; }
}

public sealed class CuentaCodex
{
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("plan")] public string? Plan { get; set; }
    [JsonPropertyName("semanal")] public Ventana? Semanal { get; set; }
    [JsonPropertyName("cinco")] public Ventana? Cinco { get; set; }
}

public sealed class Gpu
{
    [JsonPropertyName("nombre")] public string? Nombre { get; set; }
    [JsonPropertyName("pct")] public double? Pct { get; set; }
    [JsonPropertyName("vram_usada")] public double? VramUsada { get; set; }
    [JsonPropertyName("vram_tot")] public double? VramTot { get; set; }
    [JsonPropertyName("temp")] public double? Temp { get; set; }
    /// <summary>Grados que faltan para la temperatura maxima de trabajo, vatios y tope de vatios de la tarjeta.</summary>
    [JsonPropertyName("temp_margen")] public double? TempMargen { get; set; }
    [JsonPropertyName("vatios")] public double? Vatios { get; set; }
    [JsonPropertyName("vatios_max")] public double? VatiosMax { get; set; }
    /// La sonda lo dice explicitamente (NVIDIA: true; contador 3D generico: false).
    [JsonPropertyName("dedicada")] public bool? Dedicada { get; set; }

    [JsonIgnore] public double? VramPct => VramUsada is double u && VramTot is double t && t > 0 ? u / t * 100 : null;
    /// Sin dato explicito, solo cuenta como dedicada si tiene VRAM o temperatura
    /// (el uso > 0 de una integrada no la convierte en dedicada).
    [JsonIgnore] public bool EsDedicada => Dedicada ?? (VramTot is > 0 || Temp != null);
}

/// Modelo y conexion del disco del sistema (ver <see cref="Texto.ConexionDisco"/>).
public sealed class DiscoInfo
{
    [JsonPropertyName("nombre")] public string? Nombre { get; set; }
    /// "nvme", "sata", "raid" (volumen del controlador) o null.
    [JsonPropertyName("bus")] public string? Bus { get; set; }
    /// Generacion y carriles PCIe con los que esta conectado ahora.
    [JsonPropertyName("gen")] public int? Gen { get; set; }
    [JsonPropertyName("carriles")] public int? Carriles { get; set; }
    /// Discos fisicos que lo forman (RAID por software de Linux).
    [JsonPropertyName("unidades")] public int? Unidades { get; set; }
}

/// Temperaturas que la sonda considera fiables (ver recursos.ps1): el procesador
/// por el sensor del fabricante o una zona ACPI comprobada a mano, y el disco de
/// C: por SMART. Lo que no se puede leer con garantias llega como null.
public sealed class Temperaturas
{
    [JsonPropertyName("cpu")] public double? Cpu { get; set; }
    /// "hp" (BIOS de HP), "asus" (ATKACPI), "k10temp Tdie", "coretemp" o "zona".
    [JsonPropertyName("cpu_fuente")] public string? CpuFuente { get; set; }
    [JsonPropertyName("disco")] public double? Disco { get; set; }
    /// "global" cuando no se pudo asociar al disco fisico del sistema.
    [JsonPropertyName("disco_ambito")] public string? DiscoAmbito { get; set; }
}

/// Epochs: algunos origenes dan milisegundos; se normalizan a segundos.
public static class Epoch
{
    public static long? Normalizar(long? v) => v is long x && x > 100_000_000_000 ? x / 1000 : v;
}

/// Objeto opcional tolerante: si el JSON trae otra cosa (texto, numero, lista),
/// la propiedad queda en null en lugar de invalidar el estado entero.
public sealed class ObjetoTolerante<T> : JsonConverter<T?> where T : class
{
    public override bool HandleNull => true;
    public override T? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.TokenType != JsonTokenType.StartObject) { r.Skip(); return null; }
        return JsonSerializer.Deserialize<T>(ref r, o);
    }
    public override void Write(Utf8JsonWriter w, T? v, JsonSerializerOptions o)
    {
        if (v is null) w.WriteNullValue(); else JsonSerializer.Serialize(w, v, o);
    }
}

/// Lista tolerante: cualquier cosa que no sea una lista da una lista vacia y
/// los elementos que no son objetos se descartan.
public sealed class ListaTolerante<T> : JsonConverter<List<T>> where T : class
{
    public override bool HandleNull => true;
    public override List<T> Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var l = new List<T>();
        if (r.TokenType != JsonTokenType.StartArray) { r.Skip(); return l; }
        while (r.Read() && r.TokenType != JsonTokenType.EndArray)
        {
            if (r.TokenType == JsonTokenType.StartObject && JsonSerializer.Deserialize<T>(ref r, o) is T x) l.Add(x);
            else r.Skip();
        }
        return l;
    }
    public override void Write(Utf8JsonWriter w, List<T> v, JsonSerializerOptions o) => JsonSerializer.Serialize(w, v, o);
}

/// Opciones JSON comunes (lectura tolerante).
public static class Json
{
    public static readonly JsonSerializerOptions Opciones = Crear();

    static JsonSerializerOptions Crear()
    {
        var o = new JsonSerializerOptions
        {
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        // Anulables primero: null -> null (una metrica ausente nunca se convierte en 0).
        o.Converters.Add(new Anulable<int>(new EnteroTolerante()));
        o.Converters.Add(new Anulable<long>(new LargoTolerante()));
        o.Converters.Add(new Anulable<double>(new DobleTolerante()));
        o.Converters.Add(new Anulable<bool>(new LogicoTolerante()));
        o.Converters.Add(new EnteroTolerante());
        o.Converters.Add(new LargoTolerante());
        o.Converters.Add(new DobleTolerante());
        o.Converters.Add(new LogicoTolerante());
        o.Converters.Add(new TextoTolerante());
        return o;
    }

    static bool LeerNumero(ref Utf8JsonReader r, out double v)
    {
        v = 0;
        switch (r.TokenType)
        {
            case JsonTokenType.Number: return r.TryGetDouble(out v);
            case JsonTokenType.String:
                return double.TryParse(r.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            case JsonTokenType.True: v = 1; return true;
            case JsonTokenType.StartObject or JsonTokenType.StartArray: r.Skip(); return false;
            default: return false;
        }
    }

    sealed class Anulable<T>(JsonConverter<T> interno) : JsonConverter<T?> where T : struct
    {
        public override bool HandleNull => true;
        public override T? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            if (r.TokenType == JsonTokenType.Null) return null;
            if (r.TokenType == JsonTokenType.String && string.IsNullOrWhiteSpace(r.GetString())) return null;
            if (typeof(T) != typeof(bool) && r.TokenType is JsonTokenType.String
                && !double.TryParse(r.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return null;
            if (r.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) { r.Skip(); return null; }
            return interno.Read(ref r, typeof(T), o);
        }
        public override void Write(Utf8JsonWriter w, T? v, JsonSerializerOptions o)
        {
            if (v is T x) interno.Write(w, x, o); else w.WriteNullValue();
        }
    }

    sealed class EnteroTolerante : JsonConverter<int>
    {
        public override bool HandleNull => true;
        public override int Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
            LeerNumero(ref r, out var v) && !double.IsNaN(v) ? (int)Math.Clamp(Math.Round(v), int.MinValue, int.MaxValue) : 0;
        public override void Write(Utf8JsonWriter w, int v, JsonSerializerOptions o) => w.WriteNumberValue(v);
    }

    sealed class LargoTolerante : JsonConverter<long>
    {
        public override bool HandleNull => true;
        public override long Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            if (r.TokenType == JsonTokenType.Number && r.TryGetInt64(out long l)) return l;
            return LeerNumero(ref r, out var v) && !double.IsNaN(v) ? (long)Math.Clamp(Math.Round(v), long.MinValue, long.MaxValue) : 0;
        }
        public override void Write(Utf8JsonWriter w, long v, JsonSerializerOptions o) => w.WriteNumberValue(v);
    }

    sealed class DobleTolerante : JsonConverter<double>
    {
        public override bool HandleNull => true;
        public override double Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
            LeerNumero(ref r, out var v) ? v : 0;
        public override void Write(Utf8JsonWriter w, double v, JsonSerializerOptions o) => w.WriteNumberValue(v);
    }

    /// Texto: un objeto o lista (p. ej. el {} que escribe PowerShell para un valor vacio)
    /// se lee como null; un numero o un logico, como su texto.
    sealed class TextoTolerante : JsonConverter<string?>
    {
        public override bool HandleNull => true;
        public override string? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            switch (r.TokenType)
            {
                case JsonTokenType.String: return r.GetString();
                case JsonTokenType.Number: return r.TryGetDouble(out var d) ? d.ToString(CultureInfo.InvariantCulture) : null;
                case JsonTokenType.True: return "true";
                case JsonTokenType.False: return "false";
                case JsonTokenType.Null: return null;
                default: r.Skip(); return null;
            }
        }
        public override void Write(Utf8JsonWriter w, string? v, JsonSerializerOptions o)
        {
            if (v is null) w.WriteNullValue(); else w.WriteStringValue(v);
        }
    }

    sealed class LogicoTolerante : JsonConverter<bool>
    {
        public override bool HandleNull => true;
        public override bool Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            switch (r.TokenType)
            {
                case JsonTokenType.True: return true;
                case JsonTokenType.False or JsonTokenType.Null: return false;
                case JsonTokenType.String: return string.Equals(r.GetString(), "true", StringComparison.OrdinalIgnoreCase);
                case JsonTokenType.Number: return r.TryGetDouble(out var d) && d != 0;
                default: r.Skip(); return false;
            }
        }
        public override void Write(Utf8JsonWriter w, bool v, JsonSerializerOptions o) => w.WriteBooleanValue(v);
    }
}
