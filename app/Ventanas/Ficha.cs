using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PanelEquipos;

/// Ventana de la ficha de detalle. La composicion vive en FichaRender; aqui
/// queda la geometria (sesion hover congelada, columnas, posicion fija), el
/// desplazamiento vertical con la rueda y el teclado (Esc cierra la ficha fija).
internal sealed class Ficha : Flotante
{
    public FichaRender R { get; } = new();

    /// Tamaño elegido. El que se usa (Zoom) puede ser menor si no cabe.
    public double ZoomPedido { get; set; } = 1.25;
    /// Zoom por debajo del cual no se reduce para caber en alto (ver Ajustes.ZoomFichaMinimo).
    public double ZoomMinimo { get; set; }
    /// 0 = automatico; 1..3 = columnas fijas (si caben a lo ancho).
    public int ColumnasPedidas { get; set; }

    public event Action? Cerrar;
    public event Action? Interaccion;
    /// Clic derecho (o boton pintado que pide menu): tipo e id de la zona («equipo»,
    /// «aviso») o null fuera de ellas, y el punto en pantalla donde abrirlo.
    public event Action<string?, string?, Point>? MenuContextual;

    List<ZonaMenu> _zonasMenu = new();
    List<ZonaTip> _zonasTip = new();
    readonly ToolTip _tip = new() { InitialDelay = 350, ReshowDelay = 120, AutoPopDelay = 8000, ShowAlways = true };
    string _tipActual = "";
    Point? _hover;
    int _hoverIdx = -1;
    Point _ultimoClic;

    bool _fija;
    public bool Fija
    {
        get => _fija;
        set
        {
            _fija = value;
            R.Fija = value;
            Arrastrable = value;
            Activable = value;   // la ficha fija acepta el foco: Esc, rueda
            Invalidate();
        }
    }

    bool _sesionHover, _recolocarPendiente;
    Point _ancla;
    Rectangle? _junto;
    int _scroll, _altoTotal, _altoCab;

    public Ficha()
    {
        Text = "Agent Fleet Monitor";
        KeyPreview = true;
        R.Cerrar = () => Cerrar?.Invoke();
        R.CambioVista = () => { _scroll = 0; Recolocar(null); };
        R.AbrirMenu = (tipo, id) => MenuContextual?.Invoke(tipo, id, PointToScreen(_ultimoClic));
        R.Copiar = t =>
        {
            try { Clipboard.SetText(t); return true; }
            catch (ExternalException) { return false; }
            catch (ThreadStateException) { return false; }
        };
    }

    public void ReiniciarDesplazamiento() => _scroll = 0;

    protected override void Pulsado(Point p)
    {
        _ultimoClic = p;
        Interaccion?.Invoke();
        base.Pulsado(p);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Right) return;
        Interaccion?.Invoke();
        // La zona mas interna (registrada la ultima) manda.
        var z = _zonasMenu.LastOrDefault(z => z.Rect.Contains(e.Location));
        MenuContextual?.Invoke(z.Tipo, z.Id, PointToScreen(e.Location));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = Zonas.FindIndex(z => z.Rect.Contains(e.Location));
        Cursor = idx >= 0 ? Cursors.Hand : Fija ? Cursors.SizeAll : Cursors.Default;
        if (idx != _hoverIdx)
        {
            _hoverIdx = idx;
            _hover = idx >= 0 ? e.Location : null;
            Invalidate();
        }
        else if (idx >= 0) _hover = e.Location;

