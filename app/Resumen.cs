using System.Drawing.Drawing2D;

namespace PanelEquipos;

/// Resumen de equipos con dos modos fijos al construir la instancia (pueden
/// convivir ambos abiertos a la vez):
///   - enBarra=true : integrado en la barra de Windows 11 (48 px), sin sombra ni
///                    bordes DWM. En ultrawide usa 1 fila GRANDE (15 px) si cabe;
///                    si no, 2 filas amplias (13 px en 46 px); si no, compacto.
///   - enBarra=false: tira flotante movible (con su propio ZoomTira y posicion
///                    guardada dentro de WorkingArea para no chocar con la barra).
internal sealed class Resumen : Flotante
{
    public Estado? Datos { get; set; }
    public string? Error { get; set; }
    public bool Leyendo { get; set; }

    public bool EsBarra { get; }
    protected override bool ModoBarra => EsBarra;

    public event Action? Pulsada;

    enum Disposicion { UnaFilaGrande, DosFilasGrandes, Compacta }

    int _anchoCompuesto, _altoCompuesto;
    Disposicion _disp = Disposicion.UnaFilaGrande;
    int _altoBarraObjetivo = 46;
    readonly Dictionary<string, Font> _fuentesBarra = new();

    public Resumen(bool enBarra)
    {
        EsBarra = enBarra;
        Text = enBarra ? "Agent Fleet Monitor (barra)" : "Agent Fleet Monitor (tira)";
        Arrastrable = !enBarra;
        Cursor = Cursors.Hand;
    }

    protected override void Pulsado(Point p) => Pulsada?.Invoke();

    Font FBarra(string clave)
    {
        if (_fuentesBarra.TryGetValue(clave, out var f)) return f;
        float dpi = DeviceDpi / 96f;
        Font nueva = clave switch
        {
            // 1 fila grande (ultrawide: letras grandes y muy legibles en 48 px)
            "b1nom" => new Font(Formato.SansDisplay, 14.5f * dpi, FontStyle.Bold, GraphicsUnit.Pixel),
            "b1lbl" => new Font(Formato.SansSemi, 13.5f * dpi, FontStyle.Regular, GraphicsUnit.Pixel),
            "b1val" => new Font(Formato.Mono, 14.5f * dpi, FontStyle.Bold, GraphicsUnit.Pixel),
            "b1tag" => new Font(Formato.SansSemi, 12.0f * dpi, FontStyle.Bold, GraphicsUnit.Pixel),
            // 2 filas grandes (aprovechando 42-44 px de la barra de 48 px)
            "b2nom" => new Font(Formato.SansDisplay, 12.8f * dpi, FontStyle.Bold, GraphicsUnit.Pixel),
            "b2lbl" => new Font(Formato.SansSemi, 12.0f * dpi, FontStyle.Regular, GraphicsUnit.Pixel),
            "b2val" => new Font(Formato.Mono, 12.5f * dpi, FontStyle.Bold, GraphicsUnit.Pixel),
            "b2tag" => new Font(Formato.SansSemi, 10.8f * dpi, FontStyle.Bold, GraphicsUnit.Pixel),
            _ => new Font(Formato.Sans, 12.5f * dpi, FontStyle.Regular, GraphicsUnit.Pixel),
        };
        _fuentesBarra[clave] = nueva;
        return nueva;
    }

