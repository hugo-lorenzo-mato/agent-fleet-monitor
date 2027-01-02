namespace PanelEquipos;

/// Composicion de la ficha de detalle, independiente de la ventana (la usan la
/// ficha real, la vista previa de Preferencias y las capturas):
///   - cabecera fija: titulo, estado de los datos, botones y pestañas;
///   - cuerpo desplazable: tarjetas 3C o lista compacta, avisos explicados,
///     vista de un equipo o tabla de red.
internal sealed class FichaRender
{
    public const int AnchoTarjetas = 790, AnchoLista = 760;

    public Estado? Datos { get; set; }
    public ResultadoAvisos Avisos { get; set; } = ResultadoAvisos.Vacio;
    public Contenido Contenido { get; set; } = new();
    public Umbrales Umbrales { get; set; } = new();
    public EstiloFicha Estilo { get; set; } = EstiloFicha.Tarjetas;

    /// "agentes", "todos", "avisos", "red" o "equipo" (vista de EquipoFoco).
    public string Filtro { get; set; } = "agentes";
    public string? EquipoFoco { get; set; }
    /// Volver a esta pestaña desde la vista de un equipo.
    public string FiltroAnterior { get; set; } = "avisos";
    public bool InfoAbierta { get; set; }
    public bool MisionAbierta { get; set; }
    /// Historiales para las mini-graficas y la prevision de agotamiento (opcionales).
    public HistorialRecursos? HistRecursos { get; set; }
    public HistorialCuotas? HistCuotas { get; set; }

    public bool Fija { get; set; }
    public bool SiempreEncima { get; set; } = true;
    public bool Leyendo { get; set; }
    public bool OcultarCorreos { get; set; }
    public string? Error { get; set; }
    public long? ProximaTick { get; set; }
    public int Columnas { get; set; } = 1;
    /// Hora para «hace X» (las capturas la fijan).
    public long? AhoraFijo { get; set; }
    public long Ahora => AhoraFijo ?? Formato.Ahora;

    public Action? Cerrar, Actualizar, CambioVista, AlternarEncima;
    /// Copia al portapapeles; devuelve si lo consiguio.
    public Func<string, bool>? Copiar;
    /// Pide el menu contextual de una zona («aviso» o «equipo») desde un boton pintado.
    public Action<string, string>? AbrirMenu;
    /// Abre el inspector de procesos de un equipo, opcionalmente ordenado por una metrica.
    public Action<string, OrdenProcesos?>? AbrirProcesos;
    /// Instantanea reciente (< 30 s) en memoria para enriquecer tooltips sin nuevas sondas.
    public Func<string, InstantaneaProcesos?>? ObtenerProcesosRecientes;

    /// Copia y lo anuncia en la cabecera («Copiado: …»).
    public void CopiarTexto(string texto) => HacerCopia(texto);

    /// Vuelve a la pestaña anterior si estamos en la vista de un equipo.
    public void VolverAtras() { if (Filtro == "equipo") IrA(FiltroAnterior); }

    string? _avisoCopia;
    bool _copiaOk;
    long _avisoCopiaHasta;

    static readonly Bitmap? Logo = CargarLogo();

    static Bitmap? CargarLogo()
    {
        try
        {
            using var s = typeof(FichaRender).Assembly.GetManifestResourceStream("PanelEquipos.agent-fleet-monitor.ico");
            if (s is null) return null;
            using var ic = new Icon(s, 32, 32);
            return ic.ToBitmap();
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return null; }
    }

    public int AnchoBase => Estilo == EstiloFicha.ListaCompacta ? AnchoLista : AnchoTarjetas;
    public int Ancho(Lienzo l) => l.S(AnchoBase) * Math.Max(1, Columnas);

    void HacerCopia(string texto)
    {
        bool ok = Copiar?.Invoke(texto) ?? false;
        _copiaOk = ok;
        _avisoCopia = ok ? $"Copiado: {texto}" : "No se pudo copiar al portapapeles";
        _avisoCopiaHasta = Environment.TickCount64 + 2200;
    }

    void IrA(string filtro, string? equipo = null)
    {
        if (filtro == "equipo") FiltroAnterior = Filtro == "equipo" ? FiltroAnterior : Filtro;
        Filtro = filtro;
        EquipoFoco = equipo;
        CambioVista?.Invoke();
    }

    /// Equipos de una pestaña (también sirve para medir el alto maximo).
    public List<Equipo> Visibles(string filtro)
    {
        var eqs = Datos?.Equipos ?? new();
        return filtro switch
        {
            "agentes" => eqs.Where(q => Analisis.EsEquipoConAgentes(q, Contenido, Datos, Ahora, Umbrales.DatosViejosSeg)
                && (Contenido.Desconectados || Analisis.EnLinea(q))).ToList(),
            "equipo" => eqs.Where(q => q.Nombre == EquipoFoco).ToList(),
            _ => eqs.ToList(),
        };
    }

    /// Compone. Devuelve el alto de la cabecera y el total (sin desplazar).
    /// Con altoVisible > 0, el cuerpo se recorta y se desplaza «scroll» px.
    public (int cabecera, int total) Componer(Lienzo l, int scroll = 0, int altoVisible = 0)
    {
        l.Zonas.Clear();
        l.ZonasMenu.Clear();
        l.ZonasTip.Clear();
        int ancho = Ancho(l);
        int izq = l.S(16), der = ancho - l.S(16);
        l.FondoTexto = Formato.Fondo;
        int y = Cabecera(l, izq, der, l.S(14));
        int cab = y;

        var g = l.G;
        System.Drawing.Drawing2D.GraphicsState? estado = null;
        if (g != null && altoVisible > 0)
        {
            estado = g.Save();
            g.SetClip(new Rectangle(0, cab, ancho, Math.Max(0, altoVisible - cab)));
            g.TranslateTransform(0, -scroll);
            l.DesplazamientoY = -scroll;
            l.RecorteZonas = new Rectangle(0, cab, ancho, Math.Max(0, altoVisible - cab));
        }
        try
        {
            y = Cuerpo(l, izq, der, y);
        }
        finally
        {
            if (estado != null) g!.Restore(estado);
            l.DesplazamientoY = 0;
            l.RecorteZonas = null;
        }
        return (cab, y);
    }

    // ---- Cabecera -------------------------------------------------------------
    int Cabecera(Lienzo l, int izq, int der, int y)
    {
        Font fTit = l.F("titulo"), fPeq = l.F("peq");
        int xTit = izq;
        if (Logo != null)
        {
            int li = l.S(20);
            l.Imagen(Logo, new Rectangle(izq, y + (fTit.Height - li) / 2, li, li));
            xTit += li + l.S(8);
        }
        l.Texto("Agent Fleet Monitor", fTit, Formato.Texto, xTit, y);

        int derCab = der;
        if (Fija)
        {
            int t = l.S(18);
            var rx = new Rectangle(der - t, y + (fTit.Height - t) / 2, t, t);
            if (l.Pinta)
            {
                int m = l.S(4);
                float gr = Math.Max(1.5f, l.S(1.6));
                l.Linea(Formato.Tenue, rx.Left + m, rx.Top + m, rx.Right - m, rx.Bottom - m, gr);
                l.Linea(Formato.Tenue, rx.Right - m, rx.Top + m, rx.Left + m, rx.Bottom - m, gr);
            }
            l.Clic(rx, () => Cerrar?.Invoke());
            derCab = rx.Left - l.S(8);
            // Alternar «siempre encima» (chincheta).
            derCab -= Boton(l, SiempreEncima ? "📌 Encima" : "📌 Normal", derCab, y, fTit, () => AlternarEncima?.Invoke(), !SiempreEncima) + l.S(6);
        }
        derCab -= Boton(l, Leyendo ? "Leyendo…" : "↻ Actualizar", derCab, y, fTit, () => Actualizar?.Invoke(), Leyendo) + l.S(10);

        var (estado, col) = TextoEstado();
        l.Texto(estado, fPeq, col, derCab, y + (fTit.Height - fPeq.Height) / 2,
            w: Math.Max(l.S(40), derCab - (xTit + l.Ancho("Agent Fleet Monitor", fTit) + l.S(12))), derecha: true, corta: true);
        y += fTit.Height + l.S(10);
        y = Pestanas(l, izq, der, y);
        l.Linea(Formato.Linea, izq, y, der, y);
        return y + l.S(10);
    }

    int Boton(Lienzo l, string t, int derecha, int y, Font fTit, Action accion, bool apagado)
    {
        Font f = l.F("peq");
        int w = l.Ancho(t, f) + l.S(16), h = f.Height + l.S(8);
        var r = new Rectangle(derecha - w, y + (fTit.Height - h) / 2, w, h);
        if (l.Pinta)
        {
            bool hov = !apagado && l.EnHover(r);
            Color bg = hov ? Formato.Atenuar(Formato.Texto, Formato.Boton, 0.08) : Formato.Boton;
            Color bd = hov ? Formato.Atenuar(Formato.Texto, Formato.Borde, 0.22) : Formato.Borde;
            l.RedondeadoConBorde(bg, bd, r, l.S(6));
            l.FondoTexto = bg;
            l.Texto(t, f, apagado ? Formato.Tenue : Formato.Texto, r.X + l.S(8), r.Y + l.S(4));
            l.FondoTexto = Formato.Fondo;
        }
        l.Clic(r, accion);
        return w;
    }

    (string, Color) TextoEstado()
    {
        if (_avisoCopia != null && Environment.TickCount64 < _avisoCopiaHasta)
            return (_avisoCopia, _copiaOk ? Formato.Verde : Formato.Rojo);
        long edad = Analisis.EdadDatos(Datos, Ahora);
        if (Error != null)
            return (Datos is null ? "Sin conexión con el recolector" : $"⚠ Sin conexión con el recolector · datos de hace {PanelEquipos.Texto.Edad(edad)}", Formato.Rojo);
        if (Datos is null) return ("Leyendo…", Formato.Tenue);
        if (edad > Umbrales.DatosViejosSeg)
            return ($"⚠ Datos de hace {PanelEquipos.Texto.Edad(edad)}", Formato.Amarillo);
        var sm = Analisis.SalidaMayoritaria(Datos);
        string sal = sm is { } s ? (s.cuantos == s.total ? $" · todos salen por {s.salida}" : $" · {s.cuantos} de {s.total} salen por {s.salida}") : "";
        string prox = Contenido.CuentaAtras
            ? (Leyendo ? " · leyendo…" : ProximaTick is long px ? $" · próxima en {Math.Max(0, (px - Environment.TickCount64 + 999) / 1000)} s" : "")
            : "";
        return ($"Actualizado hace {PanelEquipos.Texto.Edad(edad)}{prox}{sal}", Formato.Tenue);
    }

    int Pestanas(Lienzo l, int izq, int der, int y)
    {
        var eqs = Datos?.Equipos ?? new();
        int nAg = Visibles("agentes").Count;
        int nAv = Avisos.Cuenta;
        var tabs = new (string id, string lbl, int? badge)[]
        {
            ("agentes", $"Con agentes ({nAg})", null),
            ("todos", $"Todos ({eqs.Count})", null),
            ("avisos", "Avisos", nAv > 0 ? nAv : null),
            ("red", "Red / Tailscale", null),
        };
        Font fT = l.F("peqbold"), fM = l.F("micro");
        int hTab = fT.Height + l.S(10), pad = l.S(3);
        var medidas = tabs.Select(t => l.S(10) + l.Ancho(t.lbl, fT) + (t.badge is int b ? l.S(6) + l.Ancho(b.ToString(), fM) + l.S(10) : 0) + l.S(10)).ToList();
        int wTotal = pad * 2 + medidas.Sum() + l.S(4) * (tabs.Length - 1);
        l.RedondeadoConBorde(Formato.Tarjeta, Formato.Linea, new Rectangle(izq, y, wTotal, hTab + pad * 2), l.S(8));
        int x = izq + pad;
        for (int i = 0; i < tabs.Length; i++)
        {
            var (id, lbl, badge) = tabs[i];
            bool act = Filtro == id;
            var rt = new Rectangle(x, y + pad, medidas[i], hTab);
            if (l.Pinta)
            {
                bool hov = !act && l.EnHover(rt);
                Color bgTab = act ? Formato.PestanaActiva : hov ? Formato.Atenuar(Formato.PestanaActiva, Formato.Tarjeta, 0.55) : Formato.Tarjeta;
                if (act || hov) l.Redondeado(bgTab, rt, l.S(6));
                l.FondoTexto = bgTab;
                int xt = rt.X + l.S(10);
                l.Texto(lbl, fT, act || hov ? Formato.Texto : Formato.Tenue, xt, rt.Y + l.S(5));
                if (badge is int bn)
                {
                    Color ac = Formato.PorSeveridad(Avisos.Maxima);
                    int bh = fM.Height + l.S(2);
                    l.Pastilla(bn.ToString(), fM, ac, Formato.Atenuar(ac, l.FondoTexto, 0.22),
                        xt + l.Ancho(lbl, fT) + l.S(6), rt.Y + (rt.Height - bh) / 2, l.S(5), l.S(1), l.S(6));
                }
                l.FondoTexto = Formato.Fondo;
            }
            string cap = id;
            l.Clic(rt, () => IrA(cap));
            if (id == "agentes")
                l.Tip(rt, "Equipos con cuentas o sesiones de Claude, Codex o Antigravity (activas o en espera)");
            x += medidas[i] + l.S(4);
        }
        // A la derecha: resumen de avisos y, si cabe, actividad global de la flota.
        int xDer = der;
        Color colRes = Avisos.Cuenta == 0 ? Formato.Verde : Formato.PorSeveridad(Avisos.Maxima);
        int wAv = l.Ancho(Avisos.Encabezado, l.F("peq"));
        if (izq + wTotal + l.S(16) + wAv < xDer)
        {
            l.Texto(Avisos.Encabezado, l.F("peq"), colRes, xDer, y + pad + l.S(5), derecha: true);
            xDer -= wAv + l.S(10);
        }
        if (Contenido.Sesiones)
        {
            var (fAct, fAg, fProc, fAb, fTip) = ResumenFlotaFicha();
            string? tf = fAct > 0
                ? $"{fAct} trab." + (fAg > 0 ? $" +{fAg}" : "") + (fProc > 0 ? $" · {fProc} proc." : "")
                : fAg > 0 ? $"+{fAg} sub." + (fProc > 0 ? $" · {fProc} proc." : "")
                : fProc > 0 ? $"{fProc} proc." : null;
            if (tf != null)
            {
                int wFl = l.Ancho(tf, fM) + l.S(14);
                int hFl = fM.Height + l.S(5);
                if (izq + wTotal + l.S(14) + wFl < xDer)
                {
                    int xf = xDer - wFl;
                    int yf = y + pad + (hTab - hFl) / 2;
                    Color fg = fAct > 0 || fAg > 0 ? Formato.Verde : Formato.Tenue;
                    Color bg = fAct > 0 || fAg > 0
                        ? Formato.Atenuar(Formato.Verde, Formato.Fondo, 0.14)
                        : Formato.Tarjeta;
                    l.Pastilla(tf, fM, fg, bg, xf, yf, l.S(7), l.S(2), l.S(6));
                    if (!string.IsNullOrEmpty(fTip)) l.Tip(new Rectangle(xf, yf, wFl, hFl), fTip);
                }
            }
        }
        return y + hTab + pad * 2 + l.S(8);
    }

