using System.Drawing.Drawing2D;

namespace PanelEquipos;

/// Zona clicable producida al componer (botones pintados, filas de avisos…).
internal readonly record struct Zona(Rectangle Rect, Action Accion);

/// Zona con menu contextual (clic derecho): un equipo o un aviso.
internal readonly record struct ZonaMenu(Rectangle Rect, string Tipo, string Id);

/// Zona con tooltip explicativo al pasar el raton.
internal readonly record struct ZonaTip(Rectangle Rect, string Texto);

/// Metricas reales de tinta (medidas sobre el renderizado GDI de "H0") para
/// alinear distintas fuentes por su linea base real y centrar opticamente.
internal readonly record struct MetricaFuente(int Top, int Base, int CapH);

/// Cache de fuentes por (clave, escala). La escala incluye el DPI real del
/// monitor y el tamaño elegido, asi un cambio de DPI crea fuentes nuevas.
internal sealed class Fuentes : IDisposable
{
    readonly Dictionary<(string, int), Font> _cache = new();
    readonly Dictionary<Font, MetricaFuente> _metricas = new();

    // Tamaños en pixeles a 96 ppp y escala 1.
    static (string familia, float px, FontStyle estilo) Definicion(string clave) => clave switch
    {
        "titulo" => (Formato.SansDisplay, 16.7f, FontStyle.Bold),
        "equipo" => (Formato.SansDisplay, 15.3f, FontStyle.Bold),
        "fuerte" => (Formato.Sans, 12.7f, FontStyle.Bold),
        "etiqueta" => (Formato.SansSemi, 11.7f, FontStyle.Regular),
        "peq" => (Formato.Sans, 11.2f, FontStyle.Regular),
        "peqbold" => (Formato.Sans, 11.2f, FontStyle.Bold),
        "micro" => (Formato.Sans, 10.1f, FontStyle.Bold),
        "num" => (Formato.Mono, 13.1f, FontStyle.Bold),
        "numgrande" => (Formato.Mono, 13.9f, FontStyle.Bold),
        "numpeq" => (Formato.Mono, 10.8f, FontStyle.Regular),
        "numpeqbold" => (Formato.Mono, 10.8f, FontStyle.Bold),
        // Barra de Windows: 1 fila grande y 2 filas
        "b1nom" => (Formato.SansDisplay, 14.5f, FontStyle.Bold),
        "b1lbl" => (Formato.SansSemi, 13.5f, FontStyle.Regular),
        "b1val" => (Formato.Mono, 14.5f, FontStyle.Bold),
        "b1tag" => (Formato.SansSemi, 12.0f, FontStyle.Bold),
        "b2nom" => (Formato.SansDisplay, 12.8f, FontStyle.Bold),
        "b2lbl" => (Formato.SansSemi, 12.0f, FontStyle.Regular),
        "b2val" => (Formato.Mono, 12.5f, FontStyle.Bold),
        "b2tag" => (Formato.SansSemi, 10.8f, FontStyle.Bold),
        _ => (Formato.Sans, 12.4f, FontStyle.Regular),
    };

    public Font Obtener(string clave, float escala)
    {
        var k = (clave, (int)Math.Round(escala * 1000));
        if (_cache.TryGetValue(k, out var f)) return f;
        // Los ajustes de zoom prueban varias escalas: se limita el tamaño de la cache.
        if (_cache.Count > 160) Limpiar();
        var (fam, px, estilo) = Definicion(clave);
        f = new Font(fam, Math.Max(6f, px * escala), estilo, GraphicsUnit.Pixel);
        _cache[k] = f;
        return f;
    }

    public MetricaFuente Metrica(Font f)
    {
        if (_metricas.TryGetValue(f, out var m)) return m;
        m = MedirTinta(f);
        _metricas[f] = m;
        return m;
    }

