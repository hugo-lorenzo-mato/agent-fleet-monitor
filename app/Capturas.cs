using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PanelEquipos;

/// Modo --capturas: genera las imagenes del README a partir de un estado.json
/// real, anonimizado y con los correos tapados. No abre nada en pantalla.
internal static class Capturas
{
    public static void Generar(string estadoJson, string carpeta)
    {
        Directory.CreateDirectory(carpeta);
        var datos = System.Text.Json.JsonSerializer.Deserialize<Estado>(File.ReadAllText(estadoJson));
        if (datos != null) Anonimizar(datos);
        long proxima = Environment.TickCount64 + 42_000;
        long hace = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 18;
        string Ruta(string n) => Path.Combine(carpeta, n);

        // 1) Tira de resumen (1 fila grande integrada en la barra de 48 px)
        using (var res = new Resumen(enBarra: true) { Datos = datos })
        using (var bmp = res.Renderizar(unaFila: true)) Guardar(Marco(bmp), Ruta("01-tira-resumen.png"));

        // 2) Icono de la bandeja en sus estados
        Guardar(Iconos(), Ruta("02-icono-bandeja.png"));

        // 3-6) Ficha: tres tamanos (Muy grande en una pantalla de 3440x1392) y fija
        var ficha = (double zoom, bool fija, Rectangle? area, string filtro) =>
        {
            using var f = new Ficha { ZoomPedido = zoom, Datos = datos, UltimaLectura = hace, Proxima = proxima, OcultarCorreos = true, Filtro = filtro };
            f.Fija = fija;
            return f.Renderizar(area);
        };
        using (var b = ficha(1.0, false, null, "agentes")) Guardar(Marco(b), Ruta("03-ficha-normal.png"));
        using (var b = ficha(1.15, false, null, "agentes")) Guardar(Marco(b), Ruta("04-ficha-grande.png"));
        using (var b = ficha(1.5, false, new Rectangle(0, 0, 3440, 1392), "todos")) Guardar(Marco(b), Ruta("05-ficha-muy-grande-2-columnas.png"));
        using (var b = ficha(1.0, true, null, "agentes")) Guardar(Marco(b), Ruta("06-ficha-fija.png"));

        // 7) Menu del clic derecho con el submenu de tamano abierto
        Guardar(Menu(), Ruta("07-menu.png"));
    }

    /// Las capturas se publican: fuera nombres de equipos, correos, nodo de
    /// salida y region del rele. Se conservan las cifras y las relaciones
    /// (que cuentas comparten equipo), que es lo que la captura ensena.
    static void Anonimizar(Estado e)
    {
        string[] nombres = { "Portátil", "Sobremesa", "Estación GPU", "Mini PC", "Oficina", "Móvil" };
        var correos = new Dictionary<string, string>();
        string Correo(string? real, string tipo)
        {
            if (real is null) return null!;
            if (!correos.TryGetValue(real, out var falso))
                correos[real] = falso = $"{tipo}{correos.Count + 1}@example.com";
            return falso;
        }
        for (int i = 0; i < e.Equipos.Count; i++)
        {
            var q = e.Equipos[i];
            q.Nombre = i < nombres.Length ? nombres[i] : $"Equipo {i + 1}";
            if (!string.IsNullOrEmpty(q.SshAlias)) q.SshAlias = $"equipo-{i + 1}";
            if (q.Tailscale != null)
            {
                q.Tailscale.Ip = null;
                if (!string.IsNullOrEmpty(q.Tailscale.Direccion))
                    q.Tailscale.Direccion = Formato.EsPrivada(q.Tailscale.Direccion.Split(':')[0]) ? "192.168.1.2:41641" : "203.0.113.2:41641";
                if (!string.IsNullOrEmpty(q.Tailscale.Rele)) q.Tailscale.Rele = "DERP";
            }
            if (q.Recursos?.Salida is { Length: > 0 }) q.Recursos.Salida = "exit-node";
            if (q.Claude != null) q.Claude.Email = Correo(q.Claude.Email, "claude");
            if (q.Codex != null) q.Codex.Email = Correo(q.Codex.Email, "codex");
        }
    }

    static void Guardar(Bitmap bmp, string ruta)
    {
        bmp.Save(ruta, ImageFormat.Png);
        bmp.Dispose();
    }

