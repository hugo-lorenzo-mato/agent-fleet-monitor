using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PanelEquipos;

public enum EstiloBarra { Capsulas, TablaCompacta, Minimo }
public enum DisposicionBarra { Auto, UnaFila, DosFilas, Compacta }
public enum Tamano { Pequeno, Normal, Grande, MuyGrande }
public enum EstiloTira { TablaClasica, Capsulas }
public enum EstiloFicha { Tarjetas, ListaCompacta }
public enum PresetContenido { SoloCuotas, Agentes, Completo, Personalizado }
public enum ModoRecursos { Nunca, SoloProblemas, Siempre }
public enum ModoAntiguos { Atenuar, MostrarEdad, Ocultar }

/// Resumen integrado en la barra de Windows 11 (48 px).
public sealed class AjustesBarra
{
    public bool Visible { get; set; } = true;
    public EstiloBarra Estilo { get; set; } = EstiloBarra.Capsulas;
    public DisposicionBarra Disposicion { get; set; } = DisposicionBarra.Auto;
    public Tamano Tamano { get; set; } = Tamano.Normal;
    /// Ancho maximo en px logicos (96 ppp); 0 = el hueco libre de la barra.
    public int AnchoMaximo { get; set; }
}

/// Tira flotante movible por el escritorio.
public sealed class AjustesTira
{
    public bool Visible { get; set; }
    public EstiloTira Estilo { get; set; } = EstiloTira.TablaClasica;
    /// Para el estilo Cápsulas (Auto, 1 fila o 2 filas).
    public DisposicionBarra Disposicion { get; set; } = DisposicionBarra.DosFilas;
    public Tamano Tamano { get; set; } = Tamano.Grande;
    public int? X { get; set; }
    public int? Y { get; set; }
}

/// Ficha de detalle (emergente al pasar el raton o fija).
public sealed class AjustesFicha
{
    public EstiloFicha Estilo { get; set; } = EstiloFicha.Tarjetas;
    public Tamano Tamano { get; set; } = Tamano.Grande;
    /// "agentes" (por defecto), "todos", "avisos" o "red".
    public string PestanaInicial { get; set; } = "agentes";
    /// 0 = automatico; 1, 2 o 3 columnas fijas.
    public int Columnas { get; set; }
    /// La ficha fija queda por encima de las demas ventanas.
    public bool SiempreEncima { get; set; } = true;
    public bool Fija { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }

    public static readonly string[] Pestanas = { "agentes", "todos", "avisos", "red" };
}

/// Que informacion se muestra (comun a barra, tira y ficha).
public sealed class Contenido
{
    public PresetContenido Preset { get; set; } = PresetContenido.Agentes;
    public bool Claude { get; set; } = true;
    public bool Codex { get; set; } = true;
    /// Sesiones y procesos de Antigravity (AGY).
    public bool Antigravity { get; set; } = true;
    /// Ventana de 5 h (si no, solo semanal y limites por modelo).
    public bool Cinco { get; set; } = true;
    /// Sesiones abiertas y cuantas trabajan.
    public bool Sesiones { get; set; } = true;
    public bool Subagentes { get; set; } = true;
    public ModoRecursos Recursos { get; set; } = ModoRecursos.SoloProblemas;
    /// Equipos sin agentes en la barra y la tira (en la ficha: pestaña «Todos»).
    public bool SinAgentes { get; set; }
    public bool Desconectados { get; set; } = true;
    public ModoAntiguos DatosAntiguos { get; set; } = ModoAntiguos.Atenuar;
    /// Segundos hasta la proxima lectura (tira clásica y ficha).
    public bool CuentaAtras { get; set; } = true;

    public static Contenido DePreset(PresetContenido p)
    {
        var c = new Contenido();
        c.AplicarPreset(p);
        return c;
    }

    /// Fija las casillas del preset (Personalizado no cambia nada).
    public void AplicarPreset(PresetContenido p)
    {
        Preset = p;
        switch (p)
        {
            case PresetContenido.SoloCuotas:
                (Claude, Codex, Antigravity, Cinco, Sesiones, Subagentes) = (true, true, false, true, false, false);
                (Recursos, SinAgentes, Desconectados, DatosAntiguos, CuentaAtras) = (ModoRecursos.Nunca, false, false, ModoAntiguos.Atenuar, false);
                break;
            case PresetContenido.Agentes:
                (Claude, Codex, Antigravity, Cinco, Sesiones, Subagentes) = (true, true, true, true, true, true);
                (Recursos, SinAgentes, Desconectados, DatosAntiguos, CuentaAtras) = (ModoRecursos.SoloProblemas, false, true, ModoAntiguos.Atenuar, true);
                break;
            case PresetContenido.Completo:
                (Claude, Codex, Antigravity, Cinco, Sesiones, Subagentes) = (true, true, true, true, true, true);
                (Recursos, SinAgentes, Desconectados, DatosAntiguos, CuentaAtras) = (ModoRecursos.Siempre, true, true, ModoAntiguos.MostrarEdad, true);
                break;
        }
    }

