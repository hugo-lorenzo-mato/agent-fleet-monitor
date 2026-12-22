namespace PanelEquipos;

/// Piezas comunes a los estilos compactos de la barra.
internal static class PiezasBarra
{
    public static (int alto, int capH, int capY) Alturas(Lienzo l, ContextoResumen c, bool unaFila)
    {
        int alto = c.EnBarra ? (c.Alto > 0 ? c.Alto : l.S(46)) : l.S(unaFila ? 42 : 52);
        int capH = c.EnBarra
            ? Math.Min(alto - l.S(4), l.S(unaFila ? 38 : 42))
            : alto - l.S(8);
        return (alto, capH, (alto - capH) / 2);
    }

    /// Cápsula de chip (aviso, antigüedad, +N): devuelve su ancho.
    public static int Chip(Lienzo l, Paleta p, string t, Font f, Color tinta, Color? acento, int x, int capY, int capH, bool punto = false)
    {
        int pad = l.S(9), d = l.S(6), sep = punto ? d + l.S(4) : 0;
        int w = pad + sep + l.Ancho(t, f) + pad;
        Color bg = acento is { } ac ? Formato.Atenuar(ac, p.Fondo, p.Clara ? 0.16 : 0.20) : p.CapBg;
        Color bd = acento is { } ac2 ? Formato.Atenuar(ac2, p.Fondo, 0.55) : p.CapBd;
        if (l.Pinta)
        {
            l.RedondeadoConBorde(bg, bd, new Rectangle(x, capY, w, capH), l.S(7));
            if (acento is { } ac3) l.Redondeado(ac3, new Rectangle(x, capY + l.S(3), l.S(3), capH - l.S(6)), l.S(2));
            l.FondoTexto = bg;
            if (punto && acento is { } ac4) l.Punto(ac4, x + pad, capY + (capH - d) / 2, d);
            l.Texto(t, f, tinta, x + pad + sep, l.YCentrado(f, capY + capH / 2));
            l.FondoTexto = p.Fondo;
        }
        return w;
    }

    /// Orden en que se conservan los equipos cuando no caben todos: primero los que tienen
    /// un aviso o el SSH sin respuesta (lo que no debe quedar escondido tras «+N»), despues
    /// el resto; cada grupo en su orden. Se pintan siempre en el orden original.
    public static int[] OrdenRecorte(IReadOnlyList<InfoEquipo> items) =>
        Enumerable.Range(0, items.Count)
            .OrderBy(i => items[i].Sev >= Severidad.Atencion || items[i].SshFallo ? 0 : 1)
            .ThenBy(i => i)
            .ToArray();

    /// Equipos que se muestran cuando no caben todos: se recorren en el orden de recorte
    /// y entra cada uno que quepa (uno demasiado ancho no deja fuera a los siguientes).
    /// total(elegidos, ocultos) da el ancho total, con la marca «+N» si ocultos > 0.
    /// Devuelve los indices en el orden original.
    public static List<int> Elegir(IReadOnlyList<InfoEquipo> items, Func<List<int>, int, int> total, int max)
    {
        var elegidos = new List<int>();
        foreach (int i in OrdenRecorte(items))
        {
            var prueba = new List<int>(elegidos) { i };
            if (total(prueba, items.Count - prueba.Count) <= max) elegidos = prueba;
        }
        elegidos.Sort();
        return elegidos;
    }

    /// Parte un texto de estado («RAM 88%», «CPU 92°C +1») en piezas: las palabras
    /// en la letra de etiqueta y las cifras en la de valores, como «Claude 46%».
    public static List<(string t, Font f)> Partir(string texto, Font etiqueta, Font valor)
    {
        var r = new List<(string t, Font f)>();
        var palabras = texto.Split(' ');
        for (int i = 0; i < palabras.Length; i++)
        {
            string w = palabras[i] + (i < palabras.Length - 1 ? " " : "");
            var f = palabras[i].Any(char.IsDigit) ? valor : etiqueta;
            if (r.Count > 0 && r[^1].f == f) r[^1] = (r[^1].t + w, f);
            else r.Add((w, f));
        }
        return r;
    }

