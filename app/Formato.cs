using System.Globalization;
using Microsoft.Win32;

namespace PanelEquipos;

// Colores, fuentes y textos compartidos por el icono, la barra, la tira, la
// ficha y la ventana de Preferencias (los textos sin Windows viven en Core/Texto).
internal static class Formato
{
    public static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    // Paleta oscura de la ficha (contraste >= 4.5:1 sobre el fondo).
    public static readonly Color Fondo = ColorTranslator.FromHtml("#0D1117");
    public static readonly Color Tarjeta = ColorTranslator.FromHtml("#161B22");
    public static readonly Color TarjetaCab = ColorTranslator.FromHtml("#1B222C");
    public static readonly Color Celda = ColorTranslator.FromHtml("#10151D");
    public static readonly Color Boton = ColorTranslator.FromHtml("#1E2631");
    public static readonly Color PestanaActiva = ColorTranslator.FromHtml("#232D3B");
    public static readonly Color Borde = ColorTranslator.FromHtml("#2A3340");
    public static readonly Color Linea = ColorTranslator.FromHtml("#232A33");
    public static readonly Color LineaSuave = ColorTranslator.FromHtml("#202630");
    public static readonly Color Texto = ColorTranslator.FromHtml("#E6EDF3");
    public static readonly Color Tenue = ColorTranslator.FromHtml("#9AA6B2");
    public static readonly Color Claude = ColorTranslator.FromHtml("#F0B37E");
    public static readonly Color Codex = ColorTranslator.FromHtml("#A5D6FF");
    public static readonly Color Antigravity = ColorTranslator.FromHtml("#C4A5FF");
    public static readonly Color Verde = ColorTranslator.FromHtml("#3FB950");
    public static readonly Color Amarillo = ColorTranslator.FromHtml("#E3B341");
    public static readonly Color Naranja = ColorTranslator.FromHtml("#F0883E");
    public static readonly Color Rojo = ColorTranslator.FromHtml("#FF7B72");
    public static readonly Color Gris = ColorTranslator.FromHtml("#6E7681");
    public static readonly Color MarcoCaptura = ColorTranslator.FromHtml("#1F2328");

    static readonly Color[] BarraClaraCols =
    {
        ColorTranslator.FromHtml("#E8EEF6"), ColorTranslator.FromHtml("#DCE4F0"), ColorTranslator.FromHtml("#C3CFDF"),
        ColorTranslator.FromHtml("#0F172A"), ColorTranslator.FromHtml("#4B5563"), ColorTranslator.FromHtml("#9A4A12"),
        ColorTranslator.FromHtml("#0969DA"), ColorTranslator.FromHtml("#6F42C1"),
    };
    static readonly Color[] BarraOscuraCols =
    {
        ColorTranslator.FromHtml("#1C2028"), ColorTranslator.FromHtml("#252B36"), ColorTranslator.FromHtml("#333C4A"),
        ColorTranslator.FromHtml("#F0F4F8"), Tenue, Claude, Codex, Antigravity,
    };
    static readonly Color[] PctClaro =
    {
        ColorTranslator.FromHtml("#CF222E"), ColorTranslator.FromHtml("#BC4C00"),
        ColorTranslator.FromHtml("#9A6700"), ColorTranslator.FromHtml("#1A7F37"),
    };

    // ---- Tema de la barra (cacheado; se invalida con WM_SETTINGCHANGE) ------
    static bool? _barraClara;