    /// Preset al que corresponden las casillas actuales (o Personalizado).
    public PresetContenido Detectar()
    {
        foreach (var p in new[] { PresetContenido.Agentes, PresetContenido.SoloCuotas, PresetContenido.Completo })
            if (Iguales(DePreset(p))) return p;
        return PresetContenido.Personalizado;
    }

    bool Iguales(Contenido o) =>
        Claude == o.Claude && Codex == o.Codex && Antigravity == o.Antigravity && Cinco == o.Cinco && Sesiones == o.Sesiones && Subagentes == o.Subagentes
        && Recursos == o.Recursos && SinAgentes == o.SinAgentes && Desconectados == o.Desconectados
        && DatosAntiguos == o.DatosAntiguos && CuentaAtras == o.CuentaAtras;
}

/// Preferencias guardadas en %LOCALAPPDATA%\PanelEquipos\ajustes.json (esquema v2).
public sealed class Ajustes
{
    public const int VersionActual = 2;

    public int Version { get; set; } = VersionActual;
    public AjustesBarra Barra { get; set; } = new();
    public AjustesTira Tira { get; set; } = new();
    public AjustesFicha Ficha { get; set; } = new();
    public Contenido Contenido { get; set; } = new();
    public Umbrales Umbrales { get; set; } = new();
    /// Globos de Windows para avisos nuevos (cuotas frescas y recursos críticos).
    public bool Globos { get; set; } = true;
    /// Distro de WSL donde vive el recolector.
    public string Distro { get; set; } = "Ubuntu";
    /// Avisos silenciados desde la pestaña Avisos: clave → hasta (epoch). Ver Silencios.
    public Dictionary<string, long> Silenciados { get; set; } = new();

    public static readonly JsonSerializerOptions OpcionesJson = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public Ajustes Clonar() =>
        JsonSerializer.Deserialize<Ajustes>(JsonSerializer.Serialize(this, OpcionesJson), OpcionesJson)!.Normalizar();

    /// Zoom de cada superficie segun su tamaño.
    public static double ZoomFicha(Tamano t) => t switch
    {
        Tamano.Pequeno => 0.9, Tamano.Normal => 1.0, Tamano.Grande => 1.25, _ => 1.5,
    };

    /// Hasta donde puede reducirse la ficha para caber en pantalla sin desplazarse: nunca
    /// hasta el tamaño inferior (si no, «Grande» se veria igual que «Normal»). Mas abajo,
    /// la ficha conserva su tamaño y se desplaza con la rueda.
    public static double ZoomFichaMinimo(Tamano t) =>
        t == Tamano.Pequeno ? 0 : (ZoomFicha(t) + ZoomFicha(t - 1)) / 2;

    public static double ZoomTira(Tamano t) => t switch
    {
        Tamano.Pequeno => 0.85, Tamano.Normal => 1.0, Tamano.Grande => 1.25, _ => 1.5,
    };

    public static double ZoomBarra(Tamano t) => t switch
    {
        Tamano.Pequeno => 0.88, Tamano.Normal => 1.0, _ => 1.12,
    };

    /// Tamaño equivalente a un zoom de la version 1 (1.0, 1.25, 1.5).
    public static Tamano TamanoDesdeZoom(double z) =>
        z < 0.95 ? Tamano.Pequeno : z < 1.12 ? Tamano.Normal : z < 1.4 ? Tamano.Grande : Tamano.MuyGrande;

    /// Corrige valores fuera de rango y objetos ausentes.
    public Ajustes Normalizar()
    {
        Version = VersionActual;
        Barra ??= new();
        Tira ??= new();
        Ficha ??= new();
        Contenido ??= new();
        Umbrales = (Umbrales ?? new()).Normalizar();
        Silenciados = Silenciados is null ? new() : new Dictionary<string, long>(Silenciados.Where(kv => !string.IsNullOrEmpty(kv.Key)));
        Barra.Estilo = Definido(Barra.Estilo, EstiloBarra.Capsulas);
        Barra.Disposicion = Definido(Barra.Disposicion, DisposicionBarra.Auto);
        Barra.Tamano = Definido(Barra.Tamano, Tamano.Normal);
        if (Barra.Tamano == Tamano.MuyGrande) Barra.Tamano = Tamano.Grande;
        Barra.AnchoMaximo = Math.Clamp(Barra.AnchoMaximo, 0, 6000);
        Tira.Estilo = Definido(Tira.Estilo, EstiloTira.TablaClasica);
        Tira.Disposicion = Definido(Tira.Disposicion, DisposicionBarra.DosFilas);
        Tira.Tamano = Definido(Tira.Tamano, Tamano.Grande);
        Ficha.Estilo = Definido(Ficha.Estilo, EstiloFicha.Tarjetas);
        Ficha.Tamano = Definido(Ficha.Tamano, Tamano.Grande);
        if (!AjustesFicha.Pestanas.Contains(Ficha.PestanaInicial)) Ficha.PestanaInicial = "agentes";
        Ficha.Columnas = Math.Clamp(Ficha.Columnas, 0, 3);
        Contenido.Preset = Definido(Contenido.Preset, PresetContenido.Agentes);
        Contenido.Recursos = Definido(Contenido.Recursos, ModoRecursos.SoloProblemas);
        Contenido.DatosAntiguos = Definido(Contenido.DatosAntiguos, ModoAntiguos.Atenuar);
        if (Contenido.Preset != PresetContenido.Personalizado) Contenido.Preset = Contenido.Detectar();
        if (string.IsNullOrWhiteSpace(Distro) || Distro.Any(c => !(char.IsLetterOrDigit(c) || c is '.' or '-' or '_')))
            Distro = "Ubuntu";
        return this;
    }

