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
