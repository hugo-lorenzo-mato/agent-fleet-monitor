namespace PanelEquipos;

/// Filtrado, ordenacion y resumen Top-N sobre una InstantaneaProcesos.
/// Reglas: los valores desconocidos (null) siempre quedan al final; la ordenacion
/// secundaria es estable por RAM y PID.
public static class AnalisisProcesos
{
    public const long MaxEdadTooltipSeg = 30;

    public static List<ProcesoInfo> FiltrarYOrdenar(
        IEnumerable<ProcesoInfo> procesos, string? filtro, OrdenProcesos orden, bool descendente = true)
    {
        IEnumerable<ProcesoInfo> q = procesos;
        if (!string.IsNullOrWhiteSpace(filtro))
        {
            string f = filtro.Trim();
            q = q.Where(p =>
                p.Nombre.Contains(f, StringComparison.OrdinalIgnoreCase)
                || p.Pid.ToString().Contains(f, StringComparison.Ordinal));
        }

        if (orden == OrdenProcesos.Nombre)
            return (descendente
                ? q.OrderByDescending(p => p.Nombre, StringComparer.OrdinalIgnoreCase)
                : q.OrderBy(p => p.Nombre, StringComparer.OrdinalIgnoreCase))
                .ThenBy(p => p.Pid).ToList();

        if (orden == OrdenProcesos.Pid)
            return (descendente ? q.OrderByDescending(p => p.Pid) : q.OrderBy(p => p.Pid)).ToList();

        static double? Valor(ProcesoInfo p, OrdenProcesos o) => o switch
        {
            OrdenProcesos.Cpu => p.CpuPct,
            OrdenProcesos.Ram => p.RamBytes,
            OrdenProcesos.Vram => p.VramBytes,
            OrdenProcesos.Gpu => p.GpuPct,
            OrdenProcesos.Io => p.IoTotalBps,
            OrdenProcesos.Tcp => p.TcpEstablecidas,
            _ => null,
        };

        // Null siempre al final, independientemente del sentido.
        var conDato = q.Where(p => Valor(p, orden) is not null);
        var sinDato = q.Where(p => Valor(p, orden) is null).OrderByDescending(p => p.RamBytes ?? -1).ThenBy(p => p.Pid);
        var ordenados = descendente
            ? conDato.OrderByDescending(p => Valor(p, orden)!.Value).ThenByDescending(p => p.RamBytes ?? -1).ThenBy(p => p.Pid)
            : conDato.OrderBy(p => Valor(p, orden)!.Value).ThenByDescending(p => p.RamBytes ?? -1).ThenBy(p => p.Pid);
        return ordenados.Concat(sinDato).ToList();
    }

    /// Top-N de una instantanea reciente (< maxEdadSeg) para mostrar en tooltips de la ficha.
    public static List<ProcesoInfo> TopReciente(InstantaneaProcesos? inst, OrdenProcesos orden, long ahora, int limite = 3, long maxEdadSeg = MaxEdadTooltipSeg)
    {
        if (inst is null || !inst.Ok || inst.Procesos.Count == 0) return new();
        if (inst.Capturado <= 0 || ahora - inst.Capturado > maxEdadSeg) return new();
        return FiltrarYOrdenar(inst.Procesos, null, orden, descendente: true)
            .Where(p => orden switch
            {
                OrdenProcesos.Cpu => p.CpuPct is > 0,
                OrdenProcesos.Ram => p.RamBytes is > 0,
                OrdenProcesos.Vram => p.VramBytes is > 0,
                OrdenProcesos.Gpu => p.GpuPct is > 0,
                OrdenProcesos.Io => p.IoTotalBps is > 0,
                OrdenProcesos.Tcp => p.TcpEstablecidas is > 0,
                _ => true,
            })
            .Take(Math.Max(1, limite)).ToList();
    }

    /// Mapea una casilla de hardware de la ficha a la columna inicial del inspector.
    /// DISCO devuelve null (espacio libre no equivale a E/S por proceso).
    public static OrdenProcesos? OrdenDeCasilla(string casilla) => casilla switch
    {
        "CPU" => OrdenProcesos.Cpu,
        "RAM" => OrdenProcesos.Ram,
        "GPU" => OrdenProcesos.Vram,
        "E/S" => OrdenProcesos.Io,
        "RED" => OrdenProcesos.Tcp,
        _ => null,
    };
}
