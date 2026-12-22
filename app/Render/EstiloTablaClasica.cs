namespace PanelEquipos;

/// Tabla clásica (diseño original de la v1, 1d997d6): una columna por equipo y
/// filas Claude / Codex / Sistema con las cifras alineadas y la cuenta atrás
/// en la esquina. Ahora con la cuota que manda (incluida la de 5 h), «~» para
/// datos antiguos, «↺» para reinicios cumplidos y el recuento de avisos.
internal sealed class EstiloTablaClasica : IEstiloResumen
{
    public Size Componer(Lienzo l, ContextoResumen c)
    {
        var p = Paleta.Para(false, false);
        var cn = c.Contenido;
        int padX = l.S(12), padY = l.S(7), hueco = l.S(16), fila = l.S(3), sep = l.S(5);
        Font fN = l.F("peq"), fV = l.F("num"), fE = l.F("etiqueta"), fB = l.F("peq");
        int hN = fN.Height, hV = fV.Height;
        l.FondoTexto = p.Fondo;

        var eqs = SeleccionResumen.Equipos(c);
        var filas = new List<(string id, string et, Color col)>();
        if (cn.Claude) filas.Add(("claude", "Claude", p.Claude));
        if (cn.Codex) filas.Add(("codex", "Codex", p.Codex));
        if (cn.Antigravity && cn.Sesiones && eqs.Any(it => it.Q.TieneAntigravity || it.AgyTotal > 0))
            filas.Add(("agy", "AGY", p.Antigravity));
        if (cn.Recursos != ModoRecursos.Nunca || filas.Count == 0) filas.Add(("sistema", "Sistema", p.Tenue));

        if (eqs.Count == 0)
        {
            string t = c.Datos is null ? (c.Error != null ? "Sin datos" : "Leyendo…") : "Sin equipos con agentes";
            Font fm = l.F("normal");
            l.Texto(t, fm, c.Datos is null && c.Error != null ? Formato.Rojo : p.Tenue, padX, padY);
            return new Size(padX + l.Ancho(t, fm) + padX, padY + fm.Height + padY);
        }

        int y0 = padY + hN + l.S(2);
        int[] ys = Enumerable.Range(0, filas.Count).Select(k => y0 + k * (hV + fila)).ToArray();
        int alto = y0 + filas.Count * hV + (filas.Count - 1) * fila + padY;

        // Columna de etiquetas, con la cuenta atrás y «usado» en la esquina libre.
        int x = padX;
        string cuenta = cn.CuentaAtras ? SeleccionResumen.CuentaAtras(c) : "";
        string esquina = (cn.Claude || cn.Codex)
            ? (cuenta.Length > 0 ? $"{cuenta} · usado" : "% usado")
            : cuenta;
        int anchoEt = Math.Max(filas.Max(z => l.Ancho(z.et, fE)), l.Ancho(esquina, fN));
        l.Texto(esquina, fN, Formato.Gris, x, padY);
        for (int k = 0; k < filas.Count; k++)
            l.Texto(filas[k].et, fE, filas[k].col, x, l.YEnBase(fE, l.BaseEnCentro(fV, ys[k] + hV / 2)));
        x += anchoEt + hueco;

        foreach (var it in eqs)
        {
            var q = it.Q;
            var ses = Analisis.SesionesVivas(q, c.Datos, c.Ahora, c.Umbrales.DatosViejosSeg);
            var cifras = new List<(string t, Color col, Font f)>();
            var insignias = new List<List<(string t, Color col)>>();
            foreach (var (id, _, colSvc) in filas)
            {
                switch (id)
                {
                    case "claude":
                        cifras.Add(Cifra(it.Cl, cn, fV));
                        insignias.Add(Insignias(cn, ses?.Claude ?? 0, ses?.ClaudeActivas ?? 0, ses?.ClaudeAgentes ?? 0, colSvc));
                        break;
                    case "codex":
                        cifras.Add(Cifra(it.Cx, cn, fV));
                        insignias.Add(Insignias(cn, ses?.Codex ?? 0, ses?.CodexActivas ?? 0, ses?.CodexAgentes ?? 0, colSvc));
                        break;
                    case "agy":
                    {
                        bool tiene = q.TieneAntigravity || (ses?.Agy ?? 0) > 0;
                        bool actOk = q.Antigravity?.Actividad != false;
                        string tAgy = !tiene || ses is null ? "—" : actOk ? $"{ses.AgyActivas}/{ses.Agy}" : $"—/{ses.Agy}";
                        Color cAgy = !tiene || ses is null ? Formato.Gris : actOk && ses.AgyActivas > 0 ? p.Antigravity : p.Tenue;
                        cifras.Add((tAgy, cAgy, fV));
                        var ins = new List<(string t, Color col)>();
                        if (cn.Subagentes && actOk && (ses?.AgyAgentes ?? 0) > 0) ins.Add(($"+{ses!.AgyAgentes}", colSvc));
                        insignias.Add(ins);
                        break;
                    }
                    default:
                        cifras.Add(Sistema(it, p, fN));
                        insignias.Add(new());
                        break;
                }
            }

            int wCifra = 0, wIns = 0, wSis = 0;
            for (int k = 0; k < filas.Count; k++)
            {
                if (filas[k].id == "sistema") { wSis = l.Ancho(cifras[k].t, cifras[k].f); continue; }
                wCifra = Math.Max(wCifra, l.Ancho(cifras[k].t, cifras[k].f));
                wIns = Math.Max(wIns, insignias[k].Count == 0 ? 0 : sep + insignias[k].Sum(z => l.Ancho(z.t, fB)));
            }
            string nombre = Formato.Corto(q.Nombre, 14);
            // «midiendo» y procesos discretos delante del nombre (la columna se alinea a la derecha).
            string proc = cn.Sesiones && it.Online && it.Procesos > 0 ? $" · {it.Procesos}p" : "";
            string mide = it.Midiendo ? "midiendo · " : "";
            int w = Math.Max(Math.Max(wCifra + wIns, wSis), l.Ancho(mide, fN) + l.Ancho(nombre, fN) + l.Ancho(proc, fN));

            Color colNombre = !it.Online ? Formato.Gris : it.Sev >= Severidad.Atencion ? p.Sev(it.Sev) : p.Tenue;
            int wProc = l.Ancho(proc, fN);
            if (proc.Length > 0) l.Texto(proc, fN, Formato.Gris, x + w, padY, derecha: true);
            l.Texto(nombre, fN, colNombre, x + w - wProc, padY, derecha: true);
            if (mide.Length > 0) l.Texto(mide, fN, Formato.Gris, x + w - wProc - l.Ancho(nombre, fN), padY, derecha: true);
            int xCifra = x + w - wIns;   // cifras alineadas; contadores a su derecha
            for (int k = 0; k < filas.Count; k++)
            {
                var (t, col, f) = cifras[k];
                int yBase = l.BaseEnCentro(fV, ys[k] + hV / 2);
                if (filas[k].id == "sistema")
                {
                    l.Texto(t, f, col, x + w, l.YEnBase(f, yBase), derecha: true);
                    continue;
                }
                l.Texto(t, f, col, xCifra, l.YEnBase(f, yBase), derecha: true);
                int xb = xCifra + sep;
                foreach (var (bt, bc) in insignias[k])
                {
                    l.Texto(bt, fB, bc, xb, l.YEnBase(fB, yBase));
                    xb += l.Ancho(bt, fB);
                }
            }
            x += w + hueco;
        }

        // Columna final: actividad de flota, avisos y antigüedad de los datos.
        var finales = new List<(string t, Color col)>();
        var flota = SeleccionResumen.ResumenFlota(eqs);
        if (cn.Sesiones && SeleccionResumen.TextoFlota(flota.activas, flota.agentes, flota.procesos, compacto: false) is string tf)
            finales.Add((tf, flota.activas > 0 ? p.Verde : p.Tenue));
        if (c.Avisos.Cuenta > 0) finales.Add(($"⚠ {PanelEquipos.Texto.Plural(c.Avisos.Cuenta, "aviso", "avisos")}", p.Sev(c.Avisos.Maxima)));
        if (SeleccionResumen.MarcaAntiguedad(c) is string viejo) finales.Add((viejo, p.Ambar));
        if (c.Error != null && c.Datos != null) finales.Add(("sin conexión", Formato.Rojo));
        if (finales.Count > 0)
        {
            int wf = finales.Max(z => l.Ancho(z.t, fN));
            int pasoF = hV + fila;
            for (int k = 0; k < finales.Count; k++)
            {
                int yk = k == 0 ? padY : (k - 1 < ys.Length ? ys[k - 1] : y0 + (k - 1) * pasoF) + (hV - fN.Height) / 2;
                l.Texto(finales[k].t, fN, finales[k].col, x, yk);
                alto = Math.Max(alto, yk + fN.Height + padY);
            }
            x += wf + hueco;
        }
        return new Size(x - hueco + padX, alto);
    }