    (int act, int ag, int proc, int ab, string tip) ResumenFlotaFicha()
    {
        int act = 0, ag = 0, proc = 0, ab = 0;
        int clA = 0, clS = 0, clP = 0, clW = 0;
        int cxA = 0, cxS = 0, cxP = 0, cxW = 0;
        int agA = 0, agS = 0, agP = 0;
        foreach (var q in Datos?.Equipos ?? new())
        {
            if (!Analisis.EnLinea(q)) continue;
            var s = Analisis.SesionesVivas(q, Datos, Ahora, Umbrales.DatosViejosSeg);
            if (s is null) continue;
            if (Contenido.Claude)
            {
                act += s.ClaudeActivas; ab += s.Claude; proc += s.ClaudeProcesosEfectivos;
                if (Contenido.Subagentes) ag += s.ClaudeAgentes;
                clA += s.ClaudeActivas; clS += s.Claude; clP += s.ClaudeProcesosEfectivos; clW += s.ClaudeWorkers;
            }
            if (Contenido.Codex)
            {
                act += s.CodexActivas; ab += s.Codex; proc += s.CodexProcesosEfectivos;
                if (Contenido.Subagentes) ag += s.CodexAgentes;
                cxA += s.CodexActivas; cxS += s.Codex; cxP += s.CodexProcesosEfectivos; cxW += s.CodexWorkers;
            }
            if (Contenido.Antigravity)
            {
                act += s.AgyActivas; ab += s.Agy; proc += s.AgyProcesosEfectivos;
                if (Contenido.Subagentes) ag += s.AgyAgentes;
                agA += s.AgyActivas; agS += s.Agy; agP += s.AgyProcesosEfectivos;
            }
        }
        var lineas = new List<string> { $"Flota en vivo · {act} trabajando de {PanelEquipos.Texto.Plural(ab, "sesión", "sesiones")} · {proc} procesos" };
        if (Contenido.Claude && (clS > 0 || clP > 0))
            lineas.Add($"Claude: {clA}/{clS} ses." + (clW > 0 ? $" ({clW} -p)" : "") + $" · {clP} proc.");
        if (Contenido.Codex && (cxS > 0 || cxP > 0))
            lineas.Add($"Codex: {cxA}/{cxS} ses." + (cxW > 0 ? $" ({cxW} exec)" : "") + $" · {cxP} proc.");
        if (Contenido.Antigravity && (agS > 0 || agP > 0))
            lineas.Add($"Antigravity (AGY): {agA}/{agS} ses. · {agP} proc.");
        if (Contenido.Subagentes && ag > 0)
            lineas.Add($"Subagentes trabajando: +{ag}");
        return (act, ag, proc, ab, string.Join("\n", lineas));
    }

    // ---- Cuerpo ---------------------------------------------------------------
    int Cuerpo(Lienzo l, int izq, int der, int y)
    {
        var eqs = Datos?.Equipos ?? new();
        if (eqs.Count == 0)
        {
            l.Texto(Error ?? "Recogiendo datos de los equipos…", l.F("normal"), Formato.Tenue, izq, y, der - izq, corta: true);
            return y + l.F("normal").Height + l.S(16);
        }
        switch (Filtro)
        {
            case "red": return TablaRed(l, eqs, izq, der, y) + l.S(14);
            case "avisos": return VistaAvisos(l, izq, der, y) + l.S(10);
            case "equipo": return VistaEquipo(l, izq, der, y) + l.S(10);
        }

        var visibles = Visibles(Filtro);
        if (visibles.Count == 0)
        {
            l.Texto("Sin equipos en esta vista.", l.F("normal"), Formato.Tenue, izq, y);
            return y + l.F("normal").Height + l.S(18);
        }
        bool todos = Filtro == "todos";
        var principales = todos ? visibles.Where(q => q.Recursos != null || q.SshFallando || q.TieneAgentes).ToList() : visibles;
        var pie = todos ? visibles.Except(principales).ToList() : new List<Equipo>();

        y = Estilo == EstiloFicha.ListaCompacta
            ? Lista(l, principales, izq, der, y)
            : Tarjetas(l, principales, y);
        if (pie.Count > 0) y = PieSinDatos(l, pie, izq, der, y);
        y = LineaPendientes(l, izq, der, y);
        return y + l.S(6);
    }

    /// Avisos de la mision sin silenciar (secciones pendientes, no el «fichero no encontrado»).
    List<Aviso> PendientesMision() =>
        Avisos.Informativos.Where(a => a.Categoria == CategoriaAviso.Mision && a.Corto.StartsWith('§')).ToList();

    /// Linea discreta con el recuento de pendientes de la mision; lleva a la pestaña Avisos.
    int LineaPendientes(Lienzo l, int izq, int der, int y)
    {
        var pend = PendientesMision();
        if (pend.Count == 0) return y;
        Font fP = l.F("peq");
        var origen = pend.Select(a => a.Equipo).Distinct().ToList();
        string archivo = origen.Count == 1
            ? (Datos?.Equipos.FirstOrDefault(q => q.Nombre == origen[0])?.Pendientes?.Archivo ?? "") : "";
        string t = $"{PanelEquipos.Texto.Plural(pend.Count, "pendiente", "pendientes")} de respuesta"
            + (archivo.Length > 0 ? $" en {archivo}" : "") + (origen.Count == 1 ? $" · {origen[0]}" : "") + "  ›";
        int yt = y + l.S(2);
        int w = Math.Min(der - izq, l.Ancho(t, fP) + l.S(4));
        l.Texto(t, fP, Formato.Tenue, izq + l.S(2), yt, w, corta: true);
        l.Clic(new Rectangle(izq, yt - l.S(3), w + l.S(4), fP.Height + l.S(6)), () => { MisionAbierta = true; IrA("avisos"); });
        return yt + fP.Height + l.S(8);
    }

    int Tarjetas(Lienzo l, List<Equipo> eqs, int y)
    {
        var sm = Analisis.SalidaMayoritaria(Datos)?.salida;
        int colW = l.S(AnchoBase), cw = colW - l.S(32);
        int cols = Math.Max(1, Columnas);
        var yCol = Enumerable.Repeat(y, cols).ToArray();
        var med = l.Medidor();
        _ranuras = Ranuras(eqs);
        try
        {
            foreach (var q in eqs)
            {
                int col = Array.IndexOf(yCol, yCol.Min());
                int cx = col * colW + l.S(16);
                int alto = Tarjeta(med, q, cx, cx + cw, 0, sm);
                if (l.Pinta) Tarjeta(l, q, cx, cx + cw, yCol[col], sm);
                l.Menu(new Rectangle(cx, yCol[col], cw, alto), "equipo", q.Nombre);
                yCol[col] += alto + l.S(9);
            }
        }
        finally { _ranuras = null; }
        return yCol.Max();
    }

    /// Celdas opcionales (GPU, E/S, red) que tiene alguna de las tarjetas de la vista: las
    /// demas las muestran vacias («—») para que las columnas de metricas coincidan entre tarjetas.
    HashSet<string>? _ranuras;

    static HashSet<string> Ranuras(IEnumerable<Equipo> eqs)
    {
        var h = new HashSet<string>();
        foreach (var r in eqs.Select(q => q.Recursos).OfType<Recursos>())
        {
            if (r.Gpu is { EsDedicada: true }) h.Add("gpu");
            if (r.DiscoActivo != null) h.Add("es");
            if (r.RedRx != null) h.Add("red");
        }
        return h;
    }

    int Tarjeta(Lienzo l, Equipo q, int x0, int x1, int y0, string? salidaMay) =>
        q.Recursos != null && Contenido.Recursos != ModoRecursos.Nunca
            ? BloqueEquipo(l, q, x0, x1, y0, salidaMay)
            : BloqueCorto(l, q, x0, x1, y0, salidaMay);

    /// Franja inferior de «Todos» para equipos solo de red o apagados (se parte en líneas).
    int PieSinDatos(Lienzo l, List<Equipo> pie, int izq, int der, int y)
    {
        Font fp = l.F("peq"), fb = l.F("peqbold");
        int d = l.S(8), linea = fp.Height + l.S(6);
        var piezas = pie.Select(q => (q, desc: DescribirSinDatos(q))).ToList();
        int ancho(int i) => d + l.S(6) + l.Ancho(piezas[i].q.Nombre, fb) + l.S(6) + l.Ancho(piezas[i].desc, fp) + l.S(22);
        int lineas = 1, xm = izq + l.S(14);
        for (int i = 0; i < piezas.Count; i++)
        {
            if (xm + ancho(i) > der - l.S(8) && xm > izq + l.S(14)) { lineas++; xm = izq + l.S(14); }
            xm += ancho(i);
        }
        int h = lineas * linea + l.S(10);
        l.RedondeadoConBorde(Formato.Tarjeta, Formato.Linea, new Rectangle(izq, y, der - izq, h), l.S(9));
        l.FondoTexto = Formato.Tarjeta;
        int xp = izq + l.S(14), yp = y + l.S(8);
        for (int i = 0; i < piezas.Count; i++)
        {
            if (xp + ancho(i) > der - l.S(8) && xp > izq + l.S(14)) { xp = izq + l.S(14); yp += linea; }
            var (q, desc) = piezas[i];
            bool on = q.Tailscale?.Online == true;
            if (on) l.Aro(Formato.Verde, xp, yp + (fp.Height - d) / 2, d);
            else l.Punto(Formato.Gris, xp, yp + (fp.Height - d) / 2, d);
            int xn = xp + d + l.S(6);
            l.Texto(q.Nombre, fb, on ? Formato.Texto : Formato.Tenue, xn, yp);
            xn += l.Ancho(q.Nombre, fb) + l.S(6);
            l.Texto(desc, fp, Formato.Tenue, xn, yp);
            l.Menu(new Rectangle(xp, yp - l.S(3), ancho(i) - l.S(10), fp.Height + l.S(6)), "equipo", q.Nombre);
            xp += ancho(i);
        }
        l.FondoTexto = Formato.Fondo;
        return y + h + l.S(8);
    }

    // ---- Pestaña Avisos -------------------------------------------------------
    int VistaAvisos(Lienzo l, int izq, int der, int y)
    {
        Font fEnc = l.F("fuerte"), fP = l.F("peq");
        Color colEnc = Avisos.Cuenta == 0 ? Formato.Verde : Formato.PorSeveridad(Avisos.Maxima);
        l.Texto(Avisos.Encabezado, fEnc, colEnc, izq, y);
        if (Avisos.Cuenta > 0)
            l.Texto("Clic en un aviso para ver su equipo", fP, Formato.Tenue, der, y + (fEnc.Height - fP.Height) / 2, derecha: true);
        y += fEnc.Height + l.S(8);

        foreach (var a in Avisos.Activos)
            y = FilaAviso(l, a, izq, der, y) + l.S(6);

        // Info: estado de datos, conexión y sesiones olvidadas; aparte, los pendientes de la misión.
        var info = Avisos.Informativos.Where(a => a.Categoria != CategoriaAviso.Mision).ToList();
        var mision = Avisos.Informativos.Where(a => a.Categoria == CategoriaAviso.Mision).ToList();
        y = Plegable(l, "Datos, conexión y sesiones", info, InfoAbierta, () => InfoAbierta = !InfoAbierta, izq, der, y);
        var origen = mision.Select(a => a.Equipo).Distinct().ToList();
        string archivo = origen.Count == 1 ? (Datos?.Equipos.FirstOrDefault(q => q.Nombre == origen[0])?.Pendientes?.Archivo ?? "") : "";
        string titMision = "Pendientes de la misión" + (origen.Count == 1 ? $" · {(archivo.Length > 0 ? archivo + " en " : "")}{origen[0]}" : "");
        _misionVariosOrigenes = origen.Count > 1;
        y = Plegable(l, titMision, mision, MisionAbierta, () => MisionAbierta = !MisionAbierta, izq, der, y);
        // Silenciados: siempre a la vista, atenuados, para poder reactivarlos.
        y = Plegable(l, "Silenciados", Avisos.Silenciados.ToList(), true, null, izq, der, y);
        return y;
    }

    /// Seccion plegable de la pestaña Avisos (sin alternar: siempre abierta).
    int Plegable(Lienzo l, string titulo, List<Aviso> avisos, bool abierta, Action? alternar, int izq, int der, int y)
    {
        if (avisos.Count == 0) return y;
        y += l.S(4);
        string t = (alternar is null ? "" : abierta ? "▾ " : "▸ ") + $"{titulo} ({avisos.Count})";
        Font fb = l.F("peqbold");
        l.Texto(t, fb, Formato.Tenue, izq, y);
        if (alternar != null)
            l.Clic(new Rectangle(izq, y - l.S(3), l.Ancho(t, fb) + l.S(12), fb.Height + l.S(6)), () => { alternar(); CambioVista?.Invoke(); });
        y += fb.Height + l.S(8);
        if (abierta)
            foreach (var a in avisos)
                y = (a.Categoria == CategoriaAviso.Mision ? FilaCompacta(l, a, izq, der, y) : FilaAviso(l, a, izq, der, y)) + l.S(6);
        return y;
    }