    /// La cuota que manda en toda la flota para un servicio (frescas primero).
    public static CuotaDom? PeorDeFlota(IEnumerable<CuotaDom?> cuotas)
    {
        var l = cuotas.Where(z => z is { Reiniciada: false }).Select(z => z!.Value).ToList();
        var frescas = l.Where(z => !z.Viejo).ToList();
        var base_ = frescas.Count > 0 ? frescas : l;
        return base_.Count == 0 ? null : base_.OrderByDescending(z => z.Pct).ThenByDescending(z => z.EsCinco).First();
    }
}

/// Mínimo: una sola cápsula con la peor cuota de Claude y de Codex de toda la
/// flota y el número de avisos. Ocupa muy poco en la barra.
internal sealed class EstiloMinimo : IEstiloResumen
{
    public Size Componer(Lienzo l, ContextoResumen c)
    {
        var p = Paleta.Para(c.EnBarra, c.Clara);
        var (alto, capH, capY) = PiezasBarra.Alturas(l, c, unaFila: true);
        Font fLbl = l.F("b1lbl"), fVal = l.F("b1val"), fTag = l.F("b1tag");
        l.FondoTexto = p.Fondo;
        int x = l.S(4);

        if (SeleccionResumen.MarcaAntiguedad(c) is string viejo)
            x += PiezasBarra.Chip(l, p, viejo, fTag, p.Ambar, p.Ambar, x, capY, capH) + l.S(6);

        int n = c.Avisos.Cuenta;
        string av = n > 0 ? PanelEquipos.Texto.Plural(n, "aviso", "avisos") : "sin avisos";
        Color avCol = n > 0 ? p.Sev(c.Avisos.Maxima) : p.Tenue;
        Color bg = n > 0 ? Formato.Atenuar(avCol, p.Fondo, p.Clara ? 0.12 : 0.15) : p.CapBg;
        Color bd = n > 0 ? Formato.Atenuar(avCol, p.Fondo, 0.5) : p.CapBd;

        var eqs = SeleccionResumen.Equipos(c);
        var segs = new List<(string t, Font f, Color col)>();
        void Add(string et, Color col, CuotaDom? d)
        {
            if (d is not { } v || Formato.Cifra(v, c.Contenido.DatosAntiguos) is not string cifra) return;
            if (segs.Count > 0) segs.Add(("  ", fLbl, p.Tenue));
            segs.Add((et + " ", fLbl, col));
            segs.Add((cifra, fVal, Formato.ColorCifra(v, p.Clara, bg)));
        }
        if (c.Contenido.Claude) Add("Claude", p.Claude, PiezasBarra.PeorDeFlota(eqs.Select(z => z.Cl)));
        if (c.Contenido.Codex) Add("Codex", p.Codex, PiezasBarra.PeorDeFlota(eqs.Select(z => z.Cx)));
        if (segs.Count > 0) segs.Insert(0, ("Usado · ", fTag, p.Tenue));
        var flota = SeleccionResumen.ResumenFlota(eqs);
        if (c.Contenido.Sesiones && SeleccionResumen.TextoFlota(flota.activas, flota.agentes, flota.procesos, compacto: false) is string tf)
        {
            if (segs.Count > 0) segs.Add(("  ·  ", fTag, p.Tenue));
            segs.Add((tf, fTag, flota.activas > 0 ? p.Txt : p.Tenue));
        }
        if (segs.Count == 0) segs.Add((c.Datos is null ? (c.Error != null ? "Sin datos" : "Leyendo…") : "Sin cuotas", fLbl, p.Tenue));

        int pad = l.S(10), d = l.S(7);
        int wSegs = segs.Sum(z => l.Ancho(z.t, z.f));
        int wSep = l.S(18);
        int w = pad + d + l.S(8) + wSegs + wSep + l.Ancho(av, fTag) + pad;
        if (l.Pinta)
        {
            l.RedondeadoConBorde(bg, bd, new Rectangle(x, capY, w, capH), l.S(7));
            if (n > 0) l.Redondeado(avCol, new Rectangle(x, capY + l.S(3), l.S(3), capH - l.S(6)), l.S(2));
        }
        l.FondoTexto = bg;
        int yMid = capY + capH / 2;
        int yBase = l.BaseEnCentro(fVal, yMid);
        l.Punto(n > 0 ? avCol : p.Verde, x + pad, yMid - d / 2, d);
        int xc = x + pad + d + l.S(8);
        foreach (var (t, f, col) in segs)
        {
            l.Texto(t, f, col, xc, l.YEnBase(f, yBase));
            xc += l.Ancho(t, f);
        }
        l.Linea(Formato.Atenuar(p.Tenue, bg, 0.4), xc + wSep / 2, capY + l.S(8), xc + wSep / 2, capY + capH - l.S(8));
        xc += wSep;
        l.Texto(av, fTag, avCol, xc, l.YEnBase(fTag, yBase));
        l.FondoTexto = p.Fondo;
        x += w;
        return new Size(x + l.S(4), alto);
    }
}

