namespace PanelEquipos;

/// Piezas comunes a los estilos compactos de la barra.
internal static class PiezasBarra
{
    public static (int alto, int capH, int capY) Alturas(Lienzo l, ContextoResumen c)
    {
        int alto = c.EnBarra ? (c.Alto > 0 ? c.Alto : l.S(46)) : l.S(48);
        int capH = c.EnBarra ? Math.Min(alto - l.S(2), l.S(43)) : alto - l.S(8);
        return (alto, capH, (alto - capH) / 2);
    }

    /// Cápsula de chip (aviso, antigüedad, +N): devuelve su ancho.
    public static int Chip(Lienzo l, Paleta p, string t, Font f, Color tinta, Color? acento, int x, int capY, int capH)
    {
        int pad = l.S(9);
        int w = pad + l.Ancho(t, f) + pad;
        Color bg = acento is { } ac ? Formato.Atenuar(ac, p.Fondo, p.Clara ? 0.16 : 0.20) : p.CapBg;
        Color bd = acento is { } ac2 ? Formato.Atenuar(ac2, p.Fondo, 0.55) : p.CapBd;
        if (l.Pinta)
        {
            l.RedondeadoConBorde(bg, bd, new Rectangle(x, capY, w, capH), l.S(7));
            l.FondoTexto = bg;
            l.Texto(t, f, tinta, x + pad, capY + (capH - f.Height) / 2);
            l.FondoTexto = p.Fondo;
        }
        return w;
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
        var (alto, capH, capY) = PiezasBarra.Alturas(l, c);
        Font fLbl = l.F("b1lbl"), fVal = l.F("b1val"), fTag = l.F("b1tag");
        l.FondoTexto = p.Fondo;
        int x = l.S(4);

        if (SeleccionResumen.MarcaAntiguedad(c) is string viejo)
            x += PiezasBarra.Chip(l, p, viejo, fTag, p.Ambar, p.Ambar, x, capY, capH) + l.S(6);

        var eqs = SeleccionResumen.Equipos(c);
        var segs = new List<(string t, Font f, Color col)>();
        void Add(string et, Color col, CuotaDom? d)
        {
            if (d is not { } v || Formato.Cifra(v, c.Contenido.DatosAntiguos) is not string cifra) return;
            if (segs.Count > 0) segs.Add(("  ", fLbl, p.Tenue));
            segs.Add((et + " ", fLbl, col));
            segs.Add((cifra, fVal, Formato.ColorCifra(v, p.Clara, p.CapBg)));
        }
        if (c.Contenido.Claude) Add("Claude", p.Claude, PiezasBarra.PeorDeFlota(eqs.Select(z => z.Cl)));
        if (c.Contenido.Codex) Add("Codex", p.Codex, PiezasBarra.PeorDeFlota(eqs.Select(z => z.Cx)));
        if (segs.Count == 0) segs.Add((c.Datos is null ? (c.Error != null ? "Sin datos" : "Leyendo…") : "Sin cuotas", fLbl, p.Tenue));

        int n = c.Avisos.Cuenta;
        string av = n > 0 ? PanelEquipos.Texto.Plural(n, "aviso", "avisos") : "sin avisos";
        Color avCol = n > 0 ? p.Sev(c.Avisos.Maxima) : p.Tenue;
        int pad = l.S(10), d = l.S(7);
        int wSegs = segs.Sum(z => l.Ancho(z.t, z.f));
        int wSep = l.S(18);
        int w = pad + d + l.S(8) + wSegs + wSep + l.Ancho(av, fTag) + pad;
        Color bg = n > 0 ? Formato.Atenuar(avCol, p.Fondo, p.Clara ? 0.12 : 0.15) : p.CapBg;
        Color bd = n > 0 ? Formato.Atenuar(avCol, p.Fondo, 0.5) : p.CapBd;
        if (l.Pinta)
        {
            l.RedondeadoConBorde(bg, bd, new Rectangle(x, capY, w, capH), l.S(7));
            if (n > 0) l.Redondeado(avCol, new Rectangle(x, capY + l.S(3), l.S(3), capH - l.S(6)), l.S(2));
        }
        l.FondoTexto = bg;
        int yMid = capY + capH / 2;
        l.Punto(n > 0 ? avCol : p.Verde, x + pad, yMid - d / 2, d);
        int xc = x + pad + d + l.S(8);
        foreach (var (t, f, col) in segs)
        {
            l.Texto(t, f, col, xc, yMid - f.Height / 2);
            xc += l.Ancho(t, f);
        }
        l.Linea(Formato.Atenuar(p.Tenue, bg, 0.4), xc + wSep / 2, capY + l.S(8), xc + wSep / 2, capY + capH - l.S(8));
        xc += wSep;
        l.Texto(av, fTag, avCol, xc, yMid - fTag.Height / 2);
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
        var (alto, capH, capY) = PiezasBarra.Alturas(l, c);
        Font fNom = l.F("b2tag"), fVal = l.F("b2val"), fLbl = l.F("b2lbl");
        int max = c.AnchoMaximo > 0 ? c.AnchoMaximo : int.MaxValue;
        int gap = l.S(6), pad = l.S(10), hueco = l.S(14);
        l.FondoTexto = p.Fondo;

        var eqs = SeleccionResumen.Equipos(c);
        var med = l.Medidor();

        int ChipsAncho(Lienzo lz, int x0)
        {
            int x1 = x0;
            if (SeleccionResumen.MarcaAntiguedad(c) is string viejo)
                x1 += PiezasBarra.Chip(lz, p, viejo, fNom, p.Ambar, p.Ambar, x1, capY, capH) + gap;
            if (c.Avisos.Cuenta > 0)
            {
                Color ac = p.Sev(c.Avisos.Maxima);
                x1 += PiezasBarra.Chip(lz, p, $"⚠ {c.Avisos.Cuenta}", fNom, ac, ac, x1, capY, capH) + gap;
            }
            return x1;
        }

        // Contenido de cada columna.
        var cols = eqs.Select(it => Columna(it, c, p, fVal, fLbl)).ToList();
        int AnchoCol(Lienzo lz, InfoEquipo it, List<(string t, Font f, Color col)> abajo) =>
            Math.Max(l.S(9) + lz.Ancho(Formato.Corto(it.Q.Nombre, 12), fNom), abajo.Sum(z => lz.Ancho(z.t, z.f)));

        // Leyenda de la fila de cuotas: «Cl · Cx» con los colores de cada servicio.
        var leyenda = new List<(string t, Color col)>();
        if (c.Contenido.Claude) leyenda.Add(("Cl", p.Claude));
        if (c.Contenido.Claude && c.Contenido.Codex) leyenda.Add((" · ", p.Tenue));
        if (c.Contenido.Codex) leyenda.Add(("Cx", p.Codex));
        int wLey = leyenda.Sum(z => med.Ancho(z.t, fLbl)) + l.S(2);

        int x0 = l.S(4);
        int xChips = ChipsAncho(med, x0);
        var anchos = eqs.Select((it, i) => AnchoCol(med, it, cols[i])).ToList();
        int visibles = eqs.Count;
        int Total(int k) => xChips + pad + wLey + anchos.Take(k).Sum(w => hueco + w) + pad
                            + (k < eqs.Count ? gap + PiezasBarra.Chip(med, p, $"+{eqs.Count - k}", fNom, p.Tenue, null, 0, capY, capH) : 0) + l.S(4);
        while (visibles > 0 && Total(visibles) > max) visibles--;

        int x = ChipsAncho(l, x0);
        if (eqs.Count == 0)
        {
            string msg = c.Datos is null ? (c.Error != null ? "Sin datos" : "Leyendo…") : "Sin equipos con agentes";
            l.Texto(msg, fLbl, p.Tenue, x + pad, (alto - fLbl.Height) / 2);
            return new Size(x + pad + l.Ancho(msg, fLbl) + pad, alto);
        }

        int wCaja = pad + wLey + anchos.Take(visibles).Sum(w => hueco + w) + pad;
        if (l.Pinta) l.RedondeadoConBorde(p.CapBg, p.CapBd, new Rectangle(x, capY, wCaja, capH), l.S(7));
        l.FondoTexto = p.CapBg;
        int yTop = capY + l.S(3), yBot = capY + capH - fVal.Height - l.S(3);
        int xc = x + pad;
        int xl = xc;
        foreach (var (t, col) in leyenda)
        {
            l.Texto(t, fLbl, col, xl, yBot + (fVal.Height - fLbl.Height) / 2);
            xl += l.Ancho(t, fLbl);
        }
        xc += wLey;
        for (int i = 0; i < visibles; i++)
        {
            var it = eqs[i];
            xc += hueco;
            if (l.Pinta)
                l.Linea(Formato.Atenuar(p.Tenue, p.CapBg, 0.3), xc - hueco / 2, capY + l.S(6), xc - hueco / 2, capY + capH - l.S(6));
            int d = l.S(6);
            Color dot = !it.Online ? Formato.Gris : it.Sev >= Severidad.Atencion ? p.Sev(it.Sev) : p.Verde;
            l.Punto(dot, xc, yTop + (fNom.Height - d) / 2, d);
            l.Texto(Formato.Corto(it.Q.Nombre, 12), fNom, it.Online ? p.Txt : p.Tenue, xc + l.S(9), yTop);
            int xb = xc;
            foreach (var (t, f, col) in cols[i])
            {
                l.Texto(t, f, col, xb, yBot + (fVal.Height - f.Height) / 2);
                xb += l.Ancho(t, f);
            }
            xc += anchos[i];
        }
        x += wCaja;
        l.FondoTexto = p.Fondo;
        if (visibles < eqs.Count)
            x += gap + PiezasBarra.Chip(l, p, $"+{eqs.Count - visibles}", fNom, p.Tenue, null, x + gap, capY, capH);
        return new Size(x + l.S(4), alto);
    }

    static List<(string t, Font f, Color col)> Columna(InfoEquipo it, ContextoResumen c, Paleta p, Font fVal, Font fLbl)
    {
        var l = new List<(string, Font, Color)>();
        if (!it.Online) { l.Add(("desc.", fLbl, Formato.Gris)); return l; }
        if (it.SshFallo) { l.Add(("sin SSH", fLbl, p.Sev(Severidad.Atencion))); return l; }
        if (!it.EsAgente)
        {
            l.Add((it.Problema ?? it.RecursosTexto ?? "OK", fLbl, it.Problema != null ? p.Sev(it.Sev) : p.Tenue));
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
        if (l.Count == 0) l.Add(("—", fLbl, p.Tenue));
        return l;
    }
}
