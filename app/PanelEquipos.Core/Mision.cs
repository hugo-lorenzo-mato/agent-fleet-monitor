using System.Text.Json.Serialization;

namespace PanelEquipos;

/// Fichero Markdown de pendientes de una mision (campo «pendientes» de
/// equipos.json), tal como lo lee cuota.sh en el Ubuntu de su equipo: una entrada
/// por seccion «## N. Titulo» con el principio de su primer parrafo.
public sealed class FuentePendientes
{
    List<SeccionMision> _secciones = new();

    [JsonPropertyName("archivo")] public string? Archivo { get; set; }
    [JsonPropertyName("existe")] public bool Existe { get; set; }
    [JsonPropertyName("modificado")] public long? Modificado { get; set; }
    /// Secciones del fichero (se envian las ultimas 500 como mucho).
    [JsonPropertyName("total")] public int? Total { get; set; }
    [JsonPropertyName("secciones"), JsonConverter(typeof(ListaTolerante<SeccionMision>))]
    public List<SeccionMision> Secciones { get => _secciones; set => _secciones = value ?? new(); }
}

public sealed class SeccionMision
{
    [JsonPropertyName("n")] public int N { get; set; }
    [JsonPropertyName("titulo")] public string? Titulo { get; set; }
    /// Primeros caracteres del primer parrafo («**RESUELTO…», «_Abierto…_»…).
    [JsonPropertyName("inicio")] public string? Inicio { get; set; }
}

/// Que secciones siguen pendientes de respuesta.
public static class Pendientes
{
    /// Marcas de seccion cerrada en el titulo: «(Hecho», «(Retirado», «(Cerrado»,
    /// «(Resuelto» y «(Respondido», en cualquier posicion y sin distinguir mayusculas.
    static readonly string[] Cierres = { "Hecho", "Retirado", "Cerrado", "Resuelto", "Respondido" };
    /// Primer parrafo que cierra la seccion.
    static readonly string[] Respuestas = { "**RESPONDIDO", "**RESUELTO" };

    public static bool EsPendiente(SeccionMision s)
    {
        string t = (s.Titulo ?? "").Trim();
        foreach (var c in Cierres)
        {
            if (t.Contains("(" + c, StringComparison.OrdinalIgnoreCase)) return false;
            // Tambien un titulo que EMPIEZA por la marca en mayusculas y sin parentesis
            // («RESUELTO el 13-12 …»); «Cerrado el acceso…» en minusculas sigue pendiente.
            string mayus = c.ToUpperInvariant();
            if (t.StartsWith(mayus, StringComparison.Ordinal)
                && (t.Length == mayus.Length || !char.IsLetter(t[mayus.Length]))) return false;
        }
        string ini = (s.Inicio ?? "").TrimStart();
        return !Respuestas.Any(r => ini.StartsWith(r, StringComparison.Ordinal));
    }

    /// Secciones pendientes en el orden del fichero (sin repetir numero).
    public static List<SeccionMision> De(FuentePendientes? f) =>
        f is null || !f.Existe
            ? new()
            : f.Secciones.Where(s => s is not null && EsPendiente(s)).GroupBy(s => s.N).Select(g => g.First()).ToList();

    /// «§12 Título», recortado a max caracteres con «…».
    public static string Etiqueta(SeccionMision s, int max = 72)
    {
        string t = $"§{s.N} {(s.Titulo ?? "").Trim()}".TrimEnd();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }
}
