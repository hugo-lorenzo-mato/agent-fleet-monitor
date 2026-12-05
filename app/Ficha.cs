using System.Drawing.Drawing2D;

namespace PanelEquipos;

/// La ficha con el detalle: una tarjeta por equipo con su conexion Tailscale,
/// recursos y las cuentas de Claude y Codex. Aparece al pasar el raton por el
/// icono o el resumen; "fija" se queda abierta, se arrastra y se cierra con la X.
internal sealed class Ficha : Flotante
{
    public Estado? Datos { get; set; }
    public string? Error { get; set; }
    public long? UltimaLectura { get; set; }
    public long? Proxima { get; set; }
    public bool Leyendo { get; set; }

    /// Para capturas publicables: en lugar del correo, una barra «correo oculto».
    public bool OcultarCorreos { get; set; }

    bool _fija;
    public bool Fija
    {
        get => _fija;
        set { _fija = value; Arrastrable = value; Invalidate(); }
    }

    /// El usuario ha pulsado la X de la ficha fija.
    public event Action? Cerrar;

    const int AnchoBase = 700;
    static readonly Color Tarjeta = ColorTranslator.FromHtml("#161B22");
    Rectangle _zonaCerrar;
    int _columnas = 1;

    /// Tamano elegido en el menu. El que se usa (Zoom) puede ser menor si no cabe.
    public double ZoomPedido { get; set; } = 1.25;
    int _altoCompuesto;
    Point _ancla;
    Rectangle? _junto;

    public Ficha() { Text = "Panel de equipos"; }

    protected override bool PuedeArrastrarDesde(Point p) => !_zonaCerrar.Contains(p);
    protected override void Pulsado(Point p) { if (Fija && _zonaCerrar.Contains(p)) Cerrar?.Invoke(); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = Fija && _zonaCerrar.Contains(e.Location) ? Cursors.Hand : Fija ? Cursors.SizeAll : Cursors.Default;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Recolocar(null);
    }

