using System.Drawing.Drawing2D;

namespace PanelEquipos;

/// Propuesta 3C: ficha de detalle con pestanas rapidas (por defecto "Con agentes"),
/// banda de cabecera por equipo, rejilla tabular de 6 celdas de hardware sin barras
/// (solo se iluminan >=70% / >=80 C) y filas limpias de Claude y Codex sin juicios
/// subjetivos ni planes.
internal sealed class Ficha : Flotante
{
    public Estado? Datos { get; set; }
    public string? Error { get; set; }
    public long? UltimaLectura { get; set; }
    public long? Proxima { get; set; }
    public bool Leyendo { get; set; }

    /// Para capturas publicables: en lugar del correo, una barra «correo oculto».
    public bool OcultarCorreos { get; set; }

    /// Pestana activa: "agentes" (por defecto), "todos", "avisos", "red".
    public string Filtro { get; set; } = "agentes";

    bool _fija;
    public bool Fija
    {
        get => _fija;
        set { _fija = value; Arrastrable = value; Invalidate(); }
    }

    public event Action? Cerrar;
    public event Action? ActualizarPedido;
    public event Action<string>? FiltroCambiado;
    public event Action? Interaccion;

    const int AnchoBase = 790;
    Rectangle _zonaCerrar;
    readonly List<(Rectangle rect, Action accion)> _botones = new();
    string? _avisoCopia;
    long _avisoCopiaHasta;
    int _columnas = 1;
    bool _sesionHover;

    /// Tamano elegido en el menu. El que se usa (Zoom) puede ser menor si no cabe.
    public double ZoomPedido { get; set; } = 1.25;
    int _altoCompuesto;
    Point _ancla;
    Rectangle? _junto;

    static readonly Bitmap? _logo = CargarLogo();

    static Bitmap? CargarLogo()
    {
        try
        {
            using var s = typeof(Ficha).Assembly.GetManifestResourceStream("PanelEquipos.agent-fleet-monitor.ico");
            if (s is null) return null;
            using var ic = new Icon(s, 32, 32);
            return ic.ToBitmap();
        }
        catch { return null; }
    }

    public Ficha() { Text = "Agent Fleet Monitor"; }

    bool EnBoton(Point p) => _zonaCerrar.Contains(p) || _botones.Any(b => b.rect.Contains(p));

    protected override bool PuedeArrastrarDesde(Point p) => !EnBoton(p);

