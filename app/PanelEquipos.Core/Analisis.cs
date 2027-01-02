namespace PanelEquipos;

/// Una ventana de cuota ya interpretada: porcentaje, si el dato es antiguo y si
/// su reinicio previsto ya se cumplio (pendiente de lectura nueva).
public readonly record struct CuotaDom(
    double Pct, bool Viejo, bool EsCinco, long? At, long? Reset, bool Reiniciada, string Etiqueta, bool EsModelo = false)
{
    public int UsadoRedondeado => Math.Clamp((int)Math.Round(Pct), 0, 100);
    public int QuedaRedondeado => 100 - UsadoRedondeado;
}

/// Reglas comunes a la barra, la tira, la ficha, el icono, los avisos y el
/// terminal (consulta.py replica estas mismas reglas):
///   - un dato es antiguo si tiene mas de 1 h (o el umbral configurado);
///   - un reinicio previsto ya cumplido no es antiguo pero tampoco vigente;
///   - la cuota que manda es la mayor entre 5 h y semanal (en empate, la de
///     5 h, que bloquea antes); un limite por modelo solo manda si no hay
///     ventanas generales, para no tapar la cuota general de la cuenta.
public static class Analisis
{
    public const long Hora = 3600;

    public static bool ReinicioCumplido(Ventana? v, long ahora) =>
        v is not null && (v.ReinicioCumplido || v.Reiniciado || (v.Reset is long r && r <= ahora));

    public static bool Viejo(Ventana? v, long ahora, long limite = Hora) =>
        v is not null && !ReinicioCumplido(v, ahora) && v.At is long a && ahora - a > limite;

    public static CuotaDom? Dom(Ventana? v, bool esCinco, string etiqueta, long ahora, long limite = Hora, bool esModelo = false)
    {
        if (v?.Pct is not double p) return null;
        bool rein = ReinicioCumplido(v, ahora);
        return new CuotaDom(p, Viejo(v, ahora, limite), esCinco, v.At, v.Reset, rein, etiqueta, esModelo);
    }

    /// Todas las ventanas de Claude con dato (5 h, semanal y modelos con uso o recientes).
    public static List<CuotaDom> VentanasClaude(CuentaClaude? c, long ahora, bool incluirCinco = true, long limite = Hora)
    {
        var l = new List<CuotaDom>();
        if (c is null) return l;
        if (incluirCinco && Dom(c.Cinco, true, "5h", ahora, limite) is { } c5) l.Add(c5);
        if (Dom(c.Semanal, false, "7d", ahora, limite) is { } sm) l.Add(sm);
        foreach (var m in c.Modelos ?? new())
        {
            if (m is null) continue;
            if (Dom(m.ComoVentana(), false, string.IsNullOrWhiteSpace(m.Nombre) ? "modelo" : m.Nombre, ahora, limite, esModelo: true) is { } d
                && (d.Pct > 0 || !d.Viejo))
                l.Add(d);
        }
        return l;
    }

    public static List<CuotaDom> VentanasCodex(CuentaCodex? x, long ahora, bool incluirCinco = true, long limite = Hora)
    {
        var l = new List<CuotaDom>();
        if (x is null) return l;
        if (incluirCinco && Dom(x.Cinco, true, "5h", ahora, limite) is { } c5) l.Add(c5);
        if (Dom(x.Semanal, false, "7d", ahora, limite) is { } sm) l.Add(sm);
        return l;
    }

    /// La que manda entre varias: la mayor de las ventanas generales (5 h / 7 d);
    /// los limites por modelo solo mandan si no hay ninguna ventana general.
    /// Si todas las de ese grupo se reiniciaron, devuelve una reiniciada («↺»).
    public static CuotaDom? Peor(IEnumerable<CuotaDom> ventanas)
    {
        var l = ventanas.ToList();
        if (l.Count == 0) return null;
        var generales = l.Where(z => !z.EsModelo).ToList();
        var ambito = generales.Count > 0 ? generales : l;
        var vivas = ambito.Where(z => !z.Reiniciada).ToList();
        if (vivas.Count == 0) return ambito[0];
        return vivas.OrderByDescending(z => z.Pct).ThenByDescending(z => z.EsCinco ? 1 : 0).First();
    }

    public static CuotaDom? PeorClaude(CuentaClaude? c, long ahora, bool incluirCinco = true, long limite = Hora) =>
        Peor(VentanasClaude(c, ahora, incluirCinco, limite));

    public static CuotaDom? PeorCodex(CuentaCodex? x, long ahora, bool incluirCinco = true, long limite = Hora) =>
        Peor(VentanasCodex(x, ahora, incluirCinco, limite));

