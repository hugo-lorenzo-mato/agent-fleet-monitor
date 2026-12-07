using System.Drawing.Drawing2D;

namespace PanelEquipos;

/// Propuesta 3C integrada en la barra de tareas de Windows 11 (48 px):
/// una capsula limpia por cada equipo con agentes (y alerta de infra si >=70%),
/// sin micro-barras, sin cuenta atras, sin sombra y adaptada al tema de la barra.
/// Si no cabe en pantallas estrechas, pasa automaticamente a modo compacto.
internal sealed class Resumen : Flotante
{
    public Estado? Datos { get; set; }
    public string? Error { get; set; }
    public bool Leyendo { get; set; }

    bool _enBarra = true;
    public bool EnBarra
    {
        get => _enBarra;
        set
        {
            _enBarra = value;
            Arrastrable = !value;
            AplicarEstiloVentana();
            Invalidate();
        }
    }

    protected override bool ModoBarra => _enBarra;

    /// Clic sin arrastrar.
    public event Action? Pulsada;

    int _anchoCompuesto, _altoCompuesto;
    bool _compacto;
    int _altoBarraObjetivo = 40;

    public Resumen()
    {
        Text = "Agent Fleet Monitor";
        Arrastrable = false;
        Cursor = Cursors.Hand;
    }

    protected override void Pulsado(Point p) => Pulsada?.Invoke();

    /// Coloca el resumen: si EnBarra=true, centrado verticalmente DENTRO de la
    /// barra de tareas de Windows 11 justo a la izquierda de TrayNotifyWnd.
    public void Recolocar(Point? guardada)
    {
        if (_enBarra && GeometriaBarraPrincipal() is { } geo)
        {
            Zoom = 1.0; // en barra siempre altura nativa, nunca escalada con Zoom
            _altoBarraObjetivo = Math.Clamp(geo.barra.Height - 8, 32, 44);
            // Espacio libre estimado entre los iconos centrados (~56% de la barra) y TrayNotifyWnd
            int libre = Math.Max(220, geo.tray.Left - (geo.barra.Left + (int)(geo.barra.Width * 0.56)) - 16);
            _compacto = false;
            var (w, h) = Medir();
            if (w > libre)
            {
                _compacto = true;
                (w, h) = Medir();
            }
            int x = Math.Max(geo.barra.Left + 8, geo.tray.Left - w - 10);
            int y = geo.barra.Top + (geo.barra.Height - h) / 2;
            Bounds = new Rectangle(x, y, w, h);
            Invalidate();
            return;
        }

        // Modo flotante clasico (si el usuario desactiva "Integrado en la barra")
        _compacto = false;
        _altoBarraObjetivo = S(40);
        var (wf, hf) = Medir();
        Point? origen = guardada ?? (Visible ? Location : null);
        var pantalla = Screen.FromPoint(origen ?? new Point(Screen.PrimaryScreen!.Bounds.Right - 1, Screen.PrimaryScreen.Bounds.Bottom - 1));
        var area = pantalla.WorkingArea;
        var total = pantalla.Bounds;
        int xf = origen?.X ?? area.Right - wf - S(12);
        int yf = origen?.Y ?? area.Bottom - hf - S(8);
        xf = Math.Clamp(xf, total.Left, Math.Max(total.Left, total.Right - wf));
        yf = Math.Clamp(yf, total.Top, Math.Max(total.Top, total.Bottom - hf));
        Bounds = new Rectangle(xf, yf, wf, hf);
        Invalidate();
    }

    (int, int) Medir()
    {
        _anchoCompuesto = Componer(null, out _altoCompuesto);
        return (_anchoCompuesto, _altoCompuesto);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool clara = _enBarra && Formato.BarraClara();
        Color fondo = _enBarra ? Formato.BarraFondo(clara) : Formato.Fondo;
        BackColor = fondo;
        g.Clear(fondo);
        int w = Componer(g, out int h);
        if ((w != _anchoCompuesto || h != _altoCompuesto) && Visible) BeginInvoke(() => Recolocar(null));
    }

    public Bitmap Renderizar(bool compacto = false)
    {
        CreateControl();
        _compacto = compacto;
        Zoom = _enBarra ? 1.0 : Zoom;
        _altoBarraObjetivo = 40;
        var (w, h) = Medir();
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool clara = false; // capturas siempre oscuras
        g.Clear(_enBarra ? Formato.BarraFondo(clara) : Formato.Fondo);
        Componer(g, out _, forzarOscuro: true);
        return bmp;
    }

