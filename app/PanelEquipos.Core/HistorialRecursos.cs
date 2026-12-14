namespace PanelEquipos;

public readonly record struct PuntoSerie(long T, double V);

/// Metricas de cada equipo en las ultimas 2 h, solo en memoria, para las
/// mini-graficas de la ficha: cpu, ram, gpu, disco y es en porcentaje (0-100) y
/// red en bytes/s de bajada. Una lectura del recolector (Estado.Generado) se
/// registra una sola vez.
public sealed class HistorialRecursos
{
    public const long Ventana = 2 * 3600;
    public const int MaxPuntos = 240;
    public static readonly string[] Metricas = { "cpu", "ram", "gpu", "disco", "es", "red" };

    readonly Dictionary<string, List<(long t, Dictionary<string, double> v)>> _series = new(StringComparer.OrdinalIgnoreCase);
    long _ultimo;

    public void Registrar(Estado? e)
    {
        if (e is null || e.Generado <= 0 || e.Generado == _ultimo) return;
        _ultimo = e.Generado;
        foreach (var q in e.Equipos)
        {
            if (q.Recursos is not { } r || string.IsNullOrEmpty(q.Nombre)) continue;
            if (!_series.TryGetValue(q.Nombre, out var l)) _series[q.Nombre] = l = new();
            if (l.Count > 0 && l[^1].t >= e.Generado) continue;
            var v = new Dictionary<string, double>();
            void Pon(string k, double? x) { if (x is double d && double.IsFinite(d)) v[k] = d; }
            Pon("cpu", Pct(r.Cpu));
            Pon("ram", Pct(r.RamPct));
            Pon("gpu", r.Gpu is { EsDedicada: true } g ? Pct(g.Pct) : null);
            Pon("disco", Pct(r.DiscoPct));
            Pon("es", Pct(r.DiscoActivo));
            Pon("red", r.RedRx is long rx && rx >= 0 ? rx : null);
            l.Add((e.Generado, v));
        }
        foreach (var k in _series.Keys.ToList())
        {
            var l = _series[k];
            l.RemoveAll(p => p.t < e.Generado - Ventana);
            if (l.Count > MaxPuntos) l.RemoveRange(0, l.Count - MaxPuntos);
            if (l.Count == 0) _series.Remove(k);
        }
    }

    static double? Pct(double? v) => v is double x && double.IsFinite(x) ? Math.Clamp(x, 0, 100) : null;

    /// Serie de una metrica (ver Metricas) de un equipo dentro de la ventana que acaba en «ahora».
    public List<PuntoSerie> Serie(string equipo, string metrica, long ahora)
    {
        if (!_series.TryGetValue(equipo, out var l)) return new();
        return l.Where(p => p.t >= ahora - Ventana && p.v.ContainsKey(metrica))
            .Select(p => new PuntoSerie(p.t, p.v[metrica])).ToList();
    }
}