    static MetricaFuente MedirTinta(Font f)
    {
        int w = Math.Max(24, f.Height * 2);
        int h = Math.Max(16, f.Height + 6);
        try
        {
            using var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Black);
                TextRenderer.DrawText(g, "H0", f, new Rectangle(0, 0, w, h), Color.White, Color.Black, Lienzo.Base);
            }
            int top = -1, bot = -1;
            for (int y = 0; y < h; y++)
            {
                bool hay = false;
                for (int x = 0; x < w; x++)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.R > 48 || px.G > 48 || px.B > 48) { hay = true; break; }
                }
                if (hay) { if (top < 0) top = y; bot = y; }
            }
            if (top >= 0 && bot >= top) return new(top, bot, bot - top + 1);
        }
        catch (ArgumentException) { }
        int t = Math.Max(1, f.Height / 5);
        int b = Math.Max(t + 1, f.Height * 4 / 5);
        return new(t, b, b - t + 1);
    }

    public void Limpiar()
    {
        foreach (var f in _cache.Values) f.Dispose();
        _cache.Clear();
        _metricas.Clear();
    }

    public void Dispose() => Limpiar();
}

/// Superficie de composicion: con Graphics pinta; sin el (G == null) solo mide.
/// Lo usan las ventanas reales, la vista previa de Preferencias y las capturas,
/// asi todas muestran exactamente lo mismo.
internal sealed class Lienzo
{
    public const TextFormatFlags Base = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    readonly Fuentes _fuentes;

    public Lienzo(Graphics? g, float escala, Fuentes fuentes, Color fondo)
    {
        G = g;
        Escala = escala;
        _fuentes = fuentes;
        FondoTexto = fondo;
    }

    public Graphics? G { get; }
    public float Escala { get; }
    public bool Pinta => G != null;
    public Color FondoTexto { get; set; }
    public List<Zona> Zonas { get; } = new();
    public List<ZonaMenu> ZonasMenu { get; } = new();
    public List<ZonaTip> ZonasTip { get; } = new();
    /// Posicion actual del raton en coordenadas cliente (solo al pintar en pantalla).
    public Point? Hover { get; set; }

    public bool EnHover(Rectangle r)
    {
        if (Hover is not Point p) return false;
        r.Offset(0, DesplazamientoY);
        if (RecorteZonas is Rectangle rec) r = Rectangle.Intersect(r, rec);
        return r.Width > 0 && r.Height > 0 && r.Contains(p);
    }

    /// Desplazamiento vertical aplicado a las zonas (contenido con scroll) y
    /// recorte de las zonas a la parte visible.
    public int DesplazamientoY { get; set; }
    public Rectangle? RecorteZonas { get; set; }

    /// Mismo tamaño de letra y escala, sin pintar (para medir).
    public Lienzo Medidor() => new(null, Escala, _fuentes, FondoTexto);

    /// Copia del lienzo con otra escala (conserva Graphics si pinta).
    public Lienzo ConEscala(float nuevaEscala) => new(G, nuevaEscala, _fuentes, FondoTexto);

    public int S(double v) => (int)Math.Round(v * Escala);
    public Font F(string clave) => _fuentes.Obtener(clave, Escala);
    public MetricaFuente Metrica(Font f) => _fuentes.Metrica(f);

    /// Linea base compartida centrada opticamente alrededor de yCentro.
    public int BaseEnCentro(Font fRef, int yCentro)
    {
        var m = Metrica(fRef);
        return yCentro + m.CapH / 2;
    }

    /// Coordenada Y para colocar la fuente f exactamente sobre la linea base yBase.
    public int YEnBase(Font f, int yBase) => yBase - Metrica(f).Base;

    /// Coordenada Y para centrar opticamente la tinta de f alrededor de yCentro.
    public int YCentrado(Font f, int yCentro)
    {
        var m = Metrica(f);
        return yCentro - (m.Top + m.Base) / 2;
    }

    public int Ancho(string t, Font f) => string.IsNullOrEmpty(t) ? 0 : TextRenderer.MeasureText(t, f, Size.Empty, Base).Width;

    public void Texto(string t, Font f, Color c, int x, int y, int w = 0, bool derecha = false, bool corta = false)
    {
        if (G is null || string.IsNullOrEmpty(t)) return;
        var flags = Base
            | TextFormatFlags.PreserveGraphicsClipping
            | TextFormatFlags.PreserveGraphicsTranslateTransform
            | (derecha ? TextFormatFlags.Right : TextFormatFlags.Left)
            | (corta ? TextFormatFlags.EndEllipsis : 0);
        int ancho = w > 0 ? w : Ancho(t, f) + 2;
        int alto = Math.Max(f.Height + 2, Metrica(f).Base + 6);
        var r = derecha ? new Rectangle(x - ancho, y, ancho, alto) : new Rectangle(x, y, ancho, alto);
        TextRenderer.DrawText(G, t, f, r, c, FondoTexto, flags);
    }

