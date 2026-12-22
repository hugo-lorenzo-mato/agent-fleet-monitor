namespace PanelEquipos;

/// Cápsulas por equipo (barra de Windows y tira flotante). Disposiciones:
/// 1 fila grande, 2 filas o compacta; en Automático se elige la mayor que cabe.
/// Si ni la compacta cabe en el ancho maximo, se recorta con «+N equipos» para
/// no pisar nunca los iconos centrados de la barra.
internal sealed class EstiloCapsulas : IEstiloResumen
{
    sealed class M
    {
        public required Paleta P;
        public required DisposicionBarra Disp;
        public required Font Nom, Lbl, Val, Tag;
        public int Alto, CapH, CapY, Gap, PadX, PadM, Radio;
        public bool Una => Disp == DisposicionBarra.UnaFila;
        public bool Comp => Disp == DisposicionBarra.Compacta;
    }

    static M Medidas(Lienzo l, ContextoResumen c, Paleta p, DisposicionBarra d)
    {
        bool una = d == DisposicionBarra.UnaFila;
        var m = new M
        {
            P = p, Disp = d,
            Nom = l.F(una ? "b1nom" : "b2nom"), Lbl = l.F(una ? "b1lbl" : "b2lbl"),
            Val = l.F(una ? "b1val" : "b2val"), Tag = l.F(una ? "b1tag" : "b2tag"),
        };
        if (c.EnBarra)
        {
            m.Alto = c.Alto > 0 ? c.Alto : l.S(46);
            m.CapH = una ? Math.Min(m.Alto - l.S(4), l.S(38)) : Math.Min(m.Alto - l.S(4), l.S(42));
            (m.Gap, m.PadX, m.PadM) = (l.S(6), l.S(una ? 10 : 9), l.S(4));
        }
        else
        {
            int hDos = Math.Max(m.Nom.Height, m.Tag.Height + l.S(2)) + Math.Max(m.Lbl.Height, m.Val.Height);
            m.Alto = una
                ? Math.Max(l.S(42), Math.Max(m.Nom.Height, m.Tag.Height + l.S(4)) + l.S(16))
                : Math.Max(l.S(52), hDos + l.S(20));
            m.CapH = m.Alto - l.S(8);
            (m.Gap, m.PadX, m.PadM) = (l.S(8), l.S(11), l.S(6));
        }
        m.CapY = (m.Alto - m.CapH) / 2;
        m.Radio = l.S(7);
        return m;
    }

    /// En la barra de 46 px con 2 filas y tamaño Grande, ajusta suavemente la
    /// escala del lienzo para que ambas filas respiren dentro de CapH sin tocar el borde.
    static Lienzo AjustarEscalaDosFilas(Lienzo l, ContextoResumen c, DisposicionBarra d)
    {
        if (!c.EnBarra || d == DisposicionBarra.UnaFila) return l;
        int alto = c.Alto > 0 ? c.Alto : l.S(46);
        int capH = Math.Min(alto - l.S(4), l.S(42));
        int hNecesario = Math.Max(l.F("b2nom").Height, l.F("b2tag").Height + 2) + Math.Max(l.F("b2lbl").Height, l.F("b2val").Height) + 6;
        if (hNecesario <= capH || hNecesario <= 0) return l;
        float factor = Math.Clamp((float)capH / hNecesario, 0.78f, 1f);
        return l.ConEscala(l.Escala * factor);
    }

