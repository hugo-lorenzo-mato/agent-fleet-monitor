using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace PanelEquipos;

/// Icono de la bandeja y orquestador de:
///   - _barra: resumen integrado dentro de la barra de Windows 11 (48 px, 1 fila grande en ultrawide)
///   - _tira : tira flotante movible (independiente, pueden estar ambas abiertas a la vez)
///   - _ficha: ficha de detalle con pestanas y geometria congelada durante la sesion hover
internal sealed class Bandeja : ApplicationContext
{
    const string Distro = "Ubuntu";
    const string Recolector = "$HOME/.local/share/panel-equipos/recolector.sh";
    const string ClaveInicio = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string NombreInicio = "PanelEquipos";
    const long RetrasoHoverMs = 400;

    readonly NotifyIcon _icono = new();
    readonly Ficha _ficha = new();
    readonly Resumen _barra = new(enBarra: true);
    readonly Resumen _tira = new(enBarra: false);
    readonly Ajustes _ajustes = Ajustes.Cargar();
    readonly System.Windows.Forms.Timer _refresco = new() { Interval = 60_000 };
    readonly System.Windows.Forms.Timer _raton = new() { Interval = 100 };
    readonly System.Windows.Forms.Timer _pulso = new() { Interval = 1000 };
    readonly ToolStripMenuItem _menuInicio, _menuFija, _menuBarra, _menuTira;
    readonly ToolStripMenuItem[] _menuZoomFicha, _menuZoomTira;
    readonly HashSet<string> _avisados = new();

    IEnumerable<Resumen> Resumenes { get { yield return _barra; yield return _tira; } }

    IntPtr _hIcono;
    bool _leyendo;
    long _ultimoMovIcono;
    Point _posIcono;
    long _fueraDesde;
    long _graciaHasta;
    long _hoverResumenDesde;
    Resumen? _origenHover;
    long _proxima;
    int _tickPulso;
    bool _barraOcultaPorSistema;

    public Bandeja()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Actualizar ahora", null, async (_, _) => await Leer());
        menu.Items.Add(new ToolStripSeparator());
        _menuFija = new ToolStripMenuItem("Ficha fija en pantalla", null, (_, _) => Fijar(!_ficha.Fija));
        _menuBarra = new ToolStripMenuItem("Resumen en la barra de Windows", null, (_, _) => VerBarra(!_ajustes.ResumenBarra));
        _menuTira = new ToolStripMenuItem("Tira flotante movible", null, (_, _) => VerTira(!_ajustes.ResumenTira));

        var tamFicha = new ToolStripMenuItem("Tamaño de la ficha");
        _menuZoomFicha = new[] { ("Normal", 1.0), ("Grande", 1.25), ("Muy grande", 1.5) }
            .Select(z => new ToolStripMenuItem(z.Item1, null, (_, _) => CambiarZoomFicha(z.Item2)) { Tag = z.Item2 }).ToArray();
        tamFicha.DropDownItems.AddRange(_menuZoomFicha);

        var tamTira = new ToolStripMenuItem("Tamaño de la tira flotante");
        _menuZoomTira = new[] { ("Normal", 1.0), ("Grande", 1.25), ("Muy grande", 1.5) }
            .Select(z => new ToolStripMenuItem(z.Item1, null, (_, _) => CambiarZoomTira(z.Item2)) { Tag = z.Item2 }).ToArray();
        tamTira.DropDownItems.AddRange(_menuZoomTira);

