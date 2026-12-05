namespace PanelEquipos;

/// Reglas comunes a la ficha y a la tira: que cuota manda, que dato es viejo
/// y que equipos comparten cuenta.
internal static class Analisis
{
    const long Hora = 3600;

    static long Ahora => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// Una copia de /usage de hace mas de 1 h puede no reflejar el consumo real.
    public static bool Viejo(Ventana? v) => v?.Fuente == "copia" && v.At is long a && Ahora - a > Hora;
    public static bool Viejo(LimiteModelo m) => m.At is long a && Ahora - a > Hora;

    /// La cuota de Claude que manda (la mayor entre la semanal y las de modelo).
    public static (double pct, bool viejo)? ClaudeMax(CuentaClaude? c)
    {
        if (c is null) return null;
        var v = new List<(double, bool)>();
        if (c.Semanal?.Pct is double s) v.Add((s, Viejo(c.Semanal)));
        foreach (var m in c.Modelos ?? new()) if (m.Pct is double p) v.Add((p, Viejo(m)));
        return v.Count > 0 ? v.MaxBy(z => z.Item1) : null;
    }

    /// Otros equipos con la misma cuenta del mismo servicio (gastan la misma cuota).
    public static List<string> Comparten(Estado? e, Equipo propio, bool claude)
    {
        string? correo = claude ? propio.Claude?.Email : propio.Codex?.Email;
        if (e is null || string.IsNullOrEmpty(correo)) return new();
        return e.Equipos
            .Where(q => q != propio && string.Equals(claude ? q.Claude?.Email : q.Codex?.Email, correo, StringComparison.OrdinalIgnoreCase))
            .Select(q => q.Nombre).ToList();
    }

    /// Nodo de salida comun a todos los equipos con datos, o null si difieren.
    public static string? SalidaComun(Estado? e)
    {
        var sal = (e?.Equipos ?? new()).Where(q => q.Recursos != null).Select(q => q.Recursos!.Salida).Distinct().ToList();
        return sal.Count == 1 ? sal[0] : null;
    }

    public static bool Accesible(Equipo q) => q.TieneDetalle && EnLinea(q);

    /// Conectado a Tailscale (o es este equipo), tenga o no datos.
    /// Conectado segun Tailscale; sin Tailscale (o si no lo conoce), el equipo
    /// local siempre y cualquier otro que haya respondido en esta lectura.
    public static bool EnLinea(Equipo q) =>
        q.Tailscale?.Online == true || q.Tailscale?.Propio == true || q.Acceso == "local" || q.TieneDetalle;

    /// "2 sesiones (1 trabajando) · 3 subagentes trabajando"
    public static string? Actividad(int sesiones, int activas, int agentes)
    {
        var l = new List<string>();
        if (sesiones > 0) l.Add((sesiones == 1 ? "1 sesión" : $"{sesiones} sesiones") + (activas > 0 ? $" ({activas} trabajando)" : " en espera"));
        if (agentes > 0) l.Add(agentes == 1 ? "1 subagente trabajando" : $"{agentes} subagentes trabajando");
        return l.Count > 0 ? string.Join(" · ", l) : null;
    }

    /// Lo que puede ser un problema en el sistema, de peor a menos malo, con
    /// una "gravedad" en la misma escala que los porcentajes (>= 70 avisa).
    public static List<(string texto, double gravedad)> Problemas(Recursos? r)
    {
        var l = new List<(string, double)>();
        if (r is null) return l;
        void Si(string t, double? v) { if (v is double x && x >= 70) l.Add(($"{t} {Formato.Pct(x)}", x)); }
        Si("CPU", r.Cpu);
        Si("RAM", r.RamPct);
        Si("Disco", r.DiscoPct);          // casi lleno
        Si("E/S", r.DiscoActivo);         // disco saturado
        Si("GPU", r.Gpu?.Pct);
        Si("VRAM", r.Gpu?.VramPct);
        if (r.Gpu?.Temp is double t && t >= 80) l.Add(($"GPU {t:0} °C", t >= 87 ? 90 : 75));
        return l.OrderByDescending(z => z.Item2).ToList();
    }
}