    public Size Componer(Lienzo l, ContextoResumen c)
    {
        var p = Paleta.Para(c.EnBarra, c.Clara);
        var items = SeleccionResumen.Equipos(c);
        int max = c.AnchoMaximo > 0 ? c.AnchoMaximo : int.MaxValue;
        var orden = c.Disposicion == DisposicionBarra.Auto
            ? new[] { DisposicionBarra.UnaFila, DisposicionBarra.DosFilas, DisposicionBarra.Compacta }
            : new[] { c.Disposicion };

        (DisposicionBarra d, List<int> mostrar, bool flotaChip, bool leyenda) plan = (orden[^1], new List<int>(), false, false);
        bool hayCuotas = items.Any(it => it.Cl != null || it.Cx != null);
        var flota = SeleccionResumen.ResumenFlota(items);
        bool hayFlota = c.Contenido.Sesiones && (flota.activas > 0 || flota.agentes > 0 || flota.procesos > 0);
        foreach (var d in orden)
        {
            var med = AjustarEscalaDosFilas(l.Medidor(), c, d);
            var mm = Medidas(med, c, p, d);
            // Chips globales opcionales (flota «N trab.» y leyenda «% usado»): solo si caben
            // TODOS los equipos (nunca empujan un equipo a «+N»). Prioridad: flota > leyenda.
            if (hayFlota && hayCuotas)
            {
                var ambos = QueCabe(med, c, mm, items, max, flota, conFlota: true, conLeyenda: true);
                if (ambos.Count == items.Count) { plan = (d, ambos, true, true); break; }
            }
            if (hayFlota)
            {
                var conFl = QueCabe(med, c, mm, items, max, flota, conFlota: true, conLeyenda: false);
                if (conFl.Count == items.Count) { plan = (d, conFl, true, false); break; }
            }
            if (hayCuotas)
            {
                var conLey = QueCabe(med, c, mm, items, max, flota, conFlota: false, conLeyenda: true);
                if (conLey.Count == items.Count) { plan = (d, conLey, false, true); break; }
            }
            var v = QueCabe(med, c, mm, items, max, flota, conFlota: false, conLeyenda: false);
            plan = (d, v, false, false);
            if (v.Count == items.Count) break;
        }
        var lUso = AjustarEscalaDosFilas(l, c, plan.d);
        var m = Medidas(lUso, c, p, plan.d);
        int ancho = Pintar(lUso, c, m, items, plan.mostrar, flota, plan.flotaChip, plan.leyenda);
        return new Size(ancho, m.Alto);
    }

    /// Equipos que caben, con los que tienen avisos primero (ver PiezasBarra.Elegir).
    List<int> QueCabe(Lienzo med, ContextoResumen c, M m, List<InfoEquipo> items, int max,
        (int activas, int agentes, int procesos, int abiertas) flota, bool conFlota, bool conLeyenda)
    {
        int x = Chips(med, c, m, m.PadM, flota, conFlota, conLeyenda);
        var anchos = items.Select(it => Capsula(med, c, m, it, 0)).ToList();
        int Total(List<int> sel, int ocultos)
        {
            int total = x + sel.Sum(i => anchos[i] + m.Gap);
            if (ocultos > 0) total += Mas(med, m, ocultos, 0) + m.Gap;
            return total - m.Gap + m.PadM;
        }
        return PiezasBarra.Elegir(items, Total, max);
    }

    int Pintar(Lienzo l, ContextoResumen c, M m, List<InfoEquipo> items, List<int> mostrar,
        (int activas, int agentes, int procesos, int abiertas) flota, bool conFlota, bool conLeyenda)
    {
        var p = m.P;
        l.FondoTexto = p.Fondo;
        if (items.Count == 0)
        {
            int xc = Chips(l, c, m, m.PadM, flota, false, false);
            string msg = c.Datos is null ? (c.Error != null ? "Sin datos" : "Leyendo…") : "Sin equipos con agentes";
            Color col = c.Datos is null && c.Error != null ? p.Sev(Severidad.Critico) : p.Tenue;
            l.Texto(msg, m.Lbl, col, xc + m.PadX, l.YCentrado(m.Lbl, m.Alto / 2));
            return xc + m.PadX + l.Ancho(msg, m.Lbl) + m.PadX + m.PadM;
        }

        int x = Chips(l, c, m, m.PadM, flota, conFlota, conLeyenda);
        foreach (int i in mostrar)
            x += Capsula(l, c, m, items[i], x) + m.Gap;
        if (mostrar.Count < items.Count)
            x += Mas(l, m, items.Count - mostrar.Count, x) + m.Gap;
        return x - m.Gap + m.PadM;
    }

