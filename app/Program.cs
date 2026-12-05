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
            var datos = System.Text.Json.JsonSerializer.Deserialize<Estado>(File.ReadAllText(args[1]));
            using (var ficha = new Ficha { ZoomPedido = zoom, Datos = datos, UltimaLectura = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 18, Proxima = Environment.TickCount64 + 42_000 })
            using (var bmp = ficha.Renderizar(args.Length > 6 ? new Rectangle(0, 0, int.Parse(args[5]), int.Parse(args[6])) : null)) bmp.Save(args[2], System.Drawing.Imaging.ImageFormat.Png);
            using (var res = new Resumen { Zoom = zoom, Datos = datos, Proxima = Environment.TickCount64 + 42_000 })
            using (var bmp = res.Renderizar()) bmp.Save(args[3], System.Drawing.Imaging.ImageFormat.Png);
            return;
        }

        // Capturas para el README (correos tapados): --capturas estado.json carpeta
        if (args.Length == 3 && args[0] == "--capturas")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Capturas.Generar(args[1], args[2]);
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
