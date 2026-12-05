using System.Globalization;

namespace PanelEquipos;

// Colores, fuentes y textos compartidos por el icono y la ficha.
internal static class Formato
{
    public static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    // Paleta oscura (contraste >= 4.5:1 sobre el fondo para el texto).
    public static readonly Color Fondo = ColorTranslator.FromHtml("#0D1117");
    public static readonly Color Borde = ColorTranslator.FromHtml("#2A3340");
    public static readonly Color Linea = ColorTranslator.FromHtml("#232A33");
    public static readonly Color Texto = ColorTranslator.FromHtml("#E6EDF3");
    public static readonly Color Tenue = ColorTranslator.FromHtml("#9AA6B2");
    public static readonly Color Claude = ColorTranslator.FromHtml("#F0B37E");
    public static readonly Color Codex = ColorTranslator.FromHtml("#A5D6FF");
    public static readonly Color Verde = ColorTranslator.FromHtml("#3FB950");
    public static readonly Color Amarillo = ColorTranslator.FromHtml("#E3B341");
    public static readonly Color Naranja = ColorTranslator.FromHtml("#F0883E");
    public static readonly Color Rojo = ColorTranslator.FromHtml("#FF7B72");
    public static readonly Color Gris = ColorTranslator.FromHtml("#6E7681");

    /// Mismos tramos que la barra de Claude Code: verde < 50, amarillo 50-69,
    /// naranja 70-84, rojo >= 85 (siempre sobre lo CONSUMIDO).
    public static Color PorPorcentaje(double pct) =>
        pct >= 85 ? Rojo : pct >= 70 ? Naranja : pct >= 50 ? Amarillo : Verde;

    public static string Pct(double? pct) =>
        pct is null ? "—" : $"{Math.Round(pct.Value).ToString("0", Es)} %";

    public static DateTimeOffset Local(long epoch) =>
        DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime();

    /// "hoy 18:59", "mañana 09:00" o "mar 8, 09:59".
    public static string Cuando(long epoch)
    {
        var t = Local(epoch);
        var hoy = DateTimeOffset.Now.Date;
        if (t.Date == hoy) return $"hoy {t:HH:mm}";
        if (t.Date == hoy.AddDays(1)) return $"mañana {t:HH:mm}";
        string dia = t.ToString("ddd", Es).TrimEnd('.');
        return $"{dia} {t.Day}, {t:HH:mm}";
    }

    /// "hace 12 s", "hace 5 min", "hace 3 h", "hace 2 d".
    public static string Hace(long epoch)
    {
        long s = Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - epoch);
        if (s < 60) return $"hace {s} s";
        if (s < 3600) return $"hace {s / 60} min";
        if (s < 86400) return $"hace {s / 3600} h";
        return $"hace {s / 86400} d";
    }

    public static string Duracion(long segundos)
    {
        if (segundos < 3600) return $"{segundos / 60} min";
        if (segundos < 86400) return $"{segundos / 3600} h";
        return $"{segundos / 86400} d {segundos % 86400 / 3600} h";
    }

    static string? Familia(params string[] nombres)
    {
        using var fams = new System.Drawing.Text.InstalledFontCollection();
        var hay = fams.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return nombres.FirstOrDefault(hay.Contains);
    }

    public static readonly string Sans = Familia("Segoe UI Variable Text", "Segoe UI") ?? "Segoe UI";
    public static readonly string SansSemi = Familia("Segoe UI Semibold", "Segoe UI") ?? "Segoe UI";
    public static readonly string SansDisplay = Familia("Segoe UI Variable Display", "Segoe UI Semibold", "Segoe UI") ?? "Segoe UI";
    public static readonly string Mono = Familia("Cascadia Mono", "Consolas") ?? "Consolas";

    /// Mezcla el color con el fondo (para datos viejos: mismo tono, menos peso).
    public static Color Atenuar(Color c, Color fondo, double k = 0.5) => Color.FromArgb(
        (int)(c.R * k + fondo.R * (1 - k)), (int)(c.G * k + fondo.G * (1 - k)), (int)(c.B * k + fondo.B * (1 - k)));

    /// "promax" -> "Pro Max", "pro" -> "Pro", "ultra" -> "Ultra"...
    public static string? Plan(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return null;
        string k = p.Trim().ToLowerInvariant().Replace("_", "").Replace(" ", "");
        return k switch
        {
            "promax" => "Pro Max", "pro" => "Pro", "plus" => "Plus", "max" => "Max",
            "ultra" => "Ultra", "team" => "Team", "enterprise" => "Enterprise", "free" => "Free",
            _ => char.ToUpperInvariant(p.Trim()[0]) + p.Trim()[1..],
        };
    }

    /// "1 %" o "~90 %" (el ~ delante marca un dato de mas de 1 h).
    public static string Cifra(double pct, bool viejo) => (viejo ? "~" : "") + Pct(pct);

    /// Bytes por segundo: "0 KB/s", "850 KB/s", "12,4 MB/s".
    public static string Tasa(long? bps)
    {
        double b = bps ?? 0;
        if (b < 1024 * 1024) return $"{(b / 1024).ToString("0", Es)} KB/s";
        return $"{(b / 1024 / 1024).ToString(b < 100 * 1024 * 1024 ? "0.0" : "0", Es)} MB/s";
    }

    /// Tasa compacta para columnas estrechas: "35K", "1,2M" (bytes/s).
    public static string TasaCorta(long? bps)
    {
        double b = bps ?? 0;
        if (b < 1024 * 1024) return $"{(b / 1024).ToString("0", Es)}K";
        return $"{(b / 1024 / 1024).ToString("0.#", Es)}M";
    }

    public static bool EsPrivada(string ip) =>
        ip.StartsWith("192.168.") || ip.StartsWith("10.") ||
        (ip.StartsWith("172.") && int.TryParse(ip.Split('.')[1], out int b) && b is >= 16 and <= 31);
}