    /// Chips globales a la izquierda: antigüedad («⚠ hace 12 min»), avisos, actividad de flota y «% usado».
    static int Chips(Lienzo l, ContextoResumen c, M m, int x,
        (int activas, int agentes, int procesos, int abiertas) flota, bool conFlota, bool conLeyenda)
    {
        var p = m.P;
        if (SeleccionResumen.MarcaAntiguedad(c) is string viejo)
            x += Chip(l, m, viejo, p.Ambar, x) + m.Gap;
        int n = c.Avisos.Cuenta;
        if (n > 0)
        {
            string t = m.Comp ? $"{n}" : PanelEquipos.Texto.Plural(n, "aviso", "avisos");
            x += Chip(l, m, t, p.Sev(c.Avisos.Maxima), x, punto: true) + m.Gap;
        }
        if (conFlota && SeleccionResumen.TextoFlota(flota.activas, flota.agentes, flota.procesos, m.Comp) is string tf)
            x += ChipFlota(l, m, tf, flota.activas > 0 || flota.agentes > 0, x) + m.Gap;
        if (conLeyenda)
            x += LeyendaUsado(l, m, x) + m.Gap;
        return x;
    }

    static int ChipFlota(Lienzo l, M m, string t, bool activo, int x)
    {
        var p = m.P;
        int d = l.S(6), sep = activo ? d + l.S(5) : 0;
        int px = l.S(8);
        int w = px + sep + l.Ancho(t, m.Tag) + px;
        Color bg = activo ? Formato.Atenuar(p.Verde, p.CapBg, p.Clara ? 0.14 : 0.16) : p.CapBg;
        Color bd = activo ? Formato.Atenuar(p.Verde, p.CapBd, 0.45) : p.CapBd;
        if (l.Pinta)
        {
            l.RedondeadoConBorde(bg, bd, new Rectangle(x, m.CapY, w, m.CapH), m.Radio);
            l.FondoTexto = bg;
            if (activo) l.Punto(p.Verde, x + px, m.CapY + (m.CapH - d) / 2, d);
            l.Texto(t, m.Tag, activo ? p.Txt : p.Tenue, x + px + sep, l.YCentrado(m.Tag, m.CapY + m.CapH / 2));
            l.FondoTexto = p.Fondo;
        }
        return w;
    }

    static int LeyendaUsado(Lienzo l, M m, int x)
    {
        var p = m.P;
        const string t = "% usado";
        int px = l.S(7);
        int w = px + l.Ancho(t, m.Tag) + px;
        if (l.Pinta)
        {
            l.RedondeadoConBorde(p.CapBg, p.CapBd, new Rectangle(x, m.CapY, w, m.CapH), m.Radio);
            l.FondoTexto = p.CapBg;
            l.Texto(t, m.Tag, p.Tenue, x + px, l.YCentrado(m.Tag, m.CapY + m.CapH / 2));
            l.FondoTexto = p.Fondo;
        }
        return w;
    }

    static int Chip(Lienzo l, M m, string t, Color ac, int x, bool punto = false)
    {
        var p = m.P;
        int d = l.S(7), sep = punto ? d + l.S(4) : 0;
        int w = m.PadX + sep + l.Ancho(t, m.Tag) + m.PadX;
        Color bg = Formato.Atenuar(ac, p.Fondo, p.Clara ? 0.16 : 0.20);
        Color bd = Formato.Atenuar(ac, p.Fondo, 0.55);
        if (l.Pinta)
        {
            l.RedondeadoConBorde(bg, bd, new Rectangle(x, m.CapY, w, m.CapH), m.Radio);
            l.Redondeado(ac, new Rectangle(x, m.CapY + l.S(3), l.S(3), m.CapH - l.S(6)), l.S(2));
            l.FondoTexto = bg;
            if (punto) l.Punto(ac, x + m.PadX, m.CapY + (m.CapH - d) / 2, d);
            l.Texto(t, m.Tag, ac, x + m.PadX + sep, l.YCentrado(m.Tag, m.CapY + m.CapH / 2));
            l.FondoTexto = p.Fondo;
        }
        return w;
    }

    static int Mas(Lienzo l, M m, int n, int x)
    {
        var p = m.P;
        string t = n == 1 ? "+1 equipo" : $"+{n} equipos";
        int w = m.PadX + l.Ancho(t, m.Tag) + m.PadX;
        if (l.Pinta)
        {
            l.RedondeadoConBorde(p.CapBg, p.CapBd, new Rectangle(x, m.CapY, w, m.CapH), m.Radio);
            l.FondoTexto = p.CapBg;
            l.Texto(t, m.Tag, p.Tenue, x + m.PadX, l.YCentrado(m.Tag, m.CapY + m.CapH / 2));
            l.FondoTexto = p.Fondo;
        }
        return w;
    }

