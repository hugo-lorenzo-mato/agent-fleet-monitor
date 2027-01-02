namespace PanelEquipos;

/// Todo lo que necesita un estilo de resumen (barra o tira) para componerse.
internal sealed class ContextoResumen
{
    public Estado? Datos { get; init; }
    public ResultadoAvisos Avisos { get; init; } = ResultadoAvisos.Vacio;
    public Contenido Contenido { get; init; } = new();
    public Umbrales Umbrales { get; init; } = new();
    public bool EnBarra { get; init; }
    public bool Clara { get; init; }
    /// Alto objetivo en px reales (la barra de tareas manda; en la tira, 0 = natural).
    public int Alto { get; init; }
    public DisposicionBarra Disposicion { get; init; } = DisposicionBarra.Auto;
    /// Ancho maximo en px reales; 0 = sin limite.
    public int AnchoMaximo { get; init; }
    public string? Error { get; init; }
    public bool Leyendo { get; init; }
    /// Environment.TickCount64 de la proxima lectura (cuenta atras).
    public long? ProximaTick { get; init; }
    public long Ahora { get; init; } = Formato.Ahora;
}

internal interface IEstiloResumen
{
    /// Compone (o solo mide si l.G es null) y devuelve el tamaño ocupado.
    Size Componer(Lienzo l, ContextoResumen c);
}

/// Colores del resumen: barra (tema claro u oscuro de Windows) o tira (oscura).
internal readonly record struct Paleta(Color Fondo, Color CapBg, Color CapBd, Color Txt, Color Tenue, Color Claude, Color Codex, Color Antigravity, bool Clara)
{
    public static Paleta Para(bool barra, bool clara) => barra
        ? new(Formato.BarraFondo(clara), Formato.BarraCapsula(clara), Formato.BarraCapsulaBorde(clara), Formato.BarraTexto(clara),
              Formato.BarraTenue(clara), Formato.BarraClaude(clara), Formato.BarraCodex(clara), Formato.BarraAntigravity(clara), clara)
        : new(Formato.Fondo, Formato.Tarjeta, Formato.Borde, Formato.Texto, Formato.Tenue, Formato.Claude, Formato.Codex, Formato.Antigravity, false);

    public Color Sev(Severidad? s) => Formato.PorSeveridad(s, Clara);
    public Color Verde => Formato.PorSeveridad(null, Clara);
    public Color Ambar => Clara ? ColorTranslator.FromHtml("#9A6700") : Formato.Amarillo;
}

/// Lo que se muestra de cada equipo en un resumen, ya interpretado.
internal sealed record InfoEquipo(
    Equipo Q, bool Online, bool SshFallo, Severidad? Sev, string? Problema, int ProblemasExtra,
    CuotaDom? Cl, CuotaDom? Cx, int Activas, int Abiertas, int Agentes, string? RecursosTexto)
{
    public bool EsAgente => Analisis.EsEquipoConAgentes(Q);
    /// Medicion en marcha (patron «midiendo» de equipos.json) segun la lectura actual.
    public bool Midiendo { get; init; }
    /// Limite por modelo de Claude en umbral de atencion y por encima de la cuota general.
    public CuotaDom? ModeloAviso { get; init; }
    /// Total de procesos de agentes en marcha (incluye workers, daemons y sandboxes).
    public int Procesos { get; init; }
    /// Workers no interactivos en marcha (claude -p, codex exec, agy -p).
    public int Workers { get; init; }
    /// Estado vivo de Antigravity (AGY) cuando esta habilitado.
    public int AgyActivas { get; init; }
    public int AgyTotal { get; init; }
    public int AgyAgentes { get; init; }
    public int AgyProcesos { get; init; }
    /// Texto ya interpretado para AGY en barra/tira («1/2», «—/2», «—» o null si no se muestra).
    public string? AgyTexto { get; init; }
}

