using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PanelEquipos;

/// Globos de Windows a partir de los MISMOS avisos que ve la ficha: solo para
/// causas nuevas o escaladas de gravedad (Atencion -> Critico), nunca para
/// datos antiguos, y sin repetir el globo si una cuota envejece y luego se
/// refresca antes del reinicio.
internal sealed class Notificador
{
    readonly NotifyIcon _icono;
    readonly Dictionary<string, Severidad> _anteriores = new();

    public Notificador(NotifyIcon icono) => _icono = icono;

    public static bool Notificable(Aviso a) =>
        a.Activo && !a.Antiguo &&
        (a.Categoria == CategoriaAviso.Cuota || (a.Categoria == CategoriaAviso.Recursos && a.Severidad == Severidad.Critico));

    public void Procesar(ResultadoAvisos r, bool globos)
    {
        var actuales = r.Activos.Where(Notificable).ToList();
        var nuevos = actuales
            .Where(a => !_anteriores.TryGetValue(a.Clave, out var prev) || a.Severidad > prev)
            .ToList();
        // Conservamos las claves presentes en Todos (aunque ahora sean antiguas) para no
        // repetir un globo si la cuota se refresca antes de reiniciarse.
        var vigentes = r.Todos.Select(a => a.Clave).ToHashSet();
        foreach (var k in _anteriores.Keys.Where(k => !vigentes.Contains(k)).ToList())
            _anteriores.Remove(k);
        foreach (var a in actuales)
            _anteriores[a.Clave] = _anteriores.TryGetValue(a.Clave, out var prev) && prev > a.Severidad ? prev : a.Severidad;

        if (!globos || nuevos.Count == 0) return;
        if (nuevos.Count > 1)
        {
            _icono.ShowBalloonTip(8000, r.Encabezado, string.Join(" · ", nuevos.Take(3).Select(a => a.Titulo)),
                nuevos.Any(a => a.Severidad == Severidad.Critico) ? ToolTipIcon.Error : ToolTipIcon.Warning);
            return;
        }
        var a0 = nuevos[0];
        string texto = PanelEquipos.Texto.Lista(a0.Afectados.Count > 0 ? a0.Afectados : new[] { a0.Equipo }) + " · " + a0.Detalle;
        _icono.ShowBalloonTip(8000, a0.Titulo, texto.Length > 200 ? texto[..200] : texto,
            a0.Severidad == Severidad.Critico ? ToolTipIcon.Error : ToolTipIcon.Warning);
    }
}

/// Icono de la bandeja: cifra de la peor cuota vigente sobre un fondo cuyo
/// color sale de esa cuota y de la severidad maxima de los avisos activos no
/// silenciados (los silenciados ya no estan en ResultadoAvisos.Activos).
internal sealed class IconoBandeja : IDisposable
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);

    readonly NotifyIcon _icono;
    IntPtr _h;

    public IconoBandeja(NotifyIcon icono) => _icono = icono;

    /// Peores cuotas vigentes (frescas primero entre cuentas) respetando Contenido y Umbrales.
    public static (CuotaDom? peor, CuotaDom? claude, CuotaDom? codex) PeoresCuotas(
        Estado? e, long ahora, Contenido? contenido = null, Umbrales? umbrales = null)
    {
        if (e is null) return (null, null, null);
        var cn = contenido ?? new Contenido();
        long lim = (umbrales ?? new Umbrales()).CuotaAntiguaSeg;
        var eqs = e.Equipos.Where(q => cn.Desconectados || Analisis.EnLinea(q)).ToList();
        var cl = cn.Claude ? PiezasBarra.PeorDeFlota(eqs.Select(q => Analisis.PeorClaude(q.Claude, ahora, cn.Cinco, lim))) : null;
        var cx = cn.Codex ? PiezasBarra.PeorDeFlota(eqs.Select(q => Analisis.PeorCodex(q.Codex, ahora, cn.Cinco, lim))) : null;
        var peor = PiezasBarra.PeorDeFlota(new[] { cl, cx });
        return (peor, cl, cx);
    }

    public static CuotaDom? PeorCuota(Estado? e, long ahora, Contenido? contenido = null, Umbrales? umbrales = null) =>
        PeoresCuotas(e, ahora, contenido, umbrales).peor;

    public void Poner(Estado? e, ResultadoAvisos avisos, bool gris, Contenido? contenido = null, Umbrales? umbrales = null)
    {
        var (peor, cl, cx) = gris ? (null, null, null) : PeoresCuotas(e, Formato.Ahora, contenido, umbrales);
        int n;
        try { n = GetSystemMetricsForDpi(49 /* SM_CXSMICON */, Flotante.DpiBarra()); }
        catch (EntryPointNotFoundException) { n = 16; }
        n = Math.Max(16, n);
        using var bmp = Dibujar(peor?.Pct, gris ? null : avisos.Maxima, n);
        IntPtr h = bmp.GetHicon();
        var anterior = _icono.Icon;
        _icono.Icon = Icon.FromHandle(h);
        anterior?.Dispose();
        if (_h != IntPtr.Zero) DestroyIcon(_h);
        _h = h;

        _icono.Text = EstadoIcono.Tooltip(cl, cx, avisos, gris);
    }

    /// Fondo segun la cuota (y como minimo el color de la severidad de los
    /// avisos); tinta oscura sobre colores claros para un contraste >= 4.5:1.
    internal static Bitmap Dibujar(double? max, Severidad? avisos, int n)
    {
        var bmp = new Bitmap(n, n);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        // Tramo de la cuota y, por encima, el peor aviso activo NO silenciado (EstadoIcono).
        Color fondo = EstadoIcono.Tramo(max, avisos) switch
        {
            TramoIcono.Rojo => Formato.Rojo, TramoIcono.Naranja => Formato.Naranja,
            TramoIcono.Amarillo => Formato.Amarillo, TramoIcono.Verde => Formato.Verde, _ => Formato.Gris,
        };
        using (var path = new GraphicsPath())
        {
            float r = n * 0.28f, d = r * 2;
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(n - d - 0.5f, 0, d, d, 270, 90);
            path.AddArc(n - d - 0.5f, n - d - 0.5f, d, d, 0, 90);
            path.AddArc(0, n - d - 0.5f, d, d, 90, 90);
            path.CloseFigure();
            using var b = new SolidBrush(fondo);
            g.FillPath(b, path);
        }
        string t = max is not double v ? (avisos is null ? "…" : "!") : Math.Round(v) >= 100 ? "!" : Math.Round(v).ToString("0");
        // Tinta oscura sobre verde/amarillo/naranja/rojo claros (contraste >= 6:1);
        // blanca solo sobre el gris de «leyendo».
        Color tinta = fondo == Formato.Gris ? Color.White : Formato.Fondo;
        float tam = n * (t.Length >= 2 ? 0.60f : 0.74f);
        using var fuente = new Font(Formato.SansDisplay, tam, FontStyle.Bold, GraphicsUnit.Pixel);
        using var tb = new SolidBrush(tinta);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(t, fuente, tb, new RectangleF(-1, 0.5f, n + 2, n), sf);
        return bmp;
    }

    public void Dispose()
    {
        if (_h != IntPtr.Zero) { DestroyIcon(_h); _h = IntPtr.Zero; }
    }
}