    static void Marco(Lienzo l, M m, Color bg, Color bd, Color? acento, int x, int w)
    {
        if (!l.Pinta) return;
        l.RedondeadoConBorde(bg, bd, new Rectangle(x, m.CapY, w, m.CapH), m.Radio);
        if (acento is { } ac) l.Redondeado(ac, new Rectangle(x, m.CapY + l.S(3), l.S(3), m.CapH - l.S(6)), l.S(2));
    }

    /// Insignia redondeada dentro de la cápsula; devuelve su ancho.
    static int Insignia(Lienzo l, M m, string t, Color tinta, Color fondo, int x, int yCentro, Color bgCapsula)
    {
        int w = l.Ancho(t, m.Tag) + l.S(12), h = l.Metrica(m.Tag).CapH + l.S(10);
        if (l.Pinta)
        {
            int y = yCentro - h / 2;
            l.Redondeado(fondo, new Rectangle(x, y, w, h), l.S(5));
            l.FondoTexto = fondo;
            l.Texto(t, m.Tag, tinta, x + l.S(6), l.YCentrado(m.Tag, y + h / 2));
            l.FondoTexto = bgCapsula;
        }
        return w;
    }

    /// Geometria comun de las 2 filas: la misma en todas las cápsulas (con insignia o
    /// sin ella, con agentes o sin ellos), para que nombres y cifras queden alineados.
    static (int yMidTop, int yBaseTop, int yBaseBot) Filas(Lienzo l, M m)
    {
        int bhBadge = l.Metrica(m.Tag).CapH + l.S(6);
        int hTop = Math.Max(m.Nom.Height, bhBadge);
        int hBot = Math.Max(m.Lbl.Height, m.Val.Height);
        var (yTop, yBot) = CentrarDosFilas(m.CapY, m.CapH, hTop, hBot);
        return (yTop + hTop / 2, l.BaseEnCentro(m.Nom, yTop + hTop / 2), l.BaseEnCentro(m.Val, yBot + hBot / 2));
    }

    /// Centra verticalmente una pila de 2 filas dentro de la cápsula.
    static (int yTop, int yBot) CentrarDosFilas(int capY, int capH, int hTop, int hBot)
    {
        int sobrante = capH - hTop - hBot;
        int gapY = Math.Clamp(sobrante / 3, 1, 5);
        int yTop = capY + Math.Max(1, (capH - hTop - gapY - hBot) / 2);
        return (yTop, yTop + hTop + gapY);
    }