internal static class SeleccionResumen
{
    /// Equipos del resumen segun el contenido elegido. Orden estable (el de equipos.json).
    public static List<InfoEquipo> Equipos(ContextoResumen c)
    {
        var l = new List<InfoEquipo>();
        foreach (var q in c.Datos?.Equipos ?? new())
        {
            bool online = Analisis.EnLinea(q) || q.SshFallando;
            if (!online && !c.Contenido.Desconectados) continue;
            bool agente = Analisis.EsEquipoConAgentes(q, c.Contenido, c.Datos, c.Ahora, c.Umbrales.DatosViejosSeg);
            if (!agente)
            {
                bool conProblema = q.SshFallando
                    || (c.Contenido.Recursos != ModoRecursos.Nunca
                        && c.Avisos.DeEquipo(q.Nombre).Any(a => a.Categoria == CategoriaAviso.Recursos));
                if (!(c.Contenido.SinAgentes || (online && conProblema))) continue;
                if (!online && q.Acceso == "sin acceso" && q.Tailscale is null) continue;
            }
            l.Add(Info(c, q, online));
        }
        return l;
    }

    public static InfoEquipo Info(ContextoResumen c, Equipo q, bool online)
    {
        var avisos = c.Avisos.DeEquipo(q.Nombre).ToList();
        var problemas = c.Contenido.Recursos == ModoRecursos.Nunca
            ? avisos.Where(a => a.Categoria == CategoriaAviso.Conexion).ToList()
            : avisos.Where(a => a.Categoria != CategoriaAviso.Cuota).ToList();
        Severidad? sev = avisos.Count == 0 ? null : avisos.Max(a => a.Severidad);
        var ses = Analisis.SesionesVivas(q, c.Datos, c.Ahora, c.Umbrales.DatosViejosSeg);
        var cn = c.Contenido;
        int activas = cn.Sesiones
            ? (cn.Claude ? ses?.ClaudeActivas ?? 0 : 0)
              + (cn.Codex ? ses?.CodexActivas ?? 0 : 0)
              + (cn.Antigravity ? ses?.AgyActivas ?? 0 : 0)
            : 0;
        int abiertas = cn.Sesiones
            ? (cn.Claude ? ses?.Claude ?? 0 : 0)
              + (cn.Codex ? ses?.Codex ?? 0 : 0)
              + (cn.Antigravity ? ses?.Agy ?? 0 : 0)
            : 0;
        int agentes = cn.Subagentes
            ? (cn.Claude ? ses?.ClaudeAgentes ?? 0 : 0)
              + (cn.Codex ? ses?.CodexAgentes ?? 0 : 0)
              + (cn.Antigravity ? ses?.AgyAgentes ?? 0 : 0)
            : 0;
        int procesos = cn.Sesiones
            ? (cn.Claude ? ses?.ClaudeProcesosEfectivos ?? 0 : 0)
              + (cn.Codex ? ses?.CodexProcesosEfectivos ?? 0 : 0)
              + (cn.Antigravity ? ses?.AgyProcesosEfectivos ?? 0 : 0)
            : 0;
        int workers = cn.Sesiones
            ? (cn.Claude ? ses?.ClaudeWorkers ?? 0 : 0)
              + (cn.Codex ? ses?.CodexWorkers ?? 0 : 0)
              + (cn.Antigravity ? ses?.AgyWorkers ?? 0 : 0)
            : 0;
        string? recursos = null;
        if (cn.Recursos == ModoRecursos.Siempre && q.Recursos is { } r && problemas.Count == 0)
            recursos = $"CPU {Formato.Pct(r.Cpu)} · RAM {Formato.Pct(r.RamPct)}";
        long lim = c.Umbrales.CuotaAntiguaSeg;
        var cl = cn.Claude ? Analisis.PeorClaude(q.Claude, c.Ahora, cn.Cinco, lim) : null;
        var cx = cn.Codex ? Analisis.PeorCodex(q.Codex, c.Ahora, cn.Cinco, lim) : null;
        CuotaDom? modeloAviso = null;
        if (cn.Claude && Analisis.PeorModeloClaude(q.Claude, c.Ahora, lim) is { } mod
            && mod.UsadoRedondeado >= c.Umbrales.CuotaAtencion
            && (cl is null || cl.Value.Reiniciada || mod.Pct > cl.Value.Pct)
            && !(mod.Viejo && cn.DatosAntiguos == ModoAntiguos.Ocultar))
            modeloAviso = mod;
        bool agyActOk = q.Antigravity?.Actividad != false;
        int agyAct = cn.Antigravity && cn.Sesiones && agyActOk ? ses?.AgyActivas ?? 0 : 0;
        int agyTot = cn.Antigravity && cn.Sesiones ? ses?.Agy ?? 0 : 0;
        int agyAg = cn.Antigravity && cn.Subagentes && agyActOk ? ses?.AgyAgentes ?? 0 : 0;
        bool soloAgy = q.TieneAntigravity && cl is null && cx is null;
        string? agyTexto = !cn.Antigravity || !cn.Sesiones ? null
            : ses is null ? (soloAgy ? "—" : null)
            : agyTot > 0 || soloAgy ? (agyActOk ? $"{agyAct}/{agyTot}" : $"—/{agyTot}") : null;
        return new InfoEquipo(q, online, q.SshFallando, sev,
            problemas.FirstOrDefault()?.Corto, Math.Max(0, problemas.Count - 1),
            cl, cx, activas, abiertas, agentes, recursos)
        {
            Midiendo = online && !q.SshFallando && Analisis.Midiendo(q, c.Datos, c.Ahora, c.Umbrales.DatosViejosSeg),
            ModeloAviso = modeloAviso,
            Procesos = procesos,
            Workers = workers,
            AgyActivas = agyAct,
            AgyTotal = agyTot,
            AgyAgentes = agyAg,
            AgyProcesos = cn.Antigravity && cn.Sesiones ? ses?.AgyProcesosEfectivos ?? 0 : 0,
            AgyTexto = agyTexto,
        };
    }

