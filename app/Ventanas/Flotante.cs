using System.Runtime.InteropServices;

namespace PanelEquipos;

/// Base de las ventanas propias (ficha, barra y tira): sin marco, por encima
/// (configurable), sin robar el foco salvo que se pida (ficha fija), arrastrables
/// cuando no van ancladas en la barra y respetuosas con pantalla completa,
/// barra auto-oculta y paneles del sistema.
internal abstract class Flotante : Form
{
    public double Zoom { get; set; } = 1.25;

    /// Cuando es true, la ventana vive integrada dentro de la barra de Windows 11:
    /// sin sombra (CS_DROPSHADOW), sin esquinas redondeadas DWM y con fondo de barra.
    protected virtual bool ModoBarra => false;

    /// Se puede arrastrar con el raton (al soltar se avisa con la nueva posicion).
    public bool Arrastrable { get; set; }
    public event Action<Point>? Movida;

    /// Fuentes por escala real (DPI del monitor x tamaño): se limpian al cambiar de DPI.
    protected readonly Fuentes Fuentes = new();

    /// Zonas clicables del ultimo pintado.
    protected List<Zona> Zonas { get; set; } = new();

    bool _siempreEncima = true;
    bool _activable;

    protected Flotante()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Formato.Fondo;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    /// Por encima de las demas ventanas (la ficha fija puede quedar «normal»).
    public bool SiempreEncima
    {
        get => _siempreEncima;
        set
        {
            if (_siempreEncima == value) return;
            _siempreEncima = value;
            TopMost = value;
        }
    }

    /// Activable: recibe el foco al pulsarla (teclado, Esc). Por defecto no
    /// lo roba (WS_EX_NOACTIVATE), para no interrumpir lo que se esta haciendo.
    public bool Activable
    {
        get => _activable;
        set
        {
            if (_activable == value) return;
            _activable = value;
            if (!IsHandleCreated) return;
            long ex = GetWindowLongPtr(Handle, GWL_EXSTYLE).ToInt64();
            ex = value ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE;
            SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(ex));
        }
    }

    protected override bool ShowWithoutActivation => true;

    const int GWL_EXSTYLE = -20;
    const long WS_EX_NOACTIVATE = 0x08000000;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80; // TOOLWINDOW
            if (!_activable) cp.ExStyle |= (int)WS_EX_NOACTIVATE;
            if (_siempreEncima) cp.ExStyle |= 0x8; // TOPMOST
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
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? clase, string? titulo);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr padre, IntPtr despues, string? clase, string? titulo);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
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
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { /* Windows 10: sin atributos DWM de Win11 */ }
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
        catch (EntryPointNotFoundException) { }
        return false;
    }

    /// True si la barra de tareas esta configurada para ocultarse automaticamente.
    public static bool BarraAutoOculta()
    {
        var abd = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
        uint st = (uint)SHAppBarMessage(4 /* ABM_GETSTATE */, ref abd);
        return (st & 1 /* ABS_AUTOHIDE */) != 0;
    }

    static bool? _iconosIzquierda;

    /// True si los iconos de la barra de Windows 11 estan alineados a la izquierda
    /// (TaskbarAl == 0). Cacheado; se invalida con WM_SETTINGCHANGE.
    public static bool IconosBarraIzquierda()
    {
        if (_iconosIzquierda is bool b) return b;
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            _iconosIzquierda = k?.GetValue("TaskbarAl") is int v && v == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            _iconosIzquierda = false;
        }
        return _iconosIzquierda.Value;
    }

    public static void InvalidarAjustesBarra() => _iconosIzquierda = null;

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

        // Si esta auto-oculta, solo consideramos visible si sobresale en pantalla.
        var scr = Screen.FromRectangle(rectBarra).Bounds;
        var vis = Rectangle.Intersect(rectBarra, scr);
        bool esVisible = IsWindowVisible(tb) && vis.Height >= 24 && vis.Width >= 200;
        return (rectBarra, rectTray, esVisible);
    }

    /// DPI de la barra de tareas principal (para el icono de la bandeja).
    public static uint DpiBarra()
    {
        var tb = FindWindow("Shell_TrayWnd", null);
        try { return tb != IntPtr.Zero ? Math.Max(96u, GetDpiForWindow(tb)) : 96u; }
        catch (EntryPointNotFoundException) { return 96u; }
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
        if (!_siempreEncima || !IsHandleCreated || !Visible || !TocaBarraDeTareas(Bounds) || HayPanelDelSistema()) return;
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // TOPMOST, NOSIZE|NOMOVE|NOACTIVATE
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Fuentes.Limpiar();
        AlCambiarDpi();
    }

    /// Se llama tras un cambio de DPI (otro monitor o escala): recalcular y recolocar.
    protected virtual void AlCambiarDpi() => Invalidate();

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

    protected bool EnZona(Point p) => Zonas.Any(z => z.Rect.Contains(p));

    protected virtual bool PuedeArrastrarDesde(Point p) => !EnZona(p);

    protected virtual void Pulsado(Point p)
    {
        foreach (var z in Zonas.ToList())
            if (z.Rect.Contains(p)) { z.Accion(); Invalidate(); return; }
    }

    // ---- Escala ---------------------------------------------------------------
    protected float Escala => (float)(DeviceDpi / 96.0 * Zoom);
    protected int S(double v) => (int)Math.Round(v * Escala);

    protected override void Dispose(bool disposing)
    {
        if (disposing) Fuentes.Dispose();
        base.Dispose(disposing);
    }
}
