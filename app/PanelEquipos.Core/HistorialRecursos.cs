namespace PanelEquipos;

public readonly record struct PuntoSerie(long T, double V);

/// CPU y RAM de cada equipo en las ultimas 2 h, solo en memoria, para las
/// mini-graficas de la ficha. Una lectura del recolector (Estado.Generado) se
/// registra una sola vez.
public sealed class HistorialRecursos
{
    public const long Ventana = 2 * 3600;
    public const int MaxPuntos = 240;

    readonly Dictionary<string, List<(long t, double? cpu, double? ram)>> _series = new(StringComparer.OrdinalIgnoreCase);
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
            l.Add((e.Generado, Valido(r.Cpu), Valido(r.RamPct)));
        }
        foreach (var k in _series.Keys.ToList())
        {
            var l = _series[k];
            l.RemoveAll(p => p.t < e.Generado - Ventana);
            if (l.Count > MaxPuntos) l.RemoveRange(0, l.Count - MaxPuntos);
            if (l.Count == 0) _series.Remove(k);
        }
    }

    static double? Valido(double? v) => v is double x && double.IsFinite(x) ? Math.Clamp(x, 0, 100) : null;

    /// Serie de «cpu» o «ram» de un equipo dentro de la ventana que acaba en «ahora».
    public List<PuntoSerie> Serie(string equipo, string metrica, long ahora)
    {
        if (!_series.TryGetValue(equipo, out var l)) return new();
        return l.Where(p => p.t >= ahora - Ventana)
            .Select(p => (p.t, v: metrica == "cpu" ? p.cpu : p.ram))
            .Where(p => p.v is not null)
            .Select(p => new PuntoSerie(p.t, p.v!.Value)).ToList();
    }
}