    /// Dibuja las capsulas 3C: 1 capsula por cada equipo con agentes en linea
    /// (o con SSH caido) + 1 capsula de alerta por cada equipo sin agentes con
    /// algun recurso >= 70 %.
    int Componer(Graphics? g, out int alto, bool forzarOscuro = false)
    {
        bool clara = !forzarOscuro && _enBarra && Formato.BarraClara();
        Color fondo = _enBarra ? Formato.BarraFondo(clara) : Formato.Fondo;
        Color capBg = _enBarra ? Formato.BarraCapsula(clara) : Formato.Tarjeta;
        Color capBd = _enBarra ? Formato.BarraCapsulaBorde(clara) : Formato.Borde;
        Color txt = _enBarra ? Formato.BarraTexto(clara) : Formato.Texto;
        Color tenue = _enBarra ? Formato.BarraTenue(clara) : Formato.Tenue;
        Color clCol = _enBarra ? Formato.BarraClaude(clara) : Formato.Claude;
        Color cxCol = _enBarra ? Formato.BarraCodex(clara) : Formato.Codex;
        Color rojo = Formato.BarraPorPct(90, clara);
        Color naranja = Formato.BarraPorPct(75, clara);
        Color verde = Formato.BarraPorPct(10, clara);

        alto = Math.Max(38, _altoBarraObjetivo);
        int capH = Math.Min(alto - 2, S(38));
        int capY = (alto - capH) / 2;
        int gap = S(6), padX = S(10), padM = S(4);

        var todos = Datos?.Equipos ?? new List<Equipo>();
        var agentes = todos.Where(q => Analisis.EnLinea(q) && Analisis.EsEquipoConAgentes(q)).ToList();
        var infraAlertas = todos.Where(q => Analisis.EnLinea(q) && !Analisis.EsEquipoConAgentes(q) && Analisis.Problemas(q.Recursos).Count > 0).ToList();

        if (agentes.Count == 0 && infraAlertas.Count == 0)
        {
            string msg = Error != null ? "Sin datos" : "Leyendo…";
            var fn = F("peq");
            int wm = padM + padX + Ancho(msg, fn) + padX + padM;
            FondoTexto = fondo;
            Texto(g, msg, fn, Error != null ? rojo : tenue, padM + padX, (alto - fn.Height) / 2);
            return wm;
        }

        Font fName = F("peqbold"), fSub = F("micro"), fLbl = F("peq"), fVal = F("numpeqbold");
        int x = padM;

        // 1) Equipos con agentes
        foreach (var q in agentes)
        {
            if (q.SshFallando)
            {
                string nom = Formato.Corto(q.Nombre);
                string sub = "Sin SSH";
                int w = padX + S(11) + Math.Max(Ancho(nom, fName), Ancho(sub, fSub)) + padX;
                Color bgAl = Formato.Atenuar(naranja, fondo, clara ? 0.14 : 0.16);
                Color bdAl = Formato.Atenuar(naranja, fondo, 0.45);
                if (g != null) RedondeadoConBorde(g, bgAl, bdAl, new Rectangle(x, capY, w, capH), S(7));
                FondoTexto = bgAl;
                int y1 = capY + S(3), y2 = capY + capH - fSub.Height - S(3);
                Punto(g, naranja, x + padX, y1 + (fName.Height - S(6)) / 2, S(6));
                Texto(g, nom, fName, txt, x + padX + S(10), y1);
                Texto(g, sub, fSub, naranja, x + padX, y2);
                FondoTexto = fondo;
                x += w + gap;
                continue;
            }

            var cl = Analisis.PeorClaude(q.Claude);
            var cx = Analisis.PeorCodex(q.Codex);
            var ses = Analisis.SesionesVivas(q);
            int activas = (ses?.ClaudeActivas ?? 0) + (ses?.CodexActivas ?? 0);
            var probs = Analisis.Problemas(q.Recursos);
            Color dotCol = probs.Count > 0 ? Formato.BarraPorPct(probs[0].gravedad, clara) : verde;

            string nombre = Formato.Corto(q.Nombre);
            // Badge superior derecho: alerta de hardware (si >=70%) o sesiones trabajando
            string? topBadge = null;
            Color topBadgeFg = txt, topBadgeBg = Formato.Atenuar(txt, capBg, 0.12);
            if (probs.Count > 0)
            {
                bool crit = probs[0].gravedad >= 85;
                topBadge = _compacto ? probs[0].texto : probs[0].texto + (probs.Count > 1 ? $" +{probs.Count - 1}" : "");
                topBadgeFg = crit ? rojo : naranja;
                topBadgeBg = Formato.Atenuar(topBadgeFg, capBg, clara ? 0.16 : 0.22);
            }
            else if (activas > 0)
            {
                topBadge = _compacto ? $"{activas}" : $"{activas} trab.";
            }

            // Fila inferior: Claude y Codex
            var segs = new List<(string t, Font f, Color c)>();
            void AddQ(string lbl, Color lc, Analisis.CuotaDom? d)
            {
                if (d is not { } v) return;
                if (segs.Count > 0)
                    segs.Add((_compacto ? " / " : "  ", fLbl, Formato.Atenuar(tenue, capBg, 0.5)));
                if (!_compacto) segs.Add((lbl + " ", fLbl, lc));
                Color vc = Formato.BarraPorPct(v.Pct, clara);
                if (v.Viejo) vc = Formato.Atenuar(vc, capBg, 0.62);
                segs.Add((Formato.Cifra(v.Pct, v.Viejo, v.EsCinco), fVal, vc));
            }
            AddQ("Claude", clCol, cl);
            AddQ("Codex", cxCol, cx);
            if (segs.Count == 0) segs.Add(("—", fLbl, tenue));

            int wBadge = topBadge is null ? 0 : Ancho(topBadge, fSub) + S(10);
            int wTop = S(10) + Ancho(nombre, fName) + (wBadge > 0 ? S(8) + wBadge : 0);
            int wBot = segs.Sum(z => Ancho(z.t, z.f));
            int wCap = padX + Math.Max(wTop, wBot) + padX;

            if (g != null) RedondeadoConBorde(g, capBg, capBd, new Rectangle(x, capY, wCap, capH), S(7));
            FondoTexto = capBg;
            int yTop = capY + S(3);
            int yBot = capY + capH - Math.Max(fLbl.Height, fVal.Height) - S(3);

            Punto(g, dotCol, x + padX, yTop + (fName.Height - S(6)) / 2, S(6));
            Texto(g, nombre, fName, txt, x + padX + S(10), yTop);

            if (topBadge != null)
            {
                int bx = x + wCap - padX - wBadge;
                int bh = fSub.Height + S(2);
                int by = yTop + (fName.Height - bh) / 2;
                if (g != null) Redondeado(g, topBadgeBg, new Rectangle(bx, by, wBadge, bh), S(4));
                FondoTexto = topBadgeBg;
                Texto(g, topBadge, fSub, topBadgeFg, bx + S(5), by + S(1));
                FondoTexto = capBg;
            }

            int xb = x + padX;
            foreach (var (t, f, c) in segs)
            {
                Texto(g, t, f, c, xb, yBot + (fVal.Height - f.Height) / 2);
                xb += Ancho(t, f);
            }
            FondoTexto = fondo;
            x += wCap + gap;
        }

        // 2) Equipos sin agentes solo si tienen alerta de recursos (>=70%)
        foreach (var q in infraAlertas)
        {
            var probs = Analisis.Problemas(q.Recursos);
            bool crit = probs[0].gravedad >= 85;
            Color ac = crit ? rojo : naranja;
            Color bgAl = Formato.Atenuar(ac, fondo, clara ? 0.13 : 0.15);
            Color bdAl = Formato.Atenuar(ac, fondo, 0.44);
            string nom = Formato.Corto(q.Nombre);
            string det = probs[0].texto + (probs.Count > 1 ? $" +{probs.Count - 1}" : "");
            int wCap = padX + Math.Max(S(10) + Ancho(nom, fName), Ancho(det, fVal)) + padX;

            if (g != null) RedondeadoConBorde(g, bgAl, bdAl, new Rectangle(x, capY, wCap, capH), S(7));
            FondoTexto = bgAl;
            int y1 = capY + S(3), y2 = capY + capH - fVal.Height - S(3);
            Punto(g, ac, x + padX, y1 + (fName.Height - S(6)) / 2, S(6));
            Texto(g, nom, fName, ac, x + padX + S(10), y1);
            Texto(g, det, fVal, ac, x + padX, y2);
            FondoTexto = fondo;
            x += wCap + gap;
        }

        return x - gap + padM;
    }
}