    /// Totales de actividad y procesos en toda la flota conectada.
    public static (int activas, int agentes, int procesos, int abiertas) ResumenFlota(IEnumerable<InfoEquipo> items)
    {
        int act = 0, ag = 0, proc = 0, ab = 0;
        foreach (var it in items)
        {
            if (!it.Online) continue;
            act += it.Activas;
            ag += it.Agentes;
            proc += it.Procesos;
            ab += it.Abiertas;
        }
        return (act, ag, proc, ab);
    }

    /// Etiqueta breve del indicador global de flota («18 trab. · 24p», «18t», «12 proc.»).
    public static string? TextoFlota(int activas, int agentes, int procesos, bool compacto)
    {
        if (activas > 0)
        {
            string base_ = compacto ? $"{activas}t" : $"{activas} trab.";
            if (agentes > 0) base_ += compacto ? $"+{agentes}" : $" +{agentes}";
            if (!compacto && procesos > activas) base_ += $" · {procesos}p";
            return base_;
        }
        if (agentes > 0)
            return compacto ? $"+{agentes} sub." : $"+{agentes} sub." + (procesos > 0 ? $" · {procesos}p" : "");
        if (procesos > 0)
            return compacto ? $"{procesos}p" : $"{procesos} proc.";
        return null;
    }

    /// «⚠ hace 12 min» si los datos son viejos o la ultima lectura fallo.
    public static string? MarcaAntiguedad(ContextoResumen c)
    {
        if (c.Datos is null) return null;
        long edad = Analisis.EdadDatos(c.Datos, c.Ahora);
        if (edad > c.Umbrales.DatosViejosSeg || (c.Error != null && edad > 90))
            return "⚠ hace " + PanelEquipos.Texto.Edad(edad);
        return null;
    }

    /// Texto de la cuenta atras: «42 s» o «↻» mientras lee.
    public static string CuentaAtras(ContextoResumen c) =>
        c.Leyendo ? "↻" : c.ProximaTick is long px ? $"{Math.Max(0, (px - Environment.TickCount64 + 999) / 1000)} s" : "";

    public static IEstiloResumen Barra(EstiloBarra e) => e switch
    {
        EstiloBarra.TablaCompacta => new EstiloTablaCompacta(),
        EstiloBarra.Minimo => new EstiloMinimo(),
        _ => new EstiloCapsulas(),
    };

    public static IEstiloResumen Tira(EstiloTira e) => e == EstiloTira.Capsulas ? new EstiloCapsulas() : new EstiloTablaClasica();

    /// Renderiza un estilo a bitmap (vista previa y capturas).
    public static Bitmap Bitmap(IEstiloResumen estilo, ContextoResumen c, float escala, Fuentes fuentes)
    {
        var p = Paleta.Para(c.EnBarra, c.Clara);
        var med = new Lienzo(null, escala, fuentes, p.Fondo);
        var tam = estilo.Componer(med, c);
        var bmp = new Bitmap(Math.Max(1, tam.Width), Math.Max(1, tam.Height));
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(p.Fondo);
        estilo.Componer(new Lienzo(g, escala, fuentes, p.Fondo), c);
        return bmp;
    }
}