    static T Definido<T>(T v, T def) where T : struct, Enum => Enum.IsDefined(v) ? v : def;
}

/// Lectura, migracion y guardado atomico de Ajustes.
public static class AlmacenAjustes
{
    public static string RutaPorDefecto => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PanelEquipos", "ajustes.json");

    /// Carga las preferencias. Si el fichero esta dañado se aparta como
    /// «.corrupto» (no se pierde) y se devuelven valores por defecto.
    public static Ajustes Cargar(string ruta, out string? problema)
    {
        problema = null;
        if (!File.Exists(ruta)) return new Ajustes().Normalizar();
        string texto;
        try { texto = File.ReadAllText(ruta); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problema = $"No se pudieron leer las preferencias: {ex.Message}";
            return new Ajustes().Normalizar();
        }
        try
        {
            return Migrar(JsonNode.Parse(texto, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            }));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            problema = "Preferencias dañadas: se usan las de fábrica (copia en ajustes.json.corrupto).";
            try { File.Copy(ruta, ruta + ".corrupto", overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return new Ajustes().Normalizar();
        }
    }

    /// Convierte cualquier version conocida (v1 plana o v2) al esquema actual.
    public static Ajustes Migrar(JsonNode? nodo)
    {
        if (nodo is not JsonObject o) return new Ajustes().Normalizar();
        int version = o["Version"] is JsonValue v && v.TryGetValue(out int n) ? n : 1;
        if (version >= 2)
        {
            var a2 = o.Deserialize<Ajustes>(Ajustes.OpcionesJson) ?? new Ajustes();
            // Compatibilidad con ajustes v2 anteriores sin la casilla Antigravity:
            // si el usuario tenía SoloCuotas, se mantiene SoloCuotas.
            if (o["Contenido"] is JsonObject co && co["Antigravity"] is null && a2.Contenido.Preset == PresetContenido.SoloCuotas)
                a2.Contenido.Antigravity = false;
            return a2.Normalizar();
        }

        // --- Version 1 (plana) ---
        var a = new Ajustes();
        double? D(string k) => o[k] is JsonValue x && x.TryGetValue(out double d) ? d : null;
        bool? B(string k) => o[k] is JsonValue x && x.TryGetValue(out bool b) ? b : null;
        int? I(string k) => o[k] is JsonValue x && x.TryGetValue(out int i) ? i : null;

        if (D("Zoom") is double zf && zf > 0) a.Ficha.Tamano = Ajustes.TamanoDesdeZoom(zf);
        if (D("ZoomTira") is double zt && zt > 0) a.Tira.Tamano = Ajustes.TamanoDesdeZoom(zt);
        a.Ficha.Fija = B("Fija") ?? false;
        a.Ficha.X = I("FijaX");
        a.Ficha.Y = I("FijaY");
        a.Barra.Visible = B("ResumenBarra") ?? true;
        a.Tira.Visible = B("ResumenTira") ?? false;
        a.Tira.X = I("TiraX") ?? I("ResumenX");
        a.Tira.Y = I("TiraY") ?? I("ResumenY");
        // Claves aun mas antiguas: Resumen + EnBarra.
        if (B("Resumen") is bool resumen)
        {
            bool enBarra = B("EnBarra") ?? true;
            a.Barra.Visible = resumen && enBarra;
            a.Tira.Visible = resumen && !enBarra;
        }
        // La pestaña que quedo abierta en v1 no se hereda: por defecto, «Con agentes».
        return a.Normalizar();
    }

    /// Escribe en «.tmp» y lo mueve encima (reemplazo atomico en el mismo volumen).
    public static bool Guardar(Ajustes a, string ruta, out string? problema)
    {
        problema = null;
        string tmp = ruta + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(fs, a, Ajustes.OpcionesJson);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, ruta, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problema = $"No se pudieron guardar las preferencias: {ex.Message}";
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}