    /// Coloca la ventana: si EsBarra, centrada dentro de la barra de Windows 11
    /// eligiendo 1 fila grande -> 2 filas grandes -> compacta segun el hueco real.
    /// Si es tira flotante, se mantiene dentro de WorkingArea (sin solapar la barra).
    public void Recolocar(Point? guardada)
    {
        if (EsBarra && GeometriaBarraPrincipal() is { } geo)
        {
            Zoom = 1.0;
            _altoBarraObjetivo = Math.Clamp(geo.barra.Height - 2, 36, 48);
            double fraccionIconos = IconosBarraIzquierda() ? 0.28 : 0.56;
            int libre = Math.Max(260, geo.tray.Left - (geo.barra.Left + (int)(geo.barra.Width * fraccionIconos)) - 14);

            int w = 0, h = 0;
            foreach (var d in new[] { Disposicion.UnaFilaGrande, Disposicion.DosFilasGrandes, Disposicion.Compacta })
            {
                _disp = d;
                (w, h) = Medir();
                if (w <= libre || d == Disposicion.Compacta) break;
            }
            int x = Math.Max(geo.barra.Left + 8, geo.tray.Left - w - 10);
            int y = geo.barra.Top + (geo.barra.Height - h) / 2;
            Bounds = new Rectangle(x, y, w, h);
            Invalidate();
            return;
        }

        // Modo tira flotante movible: 2 filas comodas escaladas con ZoomTira, dentro de WorkingArea
        _disp = Disposicion.DosFilasGrandes;
        _altoBarraObjetivo = S(48);
        var (wf, hf) = Medir();
        Point? origen = guardada ?? (Visible ? Location : null);
        var pantalla = Screen.FromPoint(origen ?? new Point(Screen.PrimaryScreen!.Bounds.Right - 1, Screen.PrimaryScreen.Bounds.Bottom - 1));
        var area = pantalla.WorkingArea;
        int xf = origen?.X ?? area.Right - wf - S(14);
        int yf = origen?.Y ?? area.Bottom - hf - S(10);
        xf = Math.Clamp(xf, area.Left, Math.Max(area.Left, area.Right - wf));
        yf = Math.Clamp(yf, area.Top, Math.Max(area.Top, area.Bottom - hf));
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
        bool clara = EsBarra && Formato.BarraClara();
        Color fondo = EsBarra ? Formato.BarraFondo(clara) : Formato.Fondo;
        BackColor = fondo;
        g.Clear(fondo);
        int w = Componer(g, out int h);
        if ((w != _anchoCompuesto || h != _altoCompuesto) && Visible) BeginInvoke(() => Recolocar(null));
    }

    /// Renderiza a bitmap sin mutar ninguna instancia viva (usado en --capturas).
    public Bitmap Renderizar(bool unaFila = true)
    {
        CreateControl();
        _disp = unaFila ? Disposicion.UnaFilaGrande : Disposicion.DosFilasGrandes;
        _altoBarraObjetivo = EsBarra ? 44 : S(48);
        var (w, h) = Medir();
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(EsBarra ? Formato.BarraFondo(false) : Formato.Fondo);
        Componer(g, out _, forzarOscuro: true);
        return bmp;
    }

