using System.Globalization;
using Microsoft.Win32;

namespace PanelEquipos;

// Colores, fuentes y textos compartidos por el icono, la barra y la ficha.
internal static class Formato
{
    public static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    // Paleta oscura de la ficha (contraste >= 4.5:1 sobre el fondo).
    public static readonly Color Fondo = ColorTranslator.FromHtml("#0D1117");
    public static readonly Color Tarjeta = ColorTranslator.FromHtml("#161B22");
    public static readonly Color TarjetaCab = ColorTranslator.FromHtml("#1B222C");
    public static readonly Color Celda = ColorTranslator.FromHtml("#10151D");
    public static readonly Color Boton = ColorTranslator.FromHtml("#1E2631");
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

    // Tema de la barra de tareas de Windows 11 (claro u oscuro).
    public static bool BarraClara()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }

    public static Color BarraFondo(bool clara) => clara ? ColorTranslator.FromHtml("#E8EEF6") : ColorTranslator.FromHtml("#1C2028");
    public static Color BarraCapsula(bool clara) => clara ? ColorTranslator.FromHtml("#DCE4F0") : ColorTranslator.FromHtml("#252B36");
    public static Color BarraCapsulaBorde(bool clara) => clara ? ColorTranslator.FromHtml("#C3CFDF") : ColorTranslator.FromHtml("#333C4A");
    public static Color BarraTexto(bool clara) => clara ? ColorTranslator.FromHtml("#0F172A") : ColorTranslator.FromHtml("#F0F4F8");
    public static Color BarraTenue(bool clara) => clara ? ColorTranslator.FromHtml("#4B5563") : Tenue;
    public static Color BarraClaude(bool clara) => clara ? ColorTranslator.FromHtml("#9A4A12") : Claude;
    public static Color BarraCodex(bool clara) => clara ? ColorTranslator.FromHtml("#0969DA") : Codex;
    public static Color BarraPorPct(double pct, bool clara) => clara
        ? (pct >= 85 ? ColorTranslator.FromHtml("#CF222E") : pct >= 70 ? ColorTranslator.FromHtml("#BC4C00") : pct >= 50 ? ColorTranslator.FromHtml("#9A6700") : ColorTranslator.FromHtml("#1A7F37"))
        : PorPorcentaje(pct);

    /// Mismos tramos que la barra de Claude Code: verde < 50, amarillo 50-69,
    /// naranja 70-84, rojo >= 85 (siempre sobre lo CONSUMIDO).
    public static Color PorPorcentaje(double pct) =>
        pct >= 85 ? Rojo : pct >= 70 ? Naranja : pct >= 50 ? Amarillo : Verde;

    public static string Pct(double? pct) =>
        pct is null ? "—" : $"{Math.Round(pct.Value).ToString("0", Es)}%";

    public static string PctEsp(double? pct) =>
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
        return $"{segundos / 86400}d {segundos % 86400 / 3600}h";
    }

    public static string Disco(double usadoGb, double totalGb)
    {
        if (totalGb >= 1000)
            return $"{(usadoGb / 1000).ToString("0.#", Es)}/{(totalGb / 1000).ToString("0.#", Es)} TB";
        return $"{usadoGb.ToString("0", Es)}/{totalGb.ToString("0", Es)} GB";
    }

    public static string Corto(string nombre) =>
        nombre.Length <= 11 ? nombre : nombre.Replace("Estación ", "Est. ");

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

    /// Mezcla el color con el fondo (para datos viejos o fondos sutiles de celda).
    public static Color Atenuar(Color c, Color fondo, double k = 0.5) => Color.FromArgb(
        Math.Clamp((int)(c.R * k + fondo.R * (1 - k)), 0, 255),
        Math.Clamp((int)(c.G * k + fondo.G * (1 - k)), 0, 255),
        Math.Clamp((int)(c.B * k + fondo.B * (1 - k)), 0, 255));

    public static string Cifra(double pct, bool viejo, bool esCinco = false) =>
        (viejo ? "~" : "") + Pct(pct) + (esCinco ? " 5h" : "");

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
