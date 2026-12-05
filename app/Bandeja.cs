using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace PanelEquipos;

/// Icono de la bandeja: muestra la cuota mas alta de todos los equipos y, al
/// pasar el raton, la ficha con el detalle. Cada 60 s lanza el recolector en
/// el Ubuntu de este equipo (wsl.exe) y lee el JSON que devuelve.
internal sealed class Bandeja : ApplicationContext
{
    const string Distro = "Ubuntu";
    const string Recolector = "$HOME/.local/share/panel-equipos/recolector.sh";
    const string ClaveInicio = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string NombreInicio = "PanelEquipos";

    readonly NotifyIcon _icono = new();
    readonly Ficha _ficha = new();
    readonly Resumen _resumen = new();
    readonly Ajustes _ajustes = Ajustes.Cargar();
    readonly System.Windows.Forms.Timer _refresco = new() { Interval = 60_000 };
    readonly System.Windows.Forms.Timer _raton = new() { Interval = 120 };
    readonly System.Windows.Forms.Timer _pulso = new() { Interval = 1000 };
    readonly ToolStripMenuItem _menuInicio, _menuFija, _menuResumen;
    readonly ToolStripMenuItem[] _menuZoom;
    readonly HashSet<string> _avisados = new();

    IntPtr _hIcono;
    bool _leyendo;
    long _ultimoMovIcono;
    Point _posIcono;
    long _fueraDesde;
    long _proxima; // TickCount64 de la proxima lectura