    public static GraphicsPath RutaRedondeada(Rectangle r, int radio)
    {
        radio = Math.Max(1, Math.Min(radio, Math.Min(r.Width, r.Height) / 2));
        var path = new GraphicsPath();
        int d = radio * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Redondeado(Color c, Rectangle r, int radio)
    {
        if (G is null || r.Width <= 0 || r.Height <= 0) return;
        using var b = new SolidBrush(c);
        if (radio <= 0) { G.FillRectangle(b, r); return; }
        using var path = RutaRedondeada(r, radio);
        G.FillPath(b, path);
    }

    public void RedondeadoConBorde(Color relleno, Color borde, Rectangle r, int radio)
    {
        if (G is null || r.Width <= 1 || r.Height <= 1) return;
        var rr = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
        using var path = RutaRedondeada(rr, radio);
        using var b = new SolidBrush(relleno);
        G.FillPath(b, path);
        using var p = new Pen(borde, 1f);
        G.DrawPath(p, path);
    }

    public void Punto(Color c, int x, int y, int d)
    {
        if (G is null) return;
        using var b = new SolidBrush(c);
        G.FillEllipse(b, x, y, d, d);
    }

    public void Aro(Color c, int x, int y, int d)
    {
        if (G is null) return;
        using var p = new Pen(c, Math.Max(1.5f, S(1.5)));
        G.DrawEllipse(p, x, y, d, d);
    }

    public void Linea(Color c, int x1, int y1, int x2, int y2, float grosor = 1f)
    {
        if (G is null) return;
        using var p = new Pen(c, grosor);
        G.DrawLine(p, x1, y1, x2, y2);
    }

    public void Imagen(Image img, Rectangle r)
    {
        if (G is null) return;
        var antes = G.InterpolationMode;
        G.InterpolationMode = InterpolationMode.HighQualityBicubic;
        G.DrawImage(img, r);
        G.InterpolationMode = antes;
    }

    /// Registra una zona clicable (solo al pintar: medir no genera zonas).
    public void Clic(Rectangle r, Action accion)
    {
        if (G is null) return;
        r.Offset(0, DesplazamientoY);
        if (RecorteZonas is Rectangle rec) r = Rectangle.Intersect(r, rec);
        if (r.Width > 0 && r.Height > 0) Zonas.Add(new Zona(r, accion));
    }

    /// Registra una zona con menu contextual (clic derecho).
    public void Menu(Rectangle r, string tipo, string id)
    {
        if (G is null) return;
        r.Offset(0, DesplazamientoY);
        if (RecorteZonas is Rectangle rec) r = Rectangle.Intersect(r, rec);
        if (r.Width > 0 && r.Height > 0) ZonasMenu.Add(new ZonaMenu(r, tipo, id));
    }

    /// Registra una zona con tooltip explicativo.
    public void Tip(Rectangle r, string texto)
    {
        if (G is null || string.IsNullOrEmpty(texto)) return;
        r.Offset(0, DesplazamientoY);
        if (RecorteZonas is Rectangle rec) r = Rectangle.Intersect(r, rec);
        if (r.Width > 0 && r.Height > 0) ZonasTip.Add(new ZonaTip(r, texto));
    }

    /// Linea quebrada fina (mini-graficas).
    public void Polilinea(Color c, PointF[] puntos, float grosor = 1f)
    {
        if (G is null || puntos.Length < 2) return;
        using var p = new Pen(c, grosor) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        G.DrawLines(p, puntos);
    }

    /// Pastilla con texto (insignias): devuelve su ancho.
    public int Pastilla(string t, Font f, Color tinta, Color fondo, int x, int y, int padX, int padY, int radio)
    {
        int w = Ancho(t, f) + 2 * padX, h = f.Height + 2 * padY;
        if (G != null)
        {
            Redondeado(fondo, new Rectangle(x, y, w, h), radio);
            var ant = FondoTexto;
            FondoTexto = fondo;
            Texto(t, f, tinta, x + padX, YCentrado(f, y + h / 2));
            FondoTexto = ant;
        }
        return w;
    }
}