        string tip = _zonasTip.LastOrDefault(z => z.Rect.Contains(e.Location)).Texto ?? "";
        if (tip != _tipActual)
        {
            _tipActual = tip;
            _tip.SetToolTip(this, tip);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIdx >= 0 || _hover != null) { _hoverIdx = -1; _hover = null; Invalidate(); }
        if (_tipActual.Length > 0) { _tipActual = ""; _tip.SetToolTip(this, ""); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int max = Math.Max(0, _altoTotal - ClientSize.Height);
        if (max == 0) return;
        Interaccion?.Invoke();
        _scroll = Math.Clamp(_scroll - e.Delta * S(60) / 120, 0, max);
        Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (R.Filtro == "equipo") { R.VolverAtras(); return true; }
            if (Fija) { Cerrar?.Invoke(); return true; }
        }
        if (keyData == Keys.F5) { R.Actualizar?.Invoke(); return true; }
        int max = Math.Max(0, _altoTotal - ClientSize.Height);
        int paso = keyData switch
        {
            Keys.Down => S(40), Keys.Up => -S(40), Keys.PageDown => ClientSize.Height - _altoCab,
            Keys.PageUp => -(ClientSize.Height - _altoCab), Keys.Home => -_scroll, Keys.End => max, _ => 0,
        };
        if (paso != 0 && max > 0)
        {
            _scroll = Math.Clamp(_scroll + paso, 0, max);
            Invalidate();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void AlCambiarDpi()
    {
        if (!Visible) return;
        if (_sesionHover && !Fija) IniciarSesionHover(_ancla, _junto);
        else Recolocar(null);
    }

    Lienzo Medidor() => new(null, Escala, Fuentes, Formato.Fondo);
    int AltoTotal() => R.Componer(Medidor()).total;

    /// Abre una sesion hover con geometria congelada (mismo ancho, columnas y alto
    /// suficiente para las 4 pestañas) para que cambiar de pestaña nunca mueva ni
    /// cierre la ficha debajo del puntero.
    public void IniciarSesionHover(Point puntero, Rectangle? encimaDe)
    {
        _sesionHover = false;
        _ancla = puntero;
        _junto = encimaDe;
        _scroll = 0;
        var pantalla = Screen.FromPoint(_ancla);
        var area = pantalla.WorkingArea;

        string filtro = R.Filtro;
        R.Filtro = "todos";
        Ajustar(area);
        int maxH = 0;
        foreach (var f in AjustesFicha.Pestanas)
        {
            R.Filtro = f;
            maxH = Math.Max(maxH, AltoTotal());
        }
        R.Filtro = filtro;
        _altoTotal = AltoTotal();
        int w = R.Ancho(Medidor());
        int h = Math.Min(maxH, area.Height - S(16));
        Bounds = PosicionarEmergente(area, pantalla.Bounds, w, h);
        _sesionHover = true;
        Invalidate();
    }

    public void FinalizarSesionHover() => _sesionHover = false;

    Rectangle PosicionarEmergente(Rectangle area, Rectangle total, int w, int h)
    {
        int m = S(8), x, y;
        if (_junto is { } j)
        {
            x = j.Right - w;
            y = j.Top - h - m >= area.Top ? j.Top - h - m : area.Bottom - h - m;
        }
        else if (area.Bottom < total.Bottom) { x = _ancla.X - w / 2; y = area.Bottom - h - m; }
        else if (area.Top > total.Top) { x = _ancla.X - w / 2; y = area.Top + m; }
        else if (area.Right < total.Right) { x = area.Right - w - m; y = _ancla.Y - h / 2; }
        else { x = area.Left + m; y = _ancla.Y - h / 2; }
        x = Math.Clamp(x, area.Left + m, Math.Max(area.Left + m, area.Right - w - m));
        y = Math.Clamp(y, area.Top + m, Math.Max(area.Top + m, area.Bottom - h - m));
        return new Rectangle(x, y, w, h);
    }

    public void Recolocar(Point? puntero, Point? posicionFija = null, Rectangle? encimaDe = null, bool anclarEmergente = false)
    {
        _recolocarPendiente = false;
        if (puntero is { } p) _ancla = p;
        if (encimaDe is { } r0) _junto = r0;
        else if (anclarEmergente) _junto = null;

        // Durante una sesion hover, NO encoger ni mover la ventana al cambiar de
        // pestaña: solo crecer si llega un dato nuevo mas alto (y si no, scroll).
        if (_sesionHover && !Fija)
        {
            _altoTotal = AltoTotal();
            if (_altoTotal > Bounds.Height)
            {
                var areaH = Screen.FromPoint(Location).WorkingArea;
                int nuevoH = Math.Min(_altoTotal, areaH.Height - S(16));
                int nuevoY = Math.Max(areaH.Top + S(8), Bounds.Bottom - nuevoH);
                Bounds = new Rectangle(Bounds.X, nuevoY, Bounds.Width, nuevoH);
            }
            _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _altoTotal - Height));
            Invalidate();
            return;
        }

