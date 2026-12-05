using System.Drawing.Drawing2D;

namespace PanelEquipos;

/// Tira de resumen siempre visible junto a la barra de tareas (Windows 11 no
/// admite controles dentro de la barra). Una pastilla por equipo con su cuota
/// de Claude y de Codex. Se arrastra a donde se quiera, tambien sobre la barra.
internal sealed class Resumen : Flotante
{
    public Estado? Datos { get; set; }
    public string? Error { get; set; }

    /// Cuenta atras hasta la proxima lectura (TickCount64) y si esta leyendo.
    public long? Proxima { get; set; }
    public bool Leyendo { get; set; }

    /// Clic sin arrastrar.
    public event Action? Pulsada;

    int _anchoCompuesto, _altoCompuesto;

    public Resumen()
    {
        Text = "Resumen de equipos";
        Arrastrable = true;
        Cursor = Cursors.Hand;
    }

    protected override void Pulsado(Point p) => Pulsada?.Invoke();

    /// Coloca la tira: en la posicion guardada o, si no hay, encima del reloj.
    public void Recolocar(Point? guardada)
    {
        var (w, h) = Medir();
        Point? origen = guardada ?? (Visible ? Location : null);
        var pantalla = Screen.FromPoint(origen ?? new Point(Screen.PrimaryScreen!.Bounds.Right - 1, Screen.PrimaryScreen.Bounds.Bottom - 1));
        var area = pantalla.WorkingArea;
        var total = pantalla.Bounds; // puede ir encima de la barra de tareas
        int x = origen?.X ?? area.Right - w - S(12);
        int y = origen?.Y ?? area.Bottom - h - S(8);
        x = Math.Clamp(x, total.Left, Math.Max(total.Left, total.Right - w));
        y = Math.Clamp(y, total.Top, Math.Max(total.Top, total.Bottom - h));
        Bounds = new Rectangle(x, y, w, h);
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
        g.Clear(Formato.Fondo);
        int w = Componer(g, out int h);
        if ((w != _anchoCompuesto || h != _altoCompuesto) && Visible) BeginInvoke(() => Recolocar(null));
    }