    bool _misionVariosOrigenes;

    /// Fila de una sola linea (pendientes de la mision): «§N Título» y el boton de silenciar.
    int FilaCompacta(Lienzo l, Aviso a, int izq, int der, int y)
    {
        Font fT = l.F("normal"), fP = l.F("peq");
        int pad = l.S(12), h = fT.Height + l.S(12);
        var r = new Rectangle(izq, y, der - izq, h);
        Color bg = Formato.Tarjeta;
        if (l.Pinta) l.RedondeadoConBorde(bg, Formato.Linea, r, l.S(8));
        l.FondoTexto = bg;
        int yt = y + l.S(6), yp = yt + (fT.Height - fP.Height) / 2;
        string accion = a.Silenciado ? "quitar silencio" : "silenciar";
        int wAcc = l.Ancho(accion, fP);
        var rAcc = new Rectangle(der - pad - wAcc - l.S(4), yp - l.S(2), wAcc + l.S(8), fP.Height + l.S(4));
        l.Texto(accion, fP, Formato.Atenuar(Formato.Tenue, bg, 0.8), der - pad, yp, derecha: true);
        string clave = a.Clave;
        l.Clic(rAcc, () => AbrirMenu?.Invoke("aviso", clave));
        int xMax = rAcc.Left - l.S(10);
        if (a.SilenciadoHasta is long hasta)
        {
            string sil = $"silenciado hasta {PanelEquipos.Texto.DiaHora(hasta, Ahora)}";
            l.Texto(sil, fP, Formato.Gris, xMax, yp, derecha: true);
            xMax -= l.Ancho(sil, fP) + l.S(10);
        }
        if (_misionVariosOrigenes)
        {
            string origen = a.Equipo;
            l.Texto(origen, fP, Formato.Tenue, xMax, yp, derecha: true);
            xMax -= l.Ancho(origen, fP) + l.S(10);
        }
        l.Texto(a.Titulo, fT, a.Silenciado ? Formato.Gris : Formato.Atenuar(Formato.Texto, bg, 0.85), izq + pad, yt,
            Math.Max(l.S(30), xMax - izq - pad), corta: true);
        l.FondoTexto = Formato.Fondo;
        string destino = a.Equipo;
        if ((Datos?.Equipos ?? new()).Any(q => q.Nombre == destino))
            l.Clic(r, () => IrA("equipo", destino));
        l.Menu(r, "aviso", a.Clave);
        return y + h;
    }

    int FilaAviso(Lienzo l, Aviso a, int izq, int der, int y)
    {
        Font fTit = l.F("fuerte"), fP = l.F("peq"), fM = l.F("micro");
        int pad = l.S(12);
        int h = l.S(9) + fTit.Height + l.S(4) + fP.Height + l.S(9);
        Color ac = a.Silenciado ? Formato.Atenuar(Formato.PorSeveridad(a.Severidad), Formato.Tarjeta, 0.55) : Formato.PorSeveridad(a.Severidad);
        Color bg = a.Activo ? Formato.Atenuar(ac, Formato.Tarjeta, 0.08) : Formato.Tarjeta;
        var r = new Rectangle(izq, y, der - izq, h);
        if (l.Pinta)
        {
            l.RedondeadoConBorde(bg, Formato.Linea, r, l.S(8));
            if (a.Activo) l.Redondeado(ac, new Rectangle(izq, y + l.S(3), l.S(3), h - l.S(6)), l.S(2));
        }
        l.FondoTexto = bg;
        int yt = y + l.S(9);
        int xp = izq + pad;
        string sev = Formato.NombreSeveridad(a.Severidad);
        int bh = fM.Height + l.S(4);
        xp += l.Pastilla(sev, fM, ac, Formato.Atenuar(ac, bg, 0.2), xp, yt + (fTit.Height - bh) / 2, l.S(6), l.S(2), l.S(5)) + l.S(10);
        l.Texto(a.Titulo, fTit, a.Activo ? Formato.Texto : Formato.Tenue, xp, yt);
        int xe = xp + l.Ancho(a.Titulo, fTit) + l.S(10);
        string eqs = PanelEquipos.Texto.Lista(a.Afectados.Count > 0 ? a.Afectados : new[] { a.Equipo });
        string edad = a.Desde is long d ? PanelEquipos.Texto.Hace(d, Ahora) : "";
        int wEdad = l.Ancho(edad, fP);
        l.Texto(edad, fP, Formato.Tenue, der - pad, yt + (fTit.Height - fP.Height) / 2, derecha: true);
        l.Texto("· " + eqs, l.F("peqbold"), Formato.Tenue, xe, yt + (fTit.Height - fP.Height) / 2,
            Math.Max(l.S(30), der - pad - wEdad - l.S(10) - xe), corta: true);

        string detalle = a.Detalle;
        if (a.Cuenta != null)
            detalle = (OcultarCorreos ? "cuenta oculta" : a.Cuenta) + " · " + detalle;
        if (a.SilenciadoHasta is long hasta)
            detalle = $"silenciado hasta {PanelEquipos.Texto.DiaHora(hasta, Ahora)} · " + detalle;
        int yd = yt + fTit.Height + l.S(4);

        // Boton discreto a la derecha del detalle: silenciar (o quitar el silencio).
        string accion = a.Silenciado ? "quitar silencio" : "silenciar";
        int wAcc = l.Ancho(accion, fP);
        var rAcc = new Rectangle(der - pad - wAcc - l.S(4), yd - l.S(2), wAcc + l.S(8), fP.Height + l.S(4));
        l.Texto(accion, fP, Formato.Atenuar(Formato.Tenue, bg, 0.8), der - pad, yd, derecha: true);
        string clave = a.Clave;
        l.Clic(rAcc, () => AbrirMenu?.Invoke("aviso", clave));

        l.Texto(detalle, fP, Formato.Tenue, xp, yd, Math.Max(l.S(30), rAcc.Left - l.S(10) - xp), corta: true);
        l.FondoTexto = Formato.Fondo;

        string destino = a.Afectados.Count > 0 ? a.Afectados[0] : a.Equipo;
        if ((Datos?.Equipos ?? new()).Any(q => q.Nombre == destino))
            l.Clic(r, () => IrA("equipo", destino));
        l.Menu(r, "aviso", a.Clave);
        return y + h;
    }

    // ---- Vista de un equipo ---------------------------------------------------
    int VistaEquipo(Lienzo l, int izq, int der, int y)
    {
        Font fb = l.F("peqbold");
        string volver = FiltroAnterior switch { "avisos" => "← Avisos", "todos" => "← Todos", "red" => "← Red", _ => "← Con agentes" };
        int w = l.Ancho(volver, fb) + l.S(16), h = fb.Height + l.S(8);
        var r = new Rectangle(izq, y, w, h);
        if (l.Pinta)
        {
            l.RedondeadoConBorde(Formato.Boton, Formato.Borde, r, l.S(6));
            l.FondoTexto = Formato.Boton;
            l.Texto(volver, fb, Formato.Texto, izq + l.S(8), y + l.S(4));
            l.FondoTexto = Formato.Fondo;
        }
        l.Clic(r, () => IrA(FiltroAnterior));
        var q = Visibles("equipo").FirstOrDefault();
        if (q is { Acceso: "local" or "ssh" } && Analisis.EnLinea(q))
        {
            string etProc = "Procesos…";
            int wp = l.Ancho(etProc, fb) + l.S(16);
            var rp = new Rectangle(der - wp, y, wp, h);
            if (l.Pinta)
            {
                bool hov = l.EnHover(rp);
                Color bg = hov ? Formato.Atenuar(Formato.Texto, Formato.Boton, 0.08) : Formato.Boton;
                Color bd = hov ? Formato.Atenuar(Formato.Texto, Formato.Borde, 0.22) : Formato.Borde;
                l.RedondeadoConBorde(bg, bd, rp, l.S(6));
                l.FondoTexto = bg;
                l.Texto(etProc, fb, Formato.Texto, rp.X + l.S(8), rp.Y + l.S(4));
                l.FondoTexto = Formato.Fondo;
            }
            string nomEq = q.Nombre;
            l.Clic(rp, () => AbrirProcesos?.Invoke(nomEq, null));
        }
        y += h + l.S(10);

        _misionVariosOrigenes = false;
        if (q is null)
        {
            l.Texto("Ese equipo ya no está en los datos.", l.F("normal"), Formato.Tenue, izq, y);
            return y + l.F("normal").Height + l.S(10);
        }
        int cw = Math.Min(der - izq, l.S(AnchoBase) - l.S(32));
        int xCard = izq + (der - izq - cw) / 2;
        int alto = Tarjeta(l.Medidor(), q, xCard, xCard + cw, 0, Analisis.SalidaMayoritaria(Datos)?.salida);
        if (l.Pinta) Tarjeta(l, q, xCard, xCard + cw, y, Analisis.SalidaMayoritaria(Datos)?.salida);
        l.Menu(new Rectangle(xCard, y, cw, alto), "equipo", q.Nombre);
        y += alto + l.S(12);
        foreach (var a in Avisos.DeEquipo(q.Nombre, incluirInfo: true))
            y = (a.Categoria == CategoriaAviso.Mision ? FilaCompacta(l, a, xCard, xCard + cw, y) : FilaAviso(l, a, xCard, xCard + cw, y)) + l.S(6);
        return y;
    }

    // ---- Lista compacta -------------------------------------------------------
    int Lista(Lienzo l, List<Equipo> eqs, int izq, int der, int y)
    {
        int w = der - izq, pad = l.S(12);
        Font fH = l.F("micro"), fN = l.F("fuerte"), fV = l.F("num"), fP = l.F("peq");

        // Posiciones dinamicas: si se ocultan columnas (p. ej. Solo cuotas),
        // las visibles reparten el ancho sin dejar huecos vacios.
        var textosDatos = eqs.Select(q => q.LecturaActual == true ? "ahora" : q.Lectura is long le ? PanelEquipos.Texto.Hace(le, Ahora) : "—").ToList();
        int wDatos = Math.Max(l.Ancho("DATOS", fH), textosDatos.Count > 0 ? textosDatos.Max(t => l.Ancho(t, fP)) : 0) + l.S(16);
        int xDatos = der - pad;
        int xFinCols = xDatos - wDatos;

        var activas = new List<(string id, string hdr, double peso)> { ("equipo", "EQUIPO", 24) };
        if (Contenido.Claude) activas.Add(("claude", "CLAUDE · USADO", 18));
        if (Contenido.Codex) activas.Add(("codex", "CODEX · USADO", 18));
        if (Contenido.Sesiones) activas.Add(("sesiones", "SES. / PROC.", 17));
        if (Contenido.Recursos != ModoRecursos.Nunca) activas.Add(("sistema", "SISTEMA", 23));

        double sumaPesos = activas.Sum(c => c.peso);
        int anchoDisp = Math.Max(l.S(200), xFinCols - (izq + pad));
        var colPos = new Dictionary<string, (int x, int ancho)>();
        int xCur = izq + pad;
        for (int i = 0; i < activas.Count; i++)
        {
            int cw = i == activas.Count - 1
                ? Math.Max(l.S(40), xFinCols - xCur)
                : (int)Math.Round(anchoDisp * (activas[i].peso / sumaPesos));
            colPos[activas[i].id] = (xCur, Math.Max(l.S(30), cw - l.S(8)));
            xCur += cw;
        }

        int hRow = Math.Max(fN.Height, fV.Height) + l.S(12);
        int hTotal = fH.Height + l.S(14) + eqs.Count * hRow;
        l.RedondeadoConBorde(Formato.Tarjeta, Formato.Linea, new Rectangle(izq, y, w, hTotal), l.S(10));
        l.FondoTexto = Formato.Tarjeta;
        int yr = y + l.S(8);
        foreach (var (id, hdr, _) in activas)
            l.Texto(hdr, fH, Formato.Tenue, colPos[id].x, yr);
        l.Texto("DATOS", fH, Formato.Tenue, xDatos, yr, derecha: true);
        yr += fH.Height + l.S(6);

        for (int idx = 0; idx < eqs.Count; idx++)
        {
            var q = eqs[idx];
            l.Linea(Formato.LineaSuave, izq + l.S(8), yr, der - l.S(8), yr);
            int yt = yr + l.S(6);
            bool online = Analisis.EnLinea(q);
            var sev = Avisos.MaximaDe(q.Nombre);
            int d = l.S(8);
            Color dot = !online ? Formato.Gris : sev is { } s ? Formato.PorSeveridad(s) : Formato.Verde;
            var (xEq, wEq) = colPos["equipo"];
            int yMid = yt + fN.Height / 2;
            int yBase = l.BaseEnCentro(fN, yMid);
            l.Punto(dot, xEq, yMid - d / 2, d);
            int wNom = Math.Max(l.S(30), wEq - d - l.S(8));
            l.Texto(q.Nombre, fN, online ? Formato.Texto : Formato.Tenue, xEq + d + l.S(8), l.YEnBase(fN, yBase), wNom, corta: true);
            int xMid = xEq + d + l.S(8) + l.Ancho(q.Nombre, fN) + l.S(6);
            if (Analisis.Midiendo(q, Datos, Ahora, Umbrales.DatosViejosSeg) && xMid + l.Ancho("midiendo", fP) < xEq + wEq)
                l.Texto("midiendo", fP, Formato.Tenue, xMid, l.YEnBase(fP, yBase));
            int yv = l.YEnBase(fV, yBase);
            int yp = l.YEnBase(fP, yBase);
            if (colPos.TryGetValue("claude", out var cCl))
                CeldaCuota(l, "Claude", q.Claude?.Plan, Analisis.PeorClaude(q.Claude, Ahora, Contenido.Cinco, Umbrales.CuotaAntiguaSeg), cCl.x, yv, yp, fV, fP, cCl.ancho, yr, hRow);
            if (colPos.TryGetValue("codex", out var cCx))
                CeldaCuota(l, "Codex", q.Codex?.Plan, Analisis.PeorCodex(q.Codex, Ahora, Contenido.Cinco, Umbrales.CuotaAntiguaSeg), cCx.x, yv, yp, fV, fP, cCx.ancho, yr, hRow);
            if (colPos.TryGetValue("sesiones", out var cSe))
            {
                var ses = Analisis.SesionesVivas(q, Datos, Ahora, Umbrales.DatosViejosSeg);
                if (ses is null)
                    l.Texto("—", fP, Formato.Gris, cSe.x, yp, cSe.ancho, corta: true);
                else
                {
                    var (sAct, sAb, sAg, sProc, sTip) = ResumenEquipoSesiones(ses);
                    string st = $"{sAct}/{sAb}"
                        + (Contenido.Subagentes && sAg > 0 ? $" +{sAg}" : "")
                        + (sProc > 0 ? $" · {sProc}p" : "");
                    l.Texto(st, fP, sAct > 0 ? Formato.Texto : Formato.Tenue, cSe.x, yp, cSe.ancho, corta: true);
                    if (sProc > 0 || sAb > 0) l.Tip(new Rectangle(cSe.x, yr, cSe.ancho, hRow), sTip);
                }
            }
            if (colPos.TryGetValue("sistema", out var cSi))
            {
                var avs = Avisos.DeEquipo(q.Nombre).Where(a => a.Categoria is CategoriaAviso.Recursos or CategoriaAviso.Conexion).ToList();
                string sis; Color sc;
                if (!online) { sis = "desconectado"; sc = Formato.Gris; }
                else if (avs.Count > 0) { sis = avs[0].Corto + (avs.Count > 1 ? $" +{avs.Count - 1}" : ""); sc = Formato.PorSeveridad(avs[0].Severidad); }
                else if (q.Recursos is { } r) { sis = Contenido.Recursos == ModoRecursos.Siempre ? $"CPU {Formato.Pct(r.Cpu)} · RAM {Formato.Pct(r.RamPct)}" : "OK"; sc = Contenido.Recursos == ModoRecursos.Siempre ? Formato.Tenue : Formato.Verde; }
                else { sis = "—"; sc = Formato.Gris; }
                l.Texto(sis, fP, sc, cSi.x, yp, cSi.ancho, corta: true);
            }
            string datos = textosDatos[idx];
            Color colDatos = q.LecturaActual == true ? Formato.Tenue : q.Lectura is long ? Formato.Amarillo : Formato.Gris;
            l.Texto(datos, fP, colDatos, xDatos, yp, derecha: true);
            var fila = new Rectangle(izq, yr, w, hRow);
            string nom = q.Nombre;
            l.Clic(fila, () => IrA("equipo", nom));
            l.Menu(fila, "equipo", nom);
            yr += hRow;
        }
        l.FondoTexto = Formato.Fondo;
        return y + hTotal + l.S(8);
    }

