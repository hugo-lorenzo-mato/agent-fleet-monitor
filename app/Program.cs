namespace PanelEquipos;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Modo de revision: PanelEquipos.exe --captura estado.json ficha.png resumen.png [zoom [ancho alto]]
        if (args.Length >= 4 && args[0] == "--captura")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            double zoom = args.Length > 4 ? double.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture) : 1.25;
            var datos = Estado.Leer(File.ReadAllText(args[1]));
            var ajustes = new Ajustes();
            var avisos = Avisos.Evaluar(datos, ajustes.Umbrales, null, RelojSistema.Instancia);
            using (var ficha = new Ficha { ZoomPedido = zoom })
            {
                ficha.R.Datos = datos;
                ficha.R.Avisos = avisos;
                ficha.R.OcultarCorreos = true;
                ficha.R.ProximaTick = Environment.TickCount64 + 42_000;
                Rectangle? area = args.Length > 6 ? new Rectangle(0, 0, int.Parse(args[5]), int.Parse(args[6])) : null;
                using var bmp = ficha.Renderizar(area);
                bmp.Save(args[2], System.Drawing.Imaging.ImageFormat.Png);
            }
            using (var fuentes = new Fuentes())
            {
                var c = new ContextoResumen
                {
                    Datos = datos, Avisos = avisos, Contenido = ajustes.Contenido, Umbrales = ajustes.Umbrales,
                    EnBarra = true, Alto = 46, AnchoMaximo = 1800, ProximaTick = Environment.TickCount64 + 42_000,
                };
                using var bmp = SeleccionResumen.Bitmap(SeleccionResumen.Barra(ajustes.Barra.Estilo), c, 1f, fuentes);
                bmp.Save(args[3], System.Drawing.Imaging.ImageFormat.Png);
            }
            return;
        }

        // Capturas para el README (anonimizadas, correos tapados): --capturas estado.json carpeta
        if (args.Length == 3 && args[0] == "--capturas")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Capturas.Generar(args[1], args[2]);
            return;
        }

        // Revision de diseño con la escala real y los ajustes del usuario (solo local): --revision estado.json carpeta
        if (args.Length == 3 && args[0] == "--revision")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Revision.Generar(args[1], args[2]);
            return;
        }

        // Una sola copia: si ya esta en la bandeja, no se abre otra.
        using var unica = new Mutex(true, "Local\\PanelEquipos.Bandeja", out bool primera);
        if (!primera) return;

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Bandeja());
    }
}