    public Bitmap Renderizar()
    {
        CreateControl();
        var (w, h) = Medir();
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Formato.Fondo);
        Componer(g, out _);
        return bmp;
    }

    /// Tabla: una columna por equipo conectado y tres filas (Claude, Codex,
    /// Sistema). Junto a cada cuota, en pequeno: "×N" sesiones abiertas (en
    /// blanco si alguna trabaja) y "+N" subagentes trabajando.
    int Componer(Graphics? g, out int alto)
    {
        int padX = S(12), padY = S(7), hueco = S(16), fila = S(3), sep = S(5);
        var eqs = (Datos?.Equipos ?? new()).Where(Analisis.EnLinea).ToList();
        Font fN = F("peq"), fV = F("num"), fE = F("etiqueta"), fB = F("peq");
        int hN = fN.Height, hV = fV.Height;
        alto = padY + hN + S(2) + 3 * hV + 2 * fila + padY;

        if (eqs.Count == 0)
        {
            alto = padY + F("normal").Height + padY;
            string t = Error != null ? "Sin datos" : "Leyendo…";
            Texto(g, t, F("normal"), Error != null ? Formato.Rojo : Formato.Tenue, padX, padY);
            return padX + Ancho(t, F("normal")) + padX;
        }

        int[] ys = { padY, padY + hN + S(2), padY + hN + S(2) + hV + fila, padY + hN + S(2) + 2 * (hV + fila) };
        var etiquetas = new (string, Color)[] { ("Claude", Formato.Claude), ("Codex", Formato.Codex), ("Sistema", Formato.Tenue) };
        int x = padX;
        int anchoEt = etiquetas.Max(z => Ancho(z.Item1, fE));
        // Esquina libre: segundos hasta la proxima lectura ("↻" mientras lee)
        string cuenta = Leyendo ? "↻" : Proxima is long px ? $"{Math.Max(0, (px - Environment.TickCount64 + 999) / 1000)} s" : "";
        Texto(g, cuenta, fN, Formato.Gris, x, ys[0]);
        for (int k = 0; k < 3; k++)
            Texto(g, etiquetas[k].Item1, fE, etiquetas[k].Item2, x, ys[k + 1] + (hV - fE.Height) / 2);
        x += anchoEt + hueco;

        foreach (var e in eqs)
        {
            var ses = e.Sesiones;
            var cl = Analisis.ClaudeMax(e.Claude);
            var cx = e.Codex?.Semanal?.Pct;
            var prob = Analisis.Problemas(e.Recursos);

            // Cifra principal de cada fila
            var cifras = new (string t, Color c, Font f)[]
            {
                cl is { } q ? (Formato.Cifra(q.pct, q.viejo), q.viejo ? Formato.Atenuar(Formato.PorPorcentaje(q.pct), Formato.Fondo, 0.55) : Formato.PorPorcentaje(q.pct), fV)
                            : ("—", Formato.Gris, fV),
                cx is double xx ? (Formato.Pct(xx), Formato.PorPorcentaje(xx), fV) : ("—", Formato.Gris, fV),
                e.Recursos is null ? (e.TieneDetalle ? "—" : "conectado", Formato.Gris, fN)
                    : prob.Count == 0 ? ("OK", Formato.Verde, fN)
                    : (prob[0].texto, Formato.PorPorcentaje(prob[0].gravedad), fN),
            };
            // Actividad: sesiones (×N) y subagentes trabajando (+N)
            var badges = new List<(string t, Color c)>[]
            {
                Badges(ses?.Claude ?? 0, ses?.ClaudeActivas ?? 0, ses?.ClaudeAgentes ?? 0, Formato.Claude),
                Badges(ses?.Codex ?? 0, ses?.CodexActivas ?? 0, ses?.CodexAgentes ?? 0, Formato.Codex),
                new(),
            };

            int wCifra = cifras.Take(2).Max(z => Ancho(z.t, z.f));
            int wBadge = badges.Max(b => b.Count == 0 ? 0 : sep + b.Sum(z => Ancho(z.t, fB)));
            int wSistema = Ancho(cifras[2].t, cifras[2].f);
            int w = Math.Max(Math.Max(wCifra + wBadge, wSistema), Ancho(e.Nombre, fN));

            Texto(g, e.Nombre, fN, Formato.Tenue, x + w, ys[0], derecha: true);
            int xCifra = x + w - wBadge; // las cifras alineadas; los contadores a su derecha
            for (int k = 0; k < 2; k++)
            {
                var (t, c, f) = cifras[k];
                Texto(g, t, f, c, xCifra, ys[k + 1] + (hV - f.Height) / 2, derecha: true);
                int xb = xCifra + sep;
                foreach (var (bt, bc) in badges[k])
                {
                    Texto(g, bt, fB, bc, xb, ys[k + 1] + (hV - fB.Height) / 2 + S(1));
                    xb += Ancho(bt, fB);
                }
            }
            Texto(g, cifras[2].t, cifras[2].f, cifras[2].c, x + w, ys[3] + (hV - cifras[2].f.Height) / 2, derecha: true);
            x += w + hueco;
        }

        if (Error != null) Punto(g, Formato.Rojo, x - hueco + S(4), ys[0] + S(4), S(6));
        return x - hueco + padX;
    }

    /// "×2" (blanco si alguna sesion trabaja, gris si todas esperan) y "+3"
    /// subagentes trabajando, en el color del servicio.
    static List<(string, Color)> Badges(int sesiones, int activas, int agentes, Color servicio)
    {
        var l = new List<(string, Color)>();
        if (sesiones > 0) l.Add(($"×{sesiones}", activas > 0 ? Formato.Texto : Formato.Gris));
        if (agentes > 0) l.Add(((l.Count > 0 ? " " : "") + $"+{agentes}", servicio));
        return l;
    }
}