    void CeldaCuota(Lienzo l, string servicio, string? plan, CuotaDom? d, int x, int yv, int yp, Font fV, Font fP, int w, int yr, int hRow)
    {
        if (d is not { } v || Formato.Cifra(v, Contenido.DatosAntiguos) is not string t)
        {
            l.Texto("—", fP, Formato.Gris, x, yp);
            return;
        }
        l.Texto(t, fV, Formato.ColorCifra(v, false, Formato.Tarjeta), x, yv, w, corta: true);
        l.Tip(new Rectangle(x, yr, w, hRow), TooltipVentana(servicio, plan, v, null));
    }

    // ---- Tarjeta 3C completa ---------------------------------------------------
    int BloqueEquipo(Lienzo l, Equipo q, int x0, int x1, int y0, string? salidaMay)
    {
        var r = q.Recursos!;
        var u = Umbrales;
        var avisosRec = Avisos.DeEquipo(q.Nombre).Where(a => a.Categoria == CategoriaAviso.Recursos).ToList();
        Severidad? sevRec = avisosRec.Count == 0 ? null : avisosRec.Max(a => a.Severidad);
        int w = x1 - x0, pad = l.S(14);
        // Subtitulos de las celdas en la letra de texto: la monoespaciada no cabia («376 G...»).
        Font fEq = l.F("equipo"), fBig = l.F("numgrande"), fNp = l.F("peq"), fP = l.F("peq");

        int hBand = fEq.Height + l.S(18);
        // Franja fina al pie de cada tarjeta para su mini-grafica de 2 h (solo si hay historial).
        int hGraf = HistRecursos != null ? l.S(9) : 0;
        int hCeldas = fBig.Height + fNp.Height + l.S(16) + hGraf;
        int hBody = l.S(10) + hCeldas + l.S(10) + FilasCuota(l.Medidor(), q, 0, 0, 0);
        if (!q.EsLinux && q.UbuntuActivo == false && q.TieneAgentes) hBody += fP.Height + l.S(8);
        int hTotal = hBand + hBody + l.S(4);

        var g = l.G;
        if (g != null)
        {
            l.RedondeadoConBorde(Formato.Tarjeta, Formato.Linea, new Rectangle(x0, y0, w, hTotal), l.S(10));
            // Banda de cabecera: recorte con Save/Restore (sin crear Region que haya que liberar).
            var st = g.Save();
            g.SetClip(new Rectangle(x0 + 1, y0 + 1, w - 2, hBand - 1), System.Drawing.Drawing2D.CombineMode.Intersect);
            l.Redondeado(Formato.TarjetaCab, new Rectangle(x0 + 1, y0 + 1, w - 2, hBand + l.S(10)), l.S(9));
            g.Restore(st);
            l.Linea(Formato.Linea, x0 + 1, y0 + hBand, x1 - 1, y0 + hBand);
            var sevEq = Avisos.MaximaDe(q.Nombre);
            if (sevEq >= Severidad.Atencion)
                l.Redondeado(Formato.PorSeveridad(sevEq), new Rectangle(x0, y0 + l.S(3), l.S(3), hTotal - l.S(6)), l.S(2));
        }

        // --- Banda de cabecera ---
        l.FondoTexto = Formato.TarjetaCab;
        int yh = y0 + l.S(9), d = l.S(8);
        Color dot = Avisos.MaximaDe(q.Nombre) is { } sd ? Formato.PorSeveridad(sd) : Formato.Verde;
        l.Punto(dot, x0 + pad, yh + (fEq.Height - d) / 2, d);
        int xn = x0 + pad + d + l.S(8);
        int wNom = l.Ancho(q.Nombre, fEq);
        var rNom = new Rectangle(xn - l.S(2), yh - l.S(2), wNom + l.S(4), fEq.Height + l.S(4));
        bool hovNom = Filtro != "equipo" && l.EnHover(rNom);
        l.Texto(q.Nombre, fEq, hovNom ? Formato.Codex : Formato.Texto, xn, yh);
        if (Filtro != "equipo")
        {
            string nomEquipo = q.Nombre;
            l.Clic(rNom, () => IrA("equipo", nomEquipo));
            l.Tip(rNom, $"Ver detalle y avisos de {q.Nombre}");
        }
        int xb = xn + wNom + l.S(10);

        string badge = avisosRec.Count > 0 ? string.Join(" · ", avisosRec.Take(3).Select(a => a.Corto))
            : q.DatosParciales ? "Datos parciales" : "Recursos OK";
        Color bFg = avisosRec.Count > 0 ? Formato.PorSeveridad(sevRec)
            : q.DatosParciales ? Formato.Amarillo : Formato.PorSeveridad(null);
        Font fBp = l.F("micro");
        int hBg = fBp.Height + l.S(5);
        xb += l.Pastilla(badge, fBp, bFg, Formato.Atenuar(bFg, Formato.TarjetaCab, avisosRec.Count == 0 ? 0.14 : 0.19),
            xb, yh + (fEq.Height - hBg) / 2, l.S(7), l.S(2), l.S(8));
        xb += PastillaProcesosEquipo(l, q, xb + l.S(6), yh, fEq, Formato.TarjetaCab);
        if (Analisis.Midiendo(q, Datos, Ahora, Umbrales.DatosViejosSeg)) xb += l.S(6) + MarcaMidiendo(l, xb + l.S(6), yh, fEq, Formato.TarjetaCab);

        int derCab = BotonSsh(l, q, x1 - pad, yh, fEq);
        var meta = new List<string> { Via(q) };
        if (salidaMay == null || r.Salida != salidaMay)
            if (r.Salida != null || (q.Tailscale != null && r.SalidaConocida != false))
                meta.Add(r.Salida is string s ? $"sale por {s}" : "sin exit node");
        if (r.EncendidoS is long enc) meta.Add($"encendido {Formato.Duracion(enc)}");
        string textoMeta = string.Join(" · ", meta);
        int wMeta = Math.Max(l.S(30), derCab - xb - l.S(10));
        // El modelo de CPU solo si cabe entero: no debe recortar la conexion (esta tambien en el tooltip de la casilla).
        if (PanelEquipos.Texto.CpuCorta(r.CpuNombre) is string modelo && l.Ancho($"{modelo} · {textoMeta}", fP) <= wMeta)
            textoMeta = $"{modelo} · {textoMeta}";
        l.Texto(textoMeta, fP, Formato.Tenue, derCab, yh + (fEq.Height - fP.Height) / 2, wMeta, derecha: true, corta: true);

        // --- Rejilla de celdas de hardware ---
        // Severidad unificada desde avisosRec (respeta histeresis y silencios) y
        // coloreando el valor causante (p. ej. temperatura o VRAM, no un «0%» sano).
        l.FondoTexto = Formato.Tarjeta;
        int y = y0 + hBand + l.S(10);
        string cpuSub = string.Join(" · ", new[] { r.Temp?.Cpu is double tc ? $"{tc:0}°" : null, r.CpuHilos is > 0 ? $"{r.CpuHilos} hilos" : null }.OfType<string>());
        var sevCpuVal = SevAviso(avisosRec, "cpu");
        var sevCpuSub = SevAviso(avisosRec, "tempcpu");
        var sevRamVal = SevAviso(avisosRec, "ram");
        var sevDiscoVal = SevAviso(avisosRec, "disco");
        var sevDiscoSub = SevAviso(avisosRec, "tempdisco");
        var sevEsVal = SevAviso(avisosRec, "es");

        var celdas = new List<(string lbl, string val, string sub, Severidad? sev, Severidad? sevVal, Severidad? sevSub)>
        {
            ("CPU", Formato.Pct(r.Cpu), cpuSub, Max(sevCpuVal, sevCpuSub), sevCpuVal, sevCpuSub),
            ("RAM", Formato.Pct(r.RamPct), r.RamUsada is double ru && r.RamTot is double rt ? $"{ru.ToString("0.#", Formato.Es)}/{rt:0} GB" : "", sevRamVal, sevRamVal, null),
        };
        if (r.Gpu is { EsDedicada: true } gp)
        {
            string sub = gp.VramUsada is double vu && gp.VramTot is double vt ? $"{vu.ToString("0.#", Formato.Es)}/{vt:0} GB" : "";
            if (gp.Temp is double t) sub += (sub.Length > 0 ? " " : "") + $"{t:0}°";
            var sevGpuVal = SevAviso(avisosRec, "gpu");
            var sevGpuSub = Max(SevAviso(avisosRec, "vram"), SevAviso(avisosRec, "temp"));
            celdas.Add(("GPU", Formato.Pct(gp.Pct), sub, Max(sevGpuVal, sevGpuSub), sevGpuVal, sevGpuSub));
        }
        else if (_ranuras?.Contains("gpu") == true) celdas.Add(("GPU", "—", "", null, null, null));
        // Subtitulos con el maximo del equipo, del mas claro al mas corto: se usa el primero que cabe entero
        // y, si no cabe ninguno, el normal (el maximo esta tambien en el tooltip de la casilla).
        var conMaximo = new Dictionary<string, string[]>();
        // Delante: si el texto no cabe se corta por el final y la temperatura se sigue viendo.
        string discoSub = r.Temp?.Disco is double td ? $"{td:0}°" : "";
        if (r.DiscoLibre is double dl)
        {
            string deTotal = $"{discoSub} {PanelEquipos.Texto.EspacioLibre(dl, r.DiscoTot, "/")}".Trim();
            conMaximo["DISCO"] = new[] { deTotal, deTotal.Replace(" GB", "G").Replace(" TB", "T") };
            if (discoSub.Length > 0) discoSub += " · ";
            discoSub += PanelEquipos.Texto.EspacioLibre(dl, null);
        }
        celdas.Add(("DISCO", Formato.Pct(r.DiscoPct), discoSub, Max(sevDiscoVal, sevDiscoSub), sevDiscoVal, sevDiscoSub));
        if (r.DiscoActivo is double da)
            celdas.Add(("E/S", Formato.Pct(da), $"L {Formato.TasaCorta(r.DiscoLee)} E {Formato.TasaCorta(r.DiscoEsc)}", sevEsVal, sevEsVal, null));
        else if (_ranuras?.Contains("es") == true) celdas.Add(("E/S", "—", "", null, null, null));
        if (r.RedRx != null)
        {
            string sube = $"↑{Formato.TasaCorta(r.RedTx)}";
            celdas.Add(("RED", $"↓{Formato.TasaCorta(r.RedRx)}", sube, null, null, null));
            if (PanelEquipos.Texto.TopeRed(r.RedBw) is string tope) conMaximo["RED"] = new[] { $"{sube} · máx {tope}" };
        }
        else if (_ranuras?.Contains("red") == true) celdas.Add(("RED", "—", "", null, null, null));

        int gap = l.S(7), n = celdas.Count;
        int cellW = (w - 2 * pad - (n - 1) * gap) / n, wSub = cellW - l.S(16);
        Font fMi = l.F("micro");
        bool puedeProcesos = q.Acceso is "local" or "ssh" && Analisis.EnLinea(q);
        var procReciente = puedeProcesos ? ObtenerProcesosRecientes?.Invoke(q.Nombre) : null;
        for (int k = 0; k < n; k++)
        {
            int cx = x0 + pad + k * (cellW + gap);
            var (lbl, val, sub, sev, sevVal, sevSub) = celdas[k];
            if (conMaximo.TryGetValue(lbl, out var cm)) sub = cm.FirstOrDefault(t => l.Ancho(t, fNp) <= wSub) ?? sub;
            var rCelda = new Rectangle(cx, y, cellW, hCeldas);
            bool vacia = lbl == "GPU" ? r.Gpu is not { EsDedicada: true } : val == "—";
            var ordenProc = puedeProcesos && !vacia ? AnalisisProcesos.OrdenDeCasilla(lbl) : null;
            bool hovCelda = ordenProc != null && l.EnHover(rCelda);
            Color ac = Formato.PorSeveridad(sev);
            Color cBg = sev != null ? Formato.Atenuar(ac, Formato.Tarjeta, 0.14)
                : hovCelda ? Formato.Atenuar(Formato.Texto, Formato.Celda, 0.05) : Formato.Celda;
            Color cBd = sev != null ? Formato.Atenuar(ac, Formato.Tarjeta, 0.48)
                : hovCelda ? Formato.Borde : Formato.Linea;
            l.RedondeadoConBorde(cBg, cBd, rCelda, l.S(7));
            l.FondoTexto = cBg;
            int px = cx + l.S(8), py = y + l.S(6);
            int yBaseCelda = l.BaseEnCentro(fBig, py + fBig.Height / 2);
            l.Texto(lbl, fMi, Formato.Tenue, px, l.YEnBase(fMi, yBaseCelda));
            Color colVal = sevVal != null ? Formato.PorSeveridad(sevVal) : vacia ? Formato.Gris : Formato.Texto;
            l.Texto(val, fBig, colVal, cx + cellW - l.S(8), l.YEnBase(fBig, yBaseCelda), derecha: true);
            int ySub = py + fBig.Height + l.S(2);
            if (!vacia)
            {
                l.Tip(rCelda, TooltipCelda(lbl, q, r, procReciente, ordenProc));
                if (ordenProc is { } ord)
                {
                    string nomEq = q.Nombre;
                    l.Clic(rCelda, () => AbrirProcesos?.Invoke(nomEq, ord));
                }
            }
            Color colSub = sevSub != null ? Formato.PorSeveridad(sevSub) : Formato.Tenue;
            if (sub.Length > 0) l.Texto(sub, fNp, colSub, px, ySub, wSub, corta: true);
            if (hGraf > 0 && !vacia && MetricaDe(lbl) is string met)
            {
                // En GPU, reservamos una microbarra fina de VRAM encima de la mini-grafica de carga.
                int wGraf = cellW - l.S(16);
                int yGrafTop = y + hCeldas - l.S(6) - hGraf;
                int hGrafEfectivo = hGraf;
                if (lbl == "GPU" && r.Gpu?.VramPct is double vpct)
                {
                    int hBarV = Math.Max(2, l.S(2));
                    var rb = new Rectangle(px, yGrafTop, wGraf, hBarV);
                    l.Redondeado(Formato.Linea, rb, l.S(1));
                    if (vpct > 0)
                    {
                        Color cv = sevSub != null ? Formato.PorSeveridad(sevSub) : Formato.ColorMetrica("vram", vpct, u);
                        int fw = Math.Clamp((int)Math.Round(wGraf * vpct / 100.0), l.S(2), wGraf);
                        l.Redondeado(cv, new Rectangle(px, yGrafTop, fw, hBarV), l.S(1));
                    }
                    yGrafTop += hBarV + l.S(2);
                    hGrafEfectivo = Math.Max(l.S(4), hGraf - hBarV - l.S(2));
                }
                var rg = new Rectangle(px, yGrafTop, wGraf, hGrafEfectivo);
                double? actual = met switch
                {
                    "cpu" => r.Cpu, "ram" => r.RamPct, "gpu" => r.Gpu?.Pct, "disco" => r.DiscoPct, "es" => r.DiscoActivo, _ => null,
                };
                MiniGrafica(l, q.Nombre, met, rg, actual);
            }
        }
        l.FondoTexto = Formato.Tarjeta;
        y += hCeldas + l.S(10);

        y = FilasCuota(l, q, x0 + pad, x1 - pad, y);
        if (!q.EsLinux && q.UbuntuActivo == false && q.TieneAgentes)
        {
            string t = q.Lectura is long le ? $"Ubuntu apagado · cuentas leídas {PanelEquipos.Texto.Hace(le, Ahora)}" : "Ubuntu apagado · sin datos de cuentas";
            l.Texto(t, fP, Formato.Tenue, x0 + pad, y, w - 2 * pad, corta: true);
        }
        l.FondoTexto = Formato.Fondo;
        return hTotal;
    }

    /// Componente, maximos, estadisticas de 2 h y Top-3 reciente (si existe) de cada casilla.
    string TooltipCelda(string casilla, Equipo q, Recursos r, InstantaneaProcesos? procReciente, OrdenProcesos? ordenProc)
    {
        static string Junta(params string?[] t) => string.Join(" · ", t.OfType<string>());
        var lineas = new List<string>();
        void Pon(string? s) { if (!string.IsNullOrWhiteSpace(s)) lineas.Add(s); }

        switch (casilla)
        {
            case "CPU":
                Pon(r.CpuNombre);
                Pon(Junta(r.CpuNucleos is > 0 ? $"{r.CpuNucleos} núcleos" : null, r.CpuHilos is > 0 ? $"{r.CpuHilos} hilos" : null));
                if (r.Temp?.Cpu is double tc)
                    Pon($"Temperatura: {tc:0} °C" + (!string.IsNullOrEmpty(r.Temp.CpuFuente) ? $" ({r.Temp.CpuFuente})" : ""));
                break;
            case "RAM":
                if (r.RamUsada is double ru && r.RamTot is double rt)
                    Pon($"{ru.ToString("0.#", Formato.Es)} de {rt.ToString("0.#", Formato.Es)} GB en uso ({Formato.Pct(r.RamPct)})");
                if (r.RamLibre is double rl)
                    Pon($"{rl.ToString("0.#", Formato.Es)} GB disponibles");
                break;
            case "GPU" when r.Gpu is { } g:
                Pon(g.Nombre);
                if (g.VramUsada is double vu && g.VramTot is double vt)
                    Pon($"VRAM: {vu.ToString("0.#", Formato.Es)} de {vt.ToString("0.#", Formato.Es)} GB ({Formato.Pct(g.VramPct)})");
                if (g.Temp is double t)
                    Pon($"{t:0}°" + (g.TempMargen is double m ? m > 0 ? $" · a {m:0}° de su máximo" : " · en su máximo" : ""));
                if (g.VatiosMax is > 0 and double wm)
                    Pon(g.Vatios is double wa ? $"{wa:0} W de {wm:0} W máximo" : $"{wm:0} W máximo");
                break;
            case "DISCO":
                Pon(r.DiscoInfo?.Nombre);
                if (r.DiscoLibre is double dl) Pon(PanelEquipos.Texto.EspacioLibre(dl, r.DiscoTot));
                if (r.Temp?.Disco is double td)
                    Pon($"Temperatura: {td:0} °C" + (r.Temp.DiscoAmbito == "global" ? " (máx. NVMe/SATA)" : ""));
                break;
            case "E/S":
                if (r.DiscoEsAmbito == "global")
                    Pon("E/S global de todos los discos físicos");
                else
                {
                    Pon(r.DiscoInfo?.Nombre);
                    Pon(PanelEquipos.Texto.ConexionDisco(r.DiscoInfo));
                    Pon(q.EsLinux ? "Disco físico del volumen raíz (/)" : "Disco físico que contiene C:");
                }
                Pon("L = lectura · E = escritura · El % es tiempo ocupado");
                break;
            case "RED":
                if (PanelEquipos.Texto.VelocidadRed(r.RedBw) is string v)
                {
                    Pon($"Conexión a {v}: máximo {PanelEquipos.Texto.TopeRed(r.RedBw)}/s");
                    Pon("Es la velocidad del enlace: con Wi-Fi varía y rinde bastante menos");
                }
                if (r.RedAmbito == "varias")
                    Pon("Tráfico agregado de varias interfaces activas");
                Pon("Gráfica: azul bajada · violeta subida (misma escala)");
                break;
        }

        if (HistRecursos != null && MetricaDe(casilla) is string met)
        {
            if (met == "red")
            {
                var rRx = HistRecursos.Rango(q.Nombre, "red", Ahora);
                var rTx = HistRecursos.Rango(q.Nombre, "red_tx", Ahora);
                if (rRx is { } x && rTx is { } y)
                    Pon($"Últimas 2 h · ↓ máx {Formato.TasaCorta((long)x.max)} · ↑ máx {Formato.TasaCorta((long)y.max)}");
            }
            else if (HistRecursos.Rango(q.Nombre, met, Ahora) is { } rng)
                Pon($"Últimas 2 h · mín {rng.min:0}% · máx {rng.max:0}%");
        }

        if (ordenProc is { } ord)
        {
            if (procReciente != null)
            {
                var top = AnalisisProcesos.TopReciente(procReciente, ord, Ahora, 3);
                if (top.Count > 0)
                {
                    Pon($"Última inspección ({PanelEquipos.Texto.Hace(procReciente.Capturado, Ahora)}):");
                    foreach (var p in top)
                    {
                        string vTxt = ord switch
                        {
                            OrdenProcesos.Cpu => p.CpuPct is double d ? $"{d.ToString("0.0", Formato.Es)}%" : "—",
                            OrdenProcesos.Ram => PanelEquipos.Texto.Bytes(p.RamBytes),
                            OrdenProcesos.Vram => PanelEquipos.Texto.Bytes(p.VramBytes),
                            OrdenProcesos.Io => Formato.TasaCorta(p.IoTotalBps),
                            OrdenProcesos.Tcp => $"{p.TcpEstablecidas ?? 0} TCP",
                            _ => "",
                        };
                        Pon($"  {p.Nombre} · {vTxt}");
                    }
                }
            }
            Pon("Clic para abrir el inspector de procesos");
        }

        return string.Join("\n", lineas);
    }

    Severidad? Avisos_NivelCarga(double? pct) => PanelEquipos.Avisos.NivelCarga(pct, Umbrales);

    /// Severidad del aviso activo de una metrica del equipo (clave «rec|equipo|metrica»), o null.
    static Severidad? SevAviso(IEnumerable<Aviso> avisos, string metrica)
    {
        Severidad? s = null;
        foreach (var a in avisos)
            if (a.Clave.EndsWith("|" + metrica, StringComparison.Ordinal) && (s is null || a.Severidad > s)) s = a.Severidad;
        return s;
    }

    /// Pastilla discreta «midiendo» (equipo con una medicion en marcha): devuelve su ancho.
    static int MarcaMidiendo(Lienzo l, int x, int yh, Font fEq, Color fondo)
    {
        Font f = l.F("numpeq");
        int h = f.Height + l.S(4);
        return l.Pastilla("midiendo", f, Formato.Tenue, Formato.Atenuar(Formato.Codex, fondo, 0.12), x, yh + (fEq.Height - h) / 2, l.S(6), l.S(2), l.S(7));
    }

    static string? MetricaDe(string etiqueta) => etiqueta switch
    {
        "CPU" => "cpu", "RAM" => "ram", "GPU" => "gpu", "DISCO" => "disco", "E/S" => "es", "RED" => "red", _ => null,
    };

    /// Mini-grafica de las ultimas 2 h: parte en segmentos ante huecos temporales
    /// (> 3 min) para no unir periodos sin datos. Porcentajes coloreados segun Umbrales;
    /// RED dibuja bajada (azul) y subida (violeta) sobre la misma escala.
    void MiniGrafica(Lienzo l, string equipo, string metrica, Rectangle r, double? actual)
    {
        if (!l.Pinta || HistRecursos is null || r.Width < l.S(22) || r.Height < l.S(4)) return;
        long t0 = Ahora - HistorialRecursos.Ventana;
        float grosor = Math.Max(1f, l.S(1.2));

        void PintarTramos(List<List<PuntoSerie>> tramos, double tope, Color col)
        {
            foreach (var seg in tramos)
            {
                if (seg.Count < 2) continue;
                var pts = seg.Select(p => new PointF(
                    r.Left + (float)Math.Clamp((p.T - t0) / (double)HistorialRecursos.Ventana, 0, 1) * r.Width,
                    r.Bottom - (float)Math.Clamp(p.V / tope, 0, 1) * r.Height)).ToArray();
                l.Polilinea(col, pts, grosor);
            }
        }

        if (metrica == "red")
        {
            var segRx = HistRecursos.Segmentos(equipo, "red", Ahora);
            var segTx = HistRecursos.Segmentos(equipo, "red_tx", Ahora);
            double maxRx = segRx.SelectMany(s => s).Select(p => p.V).DefaultIfEmpty(0).Max();
            double maxTx = segTx.SelectMany(s => s).Select(p => p.V).DefaultIfEmpty(0).Max();
            double tope = Math.Max(1, Math.Max(maxRx, maxTx));
            PintarTramos(segTx, tope, Formato.Atenuar(Formato.Antigravity, Formato.Celda, 0.72));
            PintarTramos(segRx, tope, Formato.Atenuar(Formato.Codex, Formato.Celda, 0.85));
            return;
        }

        var tramos = HistRecursos.Segmentos(equipo, metrica, Ahora);
        if (!tramos.Any(s => s.Count >= 2)) return;
        double ultimo = actual ?? tramos[^1][^1].V;
        Color c = Formato.Atenuar(Formato.ColorMetrica(metrica, ultimo, Umbrales), Formato.Celda, 0.85);
        PintarTramos(tramos, 100, c);
    }

    static Severidad? Max(Severidad? a, Severidad? b) => a is null ? b : b is null ? a : (Severidad)Math.Max((int)a, (int)b);

    int BotonSsh(Lienzo l, Equipo q, int derecha, int yh, Font fEq)
    {
        if (string.IsNullOrEmpty(q.SshAlias)) return derecha;
        Font f = l.F("peqbold");
        int ws = l.Ancho("ssh", f) + l.S(14), hs = f.Height + l.S(5);
        var rs = new Rectangle(derecha - ws, yh + (fEq.Height - hs) / 2, ws, hs);
        if (l.Pinta)
        {
            var ant = l.FondoTexto;
            bool hov = l.EnHover(rs);
            Color bg = hov ? Formato.Atenuar(Formato.Texto, Formato.Boton, 0.08) : Formato.Boton;
            Color bd = hov ? Formato.Atenuar(Formato.Texto, Formato.Borde, 0.22) : Formato.Borde;
            l.RedondeadoConBorde(bg, bd, rs, l.S(5));
            l.FondoTexto = bg;
            l.Texto("ssh", f, hov ? Formato.Texto : Formato.Tenue, rs.X + l.S(7), rs.Y + l.S(2));
            l.FondoTexto = ant;
        }
        string alias = q.SshAlias!;
        l.Clic(rs, () => HacerCopia($"ssh {alias}"));
        return rs.Left - l.S(8);
    }

    /// Pastilla discreta con el recuento de sesiones activas y procesos de agentes del equipo.
    int PastillaProcesosEquipo(Lienzo l, Equipo q, int x, int yh, Font fEq, Color fondo)
    {
        if (!Contenido.Sesiones) return 0;
        var ses = Analisis.SesionesVivas(q, Datos, Ahora, Umbrales.DatosViejosSeg);
        if (ses is null) return 0;
        var (act, ab, ag, proc, tip) = ResumenEquipoSesiones(ses);
        if (proc <= 0 && ab <= 0 && ag <= 0) return 0;
        string txt = act > 0
            ? $"{act} trab." + (ag > 0 ? $" +{ag}" : "") + (proc > 0 ? $" · {proc} proc." : "")
            : ag > 0 ? $"+{ag} sub." + (proc > 0 ? $" · {proc} proc." : "")
            : $"{proc} proc.";
        Font f = l.F("micro");
        int h = f.Height + l.S(5);
        int y = yh + (fEq.Height - h) / 2;
        Color fg = act > 0 || ag > 0 ? Formato.Texto : Formato.Tenue;
        Color bg = Formato.Atenuar(act > 0 || ag > 0 ? Formato.Texto : Formato.Tenue, fondo, 0.11);
        int w = l.Pastilla(txt, f, fg, bg, x, y, l.S(6), l.S(2), l.S(7));
        l.Tip(new Rectangle(x, y, w, h), tip);
        return l.S(6) + w;
    }

    (int act, int ab, int ag, int proc, string tip) ResumenEquipoSesiones(Sesiones s)
    {
        int act = (Contenido.Claude ? s.ClaudeActivas : 0) + (Contenido.Codex ? s.CodexActivas : 0) + (Contenido.Antigravity ? s.AgyActivas : 0);
        int ab = (Contenido.Claude ? s.Claude : 0) + (Contenido.Codex ? s.Codex : 0) + (Contenido.Antigravity ? s.Agy : 0);
        int ag = Contenido.Subagentes
            ? (Contenido.Claude ? s.ClaudeAgentes : 0) + (Contenido.Codex ? s.CodexAgentes : 0) + (Contenido.Antigravity ? s.AgyAgentes : 0)
            : 0;
        int proc = (Contenido.Claude ? s.ClaudeProcesosEfectivos : 0)
            + (Contenido.Codex ? s.CodexProcesosEfectivos : 0)
            + (Contenido.Antigravity ? s.AgyProcesosEfectivos : 0);
        var lineas = new List<string> { $"Sesiones: {act} trabajando de {ab} · Procesos de agentes: {proc}" };
        if (Contenido.Claude && (s.Claude > 0 || s.ClaudeProcesosEfectivos > 0))
            lineas.Add($"Claude: {s.ClaudeActivas}/{s.Claude} ses." + (s.ClaudeWorkers > 0 ? $" ({s.ClaudeWorkers} -p)" : "")
                + (Contenido.Subagentes && s.ClaudeAgentes > 0 ? $" +{s.ClaudeAgentes} sub." : "")
                + $" · {s.ClaudeProcesosEfectivos} proc.");
        if (Contenido.Codex && (s.Codex > 0 || s.CodexProcesosEfectivos > 0))
            lineas.Add($"Codex: {s.CodexActivas}/{s.Codex} ses." + (s.CodexWorkers > 0 ? $" ({s.CodexWorkers} exec)" : "")
                + (Contenido.Subagentes && s.CodexAgentes > 0 ? $" +{s.CodexAgentes} sub." : "")
                + $" · {s.CodexProcesosEfectivos} proc.");
        if (Contenido.Antigravity && (s.Agy > 0 || s.AgyProcesosEfectivos > 0))
            lineas.Add($"Antigravity (AGY): {s.AgyActivas}/{s.Agy} ses." + (s.AgyWorkers > 0 ? $" ({s.AgyWorkers} worker)" : "")
                + (Contenido.Subagentes && s.AgyAgentes > 0 ? $" +{s.AgyAgentes} sub." : "")
                + $" · {s.AgyProcesosEfectivos} proc.");
        return (act, ab, ag, proc, string.Join("\n", lineas));
    }

    /// Filas de Claude, Codex y Antigravity de una tarjeta (con l.G nulo, solo mide).
    int FilasCuota(Lienzo l, Equipo q, int izq, int der, int y)
    {
        var ses = Analisis.SesionesVivas(q, Datos, Ahora, Umbrales.DatosViejosSeg);
        bool lecturaViva = ses != null;
        var vCl = Contenido.Claude && q.Claude is { } cl0 ? FiltrarVentanas(Analisis.VentanasClaude(cl0, Ahora, Contenido.Cinco, Umbrales.CuotaAntiguaSeg)) : new();
        var vCx = Contenido.Codex && q.Codex is { } cx0 ? FiltrarVentanas(Analisis.VentanasCodex(cx0, Ahora, Contenido.Cinco, Umbrales.CuotaAntiguaSeg)) : new();
        bool hayCl = Contenido.Claude && (q.Claude != null || (ses?.Claude ?? 0) > 0 || (ses?.ClaudeProcesosEfectivos ?? 0) > 0);
        bool hayCx = Contenido.Codex && (q.Codex != null || (ses?.Codex ?? 0) > 0 || (ses?.CodexProcesosEfectivos ?? 0) > 0);
        bool hayAgy = Contenido.Antigravity && (q.TieneAntigravity || (ses?.Agy ?? 0) > 0 || (ses?.AgyProcesos ?? 0) > 0);
        int wSvc = Math.Max(l.S(60), hayAgy ? l.Ancho("Antigravity", l.F("fuerte")) + l.S(10) : 0);
        // Ranuras alineadas entre Claude y Codex dentro de la tarjeta: 5h y 7d caen en la misma columna.
        bool hay5h = vCl.Any(d => d.EsCinco) || vCx.Any(d => d.EsCinco);
        bool hay7d = vCl.Any(d => d.Etiqueta == "7d") || vCx.Any(d => d.Etiqueta == "7d");
        var modelos = vCl.Where(d => d.EsModelo).Select(d => d.Etiqueta).Distinct().ToList();
        string entorno = q.EsLinux ? "Linux" : "WSL";

        if (hayCl)
        {
            var cl = q.Claude;
            var prev = HistCuotas?.DetallePrevision("Claude", cl?.Email, cl?.Semanal, Ahora, q.Nombre, Umbrales.CuotaAntiguaSeg);
            y = FilaCuota(l, "Claude", Formato.Claude, cl?.Email, cl?.Plan, cl != null ? Analisis.Comparten(Datos, q, true) : new(),
                vCl, hay5h, hay7d, modelos, wSvc, entorno, Analisis.ProgresoSemanal(cl?.Semanal, Ahora),
                lecturaViva, ses?.Claude ?? 0, ses?.ClaudeActivas ?? 0, ses?.ClaudeAgentes ?? 0,
                ses?.ClaudeWorkers ?? 0, ses?.ClaudeProcesosEfectivos ?? 0, "worker", "workers",
                izq, der, y,
                ses?.ClaudeOlvidadas ?? 0, ses?.ClaudeOlvidadaS ?? 0, prev?.Agota, prev?.RitmoHora, prev?.CoberturaHoras);
        }
        if (hayCx)
        {
            var cx = q.Codex;
            var prev = HistCuotas?.DetallePrevision("Codex", cx?.Email, cx?.Semanal, Ahora, q.Nombre, Umbrales.CuotaAntiguaSeg);
            y = FilaCuota(l, "Codex", Formato.Codex, cx?.Email, cx?.Plan, cx != null ? Analisis.Comparten(Datos, q, false) : new(),
                vCx, hay5h, hay7d, modelos, wSvc, entorno, Analisis.ProgresoSemanal(cx?.Semanal, Ahora),
                lecturaViva, ses?.Codex ?? 0, ses?.CodexActivas ?? 0, ses?.CodexAgentes ?? 0,
                ses?.CodexWorkers ?? 0, ses?.CodexProcesosEfectivos ?? 0, "exec", "exec",
                izq, der, y,
                ses?.CodexOlvidadas ?? 0, ses?.CodexOlvidadaS ?? 0, prev?.Agota, prev?.RitmoHora, prev?.CoberturaHoras);
        }
        if (hayAgy)
            y = FilaAntigravity(l, wSvc, lecturaViva, q.Antigravity?.Actividad != false,
                ses?.Agy ?? 0, ses?.AgyActivas ?? 0, ses?.AgyAgentes ?? 0,
                ses?.AgyWorkers ?? 0, ses?.AgyProcesosEfectivos ?? 0,
                ses?.AgyOlvidadas ?? 0, ses?.AgyOlvidadaS ?? 0, izq, der, y);
        return y;
    }

    int FilaAntigravity(Lienzo l, int wSvc, bool lecturaViva, bool actividadConocida, int sesiones, int activas, int agentes,
        int workers, int procesos, int olvidadas, long olvidadaS, int izq, int der, int y)
    {
        Font fP = l.F("peq"), fMi = l.F("micro"), fF = l.F("fuerte");
        l.Linea(Formato.LineaSuave, izq, y, der, y);
        y += l.S(7);
        int hPill = fMi.Height + 2 * l.S(1);
        int hLinea = Math.Max(fF.Height, Math.Max(fP.Height, hPill));
        int yBase = l.BaseEnCentro(fF, y + hLinea / 2);
        int yT = l.YEnBase(fP, yBase);

        l.Texto("Antigravity", fF, Formato.Antigravity, izq, l.YEnBase(fF, yBase));
        int xe = izq + wSvc;
        int xs = xe;
        string izqTxt = "";
        if (!Contenido.Sesiones)
        {
            izqTxt = "AGY instalado";
            l.Texto(izqTxt, fP, Formato.Tenue, xs, yT);
        }
        else if (!lecturaViva)
        {
            izqTxt = "sesiones sin lectura actual";
            l.Texto(izqTxt, fP, Formato.Gris, xs, yT);
        }
        else if (sesiones > 0 && !actividadConocida)
        {
            izqTxt = $"{PanelEquipos.Texto.Plural(sesiones, "sesión", "sesiones")} · actividad desconocida"
                + (workers > 0 ? $" · {workers} worker{(workers == 1 ? "" : "s")}" : "")
                + (procesos > sesiones ? $" · {procesos} proc." : "");
            l.Texto(izqTxt, fP, Formato.Tenue, xs, yT);
        }
        else if (sesiones > 0 && activas > 0)
        {
            xs += l.Pastilla($"{activas} trabajando", fMi, Formato.Texto, Formato.Atenuar(Formato.Antigravity, Formato.Tarjeta, 0.22),
                xs, y + (hLinea - hPill) / 2, l.S(6), l.S(1), l.S(4)) + l.S(6);
            izqTxt = $"de {PanelEquipos.Texto.Plural(sesiones, "sesión", "sesiones")}"
                + (Contenido.Subagentes && agentes > 0 ? $" · +{PanelEquipos.Texto.Plural(agentes, "subagente", "subagentes")}" : "")
                + (workers > 0 ? $" · {workers} worker{(workers == 1 ? "" : "s")}" : "")
                + (procesos != sesiones ? $" · {procesos} proc." : "");
            l.Texto(izqTxt, fP, Formato.Tenue, xs, yT);
        }
        else if (sesiones > 0)
        {
            izqTxt = $"{PanelEquipos.Texto.Plural(sesiones, "sesión", "sesiones")} en espera"
                + (Contenido.Subagentes && agentes > 0 ? $" · +{PanelEquipos.Texto.Plural(agentes, "subagente", "subagentes")}" : "")
                + (workers > 0 ? $" · {workers} worker{(workers == 1 ? "" : "s")}" : "")
                + (procesos != sesiones ? $" · {procesos} proc." : "");
            l.Texto(izqTxt, fP, Formato.Tenue, xs, yT);
        }
        else if (procesos > 0)
        {
            izqTxt = "sin sesiones"
                + (workers > 0 ? $" · {workers} worker{(workers == 1 ? "" : "s")}" : "")
                + $" · {procesos} proc.";
            l.Texto(izqTxt, fP, Formato.Tenue, xs, yT);
        }
        else
        {
            izqTxt = "sin sesiones";
            l.Texto(izqTxt, fP, Formato.Gris, xs, yT);
        }
        int xFin = xs + l.Ancho(izqTxt, fP);
        if (Contenido.Sesiones && lecturaViva && olvidadas > 0)
        {
            string m = " · " + PanelEquipos.Texto.Olvidadas(olvidadas, olvidadaS);
            l.Texto(m, fP, Formato.Atenuar(Formato.Amarillo, Formato.Tarjeta, 0.8), xFin, yT);
            xFin += l.Ancho(m, fP);
        }
        if (Contenido.Sesiones && lecturaViva && (sesiones > 0 || procesos > 0))
            l.Tip(new Rectangle(izq, y - l.S(2), Math.Max(l.S(80), xFin - izq), hLinea + l.S(4)),
                $"Antigravity (AGY): {activas} trabajando de {PanelEquipos.Texto.Plural(sesiones, "sesión abierta", "sesiones abiertas")} · {procesos} procesos"
                + (Contenido.Subagentes && agentes > 0 ? $"\n+{PanelEquipos.Texto.Plural(agentes, "subagente trabajando", "subagentes trabajando")}" : ""));

        const string notaDer = "AGY · sin cuota local";
        if (der - l.Ancho(notaDer, fP) >= xFin + l.S(12))
            l.Texto(notaDer, fP, Formato.Gris, der, yT, derecha: true);
        return y + hLinea + l.S(6);
    }

    List<CuotaDom> FiltrarVentanas(List<CuotaDom> ventanas) =>
        Contenido.DatosAntiguos == ModoAntiguos.Ocultar
            ? ventanas.Where(d => !d.Viejo).ToList()
            : ventanas;

    int FilaCuota(Lienzo l, string servicio, Color colSvc, string? email, string? plan, List<string> otros,
        List<CuotaDom> ventanas, bool hay5h, bool hay7d, List<string> modelosTarjeta, int wSvc, string entorno, double? progresoSemanal,
        bool lecturaViva, int sesiones, int activas, int agentes, int workers, int procesos, string etWorkerSing, string etWorkerPlur,
        int izq, int der, int y,
        int olvidadas, long olvidadaS, long? agota, double? ritmoHora, double? coberturaHoras)
    {
        Font fN = l.F("normal"), fP = l.F("peq"), fNum = l.F("num"), fMi = l.F("micro"), fF = l.F("fuerte");
        l.Linea(Formato.LineaSuave, izq, y, der, y);
        y += l.S(7);

        // Derecha: «usado» + ranuras alineadas (5h, 7d, modelos) con barra fina debajo [+ chip edad].
        int gapSlot = l.S(10), hBar = Math.Max(2, l.S(3));
        int w5h = hay5h ? Math.Max(l.Ancho("5h", fMi) + l.S(6) + l.Ancho("~100%", fNum), l.Ancho("5h", fMi) + l.S(4) + l.Ancho("reinic.", fP)) : 0;
        int w7d = hay7d ? Math.Max(l.Ancho("7d", fMi) + l.S(6) + l.Ancho("~100%", fNum), l.Ancho("7d", fMi) + l.S(4) + l.Ancho("reinic.", fP)) : 0;

        var ranuras = new List<(string et, int w, CuotaDom? d)>();
        if (hay5h) ranuras.Add(("5h", w5h, ventanas.Where(z => z.EsCinco).Select(z => (CuotaDom?)z).FirstOrDefault()));
        if (hay7d) ranuras.Add(("7d", w7d, ventanas.Where(z => z.Etiqueta == "7d").Select(z => (CuotaDom?)z).FirstOrDefault()));
        foreach (var nm in modelosTarjeta)
        {
            var dm = ventanas.Where(z => z.EsModelo && z.Etiqueta == nm).Select(z => (CuotaDom?)z).FirstOrDefault();
            int wm = Math.Max(l.Ancho(nm, fMi) + l.S(6) + l.Ancho("~100%", fNum), l.Ancho(nm, fMi) + l.S(4) + l.Ancho("reinic.", fP));
            ranuras.Add((nm, wm, dm));
        }
        // Si todas las ranuras de la fila estan vacias, no reservar ancho innecesario.
        bool hayAlguna = ranuras.Any(z => z.d != null);
        long? edadVieja = null;
        foreach (var d in ventanas)
            if (d.Viejo && !d.Reiniciada && d.At is long at)
                edadVieja = edadVieja is long e0 ? Math.Min(e0, at) : at;

        string? chipEdad = edadVieja is long av ? PanelEquipos.Texto.Hace(av, Ahora) : null;
        int wChip = chipEdad is null ? 0 : l.S(8) + l.Ancho(chipEdad, fMi) + l.S(12);
        const string lblUsado = "usado";
        int wUsado = hayAlguna ? l.Ancho(lblUsado, fMi) + l.S(8) : 0;
        int wRanuras = hayAlguna ? ranuras.Sum(z => z.w) + gapSlot * Math.Max(0, ranuras.Count - 1) : 0;
        int totalW = hayAlguna ? wUsado + wRanuras + wChip : l.Ancho("sin dato", fP);

        int yBaseFila = l.BaseEnCentro(fN, y + fN.Height / 2);
        int yBar = y + fN.Height + l.S(1);
        if (hayAlguna)
        {
            int xv = der - totalW;
            l.Texto(lblUsado, fMi, Formato.Tenue, xv, l.YEnBase(fMi, yBaseFila));
            xv += wUsado;
            for (int i = 0; i < ranuras.Count; i++)
            {
                var (et, sw, domOpt) = ranuras[i];
                if (domOpt is { } d)
                {
                    l.Texto(et, fMi, Formato.Tenue, xv, l.YEnBase(fMi, yBaseFila));
                    if (d.Reiniciada)
                    {
                        l.Texto("reinic.", fP, Formato.Tenue, xv + sw, l.YEnBase(fP, yBaseFila), derecha: true);
                        l.Redondeado(Formato.Linea, new Rectangle(xv, yBar, sw, hBar), l.S(1));
                    }
                    else
                    {
                        Color c = Formato.ColorCifra(d, false, Formato.Tarjeta);
                        string val = $"{(d.Viejo ? "~" : "")}{d.UsadoRedondeado}%";
                        l.Texto(val, fNum, c, xv + sw, l.YEnBase(fNum, yBaseFila), derecha: true);
                        l.Redondeado(Formato.Linea, new Rectangle(xv, yBar, sw, hBar), l.S(1));
                        if (d.UsadoRedondeado > 0)
                        {
                            int fw = Math.Clamp((int)Math.Round(sw * d.UsadoRedondeado / 100.0), l.S(2), sw);
                            l.Redondeado(c, new Rectangle(xv, yBar, fw, hBar), l.S(1));
                        }
                        if (d.Etiqueta == "7d" && progresoSemanal is double prog)
                        {
                            int xm = xv + Math.Clamp((int)Math.Round(sw * prog), 1, Math.Max(1, sw - 2));
                            l.Linea(Formato.Texto, xm, yBar - l.S(1), xm, yBar + hBar + l.S(1), Math.Max(1f, l.S(1.2)));
                        }
                    }
                    l.Tip(new Rectangle(xv - l.S(2), y - l.S(2), sw + l.S(4), fN.Height + hBar + l.S(5)),
                        TooltipVentana(servicio, plan, d, d.Etiqueta == "7d" ? agota : null,
                            d.Etiqueta == "7d" ? ritmoHora : null, d.Etiqueta == "7d" ? coberturaHoras : null,
                            d.Etiqueta == "7d" ? progresoSemanal : null));
                }
                xv += sw + (i < ranuras.Count - 1 ? gapSlot : 0);
            }
            if (chipEdad != null)
            {
                xv += l.S(8);
                int ch = fMi.Height + l.S(4);
                int cwChip = l.Pastilla(chipEdad, fMi, Formato.Amarillo, Formato.Atenuar(Formato.Amarillo, Formato.Tarjeta, 0.16),
                    xv, y + (fN.Height - ch) / 2, l.S(6), l.S(2), l.S(4));
                var edades = ventanas.Where(z => z.Viejo && !z.Reiniciada && z.At is long)
                    .Select(z => $"{z.Etiqueta}: {PanelEquipos.Texto.Hace(z.At!.Value, Ahora)}");
                l.Tip(new Rectangle(xv, y - l.S(2), cwChip, fN.Height + l.S(4)),
                    "Dato antiguo (> " + Umbrales.CuotaAntiguaMin + " min)\n" + string.Join("\n", edades));
            }
        }
        else
        {
            l.Texto("sin dato", fP, Formato.Tenue, der, l.YEnBase(fP, yBaseFila), derecha: true);
        }

        // Izquierda: servicio + correo + compartida
        l.Texto(servicio, fF, colSvc, izq, l.YEnBase(fF, yBaseFila));
        int xe = izq + wSvc;
        int maxEmailW = Math.Max(l.S(60), der - totalW - xe - l.S(14));
        string shared = otros.Count > 0 ? " · también en " + string.Join(", ", otros) : "";
        if (OcultarCorreos && email != null)
        {
            const string marca = "correo oculto";
            int wb = l.Ancho("correo.oculto@ejemplo.com", fN), hb = fN.Height + l.S(2);
            if (l.Pinta)
            {
                l.Redondeado(Formato.Borde, new Rectangle(xe - l.S(4), y - l.S(1), wb + l.S(8), hb), l.S(4));
                l.FondoTexto = Formato.Borde;
                l.Texto(marca, fP, Formato.Tenue, xe + (wb - l.Ancho(marca, fP)) / 2, l.YCentrado(fP, y - l.S(1) + hb / 2));
                l.FondoTexto = Formato.Tarjeta;
            }
            if (shared.Length > 0)
                l.Texto(shared, fP, Formato.Tenue, xe + wb + l.S(6), l.YEnBase(fP, yBaseFila), Math.Max(l.S(20), maxEmailW - wb - l.S(6)), corta: true);
        }
        else
        {
            string correo = email ?? "cuenta local";
            int wc = l.Ancho(correo, fN);
            l.Texto(correo, fN, Formato.Texto, xe, l.YEnBase(fN, yBaseFila), Math.Min(wc + 2, maxEmailW), corta: true);
            if (shared.Length > 0 && wc + l.S(8) < maxEmailW)
                l.Texto(shared, fP, Formato.Tenue, xe + wc, l.YEnBase(fP, yBaseFila), maxEmailW - wc, corta: true);
        }
        if (!string.IsNullOrWhiteSpace(plan))
            l.Tip(new Rectangle(izq, y - l.S(2), wSvc + maxEmailW, fN.Height + l.S(4)),
                $"{servicio} · plan {plan}");

        // Segunda linea: sesiones a la izquierda + queda % · reinicio [+ prevision si cabe] a la derecha
        y += fN.Height + hBar + l.S(4);
        int hPill = fMi.Height + 2 * l.S(1);
        int hLinea = Math.Max(fP.Height, hPill);
        int yT = l.YEnBase(fP, l.BaseEnCentro(fP, y + hLinea / 2));
        int xs = xe;
        string izqTxt = "";
        string detProc = (workers > 0 ? $" · {workers} {(workers == 1 ? etWorkerSing : etWorkerPlur)}" : "")
            + (procesos != sesiones ? $" · {procesos} proc." : "");
        if (!Contenido.Sesiones) { }
        else if (!lecturaViva) l.Texto(izqTxt = "sesiones sin lectura actual", fP, Formato.Gris, xs, yT);
        else if (sesiones > 0 && activas > 0)
        {
            xs += l.Pastilla($"{activas} trabajando", fMi, Formato.Texto, Formato.Atenuar(Formato.Texto, Formato.Tarjeta, 0.11), xs, y + (hLinea - hPill) / 2, l.S(6), l.S(1), l.S(4)) + l.S(6);
            izqTxt = $"de {PanelEquipos.Texto.Plural(sesiones, "sesión", "sesiones")}"
                + (Contenido.Subagentes && agentes > 0 ? $" · +{PanelEquipos.Texto.Plural(agentes, "subagente", "subagentes")}" : "")
                + detProc;
            l.Texto(izqTxt, fP, Formato.Tenue, xs, yT);
        }
        else if (sesiones > 0)
        {
            izqTxt = $"{PanelEquipos.Texto.Plural(sesiones, "sesión", "sesiones")} en espera"
                + (Contenido.Subagentes && agentes > 0 ? $" · +{PanelEquipos.Texto.Plural(agentes, "subagente", "subagentes")}" : "")
                + detProc;
            l.Texto(izqTxt, fP, Formato.Tenue, xs, yT);
        }
        else if (procesos > 0 || workers > 0)
        {
            izqTxt = "sin sesiones" + detProc;
            l.Texto(izqTxt, fP, Formato.Tenue, xs, yT);
        }
        else l.Texto(izqTxt = "sin sesiones", fP, Formato.Gris, xs, yT);
        int xFin = xs + l.Ancho(izqTxt, fP);
        if (Contenido.Sesiones && lecturaViva && (sesiones > 0 || procesos > 0))
        {
            int interactivas = Math.Max(0, sesiones - workers);
            l.Tip(new Rectangle(xe, y, Math.Max(l.S(40), xFin - xe), hLinea),
                $"{servicio}: {activas} trabajando de {PanelEquipos.Texto.Plural(sesiones, "sesión abierta", "sesiones abiertas")} en {entorno}"
                + $" ({interactivas} interactivas" + (workers > 0 ? $", {workers} {(workers == 1 ? etWorkerSing : etWorkerPlur)}" : "") + ")"
                + $"\nProcesos del servicio en marcha: {procesos}"
                + (Contenido.Subagentes && agentes > 0 ? $"\n+{PanelEquipos.Texto.Plural(agentes, "subagente trabajando", "subagentes trabajando")}" : ""));
        }

        // Sesiones olvidadas: en espera y sin actividad desde hace mas de 24 h.
        if (Contenido.Sesiones && lecturaViva && olvidadas > 0)
        {
            string m = " · " + PanelEquipos.Texto.Olvidadas(olvidadas, olvidadaS);
            l.Texto(m, fP, Formato.Atenuar(Formato.Amarillo, Formato.Tarjeta, 0.8), xFin, yT);
            xFin += l.Ancho(m, fP);
        }

        // Derecha (de derecha a izquierda, sin invadir xFin): reinicio, «queda X%» y prevision solo si cabe.
        string rein = Reinicio(ventanas);
        var dom = Analisis.Peor(ventanas);
        string queda = "";
        Color colQueda = Formato.Tenue;
        if (dom is { Reiniciada: false, EsModelo: false } dg)
        {
            queda = $"queda {dg.QuedaRedondeado}%" + (dg.EsCinco ? " (5h)" : "");
            if (dg.UsadoRedondeado >= 70)
                colQueda = Formato.Atenuar(Formato.ColorCifra(dg, false, Formato.Tarjeta), Formato.Tarjeta, 0.9);
        }
        int xr = der;
        int margenMin = xFin + l.S(12);
        if (rein.Length > 0 && xr - l.Ancho(rein, fP) >= margenMin)
        {
            l.Texto(rein, fP, Formato.Tenue, xr, yT, derecha: true);
            xr -= l.Ancho(rein, fP);
        }
        else if (rein.Length > 0 && xr > margenMin + l.S(30))
        {
            int wDisp = xr - margenMin;
            l.Texto(rein, fP, Formato.Tenue, xr, yT, wDisp, derecha: true, corta: true);
            xr = margenMin;
        }

        int wSep = l.Ancho(" · ", fP);
        if (queda.Length > 0)
        {
            int wQ = l.Ancho(queda, fP) + (xr < der ? wSep : 0);
            if (xr - wQ >= margenMin)
            {
                if (xr < der) { l.Texto(" · ", fP, Formato.Gris, xr, yT, derecha: true); xr -= wSep; }
                l.Texto(queda, fP, colQueda, xr, yT, derecha: true);
                xr -= l.Ancho(queda, fP);
            }
        }
        if (agota is long ta)
        {
            string cuando = PanelEquipos.Texto.DiaHora(ta, Ahora);
            string larga = $"a este ritmo, se agota {cuando}";
            string corta = $"se agota {cuando}";
            int sepExtra = xr < der ? wSep : 0;
            string? elegida = xr - sepExtra - l.Ancho(larga, fP) >= margenMin ? larga
                            : xr - sepExtra - l.Ancho(corta, fP) >= margenMin ? corta : null;
            if (elegida != null)
            {
                if (xr < der) { l.Texto(" · ", fP, Formato.Gris, xr, yT, derecha: true); xr -= wSep; }
                l.Texto(elegida, fP, Formato.Atenuar(Formato.Naranja, Formato.Tarjeta, 0.85), xr, yT, derecha: true);
            }
        }
        return y + hLinea + l.S(6);
    }

    string TooltipVentana(string servicio, string? plan, CuotaDom d, long? agota,
        double? ritmoHora = null, double? coberturaHoras = null, double? progresoSemanal = null)
    {
        string cab = servicio + (string.IsNullOrWhiteSpace(plan) ? "" : $" ({plan})");
        string nom = d.EsCinco ? "Ventana de 5 h" : d.Etiqueta == "7d" ? "Ventana semanal (7d)" : $"Límite de modelo {d.Etiqueta}";
        var lineas = new List<string> { $"{cab} · {nom}" };
        if (d.Reiniciada)
            lineas.Add("Reinicio cumplido · pendiente de nueva lectura");
        else
            lineas.Add($"{d.UsadoRedondeado}% usado · queda {d.QuedaRedondeado}% libre");
        if (progresoSemanal is double prog)
            lineas.Add($"Transcurrido {Math.Round(prog * 100):0}% de la semana (marca vertical)");
        if (d.At is long at)
            lineas.Add($"Leído {PanelEquipos.Texto.Hace(at, Ahora)}" + (d.Viejo ? $" (dato antiguo > {Umbrales.CuotaAntiguaMin} min)" : ""));
        if (d.Reset is long r && r > Ahora)
            lineas.Add($"Reinicio: {PanelEquipos.Texto.Cuando(r, Ahora)} ({PanelEquipos.Texto.Falta(r - Ahora)})");
        if (agota is long ta)
        {
            string ritmo = ritmoHora is double rh && coberturaHoras is double ch
                ? $" (+{rh.ToString("0.#", Formato.Es)}%/h en {ch.ToString("0.#", Formato.Es)} h)" : "";
            lineas.Add($"Previsión: a este ritmo se agota {PanelEquipos.Texto.DiaHora(ta, Ahora)}{ritmo}");
        }
        return string.Join("\n", lineas);
    }

    string Reinicio(List<CuotaDom> ventanas)
    {
        var c5 = ventanas.FirstOrDefault(z => z.EsCinco);
        var sm = ventanas.FirstOrDefault(z => z.Etiqueta == "7d");
        bool hay5 = ventanas.Any(z => z.EsCinco), hay7 = ventanas.Any(z => z.Etiqueta == "7d");
        if (hay5 && !c5.Reiniciada && c5.UsadoRedondeado >= 70 && c5.Reset is long r5 && r5 > Ahora)
            return $"reinicio {PanelEquipos.Texto.Cuando(r5, Ahora)} (5h)"
                + (hay7 && !sm.Reiniciada && sm.Reset is long r7 && r7 > Ahora ? $" · {PanelEquipos.Texto.Cuando(r7, Ahora)} (7d)" : "");
        if (hay7 && sm.Reiniciada) return "semanal reiniciada · pendiente de lectura";
        return hay7 && sm.Reset is long r && r > Ahora ? $"reinicio {PanelEquipos.Texto.Cuando(r, Ahora)}" : "";
    }

    /// Tarjeta corta: SSH sin respuesta, desconectado (con sus cuentas en caché) o sin recursos.
    int BloqueCorto(Lienzo l, Equipo q, int x0, int x1, int y0, string? salidaMay)
    {
        int w = x1 - x0, pad = l.S(14);
        Font fEq = l.F("equipo"), fP = l.F("peq");
        int hCab = fEq.Height + l.S(18);
        bool sshFail = q.SshFallando;
        bool online = Analisis.EnLinea(q);
        int hCuotas = q.TieneAgentes ? FilasCuota(l.Medidor(), q, 0, 0, 0) : 0;
        int h = hCab + (hCuotas > 0 ? hCuotas + l.S(4) : 0);

        if (l.Pinta)
        {
            l.RedondeadoConBorde(Formato.Tarjeta, Formato.Linea, new Rectangle(x0, y0, w, h), l.S(9));
            var sev = Avisos.MaximaDe(q.Nombre);
            if (sev >= Severidad.Atencion) l.Redondeado(Formato.PorSeveridad(sev), new Rectangle(x0, y0 + l.S(3), l.S(3), h - l.S(6)), l.S(2));
        }
        l.FondoTexto = Formato.Tarjeta;
        int yh = y0 + l.S(9), d = l.S(8);
        if (sshFail) l.Punto(Formato.Naranja, x0 + pad, yh + (fEq.Height - d) / 2, d);
        else if (online) l.Aro(Formato.Verde, x0 + pad, yh + (fEq.Height - d) / 2, d);
        else l.Punto(Formato.Gris, x0 + pad, yh + (fEq.Height - d) / 2, d);
        int wNomC = l.Ancho(q.Nombre, fEq);
        var rNomC = new Rectangle(x0 + pad + d + l.S(8) - l.S(2), yh - l.S(2), wNomC + l.S(4), fEq.Height + l.S(4));
        bool hovNomC = Filtro != "equipo" && l.EnHover(rNomC);
        l.Texto(q.Nombre, fEq, hovNomC ? Formato.Codex : (online || sshFail ? Formato.Texto : Formato.Tenue), x0 + pad + d + l.S(8), yh);
        if (Filtro != "equipo")
        {
            string nomEquipo = q.Nombre;
            l.Clic(rNomC, () => IrA("equipo", nomEquipo));
        }
        int xNom = x0 + pad + d + l.S(8) + wNomC + l.S(10);
        if (online) xNom += PastillaProcesosEquipo(l, q, xNom, yh, fEq, Formato.Tarjeta);
        if (Analisis.Midiendo(q, Datos, Ahora, Umbrales.DatosViejosSeg)) xNom += MarcaMidiendo(l, xNom, yh, fEq, Formato.Tarjeta) + l.S(10);

        int der = BotonSsh(l, q, x1 - pad, yh, fEq);
        string txt = sshFail ? $"SSH sin respuesta · en línea en Tailscale ({Via(q)})"
            : q.Recursos != null ? $"{Via(q)} · recursos ocultos"
            : DescribirSinDatos(q);
        if (!online && q.TieneAgentes && q.Lectura is long le) txt += $" · cuentas leídas {PanelEquipos.Texto.Hace(le, Ahora)}";
        l.Texto(txt, fP, sshFail ? Formato.Naranja : Formato.Tenue, der, yh + (fEq.Height - fP.Height) / 2,
            Math.Max(l.S(30), der - xNom), derecha: true, corta: true);
        if (hCuotas > 0) FilasCuota(l, q, x0 + pad, x1 - pad, y0 + hCab);
        l.FondoTexto = Formato.Fondo;
        return h;
    }

    static string Via(Equipo q)
    {
        if (q.Tailscale?.Propio == true || q.Acceso == "local") return "Este equipo";
        var ts = q.Tailscale;
        if (ts == null) return "SSH";
        if (!string.IsNullOrEmpty(ts.Direccion))
            return Formato.EsPrivada(ts.Direccion.Split(':')[0]) ? "Directa (LAN)" : "Directa";
        return string.IsNullOrEmpty(ts.Rele) ? "Tailscale" : $"Por relé ({ts.Rele})";
    }

    string DescribirSinDatos(Equipo q)
    {
        var ts = q.Tailscale;
        bool online = ts?.Online == true;
        if (!online && ts == null)
            return q.Acceso == "sin acceso" ? "Sin acceso" : q.Sonda == "fallo" ? "No responde por SSH" : "No responde";
        if (!online)
            return ts?.VistoEpoch is long v ? $"Desconectado · visto {PanelEquipos.Texto.Hace(v, Ahora)}" : "Desconectado";
        if (q.LecturaActual == true && q.Recursos == null)
            return $"{Via(q)} · sin CPU/RAM en esta lectura";
        return q.Acceso == "sin acceso" ? $"Solo red ({Via(q)})" : $"Conectado · {Via(q)} · no responde";
    }

    /// Pestaña «Red / Tailscale»: tabla con boton para copiar la IP.
    int TablaRed(Lienzo l, List<Equipo> eqs, int izq, int der, int y)
    {
        int w = der - izq;
        int[] xs = { izq + l.S(10), izq + (int)(w * 0.20), izq + (int)(w * 0.37), izq + (int)(w * 0.56), izq + (int)(w * 0.74), der - l.S(10) };
        string[] hdr = { "EQUIPO", "ESTADO", "IP TAILSCALE", "CONEXIÓN", "EXIT NODE", "ENCENDIDO" };
        Font fN = l.F("normal"), fMi = l.F("micro"), fF = l.F("fuerte"), fP = l.F("peq"), fNp = l.F("numpeq");
        int hRow = fN.Height + l.S(14);
        int hTotal = fMi.Height + l.S(14) + eqs.Count * hRow;
        l.RedondeadoConBorde(Formato.Tarjeta, Formato.Linea, new Rectangle(izq, y, w, hTotal), l.S(10));
        l.FondoTexto = Formato.Tarjeta;
        int yr = y + l.S(8);
        for (int i = 0; i < hdr.Length; i++)
            l.Texto(hdr[i], fMi, Formato.Tenue, xs[i], yr, derecha: i == 5);
        yr += fMi.Height + l.S(6);

        foreach (var q in eqs)
        {
            l.Linea(Formato.LineaSuave, izq + l.S(8), yr, der - l.S(8), yr);
            int yt = yr + l.S(7);
            bool online = Analisis.EnLinea(q);
            l.Texto(q.Nombre, fF, Formato.Texto, xs[0], yt, xs[1] - xs[0] - l.S(8), corta: true);
            string est = q.SshFallando ? "SSH fallando" : online ? "Conectado" : "Desconectado";
            Color estC = q.SshFallando ? Formato.Naranja : online ? Formato.Verde : Formato.Gris;
            l.Texto(est, fP, estC, xs[1], yt + l.S(1), xs[2] - xs[1] - l.S(8), corta: true);

            string? ip = q.Tailscale?.Ip;
            if (!string.IsNullOrEmpty(ip))
            {
                int wip = l.Ancho(ip, fNp) + l.S(12), hip = fNp.Height + l.S(5);
                var rip = new Rectangle(xs[2], yt - l.S(1), wip, hip);
                if (l.Pinta)
                {
                    bool hov = l.EnHover(rip);
                    Color bg = hov ? Formato.Atenuar(Formato.Texto, Formato.Boton, 0.08) : Formato.Boton;
                    Color bd = hov ? Formato.Atenuar(Formato.Texto, Formato.Borde, 0.22) : Formato.Borde;
                    l.RedondeadoConBorde(bg, bd, rip, l.S(5));
                    l.FondoTexto = bg;
                    l.Texto(ip, fNp, Formato.Texto, rip.X + l.S(6), rip.Y + l.S(2));
                    l.FondoTexto = Formato.Tarjeta;
                }
                string ipCopia = ip;
                l.Clic(rip, () => HacerCopia(ipCopia));
            }
            else l.Texto("—", fP, Formato.Gris, xs[2], yt + l.S(1));

            string enc = q.Recursos?.EncendidoS is long e ? Formato.Duracion(e) : "—";
            int wEnc = Math.Max(l.Ancho(enc, fNp), l.Ancho("ENCENDIDO", fMi)) + l.S(12);
            l.Texto(online ? Via(q) : "—", fP, Formato.Tenue, xs[3], yt + l.S(1), xs[4] - xs[3] - l.S(8), corta: true);
            l.Texto(q.Recursos?.Salida ?? "—", fP, Formato.Tenue, xs[4], yt + l.S(1), Math.Max(l.S(30), xs[5] - xs[4] - wEnc), corta: true);
            l.Texto(enc, fNp, Formato.Tenue, xs[5], yt + l.S(1), derecha: true);
            l.Menu(new Rectangle(izq, yr, w, hRow), "equipo", q.Nombre);
            yr += hRow;
        }
        l.FondoTexto = Formato.Fondo;
        return y + hTotal;
    }
}