    static int Capsula(Lienzo l, ContextoResumen c, M m, InfoEquipo it, int x)
    {
        var p = m.P;
        bool prob = it.Sev >= Severidad.Atencion;
        Color acento = prob ? p.Sev(it.Sev) : p.Sev(Severidad.Atencion);
        Color bg = !it.Online ? Formato.Atenuar(Formato.Gris, p.Fondo, 0.14)
                 : prob ? Formato.Atenuar(acento, p.Fondo, p.Clara ? 0.14 : 0.17) : p.CapBg;
        Color bd = !it.Online ? Formato.Atenuar(Formato.Gris, p.Fondo, 0.35)
                 : prob ? Formato.Atenuar(acento, p.Fondo, 0.52) : p.CapBd;
        Color dot = !it.Online ? Formato.Gris : prob ? acento : p.Verde;
        string nombre = Formato.Corto(it.Q.Nombre);
        int dd = l.S(m.Una ? 7 : 6), dsep = l.S(m.Una ? 11 : 10), sep = l.S(8);
        int capY = m.CapY, capH = m.CapH;
        int yMid = capY + capH / 2;

        // Caso 1: desconectado o SSH sin respuesta
        if (!it.Online || it.SshFallo)
        {
            string est = it.SshFallo ? "Sin SSH" : "Desconectado";
            Color estC = it.SshFallo ? p.Sev(Severidad.Atencion) : p.Tenue;
            int w;
            if (m.Una)
            {
                w = m.PadX + dsep + l.Ancho(nombre, m.Nom) + sep + l.Ancho(est, m.Tag) + m.PadX;
                Marco(l, m, bg, bd, prob ? acento : null, x, w);
                l.FondoTexto = bg;
                int yBase = l.BaseEnCentro(m.Nom, yMid);
                l.Punto(dot, x + m.PadX, yMid - dd / 2, dd);
                l.Texto(nombre, m.Nom, it.Online ? p.Txt : p.Tenue, x + m.PadX + dsep, l.YEnBase(m.Nom, yBase));
                l.Texto(est, m.Tag, estC, x + m.PadX + dsep + l.Ancho(nombre, m.Nom) + sep, l.YEnBase(m.Tag, yBase));
            }
            else
            {
                w = m.PadX + Math.Max(dsep + l.Ancho(nombre, m.Nom), l.Ancho(est, m.Lbl)) + m.PadX;
                Marco(l, m, bg, bd, prob ? acento : null, x, w);
                l.FondoTexto = bg;
                var (yMidTop, yBaseTop, yBaseBot) = Filas(l, m);
                l.Punto(dot, x + m.PadX, yMidTop - dd / 2, dd);
                l.Texto(nombre, m.Nom, it.Online ? p.Txt : p.Tenue, x + m.PadX + dsep, l.YEnBase(m.Nom, yBaseTop));
                l.Texto(est, m.Lbl, estC, x + m.PadX, l.YEnBase(m.Lbl, yBaseBot));
            }
            l.FondoTexto = p.Fondo;
            return w;
        }

        // Caso 2: equipo sin agentes (aviso de recursos o resumen de recursos)
        if (!it.EsAgente)
        {
            string det = it.Problema is string pr ? pr + (it.ProblemasExtra > 0 && !m.Comp ? $" +{it.ProblemasExtra}" : "")
                       : it.RecursosTexto ?? "OK";
            Color dc = prob ? acento : p.Tenue;
            string? mide2 = it.Midiendo && !m.Comp ? "midiendo" : null;
            int wM = mide2 is null ? 0 : sep + l.Ancho(mide2, m.Tag);
            int w;
            if (m.Una)
            {
                var partes = PiezasBarra.Partir(det, m.Lbl, m.Val);
                w = m.PadX + dsep + l.Ancho(nombre, m.Nom) + wM + sep + partes.Sum(z => l.Ancho(z.t, z.f)) + m.PadX;
                Marco(l, m, bg, bd, prob ? acento : null, x, w);
                l.FondoTexto = bg;
                int yBase = l.BaseEnCentro(m.Nom, yMid);
                l.Punto(dot, x + m.PadX, yMid - dd / 2, dd);
                l.Texto(nombre, m.Nom, prob ? acento : p.Txt, x + m.PadX + dsep, l.YEnBase(m.Nom, yBase));
                if (mide2 != null) l.Texto(mide2, m.Tag, p.Tenue, x + m.PadX + dsep + l.Ancho(nombre, m.Nom) + sep, l.YEnBase(m.Tag, yBase));
                int xd = x + m.PadX + dsep + l.Ancho(nombre, m.Nom) + wM + sep;
                foreach (var (t, f) in partes) { l.Texto(t, f, dc, xd, l.YEnBase(f, yBase)); xd += l.Ancho(t, f); }
            }
            else
            {
                var partes = PiezasBarra.Partir(det, m.Lbl, m.Val);
                w = m.PadX + Math.Max(dsep + l.Ancho(nombre, m.Nom) + wM, partes.Sum(z => l.Ancho(z.t, z.f))) + m.PadX;
                Marco(l, m, bg, bd, prob ? acento : null, x, w);
                l.FondoTexto = bg;
                var (yMidTop, yBaseTop, yBaseBot) = Filas(l, m);
                l.Punto(dot, x + m.PadX, yMidTop - dd / 2, dd);
                l.Texto(nombre, m.Nom, prob ? acento : p.Txt, x + m.PadX + dsep, l.YEnBase(m.Nom, yBaseTop));
                if (mide2 != null)
                    l.Texto(mide2, m.Tag, p.Tenue, x + m.PadX + dsep + l.Ancho(nombre, m.Nom) + sep, l.YEnBase(m.Tag, yBaseTop));
                int xd = x + m.PadX;
                foreach (var (t, f) in partes) { l.Texto(t, f, dc, xd, l.YEnBase(f, yBaseBot)); xd += l.Ancho(t, f); }
            }
            l.FondoTexto = p.Fondo;
            return w;
        }

        // Caso 3: equipo con agentes conectado
        string? mide = it.Midiendo && !m.Comp ? "midiendo" : null;
        string? procTxt = c.Contenido.Sesiones && it.Procesos > 0 ? $"{it.Procesos}p" : null;
        var segs = new List<(string t, Font f, Color c)>();
        void Add(string etiqueta, string corta, Color lc, CuotaDom? d)
        {
            if (d is not { } v) return;
            string? cifra = Formato.Cifra(v, c.Contenido.DatosAntiguos);
            if (cifra is null) return;
            if (segs.Count > 0) segs.Add((m.Comp ? " " : "  ", m.Lbl, Formato.Atenuar(p.Tenue, bg, 0.55)));
            segs.Add(((m.Comp ? corta : etiqueta) + " ", m.Lbl, lc));
            segs.Add((cifra, m.Val, Formato.ColorCifra(v, p.Clara, bg)));
        }
        Add("Claude", "Cl", p.Claude, it.Cl);
        Add("Codex", "Cx", p.Codex, it.Cx);
        if (c.Contenido.Antigravity && (it.AgyTotal > 0 || (it.Q.TieneAntigravity && it.Cl is null && it.Cx is null)))
        {
            if (segs.Count > 0) segs.Add((m.Comp ? " " : "  ", m.Lbl, Formato.Atenuar(p.Tenue, bg, 0.55)));
            segs.Add(("AGY ", m.Lbl, p.Antigravity));
            segs.Add(($"{it.AgyActivas}/{it.AgyTotal}", m.Val, it.AgyActivas > 0 ? p.Txt : p.Tenue));
        }
        if (segs.Count == 0) segs.Add(("—", m.Lbl, p.Tenue));

        string? modTxt = it.ModeloAviso is { } mod ? $"{mod.Etiqueta} {(mod.Viejo ? "~" : "")}{mod.UsadoRedondeado}%" : null;
        string? probTxt = it.Problema is string pt ? pt + (!m.Comp && it.ProblemasExtra > 0 ? $" +{it.ProblemasExtra}" : "")
                        : modTxt ?? it.RecursosTexto;
        bool probEsAviso = it.Problema != null || modTxt != null;
        Color modCol = it.ModeloAviso is { } mod2 ? Formato.ColorCifra(mod2, p.Clara, bg) : acento;
        Color probFg = it.Problema != null ? acento : modTxt != null ? modCol : p.Tenue;
        Color probBg = probEsAviso ? Formato.Atenuar(it.Problema != null ? acento : modCol, bg, p.Clara ? 0.18 : 0.24) : Formato.Atenuar(p.Txt, bg, 0.10);
        string? actTxt = it.Activas > 0
            ? (m.Comp ? $"{it.Activas}" : $"{it.Activas} trab.") + (it.Agentes > 0 ? $" +{it.Agentes}" : "")
            : it.Agentes > 0 ? $"+{it.Agentes} sub." : null;
        Color actBg = Formato.Atenuar(p.Txt, bg, 0.12);
        int gapProc = l.S(5);
        int wProc = procTxt is null ? 0 : gapProc + l.Ancho(procTxt, m.Tag);

        if (m.Una)
        {
            // ● Nombre 21p [RAM 91%]  Claude 45%  Codex 70%  AGY 1/2  [9 trab. +1]
            int wProb = probTxt is null ? 0 : sep + l.Ancho(probTxt, m.Tag) + l.S(12);
            int wQ = segs.Sum(z => l.Ancho(z.t, z.f));
            int wAct = actTxt is null ? 0 : sep + l.Ancho(actTxt, m.Tag) + l.S(12);
            int wMide = mide is null ? 0 : sep + l.Ancho(mide, m.Tag);
            int w = m.PadX + dsep + l.Ancho(nombre, m.Nom) + wProc + wMide + wProb + l.S(10) + wQ + wAct + m.PadX;
            Marco(l, m, bg, bd, prob ? acento : null, x, w);
            l.FondoTexto = bg;
            int yBase = l.BaseEnCentro(m.Nom, yMid);
            int xc = x + m.PadX;
            l.Punto(dot, xc, yMid - dd / 2, dd);
            xc += dsep;
            l.Texto(nombre, m.Nom, p.Txt, xc, l.YEnBase(m.Nom, yBase));
            xc += l.Ancho(nombre, m.Nom);
            if (procTxt != null) { l.Texto(procTxt, m.Tag, p.Tenue, xc + gapProc, l.YEnBase(m.Tag, yBase)); xc += wProc; }
            if (mide != null) { l.Texto(mide, m.Tag, p.Tenue, xc + sep, l.YEnBase(m.Tag, yBase)); xc += wMide; }
            if (probTxt != null) xc += sep + Insignia(l, m, probTxt, probFg, probBg, xc + sep, yMid, bg);
            xc += l.S(10);
            foreach (var (t, f, col) in segs)
            {
                l.Texto(t, f, col, xc, l.YEnBase(f, yBase));
                xc += l.Ancho(t, f);
            }
            if (actTxt != null) Insignia(l, m, actTxt, p.Txt, actBg, xc + sep, yMid, bg);
            l.FondoTexto = p.Fondo;
            return w;
        }
        else
        {
            // 2 filas o compacta: arriba nombre + procesos + insignia; abajo cuotas/AGY.
            string? arriba = probTxt ?? actTxt;
            bool arribaEsProb = probTxt != null;
            if (arribaEsProb && actTxt != null) segs.Add(($"  · {actTxt}", m.Tag, p.Txt));
            int wBadge = arriba is null ? 0 : l.Ancho(arriba, m.Tag) + l.S(10);
            int wMide = mide is null ? 0 : sep + l.Ancho(mide, m.Tag);
            int wTop = dsep + l.Ancho(nombre, m.Nom) + wProc + wMide + (wBadge > 0 ? sep + wBadge : 0);
            int wBot = segs.Sum(z => l.Ancho(z.t, z.f));
            int w = m.PadX + Math.Max(wTop, wBot) + m.PadX;
            Marco(l, m, bg, bd, prob ? acento : null, x, w);
            l.FondoTexto = bg;
            int bhBadge = l.Metrica(m.Tag).CapH + l.S(6);
            var (yMidTop, yBaseTop, yBaseBot) = Filas(l, m);
            l.Punto(dot, x + m.PadX, yMidTop - dd / 2, dd);
            int xTop = x + m.PadX + dsep;
            l.Texto(nombre, m.Nom, p.Txt, xTop, l.YEnBase(m.Nom, yBaseTop));
            xTop += l.Ancho(nombre, m.Nom);
            if (procTxt != null)
            {
                l.Texto(procTxt, m.Tag, p.Tenue, xTop + gapProc, l.YEnBase(m.Tag, yBaseTop));
                xTop += wProc;
            }
            if (mide != null)
                l.Texto(mide, m.Tag, p.Tenue, xTop + sep, l.YEnBase(m.Tag, yBaseTop));
            if (arriba != null && l.Pinta)
            {
                int bx = x + w - m.PadX - wBadge;
                int by = yMidTop - bhBadge / 2;
                var fondo = arribaEsProb ? probBg : actBg;
                l.Redondeado(fondo, new Rectangle(bx, by, wBadge, bhBadge), l.S(4));
                l.FondoTexto = fondo;
                l.Texto(arriba, m.Tag, arribaEsProb ? probFg : p.Txt, bx + l.S(5), l.YCentrado(m.Tag, by + bhBadge / 2));
                l.FondoTexto = bg;
            }
            int xb = x + m.PadX;
            foreach (var (t, f, col) in segs)
            {
                l.Texto(t, f, col, xb, l.YEnBase(f, yBaseBot));
                xb += l.Ancho(t, f);
            }
            l.FondoTexto = p.Fondo;
            return w;
        }
    }
}
