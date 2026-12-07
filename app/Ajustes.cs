using System.Text.Json;
using System.Text.Json.Serialization;

namespace PanelEquipos;

/// Preferencias guardadas en %LOCALAPPDATA%\PanelEquipos\ajustes.json.
internal sealed class Ajustes
{
    public double Zoom { get; set; } = 1.25;          // zoom de la ficha: 1.0, 1.25, 1.5
    public double ZoomTira { get; set; } = 1.25;      // zoom independiente de la tira flotante
    public bool Fija { get; set; }                     // ficha abierta y siempre visible
    public int? FijaX { get; set; }
    public int? FijaY { get; set; }

    public bool ResumenBarra { get; set; } = true;     // integrado en la barra de Windows 11 (48 px)
    public bool ResumenTira { get; set; } = false;     // tira flotante movible (independiente, pueden ir ambas)
    public int? TiraX { get; set; }
    public int? TiraY { get; set; }

    public string Filtro { get; set; } = "agentes";    // "agentes" (por defecto), "todos", "avisos", "red"

    // Campos heredados para migracion transparente desde versiones anteriores
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Resumen { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? EnBarra { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? ResumenX { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? ResumenY { get; set; }

    static string Ruta => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PanelEquipos", "ajustes.json");

    public static Ajustes Cargar()
    {
        try
        {
            var a = JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(Ruta)) ?? new();
            // Migracion de claves antiguas (Resumen/EnBarra/ResumenX/ResumenY)
            if (a.Resumen.HasValue)
            {
                bool eraEnBarra = a.EnBarra ?? true;
                a.ResumenBarra = a.Resumen.Value && eraEnBarra;
                a.ResumenTira = a.Resumen.Value && !eraEnBarra;
                a.Resumen = null;
                a.EnBarra = null;
            }
            if (a.TiraX is null && a.ResumenX.HasValue) { a.TiraX = a.ResumenX; a.ResumenX = null; }
            if (a.TiraY is null && a.ResumenY.HasValue) { a.TiraY = a.ResumenY; a.ResumenY = null; }
            if (a.ZoomTira <= 0) a.ZoomTira = 1.25;
            return a;
        }
        catch { return new(); }
    }

    public void Guardar()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Ruta)!);
            File.WriteAllText(Ruta, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* sin permisos: se pierde la preferencia, nada mas */ }
    }
}
