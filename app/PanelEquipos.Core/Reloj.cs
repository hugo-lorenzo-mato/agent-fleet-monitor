using System.Globalization;
using System.Text.RegularExpressions;

namespace PanelEquipos;

/// Reloj inyectable: las reglas de antiguedad y reinicio no leen la hora global
/// directamente, asi se pueden probar con un reloj fijo.
public interface IReloj
{
    /// Segundos Unix (UTC).
    long Ahora { get; }
}

public sealed class RelojSistema : IReloj
{
    public static readonly RelojSistema Instancia = new();
    public long Ahora => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}

public sealed class RelojFijo(long ahora) : IReloj
{
    public long Ahora { get; set; } = ahora;
    public void Avanzar(long segundos) => Ahora += segundos;
}

/// Textos sin dependencias de Windows (porcentajes, edades, plurales).
public static class Texto
{
    static readonly CultureInfo Es = Cultura();

    static CultureInfo Cultura()
    {
        try { return CultureInfo.GetCultureInfo("es-ES"); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }

    public static string Num(double v, string formato = "0") =>
        v.ToString(formato, CultureInfo.InvariantCulture).Replace('.', ',');

    public static string Pct(double? pct) =>
        pct is null ? "—" : $"{Math.Round(pct.Value).ToString("0", CultureInfo.InvariantCulture)}%";

    public static string PctEsp(double? pct) =>
        pct is null ? "—" : $"{Math.Round(pct.Value).ToString("0", CultureInfo.InvariantCulture)} %";

    /// Modelo del procesador sin marca ni relleno: "i7-1280P", "Ultra 9 285HX", "Threadripper PRO 9985WX".
    public static string? CpuCorta(string? nombre)
    {
        if (string.IsNullOrWhiteSpace(nombre)) return null;
        string n = Regex.Replace(nombre, @"\((R|TM|C)\)", "", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"\s+(@|with\s).*$", "");
        n = Regex.Replace(n, @"\b(\d+th Gen|\d+-Cores?|CPU|Processor)(?=\s|$)", "");
        n = Regex.Replace(n, @"\s+", " ").Trim();
        n = Regex.Replace(n, @"^(Intel|AMD) ", "");
        n = Regex.Replace(n, @"^Core (?=i\d|Ultra)|^Ryzen (?=Threadripper)", "");
        return n.Length > 0 ? n : null;
    }

    /// "506 GB", "1,2 TB" (convencion binaria 1024, coherente con Windows y Linux).
    public static string Tamano(double gb) => gb >= 1024 ? $"{Num(gb / 1024, "0.#")} TB" : $"{Num(gb)} GB";

    /// Tamaño compacto desde bytes (para inspector de procesos): "—", "512 KB", "42,3 MB", "1,8 GB".
    public static string Bytes(long? bytes)
    {
        if (bytes is not long b || b < 0) return "—";
        if (b < 1024) return $"{b} B";
        if (b < 1024L * 1024) return $"{Num(b / 1024.0, "0")} KB";
        if (b < 1024L * 1024 * 1024) return $"{Num(b / (1024.0 * 1024.0), b < 10 * 1024 * 1024 ? "0.#" : "0")} MB";
        return $"{Num(b / (1024.0 * 1024.0 * 1024.0), "0.#")} GB";
    }

    /// "506 de 934 GB libres", "506 GB de 1,9 TB libres" o, con «/», "506/934 GB libres"; sin total, "506 GB libres".
    public static string EspacioLibre(double libre, double? total, string entre = " de ")
    {
        string l = Tamano(libre);
        if (total is not > 0) return $"{l} libres";
        string t = Tamano(total.Value);
        return (l[^2..] == t[^2..] ? l[..^3] : l) + $"{entre}{t} libres";
    }

    /// Tope de red por segundo en la unidad de las tasas (bytes): 1 Gbps -> "119M". Null sin dato.
    public static string? TopeRed(long? bits)
    {
        if (bits is not > 0) return null;
        double m = bits.Value / 8.0 / 1024 / 1024;
        return m >= 1000 ? $"{Num(m / 1024, "0.#")}G" : $"{Num(m, m < 10 ? "0.#" : "0")}M";
    }

    /// Velocidad de un enlace de red: "644 Mbps", "1 Gbps", "2,5 Gbps".
    public static string? VelocidadRed(long? bits) =>
        bits is not > 0 ? null : bits >= 1_000_000_000 ? $"{Num(bits.Value / 1e9, "0.#")} Gbps" : $"{Num(bits.Value / 1e6)} Mbps";

    // MB/s utiles por carril de PCIe 1.0 a 6.0, descontada la codificacion.
    static readonly int[] PcieCarril = { 250, 500, 985, 1969, 3938, 7563 };

    /// Limite de la conexion del disco (no de lo que rinde): "PCIe 4.0 x4 · hasta 7,9 GB/s". Null sin dato.
    public static string? ConexionDisco(DiscoInfo? d)
    {
        string porDisco = d?.Unidades > 1 ? " por disco" : "";
        return d?.Bus switch
        {
            "nvme" when d.Gen is int g && g >= 1 && g <= PcieCarril.Length && d.Carriles is > 0 and int c =>
                $"PCIe {g}.0 x{c} · hasta {Num(PcieCarril[g - 1] * c / 1000.0, "0.#")} GB/s{porDisco}",
            "sata" => $"SATA · hasta 600 MB/s{porDisco}",
            "raid" => "Volumen RAID · el controlador no da el límite de su conexión",
            _ => null,
        };
    }

    /// "12 s", "5 min", "79 min", "3 h", "2 d" (minutos hasta 2 h: mas preciso).
    public static string Edad(long segundos)
    {
        long s = Math.Max(0, segundos);
        if (s < 60) return $"{s} s";
        if (s < 7200) return $"{s / 60} min";
        if (s < 86400) return $"{s / 3600} h";
        return $"{s / 86400} d";
    }

    /// "hace 12 s", "hace 5 min", "hace 3 h", "hace 2 d".
    public static string Hace(long epoch, long ahora) => "hace " + Edad(ahora - epoch);

    /// "45 min", "3 h", "2d 4h".
    public static string Duracion(long segundos)
    {
        segundos = Math.Max(0, segundos);
        if (segundos < 3600) return $"{segundos / 60} min";
        if (segundos < 86400) return $"{segundos / 3600} h";
        return $"{segundos / 86400}d {segundos % 86400 / 3600}h";
    }

    /// "en 2 h 10 min", "en 25 min", "en 3 d".
    public static string Falta(long segundos)
    {
        segundos = Math.Max(0, segundos);
        if (segundos < 3600) return $"en {Math.Max(1, segundos / 60)} min";
        if (segundos < 86400)
        {
            long h = segundos / 3600, m = segundos % 3600 / 60;
            return m > 0 ? $"en {h} h {m} min" : $"en {h} h";
        }
        return $"en {segundos / 86400} d";
    }

    public static string Plural(int n, string s, string p) => n == 1 ? $"1 {s}" : $"{n} {p}";

    /// Marca de sesiones olvidadas: «1 olvidada · 2 d», «3 olvidadas · 26 h».
    public static string Olvidadas(int n, long edad) =>
        $"{Plural(n, "olvidada", "olvidadas")}" + (edad > 0 ? $" · {Edad(edad)}" : "");

    /// "hoy 18:00", "mañana 09:00", "jue 18:00" (dentro de la semana) o como Cuando.
    public static string DiaHora(long epoch, long ahora)
    {
        var t = DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime();
        var hoy = DateTimeOffset.FromUnixTimeSeconds(ahora).ToLocalTime().Date;
        if (t.Date == hoy) return $"hoy {t:HH:mm}";
        if (t.Date == hoy.AddDays(1)) return $"mañana {t:HH:mm}";
        if (t.Date > hoy && t.Date < hoy.AddDays(7)) return $"{t.ToString("ddd", Es).TrimEnd('.')} {t:HH:mm}";
        return Cuando(epoch, ahora);
    }

    /// Lista legible: "A", "A y B", "A, B y C".
    public static string Lista(IReadOnlyList<string> l) => l.Count switch
    {
        0 => "",
        1 => l[0],
        _ => string.Join(", ", l.Take(l.Count - 1)) + " y " + l[^1],
    };

    /// "hoy 18:59", "mañana 09:00" o "mar 8, 09:59" (hora local del sistema).
    public static string Cuando(long epoch, long ahora)
    {
        var t = DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime();
        var hoy = DateTimeOffset.FromUnixTimeSeconds(ahora).ToLocalTime().Date;
        if (t.Date == hoy) return $"hoy {t:HH:mm}";
        if (t.Date == hoy.AddDays(1)) return $"mañana {t:HH:mm}";
        string dia = t.ToString("ddd", Es).TrimEnd('.');
        return $"{dia} {t.Day}, {t:HH:mm}";
    }
}
