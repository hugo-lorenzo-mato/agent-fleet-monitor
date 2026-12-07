using System.Drawing.Drawing2D;

namespace PanelEquipos;

/// Resumen de la flota con dos modos fijos al construir la instancia (pueden
/// convivir ambos abiertos a la vez):
///   - enBarra=true : integrado en la barra de Windows 11, sin sombra ni bordes
///                    DWM. Estilos Cápsulas, Tabla compacta o Mínimo; las medidas
///                    escalan con el DPI real y nunca pasan del hueco libre.
///   - enBarra=false: tira flotante movible (Tabla clásica o Cápsulas), con su
///                    propio tamaño y posicion guardada dentro de WorkingArea.
internal sealed class Resumen : Flotante
{
    public Estado? Datos { get; set; }
    public ResultadoAvisos Avisos { get; set; } = ResultadoAvisos.Vacio;
    public string? Error { get; set; }
    public bool Leyendo { get; set; }
    public long? ProximaTick { get; set; }
    public Ajustes Ajustes { get; set; }

    public bool EsBarra { get; }
    protected override bool ModoBarra => EsBarra;

    public event Action? Pulsada;

    Size _compuesto;
    int _altoBarra, _anchoMax;
    bool _recolocarPendiente;

    public Resumen(bool enBarra, Ajustes ajustes)
    {
        EsBarra = enBarra;
        Ajustes = ajustes;
        Text = enBarra ? "Agent Fleet Monitor (barra)" : "Agent Fleet Monitor (tira)";
        Arrastrable = !enBarra;
        Cursor = Cursors.Hand;
    }

    protected override void Pulsado(Point p) => Pulsada?.Invoke();
    protected override bool PuedeArrastrarDesde(Point p) => true;

    /// La tira usa la Tabla clásica para la cuenta atrás (se repinta cada segundo).
    public bool MuestraCuentaAtras => !EsBarra && Ajustes.Tira.Estilo == EstiloTira.TablaClasica && Ajustes.Contenido.CuentaAtras;

    IEstiloResumen Estilo => EsBarra ? SeleccionResumen.Barra(Ajustes.Barra.Estilo) : SeleccionResumen.Tira(Ajustes.Tira.Estilo);

    ContextoResumen Contexto(bool clara) => new()
    {
        Datos = Datos, Avisos = Avisos, Contenido = Ajustes.Contenido, Umbrales = Ajustes.Umbrales,
        EnBarra = EsBarra, Clara = clara, Alto = _altoBarra,
        Disposicion = EsBarra ? Ajustes.Barra.Disposicion : Ajustes.Tira.Disposicion,
        AnchoMaximo = _anchoMax, Error = Error, Leyendo = Leyendo, ProximaTick = ProximaTick,
    };

    Size Medir() => Estilo.Componer(new Lienzo(null, Escala, Fuentes, Formato.Fondo), Contexto(EsBarra && Formato.BarraClara()));

    /// Coloca la ventana: en la barra, pegada a la bandeja y sin pasar del hueco
    /// libre (ni del ancho maximo elegido); la tira, dentro de WorkingArea.
    public void Recolocar(Point? guardada)
    {
        _recolocarPendiente = false;
        if (EsBarra)
        {
            Zoom = Ajustes.ZoomBarra(Ajustes.Barra.Tamano);
            if (GeometriaBarraPrincipal() is not { } geo) return;
            float dpi = DeviceDpi / 96f;
            int D(double v) => (int)Math.Round(v * dpi);
            _altoBarra = Math.Max(D(30), geo.barra.Height - D(2));
            double fraccionIconos = IconosBarraIzquierda() ? 0.28 : 0.56;
            int libre = geo.tray.Left - (geo.barra.Left + (int)(geo.barra.Width * fraccionIconos)) - D(14);
            libre = Math.Max(D(120), libre);
            _anchoMax = Ajustes.Barra.AnchoMaximo > 0 ? Math.Min(libre, D(Ajustes.Barra.AnchoMaximo)) : libre;
            _compuesto = Medir();
            int w = Math.Min(_compuesto.Width, Math.Max(_anchoMax, D(60)));
            int h = Math.Min(_compuesto.Height, geo.barra.Height);
            int x = Math.Max(geo.barra.Left + D(8), geo.tray.Left - w - D(10));
            int y = geo.barra.Top + (geo.barra.Height - h) / 2;
            Bounds = new Rectangle(x, y, w, h);
            Invalidate();
            return;
        }

        Zoom = Ajustes.ZoomTira(Ajustes.Tira.Tamano);
        Point? origen = guardada ?? (Visible ? Location : null);
        var pantalla = Screen.FromPoint(origen ?? new Point(Screen.PrimaryScreen!.Bounds.Right - 1, Screen.PrimaryScreen.Bounds.Bottom - 1));
        var area = pantalla.WorkingArea;
        _altoBarra = 0;
        _anchoMax = Math.Max(S(200), area.Width - S(16));
        _compuesto = Medir();
        int wf = Math.Min(_compuesto.Width, area.Width), hf = Math.Min(_compuesto.Height, area.Height);
        int xf = origen?.X ?? area.Right - wf - S(14);
        int yf = origen?.Y ?? area.Bottom - hf - S(10);
        xf = Math.Clamp(xf, area.Left, Math.Max(area.Left, area.Right - wf));
        yf = Math.Clamp(yf, area.Top, Math.Max(area.Top, area.Bottom - hf));
        Bounds = new Rectangle(xf, yf, wf, hf);
        Invalidate();
    }

    protected override void AlCambiarDpi()
    {
        if (Visible) Recolocar(null);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool clara = EsBarra && Formato.BarraClara();
        var p = Paleta.Para(EsBarra, clara);
        BackColor = p.Fondo;
        g.Clear(p.Fondo);
        var l = new Lienzo(g, Escala, Fuentes, p.Fondo);
        var tam = Estilo.Componer(l, Contexto(clara));
        if (tam != _compuesto && Visible && !_recolocarPendiente)
        {
            _recolocarPendiente = true;
            BeginInvoke(() => { if (!IsDisposed) Recolocar(null); });
        }
    }
}