    /// Fondo neutro alrededor para que se vean las esquinas redondeadas.
    static Bitmap Marco(Bitmap dentro, int m = 16)
    {
        var bmp = new Bitmap(dentro.Width + 2 * m, dentro.Height + 2 * m);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ColorTranslator.FromHtml("#1F2328"));
        using (var path = Redondo(new Rectangle(m, m, dentro.Width, dentro.Height), 10))
        {
            g.SetClip(path);
            g.DrawImage(dentro, m, m);
            g.ResetClip();
            using var p = new Pen(Formato.Borde, 1);
            g.DrawPath(p, path);
        }
        return bmp;
    }

    static GraphicsPath Redondo(Rectangle r, int radio)
    {
        var path = new GraphicsPath();
        int d = radio * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// Los estados del icono, sobre un fondo como el de la barra de tareas.
    static Bitmap Iconos()
    {
        var estados = new (double? pct, string texto)[]
        {
            (27, "< 50 %"), (55, "50–69 %"), (78, "70–84 %"), (90, "≥ 85 %"), (100, "agotada"), (null, "leyendo"),
        };
        int n = 40, celda = 96, alto = 112;
        var bmp = new Bitmap(celda * estados.Length + 24, alto);
        using var g = Graphics.FromImage(bmp);
        g.Clear(ColorTranslator.FromHtml("#202020"));
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using var fuente = new Font(Formato.Sans, 12, FontStyle.Regular, GraphicsUnit.Pixel);
        using var tinta = new SolidBrush(Formato.Tenue);
        using var sf = new StringFormat { Alignment = StringAlignment.Center };
        for (int i = 0; i < estados.Length; i++)
        {
            int x = 12 + i * celda;
            using var ic = Bandeja.DibujarIcono(estados[i].pct, n);
            g.DrawImage(ic, x + (celda - n) / 2, 22);
            g.DrawString(estados[i].texto, fuente, tinta, new RectangleF(x, 22 + n + 14, celda, 20), sf);
        }
        return bmp;
    }

    /// El menu real se monta igual que en Bandeja y se dibuja fuera de la
    /// pantalla y transparente, para no mostrar nada al usuario.
    static Bitmap Menu()
    {
        using var menu = new ContextMenuStrip { Opacity = 0 };
        menu.Items.Add("Actualizar ahora");
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Ficha fija en pantalla"));
        menu.Items.Add(new ToolStripMenuItem("Resumen en la barra de Windows") { Checked = true });
        menu.Items.Add(new ToolStripMenuItem("Tira flotante movible"));
        var tam = new ToolStripMenuItem("Tamaño de la ficha");
        var tamTira = new ToolStripMenuItem("Tamaño de la tira flotante");
        tam.DropDownItems.Add(new ToolStripMenuItem("Normal"));
        tam.DropDownItems.Add(new ToolStripMenuItem("Grande") { Checked = true });
        tam.DropDownItems.Add(new ToolStripMenuItem("Muy grande"));
        tam.DropDown.Opacity = 0;
        menu.Items.Add(tam);
        menu.Items.Add(tamTira);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Iniciar con Windows") { Checked = true });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir");

        var lejos = new Point(SystemInformation.VirtualScreen.Right - 1, SystemInformation.VirtualScreen.Bottom - 1);
        menu.Show(lejos);
        tam.Select();
        tam.ShowDropDown();
        Application.DoEvents();

        using var principal = new Bitmap(menu.Width, menu.Height);
        menu.DrawToBitmap(principal, new Rectangle(Point.Empty, menu.Size));
        var sub = tam.DropDown;
        using var secundario = new Bitmap(sub.Width, sub.Height);
        sub.DrawToBitmap(secundario, new Rectangle(Point.Empty, sub.Size));
        int ySub = tam.Bounds.Y - 3;
        tam.HideDropDown();
        menu.Close();

        int m = 16;
        var bmp = new Bitmap(m + principal.Width + secundario.Width - 4 + m, m + Math.Max(principal.Height, ySub + secundario.Height) + m);
        using var g = Graphics.FromImage(bmp);
        g.Clear(ColorTranslator.FromHtml("#1F2328"));
        g.DrawImage(principal, m, m);
        g.DrawImage(secundario, m + principal.Width - 4, m + ySub);
        return bmp;
    }
}
