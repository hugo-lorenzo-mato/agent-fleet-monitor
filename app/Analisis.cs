namespace PanelEquipos;

/// Reglas comunes a la barra, la ficha y el icono: peor cuota (incluida 5 h),
/// antiguedad real (Claude vivo, copia y Codex), cuentas compartidas y avisos.
internal static class Analisis
{
    const long Hora = 3600;

    static long Ahora => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public readonly record struct CuotaDom(double Pct, bool Viejo, bool EsCinco, long? At, long? Reset);

    /// Dato con mas de 1 h sin actualizarse (aplica a Claude vivo, copia y Codex).
    public static bool Viejo(Ventana? v) => v is not null && !v.Reiniciado && v.At is long a && Ahora - a > Hora;
    public static bool Viejo(LimiteModelo m) => !m.Reiniciado && m.At is long a && Ahora - a > Hora;

    /// La cuota de Claude que manda: mayor entre 5 h, semanal y modelos activos.
    public static CuotaDom? PeorClaude(CuentaClaude? c)
    {
        if (c is null) return null;
        var l = new List<CuotaDom>();
        if (c.Cinco?.Pct is double c5) l.Add(new(c5, Viejo(c.Cinco), true, c.Cinco.At, c.Cinco.Reset));
        if (c.Semanal?.Pct is double sm) l.Add(new(sm, Viejo(c.Semanal), false, c.Semanal.At, c.Semanal.Reset));
        foreach (var m in c.Modelos ?? new())
            if (m.Pct is double mp && (mp > 0 || !Viejo(m)))
                l.Add(new(mp, Viejo(m), false, m.At, m.Reset));
        if (l.Count == 0) return null;
        // Si hay empate entre 5 h y semanal, priorizar 5 h porque bloquea antes.
        return l.OrderByDescending(z => z.Pct).ThenByDescending(z => z.EsCinco ? 1 : 0).First();
    }

    /// La cuota de Codex que manda: mayor entre 5 h y semanal.
    public static CuotaDom? PeorCodex(CuentaCodex? x)
    {
        if (x is null) return null;
        var l = new List<CuotaDom>();
        if (x.Cinco?.Pct is double c5) l.Add(new(c5, Viejo(x.Cinco), true, x.Cinco.At, x.Cinco.Reset));
        if (x.Semanal?.Pct is double sm) l.Add(new(sm, Viejo(x.Semanal), false, x.Semanal.At, x.Semanal.Reset));
        if (l.Count == 0) return null;
        return l.OrderByDescending(z => z.Pct).ThenByDescending(z => z.EsCinco ? 1 : 0).First();
    }

    /// Sesiones confiables: si Ubuntu esta apagado o la lectura no es fresca,
    /// no se muestran contadores cacheados como si siguieran vivos.
    public static Sesiones? SesionesVivas(Equipo q) =>
        q.UbuntuActivo == false || q.LecturaActual == false ? null : q.Sesiones;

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

    /// Conectado segun Tailscale; sin Tailscale, el equipo local y cualquiera con respuesta.
    public static bool EnLinea(Equipo q) =>
        q.Tailscale?.Online == true || q.Tailscale?.Propio == true || q.Acceso == "local" || q.TieneDetalle;

    public static bool EsEquipoConAgentes(Equipo q) => q.TieneAgentes || q.SshFallando;

    public static bool TieneAviso(Equipo q)
    {
        if (q.SshFallando || !EnLinea(q)) return true;
        if (Problemas(q.Recursos).Count > 0) return true;
        if (PeorClaude(q.Claude) is { } cl && (cl.Pct >= 85 || cl.Viejo)) return true;
        if (PeorCodex(q.Codex) is { } cx && (cx.Pct >= 85 || cx.Viejo)) return true;
        return false;
    }

    /// Problemas de recursos ordenados de mayor a menor gravedad (>= 70 avisa).
    public static List<(string texto, double gravedad)> Problemas(Recursos? r)
    {
        var l = new List<(string, double)>();
        if (r is null) return l;
        void Si(string t, double? v) { if (v is double x && x >= 70) l.Add(($"{t} {Formato.Pct(x)}", x)); }
        Si("CPU", r.Cpu);
        Si("RAM", r.RamPct);
        Si("Disco", r.DiscoPct);
        Si("E/S", r.DiscoActivo);
        if (r.Gpu?.EsDedicada == true)
        {
            Si("GPU", r.Gpu.Pct);
            Si("VRAM", r.Gpu.VramPct);
            if (r.Gpu.Temp is double t && t >= 80) l.Add(($"GPU {t:0}°C", t >= 87 ? 90 : 75));
        }
        return l.OrderByDescending(z => z.Item2).ToList();
    }

    public static string Plural(int n, string s, string p) => n == 1 ? $"1 {s}" : $"{n} {p}";
}