    public Bandeja()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Actualizar ahora", null, async (_, _) => await Leer());
        menu.Items.Add(new ToolStripSeparator());
        _menuFija = new ToolStripMenuItem("Ficha fija en pantalla", null, (_, _) => Fijar(!_ficha.Fija));
        _menuResumen = new ToolStripMenuItem("Resumen junto a la barra", null, (_, _) => VerResumen(!_ajustes.Resumen));
        var tam = new ToolStripMenuItem("Tamaño");
        _menuZoom = new[] { ("Normal", 1.0), ("Grande", 1.25), ("Muy grande", 1.5) }
            .Select(z => new ToolStripMenuItem(z.Item1, null, (_, _) => CambiarZoom(z.Item2)) { Tag = z.Item2 }).ToArray();
        tam.DropDownItems.AddRange(_menuZoom);
        menu.Items.AddRange(new ToolStripItem[] { _menuFija, _menuResumen, tam, new ToolStripSeparator() });
        _menuInicio = new ToolStripMenuItem("Iniciar con Windows", null, (_, _) => CambiarInicio());
        menu.Items.Add(_menuInicio);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => Salir());
        menu.Opening += (_, _) =>
        {
            _menuInicio.Checked = InicioActivo();
            _menuFija.Checked = _ficha.Fija;
            _menuResumen.Checked = _ajustes.Resumen;
            foreach (var m in _menuZoom) m.Checked = Math.Abs((double)m.Tag! - _ajustes.Zoom) < 0.01;
        };

        _icono.ContextMenuStrip = menu;
        _icono.Text = ""; // sin tooltip de Windows: la ficha ocupa su lugar
        PonerIcono(null, cargando: true);
        _icono.Visible = true;

        _ficha.ZoomPedido = _resumen.Zoom = _ajustes.Zoom;
        _resumen.ContextMenuStrip = menu;
        _ficha.ContextMenuStrip = menu;

        _icono.MouseMove += (_, _) =>
        {
            _ultimoMovIcono = Environment.TickCount64;
            _posIcono = Cursor.Position;
            if (!_ficha.Visible) Mostrar(null);
        };
        _icono.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Fijar(!_ficha.Fija); };

        _resumen.MouseMove += (_, _) => { if (!_ficha.Visible) Mostrar(_resumen.Bounds); };
        _resumen.Pulsada += () => Fijar(!_ficha.Fija);
        _resumen.Movida += p => { _ajustes.ResumenX = p.X; _ajustes.ResumenY = p.Y; _ajustes.Guardar(); };
        _ficha.Movida += p => { _ajustes.FijaX = p.X; _ajustes.FijaY = p.Y; _ajustes.Guardar(); };
        _ficha.Cerrar += () => Fijar(false);

        _raton.Tick += (_, _) => VigilarRaton();
        _pulso.Tick += (_, _) => Pulso();
        _refresco.Tick += async (_, _) => await Leer();
        _refresco.Start();
        Programar();
        _pulso.Start();

        if (_ajustes.Resumen) { _resumen.Recolocar(Guardada(_ajustes.ResumenX, _ajustes.ResumenY)); _resumen.Show(); }
        if (_ajustes.Fija) Fijar(true);
        _ = Leer();
    }

    static Point? Guardada(int? x, int? y) => x is int a && y is int b ? new Point(a, b) : null;

    // ---- Ficha: emergente al pasar el raton, o fija ------------------------
    void Mostrar(Rectangle? desdeResumen)
    {
        _ficha.Recolocar(Cursor.Position, encimaDe: desdeResumen);
        if (!_ficha.Visible) _ficha.Show();
        _fueraDesde = 0;
        _raton.Start();
    }

    void Ocultar()
    {
        _ficha.Hide();
        _raton.Stop();
    }

    void Fijar(bool fijar)
    {
        _ficha.Fija = fijar;
        if (_ajustes.Fija != fijar) { _ajustes.Fija = fijar; _ajustes.Guardar(); }
        if (fijar)
        {
            _ficha.Recolocar(Cursor.Position, Guardada(_ajustes.FijaX, _ajustes.FijaY));
            if (!_ficha.Visible) _ficha.Show();
            _raton.Stop();
        }
        else Ocultar();
    }

    void VerResumen(bool ver)
    {
        _ajustes.Resumen = ver;
        _ajustes.Guardar();
        if (ver) { _resumen.Recolocar(Guardada(_ajustes.ResumenX, _ajustes.ResumenY)); _resumen.Show(); }
        else _resumen.Hide();
    }

    void CambiarZoom(double z)
    {
        _ajustes.Zoom = z;
        _ajustes.Guardar();
        _ficha.ZoomPedido = _resumen.Zoom = z;
        if (_resumen.Visible) _resumen.Recolocar(null);
        if (_ficha.Visible) _ficha.Recolocar(null);
    }

    /// Cada segundo: refresca los "hace N s" y vuelve a ponerse encima de la
    /// barra de tareas, que al pulsarla pasa por delante de las ventanas.
    /// Reinicia la cuenta de 60 s y la comparte con la tira y la ficha.
    void Programar()
    {
        _refresco.Stop();
        _refresco.Start();
        _proxima = Environment.TickCount64 + _refresco.Interval;
        _resumen.Proxima = _ficha.Proxima = _proxima;
    }

    void Pulso()
    {
        _resumen.Leyendo = _ficha.Leyendo = _leyendo;
        if (_resumen.Visible) _resumen.Invalidate();
        if (_ficha.Visible) { _ficha.Invalidate(); _ficha.ReafirmarEncima(); }
        if (_resumen.Visible) _resumen.ReafirmarEncima();
    }

    void VigilarRaton()
    {
        if (!_ficha.Visible || _ficha.Fija) { _raton.Stop(); return; }
        long ahora = Environment.TickCount64;
        var p = Cursor.Position;
        bool dentro(Rectangle r) { r.Inflate(6, 6); return r.Contains(p); }
        bool sobreFicha = dentro(_ficha.Bounds);
        bool sobreResumen = _resumen.Visible && dentro(_resumen.Bounds);
        // Windows solo avisa cuando el raton SE MUEVE sobre el icono: si sigue
        // quieto en el mismo punto, sigue encima.
        bool sobreIcono = ahora - _ultimoMovIcono < 250 ||
                          (Math.Abs(p.X - _posIcono.X) <= 1 && Math.Abs(p.Y - _posIcono.Y) <= 1);

        if (sobreFicha || sobreIcono || sobreResumen) _fueraDesde = 0;
        else
        {
            if (_fueraDesde == 0) _fueraDesde = ahora;
            if (ahora - _fueraDesde > 350) Ocultar();
        }
    }

    // ---- Lectura del recolector -------------------------------------------
    async Task Leer()
    {
        if (_leyendo) return;
        _leyendo = true;
        _resumen.Leyendo = _ficha.Leyendo = true;
        _resumen.Invalidate(); _ficha.Invalidate();
        try
        {
            var psi = new ProcessStartInfo("wsl.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[] { "-d", Distro, "--exec", "bash", "-c", Recolector }) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("no se pudo lanzar wsl.exe");
            var salida = proc.StandardOutput.ReadToEndAsync();
            var errores = proc.StandardError.ReadToEndAsync();
            using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try { await proc.WaitForExitAsync(limite.Token); }
            catch (OperationCanceledException) { try { proc.Kill(true); } catch { } throw new TimeoutException("el recolector tardó más de 90 s"); }

            string json = (await salida).Trim();
            var estado = JsonSerializer.Deserialize<Estado>(json) ?? throw new InvalidDataException("respuesta vacía");
            if (estado.Equipos.Count == 0) throw new InvalidDataException("sin equipos" + Resumen(await errores));
            _ficha.Datos = _resumen.Datos = estado;
            _ficha.Error = _resumen.Error = null;
            _ficha.UltimaLectura = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Avisar(estado);
        }
        catch (Exception ex)
        {
            _ficha.Error = _resumen.Error = ex.Message;
        }
        finally
        {
            _leyendo = false;
            _resumen.Leyendo = _ficha.Leyendo = false;
            Programar();
            PonerIcono(_ficha.Datos, cargando: false);
            if (_ficha.Visible) _ficha.Recolocar(null);
            if (_resumen.Visible) _resumen.Recolocar(null);
        }
    }

    static string Resumen(string err) => string.IsNullOrWhiteSpace(err) ? "" : ": " + err.Trim().Split('\n')[0];

    // ---- Avisos por encima del 85 % ---------------------------------------
    void Avisar(Estado e)
    {
        foreach (var (equipo, servicio, cuenta, pct, reset) in Cuotas(e))
        {
            if (pct < 85) continue;
            string clave = $"{servicio}|{cuenta}|{reset}";
            if (!_avisados.Add(clave)) continue;
            _icono.ShowBalloonTip(8000, $"{servicio}: cuota al {Math.Round(pct)} %",
                $"{equipo} · {cuenta}", ToolTipIcon.Warning);
        }
    }

    /// Todas las cuotas conocidas: (equipo, servicio, cuenta, % consumido, reinicio).
    static IEnumerable<(string, string, string, double, long)> Cuotas(Estado e)
    {
        foreach (var q in e.Equipos)
        {
            if (q.Claude is { } c)
            {
                string cta = c.Email ?? "?";
                if (c.Semanal?.Pct is double s) yield return (q.Nombre, "Claude", cta, s, c.Semanal.Reset ?? 0);
                if (c.Cinco?.Pct is double f) yield return (q.Nombre, "Claude 5 h", cta, f, c.Cinco.Reset ?? 0);
                foreach (var m in c.Modelos ?? new())
                    if (m.Pct is double mp) yield return (q.Nombre, $"Claude {m.Nombre}", cta, mp, m.Reset ?? 0);
            }
            if (q.Codex?.Semanal?.Pct is double x) yield return (q.Nombre, "Codex", q.Codex.Email ?? "?", x, q.Codex.Semanal.Reset ?? 0);
        }
    }

    // ---- Icono: la cuota mas alta, en su color -----------------------------
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();

    void PonerIcono(Estado? e, bool cargando)
    {
        double? max = e is null ? null : Cuotas(e).Select(z => (double?)z.Item4).DefaultIfEmpty(null).Max();
        int n;
        try { n = GetSystemMetricsForDpi(49, GetDpiForSystem()); } catch { n = 16; } // SM_CXSMICON
        if (n < 16) n = 16;

        bool gris = cargando || max is null || (_ficha.Error != null && e is null);
        using var bmp = DibujarIcono(gris ? null : max, n);
        IntPtr h = bmp.GetHicon();
        var anterior = _icono.Icon;
        _icono.Icon = Icon.FromHandle(h);
        anterior?.Dispose();
        if (_hIcono != IntPtr.Zero) DestroyIcon(_hIcono);
        _hIcono = h;
    }

    /// Cuadrado redondeado del color del tramo con la cuota mas alta dentro
    /// ("…" en gris sin datos, "!" al 100 %). Tambien lo usa el modo --capturas.
    internal static Bitmap DibujarIcono(double? max, int n)
    {
        var bmp = new Bitmap(n, n);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        Color fondo = max is double m ? Formato.PorPorcentaje(m) : Formato.Gris;
        using (var path = new GraphicsPath())
        {
            float r = n * 0.28f, d = r * 2;
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(n - d - 0.5f, 0, d, d, 270, 90);
            path.AddArc(n - d - 0.5f, n - d - 0.5f, d, d, 0, 90);
            path.AddArc(0, n - d - 0.5f, d, d, 90, 90);
            path.CloseFigure();
            using var b = new SolidBrush(fondo);
            g.FillPath(b, path);
        }
        string t = max is not double v ? "…" : v >= 100 ? "!" : Math.Round(v).ToString("0");
        Color tinta = fondo == Formato.Amarillo ? Formato.Fondo : Color.White;
        float tam = n * (t.Length >= 2 ? 0.60f : 0.74f);
        using var fuente = new Font(Formato.SansDisplay, tam, FontStyle.Bold, GraphicsUnit.Pixel);
        using var tb = new SolidBrush(tinta);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(t, fuente, tb, new RectangleF(-1, 0.5f, n + 2, n), sf);
        return bmp;
    }

    // ---- Inicio con Windows -------------------------------------------------
    static bool InicioActivo()
    {
        using var k = Registry.CurrentUser.OpenSubKey(ClaveInicio);
        return k?.GetValue(NombreInicio) is string v && v.Contains(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
    }

    static void CambiarInicio()
    {
        using var k = Registry.CurrentUser.CreateSubKey(ClaveInicio);
        if (InicioActivo()) k.DeleteValue(NombreInicio, false);
        else k.SetValue(NombreInicio, $"\"{Application.ExecutablePath}\"");
    }

    void Salir()
    {
        _refresco.Stop();
        _raton.Stop();
        _pulso.Stop();
        _icono.Visible = false;
        _resumen.Close();
        _icono.Dispose();
        _ficha.Close();
        if (_hIcono != IntPtr.Zero) DestroyIcon(_hIcono);
        ExitThread();
    }
}
