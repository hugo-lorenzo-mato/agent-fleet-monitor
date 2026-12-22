namespace PanelEquipos;

public enum TramoIcono { Gris, Verde, Amarillo, Naranja, Rojo }

/// Color y tooltip del icono de la bandeja: el tramo de la cuota que manda
/// (verde < 50, amarillo 50-69, naranja 70-84, rojo >= 85, sobre el porcentaje
/// usado redondeado) y, por encima, el peor aviso activo no silenciado:
/// Atencion lo pone naranja (salvo que ya sea rojo) y Critico rojo. Sin cuota
/// ni avisos, gris.
public static class EstadoIcono
{
    public static TramoIcono Tramo(double? pct, Severidad? peorAviso)
    {
        TramoIcono t = pct is double m
            ? (Math.Round(m) >= 85 ? TramoIcono.Rojo : Math.Round(m) >= 70 ? TramoIcono.Naranja : Math.Round(m) >= 50 ? TramoIcono.Amarillo : TramoIcono.Verde)
            : peorAviso switch { Severidad.Critico => TramoIcono.Rojo, Severidad.Atencion => TramoIcono.Naranja, _ => TramoIcono.Gris };
        if (peorAviso == Severidad.Critico) return TramoIcono.Rojo;
        if (peorAviso == Severidad.Atencion && t != TramoIcono.Rojo) return TramoIcono.Naranja;
        return t;
    }

    /// Tooltip corto del icono (max. 63 caracteres por limite de NotifyIcon):
    /// deja explicito que la cifra representa cuota usada.
    public static string Tooltip(CuotaDom? claude, CuotaDom? codex, ResultadoAvisos avisos, bool gris)
    {
        if (gris) return "Agent Fleet Monitor";
        static string? Parte(string nombre, CuotaDom? d)
        {
            if (d is not { } v || v.Reiniciada) return null;
            string pre = v.Viejo ? "~" : "";
            string suf = v.EsCinco ? " 5h" : v.EsModelo ? $" {v.Etiqueta}" : "";
            return $"{nombre} {pre}{v.UsadoRedondeado}%{suf}";
        }
        var largas = new[] { Parte("Claude", claude), Parte("Codex", codex) }.Where(s => s != null).ToList();
        string av = avisos.Cuenta > 0 ? Texto.Plural(avisos.Cuenta, "aviso", "avisos") : "";
        if (largas.Count == 0)
        {
            string s = $"Agent Fleet Monitor · {avisos.Encabezado}";
            return s.Length > 63 ? s[..63] : s;
        }
        string full = "Cuota usada: " + string.Join(" · ", largas) + (av.Length > 0 ? $" · {av}" : "");
        if (full.Length <= 63) return full;
        var cortas = new[] { Parte("Cl", claude), Parte("Cx", codex) }.Where(s => s != null).ToList();
        string compacta = "Usado: " + string.Join(" · ", cortas) + (av.Length > 0 ? $" · {av}" : "");
        return compacta.Length > 63 ? compacta[..63] : compacta;
    }
}