        bool usarEmergente = !Fija || encimaDe != null || anclarEmergente || (posicionFija == null && !Visible);
        Point? origen = usarEmergente ? null : (posicionFija ?? (Visible ? Location : null));
        var pantalla = Screen.FromPoint(origen ?? _ancla);
        var area = pantalla.WorkingArea;
        Ajustar(area);
        _altoTotal = AltoTotal();
        int w = R.Ancho(Medidor());
        int h = Math.Min(_altoTotal, area.Height - S(16));
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _altoTotal - h));

        if (usarEmergente)
            Bounds = PosicionarEmergente(area, pantalla.Bounds, w, h);
        else
        {
            int x = origen?.X ?? area.Right - w - S(12);
            int y = origen?.Y ?? area.Bottom - h - S(12);
            x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - w));
            y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - h));
            Bounds = new Rectangle(x, y, w, h);
        }
        Invalidate();
    }

    /// Columnas y zoom: con columnas fijas se respetan si caben a lo ancho; en
    /// automatico se prefieren 2-3 columnas en pantallas anchas antes que una
    /// torre, y solo si ni asi cabe se reduce algo el zoom. Lo que no quepa a
    /// lo alto se ve con la rueda (scroll).
    /// Siempre con la pestaña «Todos» (la que mas tarjetas tiene): asi el ancho y las
    /// columnas no cambian al pasar de una pestaña a otra con la ficha fija.
    void Ajustar(Rectangle area)
    {
        string filtro = R.Filtro;
        R.Filtro = "todos";
        try { AjustarTodos(area); }
        finally { R.Filtro = filtro; }
    }

    void AjustarTodos(Rectangle area)
    {
        int margen = (int)Math.Round(24 * DeviceDpi / 96.0);
        int nEqs = Math.Max(1, R.Visibles("todos").Count(q => q.Recursos != null || q.SshFallando || q.TieneAgentes));
        int ColsMax() => R.Estilo == EstiloFicha.ListaCompacta
            ? 1
            : Math.Clamp((area.Width - margen) / Math.Max(1, S(R.AnchoBase)), 1, 3);

        Zoom = ZoomPedido;
        if (ColumnasPedidas > 0)
        {
            foreach (double factor in new[] { 1.0, 0.9, 0.8 })
            {
                if (factor < 1 && ZoomPedido * factor < ZoomMinimo - 1e-9) break;
                Zoom = ZoomPedido * factor;
                R.Columnas = Math.Min(ColumnasPedidas, ColsMax());
                if (R.Columnas == ColumnasPedidas) return;
            }
            // Las columnas pedidas no caben sin bajar del tamaño: tamaño pedido y menos columnas.
            Zoom = ZoomPedido;
            R.Columnas = Math.Min(ColumnasPedidas, ColsMax());
            return;
        }

        int altoPreferido = (int)(area.Height * 0.60);
        int maxCols = Math.Min(ColsMax(), Math.Min(3, nEqs));
        for (int cols = 1; cols <= maxCols; cols++)
        {
            R.Columnas = cols;
            if (AltoTotal() <= altoPreferido) return;
        }
        for (int cols = maxCols; cols >= 1; cols--)
        {
            R.Columnas = cols;
            if (AltoTotal() <= area.Height - margen) return;
        }
        foreach (double factor in new[] { 0.9, 0.8 })
        {
            if (ZoomPedido * factor < ZoomMinimo - 1e-9) break;
            Zoom = ZoomPedido * factor;
            int mc = Math.Min(ColsMax(), Math.Min(3, nEqs));
            for (int cols = mc; cols >= 1; cols--)
            {
                R.Columnas = cols;
                if (AltoTotal() <= area.Height - margen) return;
            }
        }
        // No cabe sin desplazarse: restaurar el tamaño pedido y usar la rueda.
        Zoom = ZoomPedido;
        R.Columnas = Math.Min(ColsMax(), Math.Min(3, nEqs));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Formato.Fondo);
        var l = new Lienzo(g, Escala, Fuentes, Formato.Fondo) { Hover = _hover };
        var (cab, total) = R.Componer(l, _scroll, ClientSize.Height);
        Zonas = l.Zonas;
        _zonasMenu = l.ZonasMenu;
        _zonasTip = l.ZonasTip;
        _altoCab = cab;

        // Barra de desplazamiento fina cuando el contenido no cabe.
        int visible = ClientSize.Height - cab;
        if (total > ClientSize.Height && visible > S(20))
        {
            int x = ClientSize.Width - S(6);
            int rango = total - cab;
            int alto = Math.Max(S(24), visible * visible / Math.Max(1, rango));
            int y = cab + (int)((long)(visible - alto) * _scroll / Math.Max(1, total - ClientSize.Height));
            l.Redondeado(Formato.Linea, new Rectangle(x, cab + S(2), S(4), visible - S(4)), S(2));
            l.Redondeado(Formato.Tenue, new Rectangle(x, y + S(2), S(4), alto - S(4)), S(2));
        }

        if (total != _altoTotal)
        {
            _altoTotal = total;
            if (Visible && (!_sesionHover || Fija) && !_recolocarPendiente)
            {
                _recolocarPendiente = true;
                BeginInvoke(() => { if (!IsDisposed) Recolocar(null); });
            }
        }
    }

    /// Para capturas y vista previa: compone en un bitmap sin mostrar la ventana.
    public Bitmap Renderizar(Rectangle? area = null)
    {
        CreateControl();
        if (area is { } a) Ajustar(a); else { Zoom = ZoomPedido; R.Columnas = Math.Max(1, ColumnasPedidas); }
        int w = R.Ancho(Medidor());
        int h = AltoTotal();
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Formato.Fondo);
        R.Componer(new Lienzo(g, Escala, Fuentes, Formato.Fondo));
        return bmp;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
