using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PanelEquipos;

/// Base de las ventanas propias (ficha y resumen): sin marco, oscuras, con
/// esquinas redondeadas, siempre encima, sin robar el foco y arrastrables.
/// Trae la escala (DPI x zoom), las fuentes y las ayudas de dibujo.
internal abstract class Flotante : Form
{
    public double Zoom { get; set; } = 1.25;

    /// Se puede arrastrar con el raton (al soltar se avisa con la nueva posicion).
    public bool Arrastrable { get; set; }
    public event Action<Point>? Movida;

    readonly Dictionary<string, Font> _fuentes = new();
    (int dpi, double zoom) _claveFuentes;
    protected Color FondoTexto = Formato.Fondo;

    protected Flotante()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Formato.Fondo;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80 | 0x08000000 | 0x8; // TOOLWINDOW | NOACTIVATE | TOPMOST
            cp.ClassStyle |= 0x20000;               // sombra
            return cp;
        }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int redondo = 2; // DWMWCP_ROUND (Windows 11)
            DwmSetWindowAttribute(Handle, 33, ref redondo, sizeof(int));
            int borde = Formato.Borde.R | Formato.Borde.G << 8 | Formato.Borde.B << 16;
            DwmSetWindowAttribute(Handle, 34, ref borde, sizeof(int));
        }
        catch { /* Windows 10: sin esquinas redondeadas */ }
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? clase, string? titulo);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int valor, int tam);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    /// Paneles del sistema que deben quedar por delante: iconos ocultos (^),
    /// inicio, busqueda, notificaciones, menus y calendario.
    static readonly string[] PanelesSistema =
    {
        "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow", "Windows.UI.Core.CoreWindow",
        "Xaml_WindowedPopupClass", "XamlExplorerHostIslandWindow", "ControlCenterWindow", "#32768",
    };

    static string Clase(IntPtr h)
    {
        var sb = new System.Text.StringBuilder(256);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    static bool Abierta(IntPtr h)
    {
        if (h == IntPtr.Zero || !IsWindowVisible(h)) return false;
        if (DwmGetWindowAttribute(h, 14, out int oculta, sizeof(int)) == 0 && oculta != 0) return false; // DWMWA_CLOAKED
        return GetWindowRect(h, out var r) && r.R > r.L && r.B > r.T;
    }

    static bool HayPanelDelSistema()
    {
        if (PanelesSistema.Contains(Clase(GetForegroundWindow()))) return true;
        return Abierta(FindWindow("TopLevelWindowForOverflowXamlIsland", null)) || Abierta(FindWindow("NotifyIconOverflowWindow", null));
    }

    static bool TocaBarraDeTareas(Rectangle b)
    {
        foreach (var clase in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            var h = FindWindow(clase, null);
            if (h != IntPtr.Zero && GetWindowRect(h, out var r) && b.IntersectsWith(Rectangle.FromLTRB(r.L, r.T, r.R, r.B))) return true;
        }
        return false;
    }

    /// Si esta encima de la barra de tareas, vuelve a ponerse delante (al pulsar
    /// la barra, esta pasa por delante). Nunca tapa los paneles del sistema.
    public void ReafirmarEncima()
    {
        if (!IsHandleCreated || !Visible || !TocaBarraDeTareas(Bounds) || HayPanelDelSistema()) return;
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // TOPMOST, NOSIZE|NOMOVE|NOACTIVATE
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (Arrastrable && e.Button == MouseButtons.Left && PuedeArrastrarDesde(e.Location))
        {
            var antes = Location;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION
            if (Location != antes) Movida?.Invoke(Location);
            else Pulsado(e.Location);
        }
        else if (e.Button == MouseButtons.Left) Pulsado(e.Location);
    }

    protected virtual bool PuedeArrastrarDesde(Point p) => true;
    protected virtual void Pulsado(Point p) { }

    // ---- Escala y fuentes ---------------------------------------------------
    protected float Escala => (float)(DeviceDpi / 96.0 * Zoom);
    protected int S(double v) => (int)Math.Round(v * Escala);

    protected Font F(string clave)
    {
        if (_claveFuentes != (DeviceDpi, Zoom))
        {
            foreach (var f in _fuentes.Values) f.Dispose();
            _fuentes.Clear();
            _claveFuentes = (DeviceDpi, Zoom);
        }
        if (_fuentes.TryGetValue(clave, out var hecha)) return hecha;
        float px(float pt) => pt * 96f / 72f * Escala;
        Font nueva = clave switch
        {
            "titulo" => new Font(Formato.SansDisplay, px(13), FontStyle.Bold, GraphicsUnit.Pixel),
            "equipo" => new Font(Formato.SansDisplay, px(11), FontStyle.Bold, GraphicsUnit.Pixel),
            "fuerte" => new Font(Formato.Sans, px(9.5f), FontStyle.Bold, GraphicsUnit.Pixel),
            "etiqueta" => new Font(Formato.SansSemi, px(9f), FontStyle.Regular, GraphicsUnit.Pixel),
            "peq" => new Font(Formato.Sans, px(8.5f), FontStyle.Regular, GraphicsUnit.Pixel),
            "num" => new Font(Formato.Mono, px(9.5f), FontStyle.Bold, GraphicsUnit.Pixel),
            "numpeq" => new Font(Formato.Mono, px(8.5f), FontStyle.Regular, GraphicsUnit.Pixel),
            _ => new Font(Formato.Sans, px(9.5f), FontStyle.Regular, GraphicsUnit.Pixel),
        };
        _fuentes[clave] = nueva;
        return nueva;
    }

    // ---- Dibujo ---------------------------------------------------------------
    protected const TextFormatFlags Base = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    protected int Ancho(string t, Font f) => TextRenderer.MeasureText(t, f, Size.Empty, Base).Width;

    protected void Texto(Graphics? g, string t, Font f, Color c, int x, int y, int w = 0, bool derecha = false, bool corta = false)
    {
        if (g is null) return;
        var flags = Base | (derecha ? TextFormatFlags.Right : TextFormatFlags.Left) | (corta ? TextFormatFlags.EndEllipsis : 0);
        int ancho = w > 0 ? w : Ancho(t, f) + 2;
        var r = derecha ? new Rectangle(x - ancho, y, ancho, f.Height + 2) : new Rectangle(x, y, ancho, f.Height + 2);
        TextRenderer.DrawText(g, t, f, r, c, FondoTexto, flags);
    }

    protected static void Redondeado(Graphics g, Color c, Rectangle r, int radio)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        radio = Math.Min(radio, Math.Min(r.Width, r.Height) / 2);
        using var b = new SolidBrush(c);
        if (radio <= 0) { g.FillRectangle(b, r); return; }
        using var path = new GraphicsPath();
        int d = radio * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.FillPath(b, path);
    }

    protected static void Punto(Graphics? g, Color c, int x, int y, int d)
    {
        if (g is null) return;
        using var b = new SolidBrush(c);
        g.FillEllipse(b, x, y, d, d);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var f in _fuentes.Values) f.Dispose();
        base.Dispose(disposing);
    }
}
