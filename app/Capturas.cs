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
        // Todo se dibuja a la hora de la lectura (20 s despues), como si la app la acabara de recibir.
        var reloj = new RelojFijo(datos is { Generado: > 0 } ? datos.Generado + 20 : RelojSistema.Instancia.Ahora);
        var avisos = Avisos.Evaluar(datos, ajustes.Umbrales, null, reloj);
        // Historiales sinteticos (la captura no tiene horas de uso real detras): mini-graficas y prevision.
        var histRecursos = SerieRecursos(datos, reloj.Ahora);
        var histCuotas = SerieCuotas(datos, reloj.Ahora);
        long proxima = Environment.TickCount64 + 42_000;
        string Ruta(string n) => Path.Combine(carpeta, n);
        using var fuentes = new Fuentes();

        ContextoResumen Contexto(bool barra, DisposicionBarra d) => new()
        {
            Datos = datos, Avisos = avisos, Contenido = ajustes.Contenido, Umbrales = ajustes.Umbrales,
            EnBarra = barra, Clara = false, Alto = barra ? 46 : 0, Disposicion = d, AnchoMaximo = 1800, ProximaTick = proxima,
            Ahora = reloj.Ahora,
        };

        // 1) Resumen integrado en la barra de 48 px (cápsulas)
        Guardar(Marco(SeleccionResumen.Bitmap(new EstiloCapsulas(), Contexto(true, DisposicionBarra.Auto), 1f, fuentes)), Ruta("01-tira-resumen.png"));

        // 2) Icono de la bandeja en sus estados
        Guardar(Iconos(), Ruta("02-icono-bandeja.png"));

        // 3-6) Ficha: tamaños, 2 columnas en una pantalla ultrapanorámica y fija
        Bitmap Ficha(double zoom, bool fija, Rectangle? area, string filtro, EstiloFicha estilo = EstiloFicha.Tarjetas,
            ResultadoAvisos? conAvisos = null, bool infoAbierta = false)
        {
            using var f = new Ficha { ZoomPedido = zoom };
            f.R.Datos = datos;
            f.R.Avisos = conAvisos ?? avisos;
            f.R.AhoraFijo = reloj.Ahora;
            f.R.HistRecursos = histRecursos;
            f.R.HistCuotas = histCuotas;
            f.R.InfoAbierta = f.R.MisionAbierta = infoAbierta;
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

        // 10) Novedades de la ficha: mini-graficas, «midiendo», sesiones olvidadas,
        //     prevision de agotamiento y linea de pendientes de la mision.
        Guardar(Marco(Ficha(1.25, false, null, "agentes")), Ruta("10-ficha-novedades.png"));

        // 11) Pestaña Avisos con un aviso silenciado y las secciones Info desplegadas.
        var silencios = new Dictionary<string, long>();
        if (avisos.Activos.FirstOrDefault() is { } primero) Silencios.Silenciar(silencios, primero.Clave, 8, reloj.Ahora);
        var conSilencio = Avisos.Evaluar(datos, ajustes.Umbrales, null, reloj, silencios);
        Guardar(Marco(Ficha(1.0, false, null, "avisos", conAvisos: conSilencio, infoAbierta: true)), Ruta("11-avisos-silenciar.png"));

        // 12-13) Menus contextuales de un equipo y de un aviso (sin acciones).
        var equipo = datos?.Equipos.FirstOrDefault(q => (q.Recursos?.Colgados ?? 0) > 0 && q.SshAlias != null)
                     ?? datos?.Equipos.FirstOrDefault(q => q.SshAlias != null);
        if (equipo != null) Guardar(MenuBitmap(MenusFicha.Equipo(equipo, null, null)), Ruta("12-menu-equipo.png"));
        if (conSilencio.Todos.FirstOrDefault() is { } aviso)
            Guardar(MenuBitmap(MenusFicha.Aviso(aviso, reloj.Ahora, null, null)), Ruta("13-menu-aviso.png"));
    }

    /// CPU y RAM de las 2 h anteriores a la lectura: un paseo suave que acaba en el valor real.
    static HistorialRecursos SerieRecursos(Estado? e, long ahora)
    {
        var h = new HistorialRecursos();
        if (e is null) return h;
        var rnd = new Random(7);
        var eqs = e.Equipos.Where(q => q.Recursos != null).ToList();
        var cpu = eqs.ToDictionary(q => q.Nombre, q => q.Recursos!.Cpu ?? 10);
        for (int i = 120; i >= 0; i--)
        {
            var paso = new Estado { Generado = ahora - 20 - i * 60L };
            foreach (var q in eqs)
            {
                var r = q.Recursos!;
                double c = i == 0 ? r.Cpu ?? 0 : Math.Clamp(cpu[q.Nombre] * 0.7 + (r.Cpu ?? 10) * 0.3 + (rnd.NextDouble() - 0.45) * 18, 1, 100);
                cpu[q.Nombre] = c;
                double ram = (r.RamPct ?? 50) - i * 0.06 + Math.Sin(i / 9.0) * 2;
                double tot = r.RamTot ?? 16;
                double ola = Math.Sin(i / 7.0) * 0.5 + 0.5;
                paso.Equipos.Add(new Equipo { Nombre = q.Nombre, Recursos = new Recursos
                {
                    Cpu = c, RamTot = tot, RamLibre = tot * (1 - Math.Clamp(ram, 1, 100) / 100),
                    Gpu = r.Gpu is { } g0 ? new Gpu { Nombre = g0.Nombre, Pct = i == 0 ? g0.Pct : Math.Clamp((g0.Pct ?? 5) + (rnd.NextDouble() - 0.5) * 20, 0, 100), VramTot = g0.VramTot, VramUsada = g0.VramUsada } : null,
                    DiscoTot = r.DiscoTot, DiscoLibre = r.DiscoLibre is double dl0 ? dl0 + i * 0.05 : null,
                    DiscoActivo = i == 0 ? r.DiscoActivo : Math.Clamp((r.DiscoActivo ?? 2) + ola * 15 * rnd.NextDouble(), 0, 100),
                    RedRx = i == 0 ? r.RedRx : (long)((r.RedRx ?? 10_000) * (0.3 + ola * 1.5 * rnd.NextDouble())),
                    RedTx = i == 0 ? r.RedTx : (long)((r.RedTx ?? 8_000) * (0.2 + (1 - ola) * 1.2 * rnd.NextDouble())),
                } });
            }
            h.Registrar(paso);
        }
        return h;
    }

    /// Lecturas de las ultimas 8 h de la primera cuenta con margen hasta el reinicio,
    /// a un ritmo que la agotaria a mitad de camino: asi se ve «a este ritmo, se agota …».
    static HistorialCuotas SerieCuotas(Estado? e, long ahora)
    {
        var h = new HistorialCuotas();
        var cuentas = (e?.Equipos ?? new()).SelectMany(q => new[]
        {
            (servicio: "Claude", correo: q.Claude?.Email, v: q.Claude?.Semanal),
            (servicio: "Codex", correo: q.Codex?.Email, v: q.Codex?.Semanal),
        });
        foreach (var (servicio, correo, v) in cuentas)
        {
            if (correo is null || v?.Pct is not double pct || v.Reset is not long reset || pct is < 20 or > 90 || reset - ahora < 36 * 3600) continue;
            double ritmo = (100 - pct) / ((reset - ahora) / 2.0 / 3600);   // %/h
            string clave = HistorialCuotas.Clave(servicio, correo);
            for (int i = 16; i >= 0; i--)
            {
                long at = ahora - 60 - i * 1800L;
                h.Registrar(clave, new Ventana { Pct = Math.Max(0, pct - ritmo * i / 2.0), At = at, Reset = reset }, at);
            }
            break;
        }
        return h;
    }

    /// Las capturas se publican: fuera nombres de equipos, correos, nodo de
    /// salida y region del rele. Se conservan las cifras y las relaciones
    /// (que cuentas comparten equipo), que es lo que la captura ensena.
    static void Anonimizar(Estado e)
    {
        string[] nombres = { "Portátil", "Sobremesa", "Estación GPU", "Mini PC", "Oficina", "Móvil" };
        (string, int, int)[] procesadores =
        {
            ("13th Gen Intel(R) Core(TM) i7-13700H", 14, 20), ("AMD Ryzen 7 5800X 8-Core Processor", 8, 16),
            ("AMD Ryzen 9 7950X 16-Core Processor", 16, 32), ("Intel(R) N100", 4, 4),
        };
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
            if (q.Recursos is { CpuNombre: not null } rc)
                (rc.CpuNombre, rc.CpuNucleos, rc.CpuHilos) = procesadores[i % procesadores.Length];
            if (q.Recursos?.DiscoInfo is { } di) di.Nombre = "SSD";
            if (q.Recursos?.Gpu is { } gp) gp.Nombre = "GPU";
            if (q.Claude != null) q.Claude.Email = Correo(q.Claude.Email, "claude");
            if (q.Codex != null) q.Codex.Email = Correo(q.Codex.Email, "codex");
            // La mision es privada: se conserva que secciones siguen pendientes, no su texto.
            if (q.Pendientes != null)
            {
                q.Pendientes.Archivo = "PENDIENTES.md";
                string[] titulos =
                {
                    "Decisión pendiente sobre el entorno de pruebas",
                    "Elegir entre dos opciones para el despliegue",
                    "Un caso límite: ¿lo replico o hago una excepción?",
                    "Revisar un requisito antes de publicarlo",
                    "Para tu información: un cambio de proceso",
                    "Confirmar una configuración antes de activarla",
                };
                int k = 0;
                foreach (var sec in q.Pendientes.Secciones)
                {
                    bool pendiente = Pendientes.EsPendiente(sec);
                    sec.Titulo = pendiente ? titulos[k++ % titulos.Length] : "(Hecho) Tarea cerrada";
                    sec.Inicio = "";
                }
            }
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
        return MenuBitmap(mb.Menu, liberar: false);
    }

    static Bitmap MenuBitmap(ContextMenuStrip menu, bool liberar = true)
    {
        using var _ = liberar ? menu : null;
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