    static (string, Color, Font) Cifra(CuotaDom? d, Contenido cn, Font f)
    {
        if (d is not { } v) return ("—", Formato.Gris, f);
        string? t = Formato.Cifra(v, cn.DatosAntiguos);
        return t is null ? ("—", Formato.Gris, f) : (t, Formato.ColorCifra(v, false, Formato.Fondo), f);
    }

    static (string, Color, Font) Sistema(InfoEquipo it, Paleta p, Font f)
    {
        if (!it.Online) return ("desconectado", Formato.Gris, f);
        if (it.SshFallo) return ("sin SSH", Formato.Naranja, f);
        if (it.Problema is string pr) return (pr + (it.ProblemasExtra > 0 ? $" +{it.ProblemasExtra}" : ""), p.Sev(it.Sev ?? Severidad.Atencion), f);
        if (it.Q.Recursos is null) return (it.Q.TieneAgentes ? "—" : "conectado", Formato.Gris, f);
        if (it.RecursosTexto is string rt) return (rt, p.Tenue, f);
        return ("OK", Formato.Verde, f);
    }

    /// «×2» (blanco si alguna sesión trabaja, gris si todas esperan) y «+3»
    /// subagentes trabajando, en el color del servicio.
    static List<(string, Color)> Insignias(Contenido cn, int sesiones, int activas, int agentes, Color servicio)
    {
        var l = new List<(string, Color)>();
        if (cn.Sesiones && sesiones > 0) l.Add(($"×{sesiones}", activas > 0 ? Formato.Texto : Formato.Gris));
        if (cn.Subagentes && agentes > 0) l.Add(((l.Count > 0 ? " " : "") + $"+{agentes}", servicio));
        return l;
    }
}
