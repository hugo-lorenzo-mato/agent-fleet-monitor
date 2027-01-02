using System.Text.Json;
using System.Text.Json.Serialization;

namespace PanelEquipos;

public sealed class MuestraCuota
{
    [JsonPropertyName("at")] public long At { get; set; }
    [JsonPropertyName("pct")] public double Pct { get; set; }
}

/// Lecturas de la ventana semanal de una cuenta desde su ultimo reinicio.
public sealed class SerieCuota
{
    List<MuestraCuota> _muestras = new();
    [JsonPropertyName("reset")] public long Reset { get; set; }
    [JsonPropertyName("muestras")] public List<MuestraCuota> Muestras { get => _muestras; set => _muestras = value ?? new(); }
}

/// Historial de la cuota semanal de cada cuenta, con las lecturas de la propia
/// aplicacion. Se guarda en %LOCALAPPDATA%\PanelEquipos\historial-cuotas.json y
/// esta acotado: una muestra cada 5 min como mucho, 400 por cuenta (unas 33 h) y
/// 40 cuentas. Sirve para estimar si la cuota se agota antes de su reinicio.
public sealed class HistorialCuotas
{
    public const int MaxMuestras = 400, MaxSeries = 40;
    /// Separacion minima entre muestras guardadas.
    public const long Espaciado = 300;

    Dictionary<string, SerieCuota> _series = new();
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("series")] public Dictionary<string, SerieCuota> Series { get => _series; set => _series = value ?? new(); }

    public static string Clave(string servicio, string correo) => $"{servicio}|{correo.Trim().ToLowerInvariant()}";

    public static string? ClaveCuenta(string servicio, string? correo, string? equipo = null) =>
        !string.IsNullOrWhiteSpace(correo) ? Clave(servicio, correo)
        : !string.IsNullOrWhiteSpace(equipo) ? $"{servicio}|equipo:{equipo.Trim().ToLowerInvariant()}"
        : null;

    /// Registra la semanal de cada cuenta del estado. Devuelve si cambio algo.
    public bool Registrar(Estado? e, long ahora)
    {
        bool cambio = false;
        foreach (var q in e?.Equipos ?? new())
        {
            if (q.Claude is not null && ClaveCuenta("Claude", q.Claude.Email, q.Nombre) is string kc)
                cambio |= Registrar(kc, q.Claude.Semanal, ahora);
            if (q.Codex is not null && ClaveCuenta("Codex", q.Codex.Email, q.Nombre) is string kx)
                cambio |= Registrar(kx, q.Codex.Semanal, ahora);
        }
        return Podar(ahora) | cambio;
    }

    public bool Registrar(string clave, Ventana? v, long ahora)
    {
        if (v?.Pct is not double pct || v.At is not long at || v.Reset is not long reset) return false;
        if (v.ReinicioCumplido || v.Reiniciado || reset <= ahora || at > ahora + 300 || !double.IsFinite(pct)) return false;
        // Reinicio distinto (con margen para fuentes que lo redondean): ventana nueva.
        if (!Series.TryGetValue(clave, out var s) || Math.Abs(s.Reset - reset) > 3600)
            Series[clave] = s = new SerieCuota { Reset = reset };
        var ult = s.Muestras.Count > 0 ? s.Muestras[^1] : null;
        if (ult != null)
        {
            if (at <= ult.At) return false;                     // misma lectura u otra mas vieja
            if (pct < ult.Pct - 2) s.Muestras.Clear();          // bajo sin reinicio: se empieza de nuevo
            else if (at - ult.At < Espaciado) return false;
        }
        s.Reset = reset;
        s.Muestras.Add(new MuestraCuota { At = at, Pct = pct });
        if (s.Muestras.Count > MaxMuestras) s.Muestras.RemoveRange(0, s.Muestras.Count - MaxMuestras);
        return true;
    }

    /// Quita ventanas ya reiniciadas y, si sobran, las cuentas sin lecturas recientes.
    bool Podar(long ahora)
    {
        var fuera = Series.Where(kv => kv.Value.Reset <= ahora || kv.Value.Muestras.Count == 0).Select(kv => kv.Key).ToList();
        foreach (var k in fuera) Series.Remove(k);
        int sobran = Series.Count - MaxSeries;
        if (sobran > 0)
            foreach (var k in Series.OrderBy(kv => kv.Value.Muestras[^1].At).Take(sobran).Select(kv => kv.Key).ToList())
                Series.Remove(k);
        return fuera.Count > 0 || sobran > 0;
    }

    /// Cuando se agota la semanal de la cuenta a su ritmo reciente, si es antes del reinicio.
    public long? Agota(string servicio, string? correo, Ventana? semanal, long ahora, string? equipo = null, long? maxEdad = null) =>
        DetallePrevision(servicio, correo, semanal, ahora, equipo, maxEdad)?.Agota;

    /// Prevision detallada: momento de agotamiento, pendiente (%/h) y cobertura (h).
    public (long? Agota, double? RitmoHora, double? CoberturaHoras)? DetallePrevision(
        string servicio, string? correo, Ventana? semanal, long ahora, string? equipo = null, long? maxEdad = null)
    {
        if (ClaveCuenta(servicio, correo, equipo) is not string clave || semanal?.Reset is not long reset) return null;
        if (semanal.ReinicioCumplido || semanal.Reiniciado || semanal.Pct is not double pct || pct >= 100) return null;
        if (maxEdad is long lim && semanal.At is long at0 && ahora - at0 > lim) return null;
        if (!Series.TryGetValue(clave, out var s) || Math.Abs(s.Reset - reset) > 3600) return null;
        // La lectura actual manda aunque no se haya guardado (por el espaciado de 5 min).
        var muestras = s.Muestras;
        if (semanal.At is long at && (muestras.Count == 0 || at > muestras[^1].At))
            muestras = muestras.Append(new MuestraCuota { At = at, Pct = pct }).ToList();
        return Prevision.Evaluar(muestras, reset, ahora, maxEdad ?? Prevision.MaxEdad);
    }

    // ---- Persistencia ---------------------------------------------------------
    static readonly JsonSerializerOptions Opciones = new() { WriteIndented = false };

    public static string RutaPorDefecto => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PanelEquipos", "historial-cuotas.json");

    /// Lee el historial; si falta o esta dañado, empieza vacio (no es critico).
    public static HistorialCuotas Cargar(string ruta)
    {
        try
        {
            if (!File.Exists(ruta)) return new();
            var h = JsonSerializer.Deserialize<HistorialCuotas>(File.ReadAllText(ruta), Opciones) ?? new();
            foreach (var k in h.Series.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList()) h.Series.Remove(k);
            foreach (var s in h.Series.Values)
                s.Muestras = s.Muestras.Where(m => m is not null && double.IsFinite(m.Pct)).OrderBy(m => m.At).TakeLast(MaxMuestras).ToList();
            return h;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new();
        }
    }

    /// Guardado atomico («.tmp» y mover encima).
    public bool Guardar(string ruta)
    {
        string tmp = ruta + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opciones));
            File.Move(tmp, ruta, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}

