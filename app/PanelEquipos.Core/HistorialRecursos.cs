namespace PanelEquipos;

public readonly record struct PuntoSerie(long T, double V);

/// Metricas de cada equipo en las ultimas 2 h, solo en memoria, para las
/// mini-graficas de la ficha: cpu, ram, gpu, vram, disco y es en porcentaje
/// (0-100) y red / red_tx en bytes/s (bajada y subida). Una lectura del
/// recolector (Estado.Generado) se registra una sola vez.
public sealed class HistorialRecursos
{
    public const long Ventana = 2 * 3600;
    public const int MaxPuntos = 240;
    public const long MaxHuecoSeg = 180;
    public static readonly string[] Metricas = { "cpu", "ram", "gpu", "vram", "disco", "es", "red", "red_tx" };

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
            Pon("vram", r.Gpu is { EsDedicada: true } gv ? Pct(gv.VramPct) : null);
            Pon("disco", Pct(r.DiscoPct));
            Pon("es", Pct(r.DiscoActivo));
            Pon("red", r.RedRx is long rx && rx >= 0 ? rx : null);
            Pon("red_tx", r.RedTx is long tx && tx >= 0 ? tx : null);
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

    /// Parte una serie en tramos continuos cuando hay huecos temporales (> maxHueco s)
    /// para no unir con una linea periodos sin datos.
    public List<List<PuntoSerie>> Segmentos(string equipo, string metrica, long ahora, long maxHueco = MaxHuecoSeg)
    {
        var serie = Serie(equipo, metrica, ahora);
        var tramos = new List<List<PuntoSerie>>();
        List<PuntoSerie>? actual = null;
        foreach (var p in serie)
        {
            if (actual is null || (maxHueco > 0 && p.T - actual[^1].T > maxHueco))
            {
                actual = new List<PuntoSerie> { p };
                tramos.Add(actual);
            }
            else actual.Add(p);
        }
        return tramos;
    }

    /// Minimo y maximo observados en la ventana de 2 h (solo si hay al menos 2 muestras).
    public (double min, double max, int muestras)? Rango(string equipo, string metrica, long ahora)
    {
        var serie = Serie(equipo, metrica, ahora);
        if (serie.Count < 2) return null;
        return (serie.Min(p => p.V), serie.Max(p => p.V), serie.Count);
    }
}