    /// Emergente: junto a la barra de tareas, cerca del puntero.
    /// Fija: donde la dejo el usuario (posicionFija), dentro de la pantalla.
    public void Recolocar(Point? puntero, Point? posicionFija = null, Rectangle? encimaDe = null)
    {
        if (puntero is { } p) _ancla = p;
        if (encimaDe is { } r0) _junto = r0;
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
            int x = origen?.X ?? area.Right - w - S(12);
            int y = origen?.Y ?? area.Bottom - h - S(12);
            x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - w));
            y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - h));
            Bounds = new Rectangle(x, y, w, h);
        }
        else
        {
            int m = S(10), x, y;
            if (_junto is { } j && j.Contains(_ancla))
            {   // abierta desde la tira de resumen: encima (o debajo) de ella
                x = j.Right - w;
                y = j.Top - h - m >= area.Top ? j.Top - h - m : j.Bottom + m;
            }
            else if (area.Bottom < total.Bottom) { x = _ancla.X - w / 2; y = area.Bottom - h - m; }
            else if (area.Top > total.Top) { x = _ancla.X - w / 2; y = area.Top + m; }
            else if (area.Right < total.Right) { x = area.Right - w - m; y = _ancla.Y - h / 2; }
            else { x = area.Left + m; y = _ancla.Y - h / 2; }
            x = Math.Clamp(x, area.Left + m, Math.Max(area.Left + m, area.Right - w - m));
            y = Math.Clamp(y, area.Top + m, Math.Max(area.Top + m, area.Bottom - h - m));
            Bounds = new Rectangle(x, y, w, h);
        }
        Invalidate();
    }

    /// Elige columnas y tamano para que la ficha quepa en la pantalla: primero
    /// el tamano pedido en 1, 2 o 3 columnas; si no cabe, algo mas pequeno.
    void Ajustar(Rectangle area)
    {
        int margen = 24;
        foreach (double factor in new[] { 1.0, 0.9, 0.8, 0.7, 0.6 })
            for (int cols = 1; cols <= 3; cols++)
            {
                Zoom = ZoomPedido * factor;
                _columnas = cols;
                if (S(AnchoBase) * cols <= area.Width - margen && Componer(null) <= area.Height - margen) return;
            }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Formato.Fondo);
        int alto = Componer(g);
        if (alto != _altoCompuesto && Visible) BeginInvoke(() => Recolocar(null));
    }

    /// Dibuja la ficha en una imagen (modo --captura, para revisar el aspecto).
    public Bitmap Renderizar(Rectangle? area = null)
    {
        CreateControl();
        if (area is { } a) Ajustar(a); else Zoom = ZoomPedido;
        Width = S(AnchoBase) * _columnas;
        int h = Componer(null);
        var bmp = new Bitmap(Width, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Formato.Fondo);
        Componer(g);
        return bmp;
    }

    /// Dibuja (g != null) o solo mide (g == null). Devuelve el alto total.
    int Componer(Graphics? g)
    {
        int ancho = S(AnchoBase) * _columnas;
        int izq = S(16), der = ancho - S(16);
        int y = S(14);
        FondoTexto = Formato.Fondo;

        // Cabecera: titulo, frescura y (fija) la X para cerrar
        Texto(g, "Equipos", F("titulo"), Formato.Texto, izq, y);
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
            derCab = der - t - S(10);
        }
        else _zonaCerrar = Rectangle.Empty;
        string proxima = Leyendo ? " · actualizando…"
                       : Proxima is long px ? $" · próxima en {Math.Max(0, (px - Environment.TickCount64 + 999) / 1000)} s" : "";
        string estado = Error != null ? "Sin conexión con el recolector" + proxima
                      : UltimaLectura is long u ? $"Actualizado {Formato.Hace(u)}{proxima}" : "Leyendo…";
        Texto(g, estado, F("peq"), Error != null ? Formato.Rojo : Formato.Tenue, derCab, y + S(5), derecha: true);
        y += F("titulo").Height + S(4);

        var eqs = Datos?.Equipos ?? new List<Equipo>();
        string? salidaComun = Analisis.SalidaComun(Datos);
        if (eqs.Count > 0)
        {
            int acc = eqs.Count(Analisis.EnLinea);
            string sal = salidaComun != null ? $" · todos salen por {salidaComun}" : "";
            Texto(g, $"{acc} de {eqs.Count} conectados{sal}", F("peq"), Formato.Tenue, izq, y);
            y += F("peq").Height + S(12);
        }
        else
        {
            Texto(g, Error ?? "Recogiendo datos de los equipos…", F("normal"), Formato.Tenue, izq, y, der - izq, corta: true);
            y += F("normal").Height + S(12);
        }

        // Una tarjeta por equipo
        // Tarjetas repartidas en columnas: cada una va a la columna mas baja
        int colW = S(AnchoBase), cw = colW - S(20), pad = S(12);
        var yCol = Enumerable.Repeat(y, _columnas).ToArray();
        foreach (var e in eqs)
        {
            int col = Array.IndexOf(yCol, yCol.Min());
            int cx = col * colW + S(10);
            y = yCol[col];
            bool completo = e.TieneDetalle;
            int alto = (completo ? BloqueCompleto(null, e, cx + pad, cx + cw - pad, 0, salidaComun)
                                 : BloqueCorto(null, e, cx + pad, cx + cw - pad, 0)) + 2 * pad;
            if (g != null) Redondeado(g, Tarjeta, new Rectangle(cx, y, cw, alto), S(10));
            FondoTexto = Tarjeta;
            if (completo) BloqueCompleto(g, e, cx + pad, cx + cw - pad, y + pad, salidaComun);
            else BloqueCorto(g, e, cx + pad, cx + cw - pad, y + pad);
            FondoTexto = Formato.Fondo;
            yCol[col] = y + alto + S(8);
        }
        y = yCol.Max();

        // Leyenda en una linea
        y += S(2);
        int x = izq;
        foreach (var (c, t) in new[] { (Formato.Verde, "< 50 %"), (Formato.Amarillo, "50–69"), (Formato.Naranja, "70–84"), (Formato.Rojo, "≥ 85") })
        {
            Punto(g, c, x, y + S(4), S(8));
            Texto(g, t, F("peq"), Formato.Tenue, x + S(12), y);
            x += S(12) + Ancho(t, F("peq")) + S(14);
        }
        Texto(g, "% consumido · ~ dato de más de 1 h", F("peq"), Formato.Tenue, der, y, derecha: true);
        y += F("peq").Height + S(4);
        Texto(g, "En el resumen: ×2 sesiones abiertas (blanco si alguna trabaja) · +3 subagentes trabajando",
              F("peq"), Formato.Tenue, izq, y, der - izq, corta: true);
        y += F("peq").Height + S(14);
        return y;
    }

    /// Equipo sin datos: una sola linea.
    int BloqueCorto(Graphics? g, Equipo e, int izq, int der, int y)
    {
        var ts = e.Tailscale;
        bool online = ts?.Online == true;
        int d = S(9), yp = y + (F("equipo").Height - d) / 2;
        if (online)
        {   // conectado pero sin datos: circulo verde hueco
            if (g != null) { using var p = new Pen(Formato.Verde, Math.Max(1.5f, S(1.5))); g.DrawEllipse(p, izq + 1, yp + 1, d - 2, d - 2); }
        }
        else Punto(g, Formato.Gris, izq, yp, d);
        Texto(g, e.Nombre, F("equipo"), online ? Formato.Texto : Formato.Tenue, izq + S(16), y);
        string txt;
        if (!online && ts == null)
            txt = e.Acceso == "sin acceso" ? "Sin acceso" : "No responde";
        else if (!online)
        {
            txt = "Desconectado";
            if (ts?.Visto is string v && DateTimeOffset.TryParse(v, out var visto) && visto.Year > 2000)
                txt += " · visto " + Formato.Hace(visto.ToUnixTimeSeconds());
        }
        else
        {   // conectado pero sin datos (sin SSH, como el movil, o sin respuesta)
            string via = !string.IsNullOrEmpty(ts?.Direccion)
                ? (Formato.EsPrivada(ts!.Direccion!.Split(':')[0]) ? "directa (LAN)" : "directa")
                : string.IsNullOrEmpty(ts?.Rele) ? "Tailscale" : $"por relé ({ts!.Rele})";
            txt = e.Acceso == "sin acceso" ? $"Conectado · {via}" : $"Conectado · {via} · no responde";
        }
        Texto(g, txt, F("peq"), Formato.Tenue, der, y + (F("equipo").Height - F("peq").Height) / 2, derecha: true);
        return F("equipo").Height;
    }

    /// Equipo con datos: cabecera, fila de medidores y cuentas.
    int BloqueCompleto(Graphics? g, Equipo e, int izq, int der, int y, string? salidaComun)
    {
        int y0 = y;
        var ts = e.Tailscale;
        bool online = Analisis.EnLinea(e);
        int d = S(9);
        Punto(g, online ? Formato.Verde : Formato.Gris, izq, y + (F("equipo").Height - d) / 2, d);
        Texto(g, e.Nombre, F("equipo"), Formato.Texto, izq + S(16), y);

        var partes = new List<string>();
        if (ts?.Propio == true || e.Acceso == "local") partes.Add("Este equipo");
        else if (!online) partes.Add("Desconectado");
        else if (ts == null) partes.Add("SSH");
        else if (!string.IsNullOrEmpty(ts?.Direccion))
            partes.Add(Formato.EsPrivada(ts!.Direccion!.Split(':')[0]) ? "Directa (LAN)" : "Directa");
        else partes.Add(string.IsNullOrEmpty(ts?.Rele) ? "Tailscale" : $"Por relé ({ts!.Rele})");
        if (e.Recursos is { } rs)
        {
            if ((salidaComun == null || rs.Salida != salidaComun) && (rs.Salida != null || ts != null))
                partes.Add(rs.Salida is string s ? $"sale por {s}" : "sin nodo de salida");
            partes.Add($"encendido {Formato.Duracion(rs.EncendidoS)}");
        }
        Texto(g, string.Join(" · ", partes), F("peq"), Formato.Tenue, der, y + (F("equipo").Height - F("peq").Height) / 2, derecha: true);
        y += F("equipo").Height + S(10);

        // Medidores en una fila: CPU, RAM, GPU, Disco, E/S, Red
        if (e.Recursos is { } r)
        {
            var med = new List<(string et, double pct, string det, Color cdet)>
            {
                ("CPU", r.Cpu, "", Formato.Tenue),
                ("RAM", r.RamPct, $"{r.RamTot - r.RamLibre:0}/{r.RamTot:0} GB", Formato.Tenue),
            };
            if (r.Gpu is { } gp)
            {
                string det = gp.VramUsada is double vu && gp.VramTot is double vt ? $"{vu:0.#}/{vt:0} GB" : "";
                if (gp.Temp is double t) det += (det.Length > 0 ? " " : "") + $"{t:0}°";
                var cdet = gp.Temp is double tt && tt >= 80 ? (tt >= 87 ? Formato.Rojo : Formato.Naranja) : Formato.Tenue;
                med.Add(("GPU", gp.Pct ?? 0, det, cdet));
            }
            med.Add(("Disco", r.DiscoPct, $"{r.DiscoTot - r.DiscoLibre:0}/{r.DiscoTot:0} GB", Formato.Tenue));
            if (r.DiscoActivo is double da)
                med.Add(("E/S", da, $"↓{Formato.TasaCorta(r.DiscoLee)} ↑{Formato.TasaCorta(r.DiscoEsc)}", Formato.Tenue));
            if (r.RedRx != null)
            {
                double red = r.RedBw is long bw && bw > 0 ? Math.Min(100, ((r.RedRx ?? 0) + (r.RedTx ?? 0)) * 8.0 / bw * 100) : 0;
                med.Add(("Red", red, $"↓{Formato.TasaCorta(r.RedRx)} ↑{Formato.TasaCorta(r.RedTx)}", Formato.Tenue));
            }

            int hueco = S(14), n = med.Count, col = (der - izq - (n - 1) * hueco) / n;
            for (int k = 0; k < n; k++)
            {
                int x = izq + k * (col + hueco);
                var (et, pct, det, cdet) = med[k];
                Texto(g, et, F("peq"), Formato.Tenue, x, y + S(1));
                Texto(g, Formato.Pct(pct), F("num"), Formato.Texto, x + col, y, derecha: true);
                int yb = y + F("num").Height + S(4);
                if (g != null)
                {
                    Redondeado(g, Formato.Linea, new Rectangle(x, yb, col, S(5)), S(3));
                    Redondeado(g, Formato.PorPorcentaje(pct), new Rectangle(x, yb, Math.Max(S(4), (int)(col * Math.Clamp(pct, 0, 100) / 100)), S(5)), S(3));
                }
                if (det.Length > 0) Texto(g, det, F("numpeq"), cdet, x, yb + S(9), col, corta: true);
            }
            y += F("num").Height + S(4) + S(5) + S(9) + F("numpeq").Height + S(12);
        }

        // Cuentas: servicio · correo · plan, y a la derecha las cuotas
        if (e.Claude is { } cl)
        {
            var valores = new List<(string, Font, Color)>();
            if (cl.Cinco?.Pct is double c5) AddValor(valores, "5 h", c5, Analisis.Viejo(cl.Cinco));
            if (cl.Semanal?.Pct is double sm) AddValor(valores, "Semanal", sm, Analisis.Viejo(cl.Semanal));
            foreach (var m in cl.Modelos ?? new())
                if (m.Pct is double mp) AddValor(valores, m.Nombre, mp, Analisis.Viejo(m));
            var extra = new List<string>();
            if (Reinicio(cl.Semanal) is { Length: > 0 } ri) extra.Add(ri);
            if (Analisis.Actividad(e.Sesiones?.Claude ?? 0, e.Sesiones?.ClaudeActivas ?? 0, e.Sesiones?.ClaudeAgentes ?? 0) is string act) extra.Add(act);
            var otros = Analisis.Comparten(Datos, e, true);
            if (otros.Count > 0) extra.Add("también en " + string.Join(", ", otros));
            bool viejo = Analisis.Viejo(cl.Semanal);
            if (viejo && cl.Semanal!.At is long a) extra.Add("dato " + Formato.Hace(a));
            y = Cuenta(g, "Claude", Formato.Claude, cl.Email, Formato.Plan(cl.Plan), valores, extra, izq, der, y);
        }
        if (e.Codex is { } cx)
        {
            var valores = new List<(string, Font, Color)>();
            if (cx.Semanal?.Pct is double p) AddValor(valores, "Semanal", p, false);
            var extra = new List<string>();
            if (Reinicio(cx.Semanal) is { Length: > 0 } ri) extra.Add(ri);
            if (Analisis.Actividad(e.Sesiones?.Codex ?? 0, e.Sesiones?.CodexActivas ?? 0, e.Sesiones?.CodexAgentes ?? 0) is string act) extra.Add(act);
            var otros = Analisis.Comparten(Datos, e, false);
            if (otros.Count > 0) extra.Add("también en " + string.Join(", ", otros));
            y = Cuenta(g, "Codex", Formato.Codex, cx.Email, Formato.Plan(cx.Plan), valores, extra, izq, der, y);
        }
        if (e.UbuntuActivo == false && (e.Claude != null || e.Codex != null || e.Lectura != null))
        {
            string t = e.Lectura is long l ? $"Ubuntu apagado · cuentas leídas {Formato.Hace(l)}" : "Ubuntu apagado · sin datos de cuentas";
            Texto(g, t, F("peq"), Formato.Tenue, izq, y, der - izq, corta: true);
            y += F("peq").Height + S(8);
        }
        return y - S(8) - y0;
    }

    /// Anade "Semanal 90 %" a la fila (con ~ y atenuado si el dato es viejo).
    void AddValor(List<(string, Font, Color)> l, string etiqueta, double pct, bool viejo)
    {
        if (l.Count > 0) l.Add(("  ·  ", F("peq"), Formato.Tenue));
        l.Add((etiqueta + " ", F("peq"), Formato.Tenue));
        var color = Formato.PorPorcentaje(pct);
        if (viejo) color = Formato.Atenuar(color, Tarjeta, 0.55);
        l.Add((Formato.Cifra(pct, viejo), F("num"), color));
    }

    static string Reinicio(Ventana? v) =>
        v is null ? "" : v.Reiniciado ? "ya reiniciada" : v.Reset is long r ? $"reinicio {Formato.Cuando(r)}" : "";

    /// Fila de una cuenta: servicio · correo · plan, y a la derecha las cuotas
    /// en su color; debajo, en gris, el reinicio, las sesiones y avisos.
    int Cuenta(Graphics? g, string servicio, Color color, string? email, string? plan,
               List<(string t, Font f, Color c)> valores, List<string> extra, int izq, int der, int y)
    {
        int total = valores.Sum(z => Ancho(z.t, z.f));
        int xv = der - total;
        foreach (var (t, f, c) in valores)
        {
            Texto(g, t, f, c, xv, y + (F("normal").Height - f.Height) / 2);
            xv += Ancho(t, f);
        }
        if (valores.Count == 0) Texto(g, "sin dato", F("peq"), Formato.Tenue, der, y + S(1), derecha: true);
        Texto(g, servicio, F("fuerte"), color, izq, y);
        int xe = izq + S(62);
        if (OcultarCorreos && email != null)
        {   // barra de ancho fijo: no deja ver ni el correo ni su longitud
            const string marca = "correo oculto";
            int wb = Ancho("correo.oculto@ejemplo.com", F("normal"));
            int hb = F("normal").Height + S(2);
            if (g != null)
            {
                Redondeado(g, Formato.Borde, new Rectangle(xe - S(4), y - S(1), wb + S(8), hb), S(4));
                var fondoAntes = FondoTexto; FondoTexto = Formato.Borde;
                Texto(g, marca, F("peq"), Formato.Tenue, xe + (wb - Ancho(marca, F("peq"))) / 2, y + (hb - F("peq").Height) / 2 - S(1));
                FondoTexto = fondoAntes;
            }
            if (plan != null) Texto(g, $" · {plan}", F("normal"), Formato.Texto, xe + wb + S(6), y);
        }
        else
        {
            string cuenta = (email ?? "cuenta desconocida") + (plan is null ? "" : $" · {plan}");
            Texto(g, cuenta, F("normal"), Formato.Texto, xe, y, Math.Max(S(40), der - total - xe - S(14)), corta: true);
        }
        y += F("normal").Height + S(3);
        if (extra.Count > 0)
        {
            Texto(g, string.Join(" · ", extra), F("peq"), Formato.Tenue, xe, y, der - xe, corta: true);
            y += F("peq").Height;
        }
        return y + S(10);
    }
}
