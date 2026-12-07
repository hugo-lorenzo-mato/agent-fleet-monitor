using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PanelEquipos;

/// Base de las ventanas propias (ficha y barra): sin marco, siempre encima,
/// sin robar el foco, arrastrables (cuando no estan ancladas en la barra) y
/// respetuosas con pantalla completa, barra auto-oculta y paneles del sistema.
internal abstract class Flotante : Form
{
    public double Zoom { get; set; } = 1.25;

    /// Cuando es true, la ventana vive integrada dentro de la barra de Windows 11:
    /// sin sombra (CS_DROPSHADOW), sin esquinas redondeadas DWM y con fondo de barra.
    protected virtual bool ModoBarra => false;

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
            if (!ModoBarra) cp.ClassStyle |= 0x20000; // sombra solo en ventanas flotantes
            return cp;
        }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int valor, int tam);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? clase, string? titulo);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr padre, IntPtr despues, string? clase, string? titulo);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int pquns);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)]
    struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        AplicarEstiloVentana();
    }

    protected void AplicarEstiloVentana()
    {
        if (!IsHandleCreated) return;
        try
        {
            if (ModoBarra)
            {
                int recto = 1; // DWMWCP_DONOTROUND
                DwmSetWindowAttribute(Handle, 33, ref recto, sizeof(int));
                int sinBorde = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
                DwmSetWindowAttribute(Handle, 34, ref sinBorde, sizeof(int));
            }
            else
            {
                int redondo = 2; // DWMWCP_ROUND (Windows 11)
                DwmSetWindowAttribute(Handle, 33, ref redondo, sizeof(int));
                int borde = Formato.Borde.R | Formato.Borde.G << 8 | Formato.Borde.B << 16;
                DwmSetWindowAttribute(Handle, 34, ref borde, sizeof(int));
            }
        }
        catch { /* Windows 10: sin atributos DWM de Win11 */ }
    }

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

    public static bool HayPanelDelSistema()
    {
        if (PanelesSistema.Contains(Clase(GetForegroundWindow()))) return true;
        return Abierta(FindWindow("TopLevelWindowForOverflowXamlIsland", null)) || Abierta(FindWindow("NotifyIconOverflowWindow", null));
    }

    /// True cuando hay un video, juego o presentacion a pantalla completa.
    public static bool HayPantallaCompleta()
    {
        try
        {
            if (SHQueryUserNotificationState(out int st) == 0)
                return st is 2 or 3 or 4; // QUNS_BUSY, QUNS_RUNNING_D3D_FULL_SCREEN, QUNS_PRESENTATION_MODE
        }
        catch { }
        return false;
    }

    /// True si la barra de tareas esta configurada para ocultarse automaticamente.
    public static bool BarraAutoOculta()
    {
        try
        {
            var abd = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
            uint st = (uint)SHAppBarMessage(4 /* ABM_GETSTATE */, ref abd);
            return (st & 1 /* ABS_AUTOHIDE */) != 0;
        }
        catch { return false; }
    }

    /// True si los iconos de la barra de Windows 11 estan alineados a la izquierda (TaskbarAl == 0).
    public static bool IconosBarraIzquierda()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return k?.GetValue("TaskbarAl") is int v && v == 0;
        }
        catch { return false; }
    }

    /// Geometria real de la barra de tareas principal y de TrayNotifyWnd.
    public static (Rectangle barra, Rectangle tray, bool visible)? GeometriaBarraPrincipal()
    {
        var tb = FindWindow("Shell_TrayWnd", null);
        if (tb == IntPtr.Zero || !GetWindowRect(tb, out var r) || r.R <= r.L || r.B <= r.T)
            return null;
        var rectBarra = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        var tn = FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null);
        Rectangle rectTray;
        if (tn != IntPtr.Zero && GetWindowRect(tn, out var rt) && rt.R > rt.L)
            rectTray = Rectangle.FromLTRB(rt.L, rt.T, rt.R, rt.B);
        else
            rectTray = new Rectangle(rectBarra.Right - 220, rectBarra.Top, 220, rectBarra.Height);

        // Si esta auto-oculta, solo consideramos visible si sobresale en pantalla (> 6 px).
        var scr = Screen.FromRectangle(rectBarra).Bounds;
        var vis = Rectangle.Intersect(rectBarra, scr);
        bool esVisible = IsWindowVisible(tb) && vis.Height >= 24 && vis.Width >= 200;
        return (rectBarra, rectTray, esVisible);
    }

    static bool TocaBarraDeTareas(Rectangle b)
    {
        bool toca = false;
        EnumWindows((h, _) =>
        {
            string c = Clase(h);
            if ((c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") &&
                GetWindowRect(h, out var r) && b.IntersectsWith(Rectangle.FromLTRB(r.L, r.T, r.R, r.B)))
            {
                toca = true;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return toca;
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
            "titulo" => new Font(Formato.SansDisplay, px(12.5f), FontStyle.Bold, GraphicsUnit.Pixel),
            "equipo" => new Font(Formato.SansDisplay, px(11.5f), FontStyle.Bold, GraphicsUnit.Pixel),
            "fuerte" => new Font(Formato.Sans, px(9.5f), FontStyle.Bold, GraphicsUnit.Pixel),
            "etiqueta" => new Font(Formato.SansSemi, px(8.8f), FontStyle.Regular, GraphicsUnit.Pixel),
            "peq" => new Font(Formato.Sans, px(8.4f), FontStyle.Regular, GraphicsUnit.Pixel),
            "peqbold" => new Font(Formato.Sans, px(8.4f), FontStyle.Bold, GraphicsUnit.Pixel),
            "micro" => new Font(Formato.Sans, px(7.6f), FontStyle.Bold, GraphicsUnit.Pixel),
            "num" => new Font(Formato.Mono, px(9.8f), FontStyle.Bold, GraphicsUnit.Pixel),
            "numgrande" => new Font(Formato.Mono, px(10.4f), FontStyle.Bold, GraphicsUnit.Pixel),
            "numpeq" => new Font(Formato.Mono, px(8.1f), FontStyle.Regular, GraphicsUnit.Pixel),
            "numpeqbold" => new Font(Formato.Mono, px(8.1f), FontStyle.Bold, GraphicsUnit.Pixel),
            _ => new Font(Formato.Sans, px(9.3f), FontStyle.Regular, GraphicsUnit.Pixel),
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

    static GraphicsPath RutaRedondeada(Rectangle r, int radio)
    {
        radio = Math.Min(radio, Math.Min(r.Width, r.Height) / 2);
        var path = new GraphicsPath();
        int d = radio * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected static void Redondeado(Graphics g, Color c, Rectangle r, int radio)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var b = new SolidBrush(c);
        if (radio <= 0) { g.FillRectangle(b, r); return; }
        using var path = RutaRedondeada(r, radio);
        g.FillPath(b, path);
    }

    protected static void RedondeadoConBorde(Graphics g, Color relleno, Color borde, Rectangle r, int radio)
    {
        if (r.Width <= 1 || r.Height <= 1) return;
        var rr = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
        using var path = RutaRedondeada(rr, radio);
        using var b = new SolidBrush(relleno);
        g.FillPath(b, path);
        using var p = new Pen(borde, 1f);
        g.DrawPath(p, path);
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