/// Tabla compacta: una columna por equipo en dos filas (nombre arriba; Claude
/// y Codex abajo), dentro de una sola cápsula. Recorta con «+N».
internal sealed class EstiloTablaCompacta : IEstiloResumen
{
    public Size Componer(Lienzo l, ContextoResumen c)
    {
        var p = Paleta.Para(c.EnBarra, c.Clara);
        var (alto, capH, capY) = PiezasBarra.Alturas(l, c, unaFila: false);
        // En la barra de 46 px con tamaño Grande, reduce ligeramente la escala para que las 2 filas respiren.
        if (c.EnBarra)
        {
            int hNec = l.F("b2tag").Height + Math.Max(l.F("b2val").Height, l.F("b2lbl").Height) + 6;
            if (hNec > capH && hNec > 0) l = l.ConEscala(l.Escala * Math.Clamp((float)capH / hNec, 0.80f, 1f));
        }
        Font fNom = l.F("b2tag"), fVal = l.F("b2val"), fLbl = l.F("b2lbl"), fMicro = l.F("micro");
        int max = c.AnchoMaximo > 0 ? c.AnchoMaximo : int.MaxValue;
        int gap = l.S(6), pad = l.S(10), hueco = l.S(14);
        l.FondoTexto = p.Fondo;

        var eqs = SeleccionResumen.Equipos(c);
        var flota = SeleccionResumen.ResumenFlota(eqs);
        var med = l.Medidor();

        int ChipsAncho(Lienzo lz, int x0, bool conFlota)
        {
            int x1 = x0;
            if (SeleccionResumen.MarcaAntiguedad(c) is string viejo)
                x1 += PiezasBarra.Chip(lz, p, viejo, fNom, p.Ambar, p.Ambar, x1, capY, capH) + gap;
            if (c.Avisos.Cuenta > 0)
            {
                Color ac = p.Sev(c.Avisos.Maxima);
                x1 += PiezasBarra.Chip(lz, p, $"{c.Avisos.Cuenta}", fNom, ac, ac, x1, capY, capH, punto: true) + gap;
            }
            if (conFlota && c.Contenido.Sesiones && SeleccionResumen.TextoFlota(flota.activas, flota.agentes, flota.procesos, compacto: true) is string tf)
            {
                bool act = flota.activas > 0 || flota.agentes > 0;
                x1 += PiezasBarra.Chip(lz, p, tf, fNom, act ? p.Txt : p.Tenue, act ? p.Verde : null, x1, capY, capH, punto: act) + gap;
            }
            return x1;
        }

        // Contenido de cada columna.
        bool hayAgy = eqs.Any(it => it.AgyTexto != null);
        var cols = eqs.Select(it => Columna(it, c, p, fVal, fLbl)).ToList();
        string? ProcDe(InfoEquipo it) => c.Contenido.Sesiones && it.Online && it.Procesos > 0 ? $"{it.Procesos}p" : null;
        int AnchoCol(Lienzo lz, InfoEquipo it, List<(string t, Font f, Color col)> abajo)
        {
            int wTop = l.S(9) + lz.Ancho(Formato.Corto(it.Q.Nombre, 12), fNom);
            if (ProcDe(it) is string pr) wTop += l.S(4) + lz.Ancho(pr, fMicro);
            return Math.Max(wTop, abajo.Sum(z => lz.Ancho(z.t, z.f)));
        }

        // Columna de leyenda a la izquierda: «% usado» arriba y «Cl · Cx» (+ «AGY») abajo.
        var leyenda = new List<(string t, Color col)>();
        if (c.Contenido.Claude) leyenda.Add(("Cl", p.Claude));
        if (c.Contenido.Codex)
        {
            if (leyenda.Count > 0) leyenda.Add((" · ", p.Tenue));
            leyenda.Add(("Cx", p.Codex));
        }
        if (hayAgy)
        {
            if (leyenda.Count > 0) leyenda.Add((" · ", p.Tenue));
            leyenda.Add(("AGY", p.Antigravity));
        }
        const string titLey = "% usado";
        int wLey = Math.Max(med.Ancho(titLey, fMicro), leyenda.Sum(z => med.Ancho(z.t, fLbl))) + l.S(2);

        int x0 = l.S(4);
        var anchos = eqs.Select((it, i) => AnchoCol(med, it, cols[i])).ToList();
        // El chip de flota nunca empuja un equipo a «+N»: si no caben todos con el chip, se omite.
        List<int> ElegirCon(bool conFlota)
        {
            int xc0 = ChipsAncho(med, x0, conFlota);
            int Total(List<int> sel, int ocultos) => xc0 + pad + wLey + sel.Sum(i => hueco + anchos[i]) + pad
                + (ocultos > 0 ? gap + PiezasBarra.Chip(med, p, $"+{ocultos}", fNom, p.Tenue, null, 0, capY, capH) : 0) + l.S(4);
            return PiezasBarra.Elegir(eqs, Total, max);
        }
        bool usarFlota = c.Contenido.Sesiones && SeleccionResumen.TextoFlota(flota.activas, flota.agentes, flota.procesos, compacto: true) != null;
        var mostrar = ElegirCon(usarFlota);
        if (usarFlota && mostrar.Count < eqs.Count)
        {
            usarFlota = false;
            mostrar = ElegirCon(false);
        }

        int x = ChipsAncho(l, x0, usarFlota);
        if (eqs.Count == 0)
        {
            string msg = c.Datos is null ? (c.Error != null ? "Sin datos" : "Leyendo…") : "Sin equipos con agentes";
            l.Texto(msg, fLbl, p.Tenue, x + pad, (alto - fLbl.Height) / 2);
            return new Size(x + pad + l.Ancho(msg, fLbl) + pad, alto);
        }

        int wCaja = pad + wLey + mostrar.Sum(i => hueco + anchos[i]) + pad;
        if (l.Pinta) l.RedondeadoConBorde(p.CapBg, p.CapBd, new Rectangle(x, capY, wCaja, capH), l.S(7));
        l.FondoTexto = p.CapBg;
        int hBot = Math.Max(fVal.Height, fLbl.Height);
        int sob = capH - fNom.Height - hBot;
        int gapY = Math.Clamp(sob / 3, 1, 4);
        int yTop = capY + Math.Max(2, (capH - fNom.Height - gapY - hBot) / 2);
        int yBot = yTop + fNom.Height + gapY;
        int yMidTop = yTop + fNom.Height / 2;
        int yMidBot = yBot + hBot / 2;
        int yBaseTop = l.BaseEnCentro(fNom, yMidTop);
        int yBaseBot = l.BaseEnCentro(fVal, yMidBot);
        int xc = x + pad;
        l.Texto(titLey, fMicro, p.Tenue, xc, l.YEnBase(fMicro, yBaseTop));
        int xl = xc;
        foreach (var (t, col) in leyenda)
        {
            l.Texto(t, fLbl, col, xl, l.YEnBase(fLbl, yBaseBot));
            xl += l.Ancho(t, fLbl);
        }
        xc += wLey;
        foreach (int i in mostrar)
        {
            var it = eqs[i];
            xc += hueco;
            if (l.Pinta)
                l.Linea(Formato.Atenuar(p.Tenue, p.CapBg, 0.3), xc - hueco / 2, capY + l.S(6), xc - hueco / 2, capY + capH - l.S(6));
            int d = l.S(6);
            bool prob = it.Sev >= Severidad.Atencion;
            Color dot = !it.Online ? Formato.Gris : prob ? p.Sev(it.Sev) : p.Verde;
            Color colNom = !it.Online ? p.Tenue : (it.Problema != null ? p.Sev(it.Sev) : p.Txt);
            l.Punto(dot, xc, yMidTop - d / 2, d);
            string nomC = Formato.Corto(it.Q.Nombre, 12);
            l.Texto(nomC, fNom, colNom, xc + l.S(9), l.YEnBase(fNom, yBaseTop));
            if (ProcDe(it) is string pr)
                l.Texto(pr, fMicro, p.Tenue, xc + l.S(9) + l.Ancho(nomC, fNom) + l.S(4), l.YEnBase(fMicro, yBaseTop));
            int xb = xc;
            foreach (var (t, f, col) in cols[i])
            {
                l.Texto(t, f, col, xb, l.YEnBase(f, yBaseBot));
                xb += l.Ancho(t, f);
            }
            xc += anchos[i];
        }
        x += wCaja;
        l.FondoTexto = p.Fondo;
        if (mostrar.Count < eqs.Count)
            x += gap + PiezasBarra.Chip(l, p, $"+{eqs.Count - mostrar.Count}", fNom, p.Tenue, null, x + gap, capY, capH);
        return new Size(x + l.S(4), alto);
    }