    protected override void Pulsado(Point p)
    {
        Interaccion?.Invoke();
        if (Fija && _zonaCerrar.Contains(p)) { Cerrar?.Invoke(); return; }
        foreach (var (rect, accion) in _botones)
        {
            if (rect.Contains(p)) { accion(); return; }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = EnBoton(e.Location) ? Cursors.Hand : Fija ? Cursors.SizeAll : Cursors.Default;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Recolocar(null);
    }

    void Copiar(string texto)
    {
        try { Clipboard.SetText(texto); } catch { }
        _avisoCopia = $"Copiado: {texto}";
        _avisoCopiaHasta = Environment.TickCount64 + 2200;
        Invalidate();
    }

    /// Abre una sesion hover con geometria congelada (mismo ancho, columnas y alto
    /// suficiente para las 4 pestanas) para que cambiar de pestana nunca mueva ni
    /// cierre la ficha debajo del puntero.
    public void IniciarSesionHover(Point puntero, Rectangle? encimaDe)
    {
        _sesionHover = false;
        _ancla = puntero;
        _junto = encimaDe;
        var pantalla = Screen.FromPoint(_ancla);
        var area = pantalla.WorkingArea;
        var total = pantalla.Bounds;

        // Calcular Zoom y columnas mirando la vista mas poblada ("todos") para aprovechar el ultrawide
        string filtroActual = Filtro;
        Filtro = "todos";
        Ajustar(area);
        int maxH = 0;
        foreach (var f in new[] { "agentes", "todos", "avisos", "red" })
        {
            Filtro = f;
            maxH = Math.Max(maxH, Componer(null));
        }
        Filtro = filtroActual;

        _altoCompuesto = Componer(null);
        int w = S(AnchoBase) * _columnas;
        int h = Math.Min(maxH, area.Height - S(16));
        Bounds = PosicionarEmergente(area, total, w, h);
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

    public void Recolocar(Point? puntero, Point? posicionFija = null, Rectangle? encimaDe = null)
    {
        if (puntero is { } p) _ancla = p;
        if (encimaDe is { } r0) _junto = r0;

        // Durante una sesion hover, NO encoger ni mover la ventana al cambiar de pestana:
        // solo crecer hacia arriba si llega un dato nuevo mas alto.
        if (_sesionHover && !Fija)
        {
            _altoCompuesto = Componer(null);
            if (_altoCompuesto > Bounds.Height)
            {
                var areaH = Screen.FromPoint(Location).WorkingArea;
                int nuevoH = Math.Min(_altoCompuesto, areaH.Height - S(16));
                int nuevoY = Math.Max(areaH.Top + S(8), Bounds.Bottom - nuevoH);
                Bounds = new Rectangle(Bounds.X, nuevoY, Bounds.Width, nuevoH);
            }
            Invalidate();
            return;
        }

        Point? origen = Fija ? (posicionFija ?? (Visible ? Location : null)) : null;
        var pantalla = Screen.FromPoint(origen ?? _ancla);
        var area = pantalla.WorkingArea;
        var total = pantalla.Bounds;
        Ajustar(area);
        _altoCompuesto = Componer(null);
        int w = S(AnchoBase) * _columnas;
        int h = Math.Min(_altoCompuesto, area.Height - S(16));

        if (Fija)
        {
            // En fija mantenemos Top constante al cambiar de pestana para que las pestanas no salten
            int x = origen?.X ?? area.Right - w - S(12);
            int y = origen?.Y ?? area.Bottom - h - S(12);
            x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - w));
            y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - h));
            Bounds = new Rectangle(x, y, w, h);
        }
        else
        {
            Bounds = PosicionarEmergente(area, total, w, h);
        }
        Invalidate();
    }

    /// Aprovecha el ancho en monitores ultrawide: prefiere 2 o 3 columnas cuando
    /// 1 columna supera el 60% del alto de la pantalla, antes de reducir el zoom.
    void Ajustar(Rectangle area)
    {
        int margen = 24;
        int altoPreferido = (int)(area.Height * 0.60);
        int nEqs = Math.Max(1, (Datos?.Equipos ?? new()).Count(q => q.Recursos != null || q.SshFallando));

        // 1) Zoom pedido (factor 1.0): menor cols que quepa en altoPreferido
        Zoom = ZoomPedido;
        int maxCols = Math.Clamp((area.Width - margen) / Math.Max(1, S(AnchoBase)), 1, Math.Min(3, nEqs));
        for (int cols = 1; cols <= maxCols; cols++)
        {
            _columnas = cols;
            if (S(AnchoBase) * cols <= area.Width - margen && Componer(null) <= altoPreferido) return;
        }
        // 2) Si 1 columna supero altoPreferido, preferir MAS columnas (maxCols -> 1)
        // para aprovechar el ancho ultrawide en vez de crear una torre vertical
        for (int cols = maxCols; cols >= 1; cols--)
        {
            _columnas = cols;
            if (S(AnchoBase) * cols <= area.Width - margen && Componer(null) <= area.Height - margen) return;
        }
        // 3) Solo si ni asi cabe, reducir el zoom progresivamente (prefiriendo mas columnas)
        foreach (double factor in new[] { 0.9, 0.8, 0.72 })
        {
            Zoom = ZoomPedido * factor;
            int mc = Math.Clamp((area.Width - margen) / Math.Max(1, S(AnchoBase)), 1, Math.Min(3, nEqs));
            for (int cols = mc; cols >= 1; cols--)
            {
                _columnas = cols;
                if (S(AnchoBase) * cols <= area.Width - margen && Componer(null) <= area.Height - margen) return;
            }
        }
        Zoom = ZoomPedido * 0.72;
        _columnas = Math.Clamp((area.Width - margen) / Math.Max(1, S(AnchoBase)), 1, Math.Min(3, nEqs));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Formato.Fondo);
        int alto = Componer(g);
        if (Visible && (!_sesionHover || Fija) && alto != _altoCompuesto) BeginInvoke(() => Recolocar(null));
    }

    public Bitmap Renderizar(Rectangle? area = null)
    {
        CreateControl();
        if (area is { } a) Ajustar(a); else { Zoom = ZoomPedido; _columnas = 1; }
        Width = S(AnchoBase) * _columnas;
        int h = Componer(null);
        var bmp = new Bitmap(Width, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Formato.Fondo);
        Componer(g);
        return bmp;
    }

    int Componer(Graphics? g)
    {
        if (g != null) _botones.Clear();
        int ancho = S(AnchoBase) * _columnas;
        int izq = S(16), der = ancho - S(16);
        int y = S(14);
        FondoTexto = Formato.Fondo;

        // 1) Cabecera: icono + Agent Fleet Monitor + estado + boton Actualizar + X (si fija)
        int xTit = izq;
        if (_logo != null)
        {
            int li = S(20);
            if (g != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_logo, izq, y + (F("titulo").Height - li) / 2, li, li);
            }
            xTit += li + S(8);
        }
        Texto(g, "Agent Fleet Monitor", F("titulo"), Formato.Texto, xTit, y);

        int derCab = der;
        if (Fija)
        {
            int t = S(18);
            _zonaCerrar = new Rectangle(der - t, y + S(2), t, t);
            if (g != null)
            {
                using var pen = new Pen(Formato.Tenue, Math.Max(1.5f, S(1.6)));
                int m = S(4);
                g.DrawLine(pen, _zonaCerrar.Left + m, _zonaCerrar.Top + m, _zonaCerrar.Right - m, _zonaCerrar.Bottom - m);
                g.DrawLine(pen, _zonaCerrar.Right - m, _zonaCerrar.Top + m, _zonaCerrar.Left + m, _zonaCerrar.Bottom - m);
            }
            derCab = der - t - S(8);
        }
        else _zonaCerrar = Rectangle.Empty;

        // Boton "↻ Actualizar"
        string txtRef = Leyendo ? "Leyendo…" : "↻ Actualizar";
        int wRef = Ancho(txtRef, F("peq")) + S(16), hRef = F("peq").Height + S(8);
        var rRef = new Rectangle(derCab - wRef, y + (F("titulo").Height - hRef) / 2, wRef, hRef);
        if (g != null)
        {
            RedondeadoConBorde(g, Formato.Boton, Formato.Borde, rRef, S(6));
            FondoTexto = Formato.Boton;
            Texto(g, txtRef, F("peq"), Leyendo ? Formato.Tenue : Formato.Texto, rRef.X + S(8), rRef.Y + S(4));
            FondoTexto = Formato.Fondo;
            _botones.Add((rRef, () => ActualizarPedido?.Invoke()));
        }
        derCab = rRef.Left - S(10);

        var salidaMay = Analisis.SalidaMayoritaria(Datos);
        string salTxt = salidaMay is { } sm
            ? (sm.cuantos == sm.total ? $" · todos salen por {sm.salida}" : $" · {sm.cuantos} de {sm.total} salen por {sm.salida}")
            : "";
        string estado = Error != null ? "Sin conexión con el recolector"
            : _avisoCopia != null && Environment.TickCount64 < _avisoCopiaHasta ? _avisoCopia
            : UltimaLectura is long u ? $"Actualizado {Formato.Hace(u)}{salTxt}" : "Leyendo…";
        Color estCol = Error != null ? Formato.Rojo
            : _avisoCopia != null && Environment.TickCount64 < _avisoCopiaHasta ? Formato.Verde
            : Formato.Tenue;
        Texto(g, estado, F("peq"), estCol, derCab, y + (F("titulo").Height - F("peq").Height) / 2, derecha: true);
        y += F("titulo").Height + S(10);

        // 2) Barra de pestanas rapidas: Con agentes (por defecto) | Todos | Avisos | Red / Tailscale
        var eqs = Datos?.Equipos ?? new List<Equipo>();
        int nAg = eqs.Count(Analisis.EsEquipoConAgentes);
        int nAv = eqs.Count(Analisis.TieneAviso);
        var tabs = new (string id, string lbl, int? badge)[]
        {
            ("agentes", $"Con agentes ({nAg})", null),
            ("todos", $"Todos ({eqs.Count})", null),
            ("avisos", "Avisos", nAv > 0 ? nAv : null),
            ("red", "Red / Tailscale", null),
        };

        int hTab = F("peqbold").Height + S(10);
        int padBar = S(3);
        int xT = izq + padBar;
        int wTabsTotal = padBar * 2;
        var tabRects = new List<(string id, string lbl, int? badge, int w)>();
        foreach (var tb in tabs)
        {
            int wBadge = tb.badge is int bn ? S(6) + Ancho(bn.ToString(), F("micro")) + S(10) : 0;
            int wt = S(10) + Ancho(tb.lbl, F("peqbold")) + wBadge + S(10);
            tabRects.Add((tb.id, tb.lbl, tb.badge, wt));
            wTabsTotal += wt + S(4);
        }
        wTabsTotal -= S(4);

        if (g != null) RedondeadoConBorde(g, Formato.Tarjeta, Formato.Linea, new Rectangle(izq, y, wTabsTotal, hTab + padBar * 2), S(8));
        foreach (var (id, lbl, badge, wt) in tabRects)
        {
            bool act = Filtro == id;
            var rt = new Rectangle(xT, y + padBar, wt, hTab);
            if (g != null)
            {
                if (act) Redondeado(g, ColorTranslator.FromHtml("#232D3B"), rt, S(6));
                FondoTexto = act ? ColorTranslator.FromHtml("#232D3B") : Formato.Tarjeta;
                int xt = rt.X + S(10);
                Texto(g, lbl, F("peqbold"), act ? Formato.Texto : Formato.Tenue, xt, rt.Y + S(5));
                if (badge is int bn)
                {
                    string bs = bn.ToString();
                    int bw = Ancho(bs, F("micro")) + S(10), bh = F("micro").Height + S(2);
                    int bx = xt + Ancho(lbl, F("peqbold")) + S(6), by = rt.Y + (rt.Height - bh) / 2;
                    Color bBg = Formato.Atenuar(Formato.Rojo, FondoTexto, 0.22);
                    Redondeado(g, bBg, new Rectangle(bx, by, bw, bh), S(6));
                    var fPrev = FondoTexto; FondoTexto = bBg;
                    Texto(g, bs, F("micro"), Formato.Rojo, bx + S(5), by + S(1));
                    FondoTexto = fPrev;
                }
                FondoTexto = Formato.Fondo;
                string captured = id;
                _botones.Add((rt, () => { Filtro = captured; FiltroCambiado?.Invoke(captured); Recolocar(null); }));
            }
            xT += wt + S(4);
        }

        Texto(g, "Solo datos objetivos · ≥70% destacado", F("peq"), Formato.Tenue, der, y + padBar + S(5), derecha: true);
        y += hTab + padBar * 2 + S(8);
        if (g != null)
        {
            using var pen = new Pen(Formato.Linea, 1f);
            g.DrawLine(pen, izq, y, der, y);
        }
        y += S(10);

        if (eqs.Count == 0)
        {
            Texto(g, Error ?? "Recogiendo datos de los equipos…", F("normal"), Formato.Tenue, izq, y, der - izq, corta: true);
            return y + F("normal").Height + S(16);
        }

        // 3) Contenido segun pestana activa
        if (Filtro == "red")
        {
            y = ComponerTablaRed(g, eqs, izq, der, y);
            return y + S(14);
        }

        var visibles = eqs.Where(q => Filtro switch
        {
            "agentes" => Analisis.EsEquipoConAgentes(q),
            "avisos" => Analisis.TieneAviso(q),
            _ => true,
        }).ToList();

        if (visibles.Count == 0)
        {
            string vacio = Filtro == "avisos" ? "Sin avisos activos en la flota." : "Sin equipos en esta vista.";
            Texto(g, vacio, F("normal"), Formato.Verde, izq, y);
            return y + F("normal").Height + S(18);
        }

        var principales = Filtro == "todos" ? visibles.Where(q => q.Recursos != null || q.SshFallando).ToList() : visibles;
        var pieSinDatos = Filtro == "todos" ? visibles.Where(q => q.Recursos == null && !q.SshFallando).ToList() : new List<Equipo>();

        int colW = S(AnchoBase), cw = colW - S(32);
        var yCol = Enumerable.Repeat(y, _columnas).ToArray();
        foreach (var q in principales)
        {
            int col = Array.IndexOf(yCol, yCol.Min());
            int cx = col * colW + S(16);
            int cy = yCol[col];
            bool conRec = q.Recursos != null;
            int alto = conRec
                ? BloqueEquipo3C(null, q, cx, cx + cw, 0, salidaMay?.salida)
                : BloqueCorto3C(null, q, cx, cx + cw, 0);
            if (g != null)
            {
                if (conRec) BloqueEquipo3C(g, q, cx, cx + cw, cy, salidaMay?.salida);
                else BloqueCorto3C(g, q, cx, cx + cw, cy);
            }
            yCol[col] = cy + alto + S(9);
        }
        y = yCol.Max();

        // Franja compacta inferior en "Todos" para equipos solo red / apagados (Movil, Mini PC)
        if (pieSinDatos.Count > 0)
        {
            int hPie = F("peq").Height + S(16);
            if (g != null) RedondeadoConBorde(g, Formato.Tarjeta, Formato.Linea, new Rectangle(izq, y, der - izq, hPie), S(9));
            FondoTexto = Formato.Tarjeta;
            int xp = izq + S(14), yp = y + S(8);
            int d = S(8);
            foreach (var q in pieSinDatos)
            {
                bool on = q.Tailscale?.Online == true;
                if (on)
                {
                    if (g != null) { using var p = new Pen(Formato.Verde, Math.Max(1.5f, S(1.5))); g.DrawEllipse(p, xp, yp + (F("peq").Height - d) / 2, d, d); }
                }
                else Punto(g, Formato.Gris, xp, yp + (F("peq").Height - d) / 2, d);
                xp += d + S(6);
                Texto(g, q.Nombre, F("peqbold"), on ? Formato.Texto : Formato.Tenue, xp, yp);
                xp += Ancho(q.Nombre, F("peqbold")) + S(6);
                string desc = DescribirSinDatos(q);
                Texto(g, desc, F("peq"), Formato.Tenue, xp, yp);
                xp += Ancho(desc, F("peq")) + S(22);
            }
            FondoTexto = Formato.Fondo;
            y += hPie + S(8);
        }

        return y + S(6);
    }

    /// Tarjeta 3C completa: banda de cabecera destacada + rejilla de 6 celdas fijas
    /// sin barras + filas limpias de Claude y Codex.
    int BloqueEquipo3C(Graphics? g, Equipo q, int x0, int x1, int y0, string? salidaMay)
    {
        var r = q.Recursos!;
        var probs = Analisis.Problemas(r);
        int w = x1 - x0;
        int pad = S(14);
        int y = y0;

        int hBand = F("equipo").Height + S(18);
        // Medir cuerpo primero si estamos pintando, para dibujar el marco exterior de una vez
        int hCeldas = F("numgrande").Height + F("numpeq").Height + S(16);
        int hBody = S(10) + hCeldas + S(10);
        if (q.Claude != null) hBody += MedirFilaCuota(q.Claude.Email, q.Claude.Semanal, q.Claude.Cinco, Analisis.SesionesVivas(q)?.Claude ?? 0, Analisis.SesionesVivas(q)?.ClaudeActivas ?? 0, Analisis.SesionesVivas(q)?.ClaudeAgentes ?? 0);
        if (q.Codex != null) hBody += MedirFilaCuota(q.Codex.Email, q.Codex.Semanal, q.Codex.Cinco, Analisis.SesionesVivas(q)?.Codex ?? 0, Analisis.SesionesVivas(q)?.CodexActivas ?? 0, Analisis.SesionesVivas(q)?.CodexAgentes ?? 0);
        if (q.UbuntuActivo == false && q.TieneAgentes) hBody += F("peq").Height + S(8);
        int hTotal = hBand + hBody + S(4);

        if (g != null)
        {
            // Fondo de tarjeta + banda superior
            RedondeadoConBorde(g, Formato.Tarjeta, Formato.Linea, new Rectangle(x0, y0, w, hTotal), S(10));
            // Banda de cabecera ligeramente mas clara
            using (var clip = new Region(new Rectangle(x0 + 1, y0 + 1, w - 2, hBand - 1)))
            {
                var prev = g.Clip;
                g.SetClip(clip, CombineMode.Intersect);
                Redondeado(g, Formato.TarjetaCab, new Rectangle(x0 + 1, y0 + 1, w - 2, hBand + S(10)), S(9));
                g.Clip = prev;
            }
            using (var pen = new Pen(Formato.Linea, 1f))
                g.DrawLine(pen, x0 + 1, y0 + hBand, x1 - 1, y0 + hBand);

            // Borde izquierdo de acento si hay alerta (>=85 rojo, >=70 naranja)
            if (probs.Count > 0)
            {
                Color ac = probs[0].gravedad >= 85 ? Formato.Rojo : Formato.Naranja;
                Redondeado(g, ac, new Rectangle(x0, y0 + S(3), S(3), hTotal - S(6)), S(2));
            }
        }

        // --- Banda de cabecera ---
        FondoTexto = Formato.TarjetaCab;
        int yh = y0 + S(9);
        int d = S(8);
        Color dotCol = probs.Count > 0 ? Formato.PorPorcentaje(probs[0].gravedad) : Formato.Verde;
        Punto(g, dotCol, x0 + pad, yh + (F("equipo").Height - d) / 2, d);
        int xn = x0 + pad + d + S(8);
        Texto(g, q.Nombre, F("equipo"), Formato.Texto, xn, yh);
        int xb = xn + Ancho(q.Nombre, F("equipo")) + S(10);

        // Badge objetivo: "Recursos OK" o problemas exactos
        string badgeTxt = probs.Count == 0 ? "Recursos OK" : string.Join(" · ", probs.Take(3).Select(p => p.texto));
        Color badgeFg = probs.Count == 0 ? Formato.Verde : probs[0].gravedad >= 85 ? Formato.Rojo : Formato.Naranja;
        Color badgeBg = Formato.Atenuar(badgeFg, Formato.TarjetaCab, probs.Count == 0 ? 0.14 : 0.19);
        int wBg = Ancho(badgeTxt, F("numpeqbold")) + S(14), hBg = F("numpeqbold").Height + S(5);
        int yBg = yh + (F("equipo").Height - hBg) / 2;
        if (g != null)
        {
            Redondeado(g, badgeBg, new Rectangle(xb, yBg, wBg, hBg), S(8));
            FondoTexto = badgeBg;
            Texto(g, badgeTxt, F("numpeqbold"), badgeFg, xb + S(7), yBg + S(2));
            FondoTexto = Formato.TarjetaCab;
        }

        // Derecha de cabecera: conexion + salida (solo si difiere) + uptime + boton ssh
        int derCab = x1 - pad;
        if (!string.IsNullOrEmpty(q.SshAlias))
        {
            string sLbl = "ssh";
            int ws = Ancho(sLbl, F("peqbold")) + S(14), hs = F("peqbold").Height + S(5);
            var rs = new Rectangle(derCab - ws, yh + (F("equipo").Height - hs) / 2, ws, hs);
            if (g != null)
            {
                RedondeadoConBorde(g, Formato.Boton, Formato.Borde, rs, S(5));
                FondoTexto = Formato.Boton;
                Texto(g, sLbl, F("peqbold"), Formato.Tenue, rs.X + S(7), rs.Y + S(2));
                FondoTexto = Formato.TarjetaCab;
                string alias = q.SshAlias!;
                _botones.Add((rs, () => Copiar($"ssh {alias}")));
            }
            derCab = rs.Left - S(8);
        }

        var meta = new List<string>();
        if (q.Tailscale?.Propio == true || q.Acceso == "local") meta.Add("Este equipo");
        else if (q.Tailscale == null) meta.Add("SSH");
        else if (!string.IsNullOrEmpty(q.Tailscale.Direccion))
            meta.Add(Formato.EsPrivada(q.Tailscale.Direccion.Split(':')[0]) ? "Directa (LAN)" : "Directa");
        else meta.Add(string.IsNullOrEmpty(q.Tailscale.Rele) ? "Tailscale" : $"Por relé ({q.Tailscale.Rele})");
        if (salidaMay == null || r.Salida != salidaMay)
            if (r.Salida != null || q.Tailscale != null)
                meta.Add(r.Salida is string s ? $"sale por {s}" : "sin exit node");
        meta.Add($"encendido {Formato.Duracion(r.EncendidoS)}");
        Texto(g, string.Join(" · ", meta), F("peq"), Formato.Tenue, derCab, yh + (F("equipo").Height - F("peq").Height) / 2, derecha: true);

        // --- Rejilla tabular de 6 (o 5) celdas de hardware SIN BARRAS ---
        FondoTexto = Formato.Tarjeta;
        y = y0 + hBand + S(10);
        var celdas = new List<(string lbl, string val, string sub, double sev)>
        {
            ("CPU", Formato.Pct(r.Cpu), "", r.Cpu),
            ("RAM", Formato.Pct(r.RamPct), $"{r.RamTot - r.RamLibre:0.#}/{r.RamTot:0} GB", r.RamPct),
        };
        if (r.Gpu is { EsDedicada: true } gp)
        {
            string sub = gp.VramUsada is double vu && gp.VramTot is double vt ? $"{vu:0.#}/{vt:0} GB" : "";
            if (gp.Temp is double t) sub += (sub.Length > 0 ? " " : "") + $"{t:0}°";
            double sev = Math.Max(gp.Pct ?? 0, Math.Max(gp.VramPct ?? 0, gp.Temp is >= 87 ? 90 : gp.Temp is >= 80 ? 75 : 0));
            celdas.Add(("GPU", Formato.Pct(gp.Pct ?? 0), sub, sev));
        }
        celdas.Add(("DISCO", Formato.Pct(r.DiscoPct), Formato.Disco(r.DiscoTot - r.DiscoLibre, r.DiscoTot), r.DiscoPct));
        if (r.DiscoActivo is double da)
            celdas.Add(("E/S", Formato.Pct(da), $"↓{Formato.TasaCorta(r.DiscoLee)} ↑{Formato.TasaCorta(r.DiscoEsc)}", da));
        if (r.RedRx != null)
            celdas.Add(("RED", $"↓{Formato.TasaCorta(r.RedRx)}", $"↑{Formato.TasaCorta(r.RedTx)}", 0));

        int gap = S(7), n = celdas.Count;
        int cellW = (w - 2 * pad - (n - 1) * gap) / n;
        for (int k = 0; k < n; k++)
        {
            int cx = x0 + pad + k * (cellW + gap);
            var (lbl, val, sub, sev) = celdas[k];
            bool alerta = sev >= 70;
            Color cBg = alerta ? Formato.Atenuar(Formato.PorPorcentaje(sev), Formato.Tarjeta, 0.14) : Formato.Celda;
            Color cBd = alerta ? Formato.Atenuar(Formato.PorPorcentaje(sev), Formato.Tarjeta, 0.48) : Formato.Linea;
            Color cVal = alerta ? Formato.PorPorcentaje(sev) : Formato.Texto;
            if (g != null) RedondeadoConBorde(g, cBg, cBd, new Rectangle(cx, y, cellW, hCeldas), S(7));
            FondoTexto = cBg;
            int px = cx + S(8), py = y + S(6);
            Texto(g, lbl, F("micro"), Formato.Tenue, px, py + (F("numgrande").Height - F("micro").Height) / 2);
            Texto(g, val, F("numgrande"), cVal, cx + cellW - S(8), py, derecha: true);
            if (sub.Length > 0)
                Texto(g, sub, F("numpeq"), Formato.Tenue, px, py + F("numgrande").Height + S(2), cellW - S(16), corta: true);
        }
        FondoTexto = Formato.Tarjeta;
        y += hCeldas + S(10);

        // --- Filas limpias de Claude y Codex (sin barras, sin planes, sin juicios) ---
        var ses = Analisis.SesionesVivas(q);
        if (q.Claude is { } cl)
        {
            y = DibujarFilaCuota(g, "Claude", Formato.Claude, cl.Email, Analisis.Comparten(Datos, q, true),
                cl.Cinco, cl.Semanal, cl.Modelos, ses?.Claude ?? 0, ses?.ClaudeActivas ?? 0, ses?.ClaudeAgentes ?? 0,
                x0 + pad, x1 - pad, y);
        }
        if (q.Codex is { } cx2)
        {
            y = DibujarFilaCuota(g, "Codex", Formato.Codex, cx2.Email, Analisis.Comparten(Datos, q, false),
                cx2.Cinco, cx2.Semanal, null, ses?.Codex ?? 0, ses?.CodexActivas ?? 0, ses?.CodexAgentes ?? 0,
                x0 + pad, x1 - pad, y);
        }
        if (q.UbuntuActivo == false && q.TieneAgentes)
        {
            string t = q.Lectura is long l ? $"Ubuntu apagado · cuentas leídas {Formato.Hace(l)}" : "Ubuntu apagado · sin datos de cuentas";
            Texto(g, t, F("peq"), Formato.Tenue, x0 + pad, y, w - 2 * pad, corta: true);
        }

        FondoTexto = Formato.Fondo;
        return hTotal;
    }

    int MedirFilaCuota(string? email, Ventana? semanal, Ventana? cinco, int sesiones, int activas, int agentes) =>
        S(7) + F("normal").Height + S(3) + F("peq").Height + S(6);

    int DibujarFilaCuota(Graphics? g, string servicio, Color colSvc, string? email, List<string> otros,
        Ventana? cinco, Ventana? semanal, List<LimiteModelo>? modelos, int sesiones, int activas, int agentes,
        int izq, int der, int y)
    {
        if (g != null)
        {
            using var pen = new Pen(ColorTranslator.FromHtml("#202630"), 1f);
            g.DrawLine(pen, izq, y, der, y);
        }
        y += S(7);

        // Valores de cuota a la derecha: 5h XX% · 7d YY% [+ chip "hace X h" si viejo]
        var vals = new List<(string t, Font f, Color c, bool chip)>();
        long? edadVieja = null;
        void AddV(string tag, double pct, bool viejo, long? at)
        {
            if (vals.Count > 0) vals.Add((" · ", F("peq"), Formato.Gris, false));
            Color c = Formato.PorPorcentaje(pct);
            if (viejo) { c = Formato.Atenuar(c, Formato.Tarjeta, 0.62); edadVieja ??= at; }
            vals.Add(($"{tag} {Formato.Pct(pct)}", F("num"), c, false));
        }
        if (cinco?.Pct is double c5) AddV("5h", c5, Analisis.Viejo(cinco), cinco.At);
        if (semanal?.Pct is double sm) AddV("7d", sm, Analisis.Viejo(semanal), semanal.At);
        foreach (var m in modelos ?? new())
            if (m.Pct is double mp && (mp > 0 || !Analisis.Viejo(m)))
                AddV(m.Nombre, mp, Analisis.Viejo(m), m.At);
        if (edadVieja is long av)
            vals.Add((Formato.Hace(av), F("micro"), Formato.Amarillo, true));

        int totalW = vals.Sum(z => z.chip ? S(8) + Ancho(z.t, z.f) + S(12) : Ancho(z.t, z.f));
        int xv = der - totalW;
        foreach (var (t, f, c, chip) in vals)
        {
            if (chip)
            {
                xv += S(8);
                int cw = Ancho(t, f) + S(12), ch = f.Height + S(4);
                int cy = y + (F("normal").Height - ch) / 2;
                Color cBg = Formato.Atenuar(Formato.Amarillo, Formato.Tarjeta, 0.16);
                if (g != null) Redondeado(g, cBg, new Rectangle(xv, cy, cw, ch), S(4));
                FondoTexto = cBg;
                Texto(g, t, f, c, xv + S(6), cy + S(2));
                FondoTexto = Formato.Tarjeta;
                xv += cw;
            }
            else
            {
                Texto(g, t, f, c, xv, y + (F("normal").Height - f.Height) / 2);
                xv += Ancho(t, f);
            }
        }
        if (vals.Count == 0) Texto(g, "sin dato", F("peq"), Formato.Tenue, der, y + S(1), derecha: true);

        // Izquierda: servicio + correo (sin plan Ultra/Max/Pro!) + compartida
        Texto(g, servicio, F("fuerte"), colSvc, izq, y);
        int xe = izq + S(60);
        int maxEmailW = Math.Max(S(60), der - totalW - xe - S(14));
        if (OcultarCorreos && email != null)
        {
            const string marca = "correo oculto";
            int wb = Ancho("correo.oculto@ejemplo.com", F("normal")), hb = F("normal").Height + S(2);
            if (g != null)
            {
                Redondeado(g, Formato.Borde, new Rectangle(xe - S(4), y - S(1), wb + S(8), hb), S(4));
                FondoTexto = Formato.Borde;
                Texto(g, marca, F("peq"), Formato.Tenue, xe + (wb - Ancho(marca, F("peq"))) / 2, y + (hb - F("peq").Height) / 2 - S(1));
                FondoTexto = Formato.Tarjeta;
            }
            if (otros.Count > 0)
                Texto(g, " · también en " + string.Join(", ", otros), F("peq"), Formato.Tenue, xe + wb + S(6), y + (F("normal").Height - F("peq").Height) / 2, Math.Max(S(20), maxEmailW - wb - S(6)), corta: true);
        }
        else
        {
            string correo = email ?? "cuenta desconocida";
            string shared = otros.Count > 0 ? " · también en " + string.Join(", ", otros) : "";
            int wc = Ancho(correo, F("normal"));
            Texto(g, correo, F("normal"), Formato.Texto, xe, y, Math.Min(wc + 2, maxEmailW), corta: true);
            if (shared.Length > 0 && wc + S(8) < maxEmailW)
                Texto(g, shared, F("peq"), Formato.Tenue, xe + wc, y + (F("normal").Height - F("peq").Height) / 2, maxEmailW - wc, corta: true);
        }

        // Segunda linea: sesiones a la izquierda + reinicio a la derecha
        y += F("normal").Height + S(3);
        int xs = xe;
        if (sesiones > 0 && activas > 0)
        {
            string chipTxt = $"{activas} trabajando";
            int cw = Ancho(chipTxt, F("micro")) + S(12), ch = F("micro").Height + S(3);
            Color cBg = Formato.Atenuar(Formato.Texto, Formato.Tarjeta, 0.11);
            if (g != null) Redondeado(g, cBg, new Rectangle(xs, y, cw, ch), S(4));
            FondoTexto = cBg;
            Texto(g, chipTxt, F("micro"), Formato.Texto, xs + S(6), y + S(1));
            FondoTexto = Formato.Tarjeta;
            xs += cw + S(6);
            string resto = $"de {Analisis.Plural(sesiones, "sesión", "sesiones")}" + (agentes > 0 ? $" · +{Analisis.Plural(agentes, "subagente", "subagentes")}" : "");
            Texto(g, resto, F("peq"), Formato.Tenue, xs, y);
        }
        else if (sesiones > 0)
        {
            string t = $"{Analisis.Plural(sesiones, "sesión", "sesiones")} en espera" + (agentes > 0 ? $" · +{Analisis.Plural(agentes, "subagente", "subagentes")}" : "");
            Texto(g, t, F("peq"), Formato.Tenue, xs, y);
        }
        else
        {
            Texto(g, "sin sesiones", F("peq"), Formato.Gris, xs, y);
        }

        string rein = FormatearReinicio(cinco, semanal);
        if (rein.Length > 0) Texto(g, rein, F("peq"), Formato.Tenue, der, y, derecha: true);

        return y + F("peq").Height + S(6);
    }

    static string FormatearReinicio(Ventana? cinco, Ventana? semanal)
    {
        if (cinco?.Pct is >= 70 && cinco.Reset is long r5)
            return $"reinicio {Formato.Cuando(r5)} (5h)" + (semanal?.Reset is long r7 ? $" · {Formato.Cuando(r7)} (7d)" : "");
        if (semanal is null) return "";
        if (semanal.Reiniciado) return "ya reiniciada";
        return semanal.Reset is long r ? $"reinicio {Formato.Cuando(r)}" : "";
    }

    /// Tarjeta corta (SSH sin respuesta, desconectado o solo Tailscale).
    int BloqueCorto3C(Graphics? g, Equipo q, int x0, int x1, int y0)
    {
        int w = x1 - x0, pad = S(14);
        int h = F("equipo").Height + S(18);
        bool sshFail = q.SshFallando;
        bool online = q.Tailscale?.Online == true;

        if (g != null)
        {
            RedondeadoConBorde(g, Formato.Tarjeta, Formato.Linea, new Rectangle(x0, y0, w, h), S(9));
            if (sshFail) Redondeado(g, Formato.Naranja, new Rectangle(x0, y0 + S(3), S(3), h - S(6)), S(2));
        }

        FondoTexto = Formato.Tarjeta;
        int yh = y0 + S(9), d = S(8);
        if (sshFail) Punto(g, Formato.Naranja, x0 + pad, yh + (F("equipo").Height - d) / 2, d);
        else if (online) { if (g != null) { using var p = new Pen(Formato.Verde, Math.Max(1.5f, S(1.5))); g.DrawEllipse(p, x0 + pad, yh + (F("equipo").Height - d) / 2, d, d); } }
        else Punto(g, Formato.Gris, x0 + pad, yh + (F("equipo").Height - d) / 2, d);

        Texto(g, q.Nombre, F("equipo"), online || sshFail ? Formato.Texto : Formato.Tenue, x0 + pad + d + S(8), yh);

        int der = x1 - pad;
        if (!string.IsNullOrEmpty(q.SshAlias))
        {
            int ws = Ancho("ssh", F("peqbold")) + S(14), hs = F("peqbold").Height + S(5);
            var rs = new Rectangle(der - ws, yh + (F("equipo").Height - hs) / 2, ws, hs);
            if (g != null)
            {
                RedondeadoConBorde(g, Formato.Boton, Formato.Borde, rs, S(5));
                FondoTexto = Formato.Boton;
                Texto(g, "ssh", F("peqbold"), Formato.Tenue, rs.X + S(7), rs.Y + S(2));
                FondoTexto = Formato.Tarjeta;
                string alias = q.SshAlias!;
                _botones.Add((rs, () => Copiar($"ssh {alias}")));
            }
            der = rs.Left - S(8);
        }

        string txt = sshFail ? $"SSH sin respuesta · online en Tailscale ({Via(q)})" : DescribirSinDatos(q);
        Texto(g, txt, F("peq"), sshFail ? Formato.Naranja : Formato.Tenue, der, yh + (F("equipo").Height - F("peq").Height) / 2, derecha: true);
        FondoTexto = Formato.Fondo;
        return h;
    }

    static string Via(Equipo q)
    {
        var ts = q.Tailscale;
        if (ts == null) return "SSH";
        if (!string.IsNullOrEmpty(ts.Direccion))
            return Formato.EsPrivada(ts.Direccion.Split(':')[0]) ? "Directa (LAN)" : "Directa";
        return string.IsNullOrEmpty(ts.Rele) ? "Tailscale" : $"Por relé ({ts.Rele})";
    }

    static string DescribirSinDatos(Equipo q)
    {
        var ts = q.Tailscale;
        bool online = ts?.Online == true;
        if (!online && ts == null) return q.Acceso == "sin acceso" ? "Sin acceso" : "No responde";
        if (!online)
        {
            string txt = "Desconectado";
            if (ts?.Visto is string v && DateTimeOffset.TryParse(v, out var visto) && visto.Year > 2000)
                txt += " · visto " + Formato.Hace(visto.ToUnixTimeSeconds());
            return txt;
        }
        return q.Acceso == "sin acceso" ? $"Solo red ({Via(q)})" : $"Conectado · {Via(q)} · no responde";
    }

    /// Pestana "Red / Tailscale": tabla limpia con boton clicable para copiar IP.
    int ComponerTablaRed(Graphics? g, List<Equipo> eqs, int izq, int der, int y)
    {
        int w = der - izq;
        int[] xs = { izq + S(10), izq + (int)(w * 0.20), izq + (int)(w * 0.37), izq + (int)(w * 0.56), izq + (int)(w * 0.74), der - S(10) };
        string[] hdr = { "EQUIPO", "ESTADO", "IP TAILSCALE", "CONEXIÓN", "EXIT NODE", "ENCENDIDO" };
        int hRow = F("normal").Height + S(14);
        int hTotal = F("micro").Height + S(14) + eqs.Count * hRow;
        if (g != null) RedondeadoConBorde(g, Formato.Tarjeta, Formato.Linea, new Rectangle(izq, y, w, hTotal), S(10));

        FondoTexto = Formato.Tarjeta;
        int yr = y + S(8);
        for (int i = 0; i < hdr.Length; i++)
            Texto(g, hdr[i], F("micro"), Formato.Tenue, xs[i], yr, derecha: i == 5);
        yr += F("micro").Height + S(6);

        foreach (var q in eqs)
        {
            if (g != null)
            {
                using var pen = new Pen(ColorTranslator.FromHtml("#202630"), 1f);
                g.DrawLine(pen, izq + S(8), yr, der - S(8), yr);
            }
            int yt = yr + S(7);
            bool online = Analisis.EnLinea(q);
            Texto(g, q.Nombre, F("fuerte"), Formato.Texto, xs[0], yt);
            string est = q.SshFallando ? "SSH fallando" : online ? "Conectado" : "Desconectado";
            Color estC = q.SshFallando ? Formato.Naranja : online ? Formato.Verde : Formato.Gris;
            Texto(g, est, F("peq"), estC, xs[1], yt + S(1));

            string? ip = q.Tailscale?.Ip;
            if (!string.IsNullOrEmpty(ip))
            {
                int wip = Ancho(ip, F("numpeq")) + S(12), hip = F("numpeq").Height + S(5);
                var rip = new Rectangle(xs[2], yt - S(1), wip, hip);
                if (g != null)
                {
                    RedondeadoConBorde(g, Formato.Boton, Formato.Borde, rip, S(5));
                    FondoTexto = Formato.Boton;
                    Texto(g, ip, F("numpeq"), Formato.Texto, rip.X + S(6), rip.Y + S(2));
                    FondoTexto = Formato.Tarjeta;
                    string ipCopy = ip;
                    _botones.Add((rip, () => Copiar(ipCopy)));
                }
            }
            else Texto(g, "—", F("peq"), Formato.Gris, xs[2], yt + S(1));

            string via = q.Tailscale?.Propio == true || q.Acceso == "local" ? "Este equipo" : online ? Via(q) : "—";
            Texto(g, via, F("peq"), Formato.Tenue, xs[3], yt + S(1));
            Texto(g, q.Recursos?.Salida ?? "—", F("peq"), Formato.Tenue, xs[4], yt + S(1));
            Texto(g, q.Recursos is { } rr ? Formato.Duracion(rr.EncendidoS) : "—", F("numpeq"), Formato.Tenue, xs[5], yt + S(1), derecha: true);
            yr += hRow;
        }
        FondoTexto = Formato.Fondo;
        return y + hTotal;
    }
}