        menu.Items.AddRange(new ToolStripItem[] { _menuFija, _menuBarra, _menuTira, tamFicha, tamTira, new ToolStripSeparator() });
        _menuInicio = new ToolStripMenuItem("Iniciar con Windows", null, (_, _) => CambiarInicio());
        menu.Items.Add(_menuInicio);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => Salir());
        menu.Opening += (_, _) =>
        {
            _menuInicio.Checked = InicioActivo();
            _menuFija.Checked = _ficha.Fija;
            _menuBarra.Checked = _ajustes.ResumenBarra;
            _menuTira.Checked = _ajustes.ResumenTira;
            tamTira.Enabled = _ajustes.ResumenTira;
            foreach (var m in _menuZoomFicha) m.Checked = Math.Abs((double)m.Tag! - _ajustes.Zoom) < 0.01;
            foreach (var m in _menuZoomTira) m.Checked = Math.Abs((double)m.Tag! - _ajustes.ZoomTira) < 0.01;
        };

        _icono.ContextMenuStrip = menu;
        _icono.Text = "Agent Fleet Monitor";
        PonerIcono(null, cargando: true);
        _icono.Visible = true;

        _ficha.ZoomPedido = _ajustes.Zoom;
        _ficha.Filtro = string.IsNullOrEmpty(_ajustes.Filtro) ? "agentes" : _ajustes.Filtro;
        _ficha.ContextMenuStrip = menu;
        _tira.Zoom = _ajustes.ZoomTira;

        foreach (var r in Resumenes)
        {
            r.ContextMenuStrip = menu;
            var inst = r;
            inst.MouseEnter += (_, _) =>
            {
                _origenHover = inst;
                _hoverResumenDesde = Environment.TickCount64;
                _raton.Start();
            };
            inst.MouseMove += (_, _) =>
            {
                if (!_ficha.Visible && _hoverResumenDesde == 0)
                {
                    _origenHover = inst;
                    _hoverResumenDesde = Environment.TickCount64;
                    _raton.Start();
                }
            };
            inst.MouseLeave += (_, _) => { if (_origenHover == inst) _hoverResumenDesde = 0; };
            inst.Pulsada += () => { _origenHover = inst; Fijar(!_ficha.Fija); };
        }
        _tira.Movida += p => { _ajustes.TiraX = p.X; _ajustes.TiraY = p.Y; _ajustes.Guardar(); };

        _icono.MouseMove += (_, _) =>
        {
            _ultimoMovIcono = Environment.TickCount64;
            _posIcono = Cursor.Position;
            if (!_ficha.Visible) Mostrar(null);
        };
        _icono.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Fijar(!_ficha.Fija); };

        _ficha.Movida += p => { _ajustes.FijaX = p.X; _ajustes.FijaY = p.Y; _ajustes.Guardar(); };
        _ficha.Cerrar += () => Fijar(false);
        _ficha.ActualizarPedido += async () => await Leer();
        _ficha.FiltroCambiado += f => { _ajustes.Filtro = f; _ajustes.Guardar(); };
        _ficha.Interaccion += () => { _fueraDesde = 0; _graciaHasta = Environment.TickCount64 + 650; };

        _raton.Tick += (_, _) => VigilarRaton();
        _pulso.Tick += (_, _) => Pulso();
        _refresco.Tick += async (_, _) => await Leer();
        _refresco.Start();
        Programar();
        _pulso.Start();

        if (_ajustes.ResumenBarra) { _barra.Recolocar(null); _barra.Show(); }
        if (_ajustes.ResumenTira) { _tira.Recolocar(Guardada(_ajustes.TiraX, _ajustes.TiraY)); _tira.Show(); }
        if (_ajustes.Fija) Fijar(true);
        _ = Leer();
    }

    static Point? Guardada(int? x, int? y) => x is int a && y is int b ? new Point(a, b) : null;

    void Mostrar(Rectangle? desdeResumen)
    {
        _ficha.IniciarSesionHover(Cursor.Position, desdeResumen);
        if (!_ficha.Visible) _ficha.Show();
        _fueraDesde = 0;
        _raton.Start();
    }

    void Ocultar()
    {
        _ficha.FinalizarSesionHover();
        _ficha.Hide();
        if (_hoverResumenDesde == 0) _raton.Stop();
    }

    void Fijar(bool fijar)
    {
        _ficha.FinalizarSesionHover();
        _ficha.Fija = fijar;
        if (_ajustes.Fija != fijar) { _ajustes.Fija = fijar; _ajustes.Guardar(); }
        if (fijar)
        {
            Rectangle? ancla = _origenHover is { Visible: true } h ? h.Bounds
                             : _barra.Visible ? _barra.Bounds
                             : _tira.Visible ? _tira.Bounds : null;
            _ficha.Recolocar(Cursor.Position, Guardada(_ajustes.FijaX, _ajustes.FijaY), encimaDe: ancla);
            if (!_ficha.Visible) _ficha.Show();
            _hoverResumenDesde = 0;
            _raton.Stop();
        }
        else Ocultar();
    }

    void VerBarra(bool ver)
    {
        _ajustes.ResumenBarra = ver;
        _ajustes.Guardar();
        if (ver) { _barraOcultaPorSistema = false; _barra.Recolocar(null); _barra.Show(); }
        else _barra.Hide();
    }

    void VerTira(bool ver)
    {
        _ajustes.ResumenTira = ver;
        _ajustes.Guardar();
        if (ver) { _tira.Recolocar(Guardada(_ajustes.TiraX, _ajustes.TiraY)); _tira.Show(); }
        else _tira.Hide();
    }

    void CambiarZoomFicha(double z)
    {
        _ajustes.Zoom = z;
        _ajustes.Guardar();
        _ficha.ZoomPedido = z;
        if (_ficha.Visible)
        {
            if (_ficha.Fija) _ficha.Recolocar(null);
            else _ficha.IniciarSesionHover(Cursor.Position, _origenHover is { Visible: true } h ? h.Bounds : null);
        }
    }

    void CambiarZoomTira(double z)
    {
        _ajustes.ZoomTira = z;
        _ajustes.Guardar();
        _tira.Zoom = z;
        if (_tira.Visible) _tira.Recolocar(null);
    }

    void Programar()
    {
        _refresco.Stop();
        _refresco.Start();
        _proxima = Environment.TickCount64 + _refresco.Interval;
        _ficha.Proxima = _proxima;
    }

    void Pulso()
    {
        _tickPulso++;
        _ficha.Leyendo = _leyendo;
        foreach (var r in Resumenes) r.Leyendo = _leyendo;

        if (_ajustes.ResumenBarra)
        {
            bool ocultar = Flotante.HayPantallaCompleta();
            if (!ocultar && Flotante.BarraAutoOculta())
            {
                var geo = Flotante.GeometriaBarraPrincipal();
                ocultar = geo is null || !geo.Value.visible;
            }
            if (ocultar && _barra.Visible) { _barra.Hide(); _barraOcultaPorSistema = true; }
            else if (!ocultar && _barraOcultaPorSistema) { _barraOcultaPorSistema = false; _barra.Recolocar(null); _barra.Show(); }
            else if (!ocultar && _barra.Visible && _tickPulso % 5 == 0) { _barra.Recolocar(null); _barra.ReafirmarEncima(); }
        }

        if (_ficha.Visible)
        {
            _ficha.Invalidate();
            _ficha.ReafirmarEncima();
        }
    }

    void VigilarRaton()
    {
        long ahora = Environment.TickCount64;
        var p = Cursor.Position;
        bool dentro(Rectangle r) { r.Inflate(6, 6); return r.Contains(p); }

        if (!_ficha.Visible && !_ficha.Fija)
        {
            if (_hoverResumenDesde > 0 && _origenHover is { Visible: true } ori && dentro(ori.Bounds))
            {
                long espera = ori.EsBarra ? RetrasoHoverMs : 180;
                if (ahora - _hoverResumenDesde >= espera)
                {
                    _hoverResumenDesde = 0;
                    Mostrar(ori.Bounds);
                }
                return;
            }
            _hoverResumenDesde = 0;
            _raton.Stop();
            return;
        }

        if (_ficha.Fija) { _raton.Stop(); return; }
        if (ahora < _graciaHasta) { _fueraDesde = 0; return; }

        bool sobreFicha = dentro(_ficha.Bounds);
        bool sobreResumen = (_barra.Visible && dentro(_barra.Bounds)) || (_tira.Visible && dentro(_tira.Bounds));
        bool sobreIcono = ahora - _ultimoMovIcono < 250 ||
                          (Math.Abs(p.X - _posIcono.X) <= 1 && Math.Abs(p.Y - _posIcono.Y) <= 1);

        if (sobreFicha || sobreIcono || sobreResumen) _fueraDesde = 0;
        else
        {
            if (_fueraDesde == 0) _fueraDesde = ahora;
            if (ahora - _fueraDesde > 380) Ocultar();
        }
    }

    async Task Leer()
    {
        if (_leyendo) return;
        _leyendo = true;
        _ficha.Leyendo = true;
        foreach (var r in Resumenes) r.Leyendo = true;
        if (_ficha.Visible) _ficha.Invalidate();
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
            if (estado.Equipos.Count == 0) throw new InvalidDataException("sin equipos" + ResumenError(await errores));
            _ficha.Datos = estado;
            _ficha.Error = null;
            foreach (var r in Resumenes) { r.Datos = estado; r.Error = null; }
            _ficha.UltimaLectura = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Avisar(estado);
        }
        catch (Exception ex)
        {
            _ficha.Error = ex.Message;
            foreach (var r in Resumenes) r.Error = ex.Message;
        }
        finally
        {
            _leyendo = false;
            _ficha.Leyendo = false;
            foreach (var r in Resumenes) r.Leyendo = false;
            Programar();
            PonerIcono(_ficha.Datos, cargando: false);
            if (_ficha.Visible) _ficha.Recolocar(null);
            if (_barra.Visible) _barra.Recolocar(null);
            if (_tira.Visible) _tira.Recolocar(null);
        }
    }

    static string ResumenError(string err) => string.IsNullOrWhiteSpace(err) ? "" : ": " + err.Trim().Split('\n')[0];

    void Avisar(Estado e)
    {
        foreach (var (equipo, servicio, cuenta, pct, reset, viejo) in Cuotas(e))
        {
            if (viejo || pct < 85) continue;
            string clave = $"{servicio}|{cuenta}|{reset}";
            if (!_avisados.Add(clave)) continue;
            _icono.ShowBalloonTip(8000, $"{servicio}: cuota al {Math.Round(pct)}%",
                $"{equipo} · {cuenta}", ToolTipIcon.Warning);
        }
    }

    static IEnumerable<(string equipo, string servicio, string cuenta, double pct, long reset, bool viejo)> Cuotas(Estado e)
    {
        foreach (var q in e.Equipos)
        {
            if (!Analisis.EnLinea(q)) continue;
            if (q.Claude is { } c && Analisis.PeorClaude(c) is { } cl)
                yield return (q.Nombre, cl.EsCinco ? "Claude 5 h" : "Claude", c.Email ?? "?", cl.Pct, cl.Reset ?? 0, cl.Viejo);
            if (q.Codex is { } x && Analisis.PeorCodex(x) is { } cx)
                yield return (q.Nombre, cx.EsCinco ? "Codex 5 h" : "Codex", x.Email ?? "?", cx.Pct, cx.Reset ?? 0, cx.Viejo);
        }
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();

    void PonerIcono(Estado? e, bool cargando)
    {
        double? max = null;
        if (e != null)
        {
            var todas = Cuotas(e).ToList();
            var frescas = todas.Where(z => !z.viejo).Select(z => (double?)z.pct).ToList();
            max = frescas.Count > 0 ? frescas.Max() : todas.Select(z => (double?)z.pct).DefaultIfEmpty(null).Max();
        }
        int n;
        try { n = GetSystemMetricsForDpi(49, GetDpiForSystem()); } catch { n = 16; }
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
        string t = max is not double v ? "…" : Math.Round(v) >= 100 ? "!" : Math.Round(v).ToString("0");
        Color tinta = fondo == Formato.Amarillo ? Formato.Fondo : Color.White;
        float tam = n * (t.Length >= 2 ? 0.60f : 0.74f);
        using var fuente = new Font(Formato.SansDisplay, tam, FontStyle.Bold, GraphicsUnit.Pixel);
        using var tb = new SolidBrush(tinta);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(t, fuente, tb, new RectangleF(-1, 0.5f, n + 2, n), sf);
        return bmp;
    }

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
        _barra.Close();
        _tira.Close();
        _icono.Dispose();
        _ficha.Close();
        if (_hIcono != IntPtr.Zero) DestroyIcon(_hIcono);
        ExitThread();
    }
}