    /// Tema de la barra de tareas de Windows 11 (claro u oscuro). Se lee del
    /// registro una vez y se vuelve a leer solo cuando Windows avisa de un cambio.
    public static bool BarraClara()
    {
        if (_barraClara is bool b) return b;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            _barraClara = k?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            _barraClara = false;
        }
        return _barraClara.Value;
    }

    public static void InvalidarTema() => _barraClara = null;

    public static Color BarraFondo(bool clara) => (clara ? BarraClaraCols : BarraOscuraCols)[0];
    public static Color BarraCapsula(bool clara) => (clara ? BarraClaraCols : BarraOscuraCols)[1];
    public static Color BarraCapsulaBorde(bool clara) => (clara ? BarraClaraCols : BarraOscuraCols)[2];
    public static Color BarraTexto(bool clara) => (clara ? BarraClaraCols : BarraOscuraCols)[3];
    public static Color BarraTenue(bool clara) => (clara ? BarraClaraCols : BarraOscuraCols)[4];
    public static Color BarraClaude(bool clara) => (clara ? BarraClaraCols : BarraOscuraCols)[5];
    public static Color BarraCodex(bool clara) => (clara ? BarraClaraCols : BarraOscuraCols)[6];
    public static Color BarraAntigravity(bool clara) => (clara ? BarraClaraCols : BarraOscuraCols)[7];
    public static Color BarraPorPct(double pct, bool clara)
    {
        double p = Math.Round(pct);
        return clara
            ? (p >= 85 ? PctClaro[0] : p >= 70 ? PctClaro[1] : p >= 50 ? PctClaro[2] : PctClaro[3])
            : PorPorcentaje(p);
    }

    /// Mismos tramos que la barra de Claude Code: verde < 50, amarillo 50-69,
    /// naranja 70-84, rojo >= 85 (siempre sobre lo CONSUMIDO redondeado).
    public static Color PorPorcentaje(double pct)
    {
        double p = Math.Round(pct);
        return p >= 85 ? Rojo : p >= 70 ? Naranja : p >= 50 ? Amarillo : Verde;
    }

    /// Color de una severidad (Info en gris).
    public static Color PorSeveridad(Severidad? s, bool clara = false) => s switch
    {
        Severidad.Critico => clara ? PctClaro[0] : Rojo,
        Severidad.Atencion => clara ? PctClaro[1] : Naranja,
        Severidad.Info => Gris,
        _ => clara ? PctClaro[3] : Verde,
    };

    public static string NombreSeveridad(Severidad s) => s switch
    {
        Severidad.Critico => "Crítico", Severidad.Atencion => "Atención", _ => "Info",
    };

    public static long Ahora => RelojSistema.Instancia.Ahora;

    public static string Pct(double? pct) => PanelEquipos.Texto.Pct(pct);
    public static string Hace(long epoch) => PanelEquipos.Texto.Hace(epoch, Ahora);
    public static string Cuando(long epoch) => PanelEquipos.Texto.Cuando(epoch, Ahora);
    public static string Duracion(long segundos) => PanelEquipos.Texto.Duracion(segundos);

    public static string Disco(double usadoGb, double totalGb)
    {
        if (totalGb >= 1024)
            return $"{(usadoGb / 1024).ToString("0.#", Es)}/{(totalGb / 1024).ToString("0.#", Es)} TB";
        return $"{usadoGb.ToString("0", Es)}/{totalGb.ToString("0", Es)} GB";
    }

    /// Nombre corto para columnas y cápsulas estrechas (con elipsis si es largo).
    public static string Corto(string nombre, int max = 16)
    {
        string n = nombre.Replace("Estación ", "Est. ");
        return n.Length <= max ? n : n[..(max - 1)].TrimEnd() + "…";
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

    /// Mezcla el color con el fondo (para datos viejos o fondos sutiles de celda).
    public static Color Atenuar(Color c, Color fondo, double k = 0.5) => Color.FromArgb(
        Math.Clamp((int)(c.R * k + fondo.R * (1 - k)), 0, 255),
        Math.Clamp((int)(c.G * k + fondo.G * (1 - k)), 0, 255),
        Math.Clamp((int)(c.B * k + fondo.B * (1 - k)), 0, 255));

    /// Cifra de una cuota segun la preferencia de datos antiguos:
    /// «45%», «~45%», «45%·2h», «100% Fable», «↺» (reinicio cumplido, pendiente de lectura).
    /// Devuelve null si el dato antiguo debe ocultarse.
    public static string? Cifra(CuotaDom d, ModoAntiguos modo, bool conCinco = true)
    {
        if (d.Reiniciada) return "↺";
        string suf = d.EsModelo ? $" {d.Etiqueta}" : conCinco && d.EsCinco ? " 5h" : "";
        string v = $"{d.UsadoRedondeado}%{suf}";
        if (!d.Viejo) return v;
        return modo switch
        {
            ModoAntiguos.Ocultar => null,
            ModoAntiguos.MostrarEdad => d.At is long at ? $"{v}·{PanelEquipos.Texto.Edad(Ahora - at).Replace(" ", "")}" : "~" + v,
            _ => "~" + v,
        };
    }

    /// Color de una cifra de cuota (atenuado si es antigua o reiniciada).
    public static Color ColorCifra(CuotaDom d, bool clara, Color fondo) =>
        d.Reiniciada ? (clara ? BarraTenue(true) : Tenue)
        : d.Viejo ? Atenuar(BarraPorPct(d.Pct, clara), fondo, 0.62)
        : BarraPorPct(d.Pct, clara);

    /// Color de una mini-grafica respetando los umbrales configurados para su metrica.
    public static Color ColorMetrica(string metrica, double valor, Umbrales u)
    {
        double atencion = metrica switch
        {
            "ram" or "vram" => u.RamAtencion,
            "disco" => 100 - u.DiscoLibreAtencionPct,
            "cpu" or "gpu" or "es" => u.CargaAtencion,
            _ => 85,
        };
        double critico = metrica switch
        {
            "ram" or "vram" => u.RamCritico,
            "disco" => 100 - u.DiscoLibreCriticoPct,
            _ => Math.Max(atencion, 95),
        };
        if (valor >= critico) return Rojo;
        if (valor >= atencion) return Naranja;
        if (valor >= atencion * 0.72) return Amarillo;
        return Verde;
    }

    /// Tasa compacta para columnas estrechas: "35K", "1,2M", "1,5G" (bytes/s binarios).
    public static string TasaCorta(long? bps)
    {
        if (bps is not long b0) return "—";
        double b = b0;
        if (b < 1024 * 1024) return $"{(b / 1024).ToString("0", Es)}K";
        if (b < 1024d * 1024 * 1024) return $"{(b / 1024 / 1024).ToString("0.#", Es)}M";
        return $"{(b / 1024 / 1024 / 1024).ToString("0.#", Es)}G";
    }

    public static bool EsPrivada(string ip) =>
        ip.StartsWith("192.168.") || ip.StartsWith("10.") ||
        (ip.StartsWith("172.") && ip.Split('.') is { Length: > 1 } p && int.TryParse(p[1], out int b) && b is >= 16 and <= 31);
}