    int Componer(Graphics? g, out int alto, bool forzarOscuro = false)
    {
        bool clara = !forzarOscuro && EsBarra && Formato.BarraClara();
        Color fondo = EsBarra ? Formato.BarraFondo(clara) : Formato.Fondo;
        Color capBg = EsBarra ? Formato.BarraCapsula(clara) : Formato.Tarjeta;
        Color capBd = EsBarra ? Formato.BarraCapsulaBorde(clara) : Formato.Borde;
        Color txt = EsBarra ? Formato.BarraTexto(clara) : Formato.Texto;
        Color tenue = EsBarra ? Formato.BarraTenue(clara) : Formato.Tenue;
        Color clCol = EsBarra ? Formato.BarraClaude(clara) : Formato.Claude;
        Color cxCol = EsBarra ? Formato.BarraCodex(clara) : Formato.Codex;
        Color rojo = Formato.BarraPorPct(90, clara);
        Color naranja = Formato.BarraPorPct(75, clara);
        Color verde = Formato.BarraPorPct(10, clara);

        var todos = Datos?.Equipos ?? new List<Equipo>();
        // Mantener orden estable: todos los equipos con agentes (incluidos SSH caidos / desconectados)
        // + equipos sin agentes con alerta de recursos (>=70%)
        var items = todos.Where(q =>
            Analisis.EsEquipoConAgentes(q) ||
            (Analisis.EnLinea(q) && Analisis.Problemas(q.Recursos).Count > 0)).ToList();

        // Conteo global de maquinas con problemas de recursos o SSH fallando
        int conError = items.Count(q => q.SshFallando || Analisis.Problemas(q.Recursos).Count > 0);
        bool unaFila = _disp == Disposicion.UnaFilaGrande;
        bool compacto = _disp == Disposicion.Compacta;

        alto = EsBarra ? _altoBarraObjetivo : Math.Max(S(46), _altoBarraObjetivo);
        int capH = EsBarra ? (unaFila ? Math.Min(alto - 4, 38) : Math.Min(alto - 2, 43)) : alto - S(8);
        int capY = (alto - capH) / 2;
        int gap = EsBarra ? 6 : S(8);
        int padX = EsBarra ? (unaFila ? 10 : 9) : S(11);
        int padM = EsBarra ? 4 : S(6);

        if (items.Count == 0)
        {
            string msg = Error != null ? "Sin datos" : "Leyendo…";
            var fm = EsBarra ? FBarra("b2lbl") : F("normal");
            int wm = padM + padX + Ancho(msg, fm) + padX + padM;
            FondoTexto = fondo;
            Texto(g, msg, fm, Error != null ? rojo : tenue, padM + padX, (alto - fm.Height) / 2);
            return wm;
        }

        Font fName = EsBarra ? FBarra(unaFila ? "b1nom" : "b2nom") : F("fuerte");
        Font fLbl = EsBarra ? FBarra(unaFila ? "b1lbl" : "b2lbl") : F("peq");
        Font fVal = EsBarra ? FBarra(unaFila ? "b1val" : "b2val") : F("num");
        Font fTag = EsBarra ? FBarra(unaFila ? "b1tag" : "b2tag") : F("peqbold");

        int x = padM;

        // Si hay 2 o mas equipos con error (recursos >=70% o SSH), capsula resumen fija a la izquierda
        if (conError >= 2)
        {
            string av = $"{conError} avisos";
            Color ac = items.Any(q => Analisis.Problemas(q.Recursos).Any(p => p.gravedad >= 85)) ? rojo : naranja;
            Color bg = Formato.Atenuar(ac, fondo, clara ? 0.16 : 0.20);
            Color bd = Formato.Atenuar(ac, fondo, 0.55);
            int wAv = padX + 8 + Ancho(av, fTag) + padX;
            if (g != null)
            {
                RedondeadoConBorde(g, bg, bd, new Rectangle(x, capY, wAv, capH), 7);
                Redondeado(g, ac, new Rectangle(x, capY + 3, 3, capH - 6), 2);
            }
            FondoTexto = bg;
            Punto(g, ac, x + padX, capY + (capH - 7) / 2, 7);
            Texto(g, av, fTag, ac, x + padX + 10, capY + (capH - fTag.Height) / 2);
            FondoTexto = fondo;
            x += wAv + gap;
        }

        foreach (var q in items)
        {
            bool esAgente = Analisis.EsEquipoConAgentes(q);
            bool online = Analisis.EnLinea(q);
            var probs = Analisis.Problemas(q.Recursos);
            bool tieneProb = probs.Count > 0 || q.SshFallando;
            bool critico = probs.Any(p => p.gravedad >= 85);

            // Lenguaje visual unificado: cualquier maquina con problema lleva fondo tintado + acento 3px
            Color acento = q.SshFallando ? naranja : critico ? rojo : naranja;
            Color bg = !online ? Formato.Atenuar(Formato.Gris, fondo, 0.14)
                     : tieneProb ? Formato.Atenuar(acento, fondo, clara ? 0.14 : 0.17)
                     : capBg;
            Color bd = !online ? Formato.Atenuar(Formato.Gris, fondo, 0.35)
                     : tieneProb ? Formato.Atenuar(acento, fondo, 0.52)
                     : capBd;
            Color dotCol = !online ? Formato.Gris
                         : q.SshFallando ? naranja
                         : probs.Count > 0 ? Formato.BarraPorPct(probs[0].gravedad, clara)
                         : verde;

            string nombre = Formato.Corto(q.Nombre);

            // Caso 1: equipo con agentes desconectado o con SSH fallando
            if (!online || q.SshFallando)
            {
                string est = q.SshFallando ? "Sin SSH" : "Desconectado";
                Color estC = q.SshFallando ? naranja : tenue;
                int wCap;
                if (unaFila)
                {
                    wCap = padX + 11 + Ancho(nombre, fName) + 8 + Ancho(est, fTag) + padX;
                    DibujarMarcoCapsula(g, bg, bd, tieneProb ? acento : null, x, capY, wCap, capH);
                    FondoTexto = bg;
                    Punto(g, dotCol, x + padX, capY + (capH - 7) / 2, 7);
                    Texto(g, nombre, fName, online ? txt : tenue, x + padX + 11, capY + (capH - fName.Height) / 2);
                    Texto(g, est, fTag, estC, x + padX + 11 + Ancho(nombre, fName) + 8, capY + (capH - fTag.Height) / 2);
                }
                else
                {
                    wCap = padX + Math.Max(10 + Ancho(nombre, fName), Ancho(est, fTag)) + padX;
                    DibujarMarcoCapsula(g, bg, bd, tieneProb ? acento : null, x, capY, wCap, capH);
                    FondoTexto = bg;
                    int y1 = capY + 3, y2 = capY + capH - fTag.Height - 3;
                    Punto(g, dotCol, x + padX, y1 + (fName.Height - 6) / 2, 6);
                    Texto(g, nombre, fName, online ? txt : tenue, x + padX + 10, y1);
                    Texto(g, est, fTag, estC, x + padX, y2);
                }
                FondoTexto = fondo;
                x += wCap + gap;
                continue;
            }

            // Caso 2: equipo sin agentes con alerta de recursos (ej. win-clavei)
            if (!esAgente)
            {
                string det = probs[0].texto + (probs.Count > 1 ? $" +{probs.Count - 1}" : "");
                int wCap;
                if (unaFila)
                {
                    wCap = padX + 11 + Ancho(nombre, fName) + 8 + Ancho(det, fVal) + padX;
                    DibujarMarcoCapsula(g, bg, bd, acento, x, capY, wCap, capH);
                    FondoTexto = bg;
                    Punto(g, dotCol, x + padX, capY + (capH - 7) / 2, 7);
                    Texto(g, nombre, fName, acento, x + padX + 11, capY + (capH - fName.Height) / 2);
                    Texto(g, det, fVal, acento, x + padX + 11 + Ancho(nombre, fName) + 8, capY + (capH - fVal.Height) / 2);
                }
                else
                {
                    wCap = padX + Math.Max(10 + Ancho(nombre, fName), Ancho(det, fVal)) + padX;
                    DibujarMarcoCapsula(g, bg, bd, acento, x, capY, wCap, capH);
                    FondoTexto = bg;
                    int y1 = capY + 3, y2 = capY + capH - fVal.Height - 3;
                    Punto(g, dotCol, x + padX, y1 + (fName.Height - 6) / 2, 6);
                    Texto(g, nombre, fName, acento, x + padX + 10, y1);
                    Texto(g, det, fVal, acento, x + padX, y2);
                }
                FondoTexto = fondo;
                x += wCap + gap;
                continue;
            }

            // Caso 3: equipo con agentes conectado
            var cl = Analisis.PeorClaude(q.Claude);
            var cx = Analisis.PeorCodex(q.Codex);
            var ses = Analisis.SesionesVivas(q);
            int activas = (ses?.ClaudeActivas ?? 0) + (ses?.CodexActivas ?? 0);
            string? probTxt = probs.Count > 0 ? probs[0].texto + (!compacto && probs.Count > 1 ? $" +{probs.Count - 1}" : "") : null;

            var qSegs = new List<(string t, Font f, Color c)>();
            void AddQ(string lbl, Color lc, Analisis.CuotaDom? d)
            {
                if (d is not { } v) return;
                if (qSegs.Count > 0)
                    qSegs.Add((compacto ? " / " : "  ", fLbl, Formato.Atenuar(tenue, bg, 0.55)));
                if (!compacto) qSegs.Add((lbl + " ", fLbl, lc));
                Color vc = Formato.BarraPorPct(v.Pct, clara);
                if (v.Viejo) vc = Formato.Atenuar(vc, bg, 0.65);
                qSegs.Add((Formato.Cifra(v.Pct, v.Viejo, v.EsCinco), fVal, vc));
            }
            AddQ("Claude", clCol, cl);
            AddQ("Codex", cxCol, cx);
            if (qSegs.Count == 0) qSegs.Add(("—", fLbl, tenue));

            if (unaFila)
            {
                // 1 SOLA FILA GRANDE: ● Nombre [RAM 70%]  Claude 45%  Codex 70%  [6 trab.]
                int wProb = probTxt is null ? 0 : 8 + Ancho(probTxt, fTag) + 12;
                int wQ = qSegs.Sum(z => Ancho(z.t, z.f));
                string? actTxt = activas > 0 ? $"{activas} trab." : null;
                int wAct = actTxt is null ? 0 : 8 + Ancho(actTxt, fTag) + 12;
                int wCap = padX + 11 + Ancho(nombre, fName) + wProb + 10 + wQ + wAct + padX;

                DibujarMarcoCapsula(g, bg, bd, tieneProb ? acento : null, x, capY, wCap, capH);
                FondoTexto = bg;
                int xc = x + padX;
                Punto(g, dotCol, xc, capY + (capH - 7) / 2, 7);
                xc += 11;
                Texto(g, nombre, fName, txt, xc, capY + (capH - fName.Height) / 2);
                xc += Ancho(nombre, fName);

                if (probTxt != null)
                {
                    xc += 8;
                    int bw = Ancho(probTxt, fTag) + 12, bh = fTag.Height + 4;
                    int by = capY + (capH - bh) / 2;
                    Color bBg = Formato.Atenuar(acento, bg, clara ? 0.18 : 0.24);
                    if (g != null) Redondeado(g, bBg, new Rectangle(xc, by, bw, bh), 5);
                    FondoTexto = bBg;
                    Texto(g, probTxt, fTag, acento, xc + 6, by + 2);
                    FondoTexto = bg;
                    xc += bw;
                }

                xc += 10;
                foreach (var (t, f, c) in qSegs)
                {
                    Texto(g, t, f, c, xc, capY + (capH - f.Height) / 2);
                    xc += Ancho(t, f);
                }

                if (actTxt != null)
                {
                    xc += 8;
                    int bw = Ancho(actTxt, fTag) + 12, bh = fTag.Height + 4;
                    int by = capY + (capH - bh) / 2;
                    Color bBg = Formato.Atenuar(txt, bg, 0.12);
                    if (g != null) Redondeado(g, bBg, new Rectangle(xc, by, bw, bh), 5);
                    FondoTexto = bBg;
                    Texto(g, actTxt, fTag, txt, xc + 6, by + 2);
                    FondoTexto = bg;
                }
                FondoTexto = fondo;
                x += wCap + gap;
            }
            else
            {
                // 2 FILAS GRANDES (42-44 px) o COMPACTA: si hay problema Y actividad,
                // la alerta va arriba y "· N trab." se conserva al final de la linea 2
                string? topBadge = probTxt ?? (activas > 0 ? (compacto ? $"{activas}" : $"{activas} trab.") : null);
                Color topFg = probTxt != null ? acento : txt;
                Color topBg = probTxt != null
                    ? Formato.Atenuar(acento, bg, clara ? 0.18 : 0.24)
                    : Formato.Atenuar(txt, bg, 0.12);

                if (probTxt != null && activas > 0 && !compacto)
                    qSegs.Add(($"  · {activas} trab.", fTag, txt));

                int wBadge = topBadge is null ? 0 : Ancho(topBadge, fTag) + 10;
                int wTop = 10 + Ancho(nombre, fName) + (wBadge > 0 ? 8 + wBadge : 0);
                int wBot = qSegs.Sum(z => Ancho(z.t, z.f));
                int wCap = padX + Math.Max(wTop, wBot) + padX;

                DibujarMarcoCapsula(g, bg, bd, tieneProb ? acento : null, x, capY, wCap, capH);
                FondoTexto = bg;
                int yTop = capY + 2;
                int yBot = capY + capH - Math.Max(fLbl.Height, fVal.Height) - 2;

                Punto(g, dotCol, x + padX, yTop + (fName.Height - 6) / 2, 6);
                Texto(g, nombre, fName, txt, x + padX + 10, yTop);

                if (topBadge != null)
                {
                    int bx = x + wCap - padX - wBadge;
                    int bh = fTag.Height + 2;
                    int by = yTop + (fName.Height - bh) / 2;
                    if (g != null) Redondeado(g, topBg, new Rectangle(bx, by, wBadge, bh), 4);
                    FondoTexto = topBg;
                    Texto(g, topBadge, fTag, topFg, bx + 5, by + 1);
                    FondoTexto = bg;
                }

                int xb = x + padX;
                foreach (var (t, f, c) in qSegs)
                {
                    Texto(g, t, f, c, xb, yBot + (fVal.Height - f.Height) / 2);
                    xb += Ancho(t, f);
                }
                FondoTexto = fondo;
                x += wCap + gap;
            }
        }

        return x - gap + padM;
    }

    static void DibujarMarcoCapsula(Graphics? g, Color bg, Color bd, Color? acento, int x, int y, int w, int h)
    {
        if (g is null) return;
        RedondeadoConBorde(g, bg, bd, new Rectangle(x, y, w, h), 7);
        if (acento is { } ac) Redondeado(g, ac, new Rectangle(x, y + 3, 3, h - 6), 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var f in _fuentesBarra.Values) f.Dispose();
        base.Dispose(disposing);
    }
}