/// Estimacion de cuando se agota una cuota a su ritmo reciente.
public static class Prevision
{
    /// Se usa el ritmo de las ultimas 24 h de lecturas.
    public const long Ventana = 24 * 3600;
    /// Minimos para estimar: 4 lecturas que abarquen al menos 3 h.
    public const int MinMuestras = 4;
    public const long MinTramo = 3 * 3600;
    /// La ultima lectura no puede tener mas de 6 h.
    public const long MaxEdad = 6 * 3600;

    /// Momento (epoch) en que llegaria al 100 % con la pendiente de minimos
    /// cuadrados de las lecturas recientes, o null si no se agota antes del
    /// reinicio, si no sube o si hay pocos datos.
    public static long? Agotamiento(IReadOnlyList<MuestraCuota> muestras, long? reset, long ahora) =>
        Evaluar(muestras, reset, ahora, MaxEdad)?.Agota;

    public static (long? Agota, double? RitmoHora, double? CoberturaHoras)? Evaluar(
        IReadOnlyList<MuestraCuota> muestras, long? reset, long ahora, long maxEdad = MaxEdad)
    {
        if (reset is not long r || r <= ahora || muestras.Count < MinMuestras) return null;
        var ult = muestras[^1];
        if (ult.Pct >= 100 || ahora - ult.At > maxEdad) return null;
        var rec = muestras.Where(m => m.At >= ahora - Ventana).ToList();
        if (rec.Count < MinMuestras || ult.At - rec[0].At < MinTramo) return null;

        // Pendiente en % por hora (x en horas desde la primera muestra).
        double n = rec.Count, sx = 0, sy = 0, sxx = 0, sxy = 0;
        foreach (var m in rec)
        {
            double x = (m.At - rec[0].At) / 3600.0;
            sx += x; sy += m.Pct; sxx += x * x; sxy += x * m.Pct;
        }
        double den = n * sxx - sx * sx;
        if (den <= 0) return null;
        double pendiente = (n * sxy - sx * sy) / den;
        double cobertura = (ult.At - rec[0].At) / 3600.0;
        if (!(pendiente > 0.01)) return (null, Math.Max(0, pendiente), cobertura);   // < 0,01 %/h: no se mueve

        double horas = (100 - ult.Pct) / pendiente;
        if (!double.IsFinite(horas)) return (null, pendiente, cobertura);
        long t = ult.At + (long)Math.Round(horas * 3600);
        // Despues del reinicio, o ya pasado (la prevision caduco): nada.
        if (t >= r || t <= ahora) return (null, pendiente, cobertura);
        return (t, pendiente, cobertura);
    }
}