    /// Limite por modelo vigente mas alto de Claude (p. ej. Fable al 100 %), o null.
    public static CuotaDom? PeorModeloClaude(CuentaClaude? c, long ahora, long limite = Hora)
    {
        var modelos = VentanasClaude(c, ahora, incluirCinco: false, limite).Where(z => z.EsModelo && !z.Reiniciada).ToList();
        return modelos.Count == 0 ? null : modelos.OrderByDescending(z => z.Pct).First();
    }

    /// Antiguedad del estado entero (desde que lo genero el recolector).
    public static long EdadDatos(Estado? e, long ahora) => e is null || e.Generado <= 0 ? 0 : Math.Max(0, ahora - e.Generado);

    /// Sesiones confiables: si Ubuntu esta apagado, la lectura no es fresca o el
    /// estado entero es viejo, no se muestran contadores como si siguieran vivos.
    public static Sesiones? SesionesVivas(Equipo q, Estado? e, long ahora, long maxEdad = 240) =>
        q.UbuntuActivo == false || q.LecturaActual != true || EdadDatos(e, ahora) > maxEdad ? null : q.Sesiones;

    /// Otros equipos con la misma cuenta del mismo servicio (gastan la misma cuota).
    public static List<string> Comparten(Estado? e, Equipo propio, bool claude)
    {
        string? correo = claude ? propio.Claude?.Email : propio.Codex?.Email;
        if (e is null || string.IsNullOrEmpty(correo)) return new();
        return e.Equipos
            .Where(q => q != propio && string.Equals(claude ? q.Claude?.Email : q.Codex?.Email, correo, StringComparison.OrdinalIgnoreCase))
            .Select(q => q.Nombre).ToList();
    }

    /// Nodo de salida mayoritario entre equipos con recursos (ignora null al agrupar).
    public static (string salida, int cuantos, int total)? SalidaMayoritaria(Estado? e)
    {
        var conRec = (e?.Equipos ?? new()).Where(q => q.Recursos != null).ToList();
        if (conRec.Count == 0) return null;
        var top = conRec.Where(q => !string.IsNullOrEmpty(q.Recursos!.Salida))
            .GroupBy(q => q.Recursos!.Salida!)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();
        return top != null && top.Count() >= 2 ? (top.Key, top.Count(), conRec.Count) : null;
    }

    /// Conectado segun Tailscale; sin Tailscale, el equipo local o cualquiera que
    /// haya respondido en ESTA lectura (las cuentas en cache no cuentan).
    public static bool EnLinea(Equipo q) =>
        q.Tailscale?.Online == true || q.Tailscale?.Propio == true || q.Acceso == "local"
        || q.Recursos != null || q.LecturaActual == true;

    /// Equipo con cuentas, sesiones o procesos de los servicios habilitados (fuente
    /// unica de verdad compartida por la barra, la tira y la pestaña «Con agentes»).
    public static bool EsEquipoConAgentes(Equipo q, Contenido? cn = null, Estado? e = null, long? ahora = null, long maxEdad = 240)
    {
        bool verCl = cn?.Claude ?? true;
        bool verCx = cn?.Codex ?? true;
        bool verAg = cn?.Antigravity ?? true;
        var ses = ahora is long ah ? SesionesVivas(q, e, ah, maxEdad) : q.Sesiones;
        if (verCl && (q.Claude != null || (ses?.Claude ?? 0) > 0 || (ses?.ClaudeProcesos ?? 0) > 0)) return true;
        if (verCx && (q.Codex != null || (ses?.Codex ?? 0) > 0 || (ses?.CodexProcesos ?? 0) > 0)) return true;
        if (verAg && (q.Antigravity?.Instalado == true || (ses?.Agy ?? 0) > 0 || (ses?.AgyProcesos ?? 0) > 0)) return true;
        return false;
    }

    /// Fraccion (0..1) transcurrida de una ventana semanal (7 d = 604800 s) validada,
    /// para pintar el marcador de ritmo semanal. Null si falta reinicio o no es 7 d.
    public static double? ProgresoSemanal(Ventana? v, long ahora)
    {
        if (v is null || ReinicioCumplido(v, ahora) || v.Reset is not long reset) return null;
        if (v.VentanaMin is int min && min != 10080) return null;
        const double semana = 7 * 86400.0;
        long falta = reset - ahora;
        if (falta <= 0 || falta > semana) return null;
        return Math.Clamp(1.0 - falta / semana, 0.0, 1.0);
    }

    /// «Midiendo» solo con una lectura actual y un estado reciente (como las sesiones).
    public static bool Midiendo(Equipo q, Estado? e, long ahora, long maxEdad = 240) =>
        q.MidiendoAhora && EdadDatos(e, ahora) <= maxEdad;
}
