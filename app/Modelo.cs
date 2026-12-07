using System.Text.Json.Serialization;

namespace PanelEquipos;

// Forma del JSON que escribe recolector.sh (ver ese fichero).

public sealed class Estado
{
    [JsonPropertyName("generado")] public long Generado { get; set; }
    [JsonPropertyName("equipos")] public List<Equipo> Equipos { get; set; } = new();
}

public sealed class Equipo
{
    [JsonPropertyName("nombre")] public string Nombre { get; set; } = "";
    [JsonPropertyName("acceso")] public string Acceso { get; set; } = "";
    [JsonPropertyName("ssh_alias")] public string? SshAlias { get; set; }
    [JsonPropertyName("tailscale")] public Tailscale? Tailscale { get; set; }
    [JsonPropertyName("recursos")] public Recursos? Recursos { get; set; }
    [JsonPropertyName("ubuntu_activo")] public bool? UbuntuActivo { get; set; }
    [JsonPropertyName("lectura")] public long? Lectura { get; set; }
    [JsonPropertyName("lectura_actual")] public bool? LecturaActual { get; set; }
    [JsonPropertyName("sesiones")] public Sesiones? Sesiones { get; set; }
    [JsonPropertyName("claude")] public CuentaClaude? Claude { get; set; }
    [JsonPropertyName("codex")] public CuentaCodex? Codex { get; set; }

    public bool TieneDetalle => Recursos != null || Claude != null || Codex != null;
    public bool TieneAgentes => Claude != null || Codex != null;
    public bool SshFallando => Acceso == "ssh" && Tailscale?.Online == true && Recursos == null;
}

public sealed class Tailscale
{
    [JsonPropertyName("online")] public bool Online { get; set; }
    [JsonPropertyName("propio")] public bool Propio { get; set; }
    [JsonPropertyName("ip")] public string? Ip { get; set; }
    [JsonPropertyName("direccion")] public string? Direccion { get; set; }
    [JsonPropertyName("rele")] public string? Rele { get; set; }
    [JsonPropertyName("visto")] public string? Visto { get; set; }
}

public sealed class Recursos
{
    [JsonPropertyName("cpu")] public double Cpu { get; set; }
    [JsonPropertyName("ram_tot")] public double RamTot { get; set; }
    [JsonPropertyName("ram_libre")] public double RamLibre { get; set; }
    [JsonPropertyName("disco_tot")] public double DiscoTot { get; set; }
    [JsonPropertyName("disco_libre")] public double DiscoLibre { get; set; }
    [JsonPropertyName("encendido_s")] public long EncendidoS { get; set; }
    [JsonPropertyName("disco_activo")] public double? DiscoActivo { get; set; }
    [JsonPropertyName("disco_lee")] public long? DiscoLee { get; set; }
    [JsonPropertyName("disco_esc")] public long? DiscoEsc { get; set; }
    [JsonPropertyName("red_rx")] public long? RedRx { get; set; }
    [JsonPropertyName("red_tx")] public long? RedTx { get; set; }
    [JsonPropertyName("red_bw")] public long? RedBw { get; set; }
    [JsonPropertyName("gpu")] public Gpu? Gpu { get; set; }
    [JsonPropertyName("salida")] public string? Salida { get; set; }

    public double RamPct => RamTot > 0 ? (RamTot - RamLibre) / RamTot * 100 : 0;
    public double DiscoPct => DiscoTot > 0 ? (DiscoTot - DiscoLibre) / DiscoTot * 100 : 0;
    [JsonPropertyName("ubuntu")] public bool Ubuntu { get; set; }
}

public sealed class Sesiones
{
    [JsonPropertyName("claude")] public int Claude { get; set; }
    [JsonPropertyName("codex")] public int Codex { get; set; }
    [JsonPropertyName("claude_activas")] public int ClaudeActivas { get; set; }
    [JsonPropertyName("claude_agentes")] public int ClaudeAgentes { get; set; }
    [JsonPropertyName("codex_activas")] public int CodexActivas { get; set; }
    [JsonPropertyName("codex_agentes")] public int CodexAgentes { get; set; }
}

public sealed class Ventana
{
    [JsonPropertyName("pct")] public double? Pct { get; set; }
    [JsonPropertyName("reset")] public long? Reset { get; set; }
    [JsonPropertyName("at")] public long? At { get; set; }
    [JsonPropertyName("fuente")] public string? Fuente { get; set; }
    [JsonPropertyName("reiniciado")] public bool Reiniciado { get; set; }
}

public sealed class LimiteModelo
{
    [JsonPropertyName("nombre")] public string Nombre { get; set; } = "";
    [JsonPropertyName("pct")] public double? Pct { get; set; }
    [JsonPropertyName("reset")] public long? Reset { get; set; }
    [JsonPropertyName("at")] public long? At { get; set; }
    [JsonPropertyName("reiniciado")] public bool Reiniciado { get; set; }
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

    public double? VramPct => VramUsada is double u && VramTot is double t && t > 0 ? u / t * 100 : null;
    public bool EsDedicada => VramTot is > 0 || Temp != null || (Pct is > 0);
}
