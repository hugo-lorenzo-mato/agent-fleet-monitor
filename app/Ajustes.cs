using System.Text.Json;

namespace PanelEquipos;

/// Preferencias guardadas en %LOCALAPPDATA%\PanelEquipos\ajustes.json.
internal sealed class Ajustes
{
    public double Zoom { get; set; } = 1.0;            // 1.0 normal, 1.25 grande, 1.5 muy grande
    public bool Fija { get; set; }                     // ficha abierta y siempre visible
    public int? FijaX { get; set; }
    public int? FijaY { get; set; }
    public bool Resumen { get; set; } = true;          // resumen visible en la barra de tareas
    public bool EnBarra { get; set; } = true;          // integrado dentro de la barra de Windows 11 (48 px)
    public int? ResumenX { get; set; }
    public int? ResumenY { get; set; }
    public string Filtro { get; set; } = "agentes";    // "agentes" (por defecto), "todos", "avisos", "red"

    static string Ruta => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PanelEquipos", "ajustes.json");

    public static Ajustes Cargar()
    {
        try { return JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(Ruta)) ?? new(); }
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