    static List<(string t, Font f, Color col)> Columna(InfoEquipo it, ContextoResumen c, Paleta p, Font fVal, Font fLbl)
    {
        var l = new List<(string, Font, Color)>();
        if (!it.Online) { l.Add(("Desc.", fLbl, Formato.Gris)); return l; }
        if (it.SshFallo) { l.Add(("Sin SSH", fLbl, p.Sev(Severidad.Atencion))); return l; }
        if (!it.EsAgente)
        {
            string det = it.Problema is string pr ? pr + (it.ProblemasExtra > 0 ? $" +{it.ProblemasExtra}" : "") : it.RecursosTexto ?? "OK";
            Color dc = it.Problema != null ? p.Sev(it.Sev) : p.Tenue;
            foreach (var (t, f) in PiezasBarra.Partir(det, fLbl, fVal)) l.Add((t, f, dc));
            return l;
        }
        void Add(CuotaDom? d, bool activo)
        {
            if (!activo) return;
            if (l.Count > 0) l.Add((" · ", fLbl, p.Tenue));
            string? t = d is { } v ? Formato.Cifra(v, c.Contenido.DatosAntiguos, conCinco: false) : null;
            l.Add((t ?? "—", fVal, d is { } v2 && t != null ? Formato.ColorCifra(v2, p.Clara, p.CapBg) : p.Tenue));
        }
        Add(it.Cl, c.Contenido.Claude);
        Add(it.Cx, c.Contenido.Codex);
        if (it.AgyTexto is string agyTxt)
        {
            if (l.Count > 0) l.Add((" · ", fLbl, p.Tenue));
            l.Add((agyTxt, fVal, it.AgyActivas > 0 ? p.Antigravity : p.Tenue));
        }
        if (l.Count == 0) l.Add(("—", fLbl, p.Tenue));
        return l;
    }
}
