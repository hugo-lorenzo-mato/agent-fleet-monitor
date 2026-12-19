namespace PanelEquipos;

/// Modo --revision: dibuja todas las variantes de diseño (barra, tira y ficha en
/// cada estilo, disposicion, tamaño y pestaña) con la escala real de la pantalla
/// principal y los ajustes del usuario, para revisar alineaciones sin tocar la
/// aplicacion en marcha. No anonimiza: las imagenes son solo para uso local.
internal static class Revision
{
    public static void Generar(string estadoJson, string carpeta)
    {
        Directory.CreateDirectory(carpeta);
        var datos = Estado.Leer(File.ReadAllText(estadoJson));
        var ajustes = AlmacenAjustes.Cargar(AlmacenAjustes.RutaPorDefecto, out _);
        var reloj = new RelojFijo(datos is { Generado: > 0 } ? datos.Generado + 20 : RelojSistema.Instancia.Ahora);
        var avisos = Avisos.Evaluar(datos, ajustes.Umbrales, null, reloj);
        long proxima = Environment.TickCount64 + 42_000;
        var pantalla = Screen.PrimaryScreen!;
        using var fuentes = new Fuentes();
        using var medidor = new Form();
        float dpi = medidor.DeviceDpi / 96f;
        int altoBarra = Math.Max((int)Math.Round(30 * dpi), pantalla.Bounds.Bottom - pantalla.WorkingArea.Bottom - (int)Math.Round(2 * dpi));
        string Ruta(string n) => Path.Combine(carpeta, n);

        // Barra de tareas: los tres estilos, cada disposicion y tamaño.
        foreach (var est in Enum.GetValues<EstiloBarra>())
            foreach (var disp in Enum.GetValues<DisposicionBarra>())
                foreach (var tam in new[] { Tamano.Pequeno, Tamano.Normal, Tamano.Grande })
                {
                    var c = new ContextoResumen
                    {
                        Datos = datos, Avisos = avisos, Contenido = ajustes.Contenido, Umbrales = ajustes.Umbrales,
                        EnBarra = true, Alto = altoBarra, Disposicion = disp, AnchoMaximo = (int)(pantalla.Bounds.Width * 0.5),
                        ProximaTick = proxima, Ahora = reloj.Ahora,
                    };
                    using var bmp = SeleccionResumen.Bitmap(SeleccionResumen.Barra(est), c, (float)(Ajustes.ZoomBarra(tam) * dpi), fuentes);
                    bmp.Save(Ruta($"barra-{est}-{disp}-{tam}.png"));
                }

        // Tira flotante: los dos estilos, cada disposicion y tamaño.
        foreach (var est in Enum.GetValues<EstiloTira>())
            foreach (var disp in Enum.GetValues<DisposicionBarra>())
                foreach (var tam in Enum.GetValues<Tamano>())
                {
                    var c = new ContextoResumen
                    {
                        Datos = datos, Avisos = avisos, Contenido = ajustes.Contenido, Umbrales = ajustes.Umbrales,
                        EnBarra = false, Alto = 0, Disposicion = disp, AnchoMaximo = pantalla.WorkingArea.Width - (int)(16 * dpi),
                        ProximaTick = proxima, Ahora = reloj.Ahora,
                    };
                    using var bmp = SeleccionResumen.Bitmap(SeleccionResumen.Tira(est), c, (float)(Ajustes.ZoomTira(tam) * dpi), fuentes);
                    bmp.Save(Ruta($"tira-{est}-{disp}-{tam}.png"));
                }

        // Ficha: estilo x tamaño x pestaña, ajustada al area de trabajo real.
        foreach (var est in Enum.GetValues<EstiloFicha>())
            foreach (var tam in Enum.GetValues<Tamano>())
                foreach (var filtro in new[] { "agentes", "todos", "avisos", "red" })
                {
                    using var f = new Ficha { ZoomPedido = Ajustes.ZoomFicha(tam), ZoomMinimo = Ajustes.ZoomFichaMinimo(tam), ColumnasPedidas = ajustes.Ficha.Columnas };
                    f.R.Datos = datos;
                    f.R.Avisos = avisos;
                    f.R.AhoraFijo = reloj.Ahora;
                    f.R.Estilo = est;
                    f.R.Contenido = ajustes.Contenido;
                    f.R.Umbrales = ajustes.Umbrales;
                    f.R.ProximaTick = proxima;
                    f.R.OcultarCorreos = true;
                    f.R.Filtro = filtro;
                    using var bmp = f.Renderizar(pantalla.WorkingArea);
                    bmp.Save(Ruta($"ficha-{est}-{tam}-{filtro}.png"));
                }
        Console.WriteLine($"dpi={dpi * 96:0} alto barra={altoBarra} area={pantalla.WorkingArea}");
    }
}
