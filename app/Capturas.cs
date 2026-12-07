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
        var datos = Estado.Leer(File.ReadAllText(estadoJson));
        if (datos != null) Anonimizar(datos);
        var ajustes = new Ajustes();
        var avisos = Avisos.Evaluar(datos, ajustes.Umbrales, null, RelojSistema.Instancia);
        long proxima = Environment.TickCount64 + 42_000;
        string Ruta(string n) => Path.Combine(carpeta, n);
        using var fuentes = new Fuentes();

        ContextoResumen Contexto(bool barra, DisposicionBarra d) => new()
        {
            Datos = datos, Avisos = avisos, Contenido = ajustes.Contenido, Umbrales = ajustes.Umbrales,
            EnBarra = barra, Clara = false, Alto = barra ? 46 : 0, Disposicion = d, AnchoMaximo = 1800, ProximaTick = proxima,
        };

        // 1) Resumen integrado en la barra de 48 px (cápsulas)
        Guardar(Marco(SeleccionResumen.Bitmap(new EstiloCapsulas(), Contexto(true, DisposicionBarra.Auto), 1f, fuentes)), Ruta("01-tira-resumen.png"));

        // 2) Icono de la bandeja en sus estados
        Guardar(Iconos(), Ruta("02-icono-bandeja.png"));

        // 3-6) Ficha: tamaños, 2 columnas en una pantalla ultrapanorámica y fija
        Bitmap Ficha(double zoom, bool fija, Rectangle? area, string filtro, EstiloFicha estilo = EstiloFicha.Tarjetas)
        {
            using var f = new Ficha { ZoomPedido = zoom };
            f.R.Datos = datos;
            f.R.Avisos = avisos;
            f.R.Estilo = estilo;
            f.R.ProximaTick = proxima;
            f.R.OcultarCorreos = true;
            f.R.Filtro = filtro;
            f.Fija = fija;
            return f.Renderizar(area);
        }
        Guardar(Marco(Ficha(1.0, false, null, "agentes")), Ruta("03-ficha-normal.png"));
        Guardar(Marco(Ficha(1.25, false, null, "agentes")), Ruta("04-ficha-grande.png"));
        Guardar(Marco(Ficha(1.5, false, new Rectangle(0, 0, 3440, 1392), "todos")), Ruta("05-ficha-muy-grande-2-columnas.png"));
        Guardar(Marco(Ficha(1.0, true, null, "agentes")), Ruta("06-ficha-fija.png"));

        // 7) Menu del clic derecho (el real, sin acciones)
        Guardar(Menu(), Ruta("07-menu.png"));

        // 8) Tira flotante: Tabla clásica (v1)
        Guardar(Marco(SeleccionResumen.Bitmap(new EstiloTablaClasica(), Contexto(false, DisposicionBarra.DosFilas), 1.25f, fuentes)), Ruta("08-tira-tabla-clasica.png"));

        // 9) Pestaña Avisos
        Guardar(Marco(Ficha(1.0, false, null, "avisos")), Ruta("09-avisos.png"));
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
        var estados = new (double? pct, Severidad? sev, string texto)[]
        {
            (27, null, "< 50 %"), (55, null, "50–69 %"), (78, null, "70–84 %"), (90, Severidad.Atencion, "≥ 85 %"),
            (100, Severidad.Critico, "agotada"), (null, null, "leyendo"),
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
            using var ic = IconoBandeja.Dibujar(estados[i].pct, estados[i].sev, n);
            g.DrawImage(ic, x + (celda - n) / 2, 22);
            g.DrawString(estados[i].texto, fuente, tinta, new RectangleF(x, 22 + n + 14, celda, 20), sf);
        }
        return bmp;
    }

    /// El menu real (MenuBandeja, sin acciones) se dibuja fuera de la pantalla
    /// y transparente, para no mostrar nada al usuario.
    static Bitmap Menu()
    {
        using var mb = new MenuBandeja(null);
        mb.Sincronizar(fija: false, barra: true, tira: false, inicio: true);
        var menu = mb.Menu;
        menu.Opacity = 0;
        var lejos = new Point(SystemInformation.VirtualScreen.Right - 1, SystemInformation.VirtualScreen.Bottom - 1);
        menu.Show(lejos);
        Application.DoEvents();
        using var principal = new Bitmap(menu.Width, menu.Height);
        menu.DrawToBitmap(principal, new Rectangle(Point.Empty, menu.Size));
        menu.Close();

        int m = 16;
        var bmp = new Bitmap(principal.Width + 2 * m, principal.Height + 2 * m);
        using var g = Graphics.FromImage(bmp);
        g.Clear(ColorTranslator.FromHtml("#1F2328"));
        g.DrawImage(principal, m, m);
        return bmp;
    }
}
