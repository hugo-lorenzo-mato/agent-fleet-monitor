using System.Text.Json.Serialization;

namespace PanelEquipos;

/// Umbrales de los avisos (configurables en Preferencias > Avisos). Los valores
/// por defecto son los acordados en la auditoria: pocos avisos y todos con motivo.
public sealed class Umbrales
{
    // --- Cuotas -------------------------------------------------------------
    /// Generar avisos activos por cuota (si es false, las cuotas no cuentan en avisos).
    public bool AvisarCuotas { get; set; } = true;
    /// Cuota fresca: Atencion desde este porcentaje.
    public double CuotaAtencion { get; set; } = 85;
    /// Cuota fresca: Critico desde este porcentaje.
    public double CuotaCritico { get; set; } = 95;
    /// Minutos a partir de los cuales una cuota se considera antigua.
    public int CuotaAntiguaMin { get; set; } = 60;
    /// Cuota antigua (y reinicio aun pendiente) desde este porcentaje: Atencion
    /// «puede seguir alta». Por debajo, solo Info (no sube el contador rojo).
    public double CuotaAntiguaAtencion { get; set; } = 85;

    // --- Memoria ------------------------------------------------------------
    public double RamAtencion { get; set; } = 85;
    public double RamCritico { get; set; } = 95;
    /// Lecturas seguidas por encima para avisar de RAM/VRAM (1 = inmediato).
    public int LecturasRam { get; set; } = 1;

    // --- Carga sostenida (CPU, GPU, E/S de disco) ---------------------------
    public double CargaAtencion { get; set; } = 85;
    /// Lecturas consecutivas necesarias (histeresis contra picos).
    public int LecturasCarga { get; set; } = 2;

    // --- Temperatura de GPU -------------------------------------------------
    public double TempGpuAtencion { get; set; } = 80;
    public double TempGpuCritico { get; set; } = 87;

    // --- Temperatura de procesador y disco ------------------------------------
    /// El procesador sube y baja en segundos: su aviso pide LecturasCarga seguidas.
    public double TempCpuAtencion { get; set; } = 90;
    public double TempCpuCritico { get; set; } = 97;
    public double TempDiscoAtencion { get; set; } = 60;
    public double TempDiscoCritico { get; set; } = 70;

    // --- Disco (por espacio LIBRE) ------------------------------------------
    /// <summary>powershell.exe colgados a partir de los que se avisa (atención y crítico).</summary>
    public int ColgadosAtencion { get; set; } = 20;
    public int ColgadosCritico { get; set; } = 100;
    public double DiscoLibreCriticoPct { get; set; } = 10;
    public double DiscoLibreCriticoGb { get; set; } = 15;
    public double DiscoLibreAtencionPct { get; set; } = 20;

    // --- Conexion -----------------------------------------------------------
    /// Equipos apagados/desconectados como Atencion (por defecto solo Info).
    public bool ContarDesconectados { get; set; }
    /// Intentos SSH fallidos seguidos para avisar (con Tailscale en linea).
    public int LecturasSsh { get; set; } = 2;

    /// Datos del monitor con mas de estos segundos: se marcan «⚠ hace X».
    public int DatosViejosSeg { get; set; } = 240;

    [JsonIgnore] public long CuotaAntiguaSeg => Math.Max(1, CuotaAntiguaMin) * 60L;

    /// Corrige valores imposibles (ficheros editados a mano o versiones viejas).
    public Umbrales Normalizar()
    {
        static double P(double v, double def) => double.IsFinite(v) && v is > 0 and <= 100 ? v : def;
        CuotaAtencion = P(CuotaAtencion, 85);
        CuotaCritico = Math.Max(CuotaAtencion, P(CuotaCritico, 95));
        CuotaAntiguaMin = Math.Clamp(CuotaAntiguaMin, 5, 24 * 60);
        CuotaAntiguaAtencion = P(CuotaAntiguaAtencion, 85);
        RamAtencion = P(RamAtencion, 85);
        RamCritico = Math.Max(RamAtencion, P(RamCritico, 95));
        LecturasRam = Math.Clamp(LecturasRam, 1, 10);
        CargaAtencion = P(CargaAtencion, 85);
        LecturasCarga = Math.Clamp(LecturasCarga, 1, 10);
        TempGpuAtencion = double.IsFinite(TempGpuAtencion) && TempGpuAtencion is > 30 and < 130 ? TempGpuAtencion : 80;
        TempGpuCritico = Math.Max(TempGpuAtencion, double.IsFinite(TempGpuCritico) && TempGpuCritico is > 30 and < 130 ? TempGpuCritico : 87);
        // Dentro de lo que acepta la sonda (CPU < 125 °C, disco < 100 °C): un umbral fuera nunca avisaria.
        static double T(double v, double def, double max) => double.IsFinite(v) && v > 30 && v < max ? v : def;
        TempCpuAtencion = T(TempCpuAtencion, 90, 125);
        TempCpuCritico = Math.Max(TempCpuAtencion, T(TempCpuCritico, 97, 125));
        TempDiscoAtencion = T(TempDiscoAtencion, 60, 100);
        TempDiscoCritico = Math.Max(TempDiscoAtencion, T(TempDiscoCritico, 70, 100));
        ColgadosAtencion = Math.Clamp(ColgadosAtencion, 1, 10000);
        ColgadosCritico = Math.Max(ColgadosAtencion, Math.Clamp(ColgadosCritico, 1, 10000));
        DiscoLibreCriticoPct = P(DiscoLibreCriticoPct, 10);
        DiscoLibreAtencionPct = Math.Max(DiscoLibreCriticoPct, P(DiscoLibreAtencionPct, 20));
        DiscoLibreCriticoGb = double.IsFinite(DiscoLibreCriticoGb) && DiscoLibreCriticoGb >= 0 ? DiscoLibreCriticoGb : 15;
        LecturasSsh = Math.Clamp(LecturasSsh, 1, 10);
        DatosViejosSeg = Math.Clamp(DatosViejosSeg, 90, 3600);
        return this;
    }

    public Umbrales Clonar() => (Umbrales)MemberwiseClone();
}
