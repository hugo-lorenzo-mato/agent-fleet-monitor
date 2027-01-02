using Microsoft.Win32;

namespace PanelEquipos;

/// Icono de la bandeja y orquestador de:
///   - _barra: resumen integrado dentro de la barra de Windows 11
///   - _tira : tira flotante movible (independiente; pueden estar ambas)
///   - _ficha: ficha de detalle con pestañas y geometria congelada durante el hover
/// Una sola evaluacion de avisos (Avisos.Evaluar) alimenta todas las superficies,
/// el icono y los globos.
internal sealed class Bandeja : ApplicationContext
{
    const string ClaveInicio = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string NombreInicio = "PanelEquipos";
    const long RetrasoHoverMs = 400;

    readonly string _rutaAjustes = AlmacenAjustes.RutaPorDefecto;
    readonly Ajustes _ajustes;
    readonly NotifyIcon _icono = new();
    readonly IconoBandeja _dibujoIcono;
    readonly Notificador _notificador;
    readonly MenuBandeja _menu;
    readonly Ficha _ficha = new();
    readonly Resumen _barra, _tira;
    readonly HistorialAvisos _historial = new();
    /// Cuota semanal por cuenta (persistida, para la prevision) y CPU/RAM de 2 h (en memoria).
    readonly HistorialCuotas _histCuotas = HistorialCuotas.Cargar(HistorialCuotas.RutaPorDefecto);
    readonly HistorialRecursos _histRecursos = new();
    readonly Dictionary<ClaveInstantanea, InstantaneaProcesos> _cacheProcesos = new();
    bool _histSucio;
    long _histGuardado;
    ContextMenuStrip? _menuContextual;
    InspectorProcesosForm? _inspector;
    /// Equipos con una accion en curso (no se lanza otra encima) y relectura pendiente.
    readonly HashSet<string> _acciones = new(StringComparer.OrdinalIgnoreCase);
    bool _releer;
    readonly CancellationTokenSource _cierre = new();
    readonly System.Windows.Forms.Timer _refresco = new() { Interval = 60_000 };
    readonly System.Windows.Forms.Timer _raton = new() { Interval = 100 };
    readonly System.Windows.Forms.Timer _pulso = new() { Interval = 1000 };

    IEnumerable<Resumen> Resumenes { get { yield return _barra; yield return _tira; } }

    Estado? _datos;
    ResultadoAvisos _avisos = ResultadoAvisos.Vacio;
    string? _error;
    bool _leyendo, _cerrando;
    long _ultimoMovIcono;
    Point _posIcono;
    long _fueraDesde, _graciaHasta, _hoverResumenDesde;
    Resumen? _origenHover;
    long _proxima;
    int _tickPulso;
    bool _barraOcultaPorSistema;
    PreferenciasForm? _preferencias;

    public Bandeja()
    {
        _ajustes = AlmacenAjustes.Cargar(_rutaAjustes, out var problemaAjustes);
        _barra = new Resumen(enBarra: true, _ajustes);
        _tira = new Resumen(enBarra: false, _ajustes);
        _dibujoIcono = new IconoBandeja(_icono);
        _notificador = new Notificador(_icono);

        _menu = new MenuBandeja(new AccionesMenu(
            Actualizar: () => LeerSeguro(),
            Fija: () => Fijar(!_ficha.Fija, activar: true, usarGuardada: true),
            Barra: () => VerBarra(!_ajustes.Barra.Visible),
            Tira: () => VerTira(!_ajustes.Tira.Visible),
            Preferencias: AbrirPreferencias,
            Inicio: CambiarInicio,
            Salir: Salir));
        _menu.Menu.Opening += (_, _) => _menu.Sincronizar(_ficha.Fija, _ajustes.Barra.Visible, _ajustes.Tira.Visible, InicioActivo());

        _icono.ContextMenuStrip = _menu.Menu;
        _dibujoIcono.Poner(null, ResultadoAvisos.Vacio, gris: true);
        _icono.Visible = true;

        AplicarAjustesFicha();
        // Clic derecho en la ficha: menu del equipo o del aviso bajo el puntero; fuera, el general.
        _ficha.MenuContextual += (tipo, id, p) => Proteger(() => AbrirMenuContextual(tipo, id, p));
        _ficha.R.HistCuotas = _histCuotas;
        _ficha.R.HistRecursos = _histRecursos;
        _ficha.R.AbrirProcesos = (nombre, orden) => Proteger(() => AbrirInspector(nombre, orden));
        _ficha.R.ObtenerProcesosRecientes = ObtenerProcesosRecientes;
        foreach (var r in Resumenes)
        {
            r.ContextMenuStrip = _menu.Menu;
            var inst = r;
            inst.MouseEnter += (_, _) => EmpezarHover(inst);
            inst.MouseMove += (_, _) => { if (!_ficha.Visible && _hoverResumenDesde == 0) EmpezarHover(inst); };
            inst.MouseLeave += (_, _) => { if (_origenHover == inst) _hoverResumenDesde = 0; };
            inst.Pulsada += () => { _origenHover = inst; Fijar(!_ficha.Fija, activar: true, desdeResumen: inst.Bounds); };
        }
        _tira.Movida += p => { _ajustes.Tira.X = p.X; _ajustes.Tira.Y = p.Y; Guardar(); };

        _icono.MouseMove += (_, _) =>
        {
            _ultimoMovIcono = Environment.TickCount64;
            _posIcono = Cursor.Position;
            if (!_ficha.Visible) Mostrar(null);
        };
        _icono.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Fijar(!_ficha.Fija, activar: true, desdeIcono: true); };

        _ficha.Movida += p => { _ajustes.Ficha.X = p.X; _ajustes.Ficha.Y = p.Y; Guardar(); };
        _ficha.Cerrar += () => Fijar(false);
        _ficha.Interaccion += () => { _fueraDesde = 0; _graciaHasta = Environment.TickCount64 + 650; };
        _ficha.R.Actualizar = () => LeerSeguro();
        _ficha.R.AlternarEncima = () =>
        {
            _ajustes.Ficha.SiempreEncima = !_ajustes.Ficha.SiempreEncima;
            _ficha.SiempreEncima = _ajustes.Ficha.SiempreEncima;
            _ficha.R.SiempreEncima = _ajustes.Ficha.SiempreEncima;
            Guardar();
        };

        _raton.Tick += (_, _) => Proteger(VigilarRaton);
        _pulso.Tick += (_, _) => Proteger(Pulso);
        _refresco.Tick += (_, _) => LeerSeguro();
        _refresco.Start();
        Programar();
        _pulso.Start();

        // Eventos del sistema en lugar de sondear el registro cada segundo.
        SystemEvents.UserPreferenceChanged += AlCambiarPreferenciasSistema;
        SystemEvents.DisplaySettingsChanged += AlCambiarPantallas;

        if (_ajustes.Barra.Visible) { _barra.Recolocar(null); _barra.Show(); }
        if (_ajustes.Tira.Visible) { _tira.Recolocar(Guardada(_ajustes.Tira.X, _ajustes.Tira.Y)); _tira.Show(); }
        if (_ajustes.Ficha.Fija) Fijar(true, activar: false, usarGuardada: true);
        if (problemaAjustes != null) _icono.ShowBalloonTip(6000, "Agent Fleet Monitor", problemaAjustes, ToolTipIcon.Info);
        LeerSeguro();
    }

    static Point? Guardada(int? x, int? y) => x is int a && y is int b ? new Point(a, b) : null;

    void Guardar()
    {
        if (!AlmacenAjustes.Guardar(_ajustes, _rutaAjustes, out var problema) && problema != null && !_cerrando)
            _icono.ShowBalloonTip(5000, "Agent Fleet Monitor", problema, ToolTipIcon.Warning);
    }

    /// Ninguna excepcion de un temporizador o de un evento cierra la aplicacion.
    void Proteger(Action a)
    {
        if (_cerrando) return;
        try { a(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _error = ex.Message;
        }
    }

    void AlCambiarPreferenciasSistema(object? s, UserPreferenceChangedEventArgs e) => Proteger(() =>
    {
        Formato.InvalidarTema();
        Flotante.InvalidarAjustesBarra();
        if (_barra.Visible) { _barra.Recolocar(null); _barra.Invalidate(); }
        PonerIcono();
    });

    void AlCambiarPantallas(object? s, EventArgs e) => Proteger(() =>
    {
        if (_barra.Visible) _barra.Recolocar(null);
        if (_tira.Visible) _tira.Recolocar(null);
        if (_ficha.Visible && _ficha.Fija) _ficha.Recolocar(null);
        PonerIcono();
    });

    void AplicarAjustesFicha()
    {
        var f = _ajustes.Ficha;
        _ficha.ZoomPedido = Ajustes.ZoomFicha(f.Tamano);
        _ficha.ZoomMinimo = Ajustes.ZoomFichaMinimo(f.Tamano);
        _ficha.ColumnasPedidas = f.Columnas;
        _ficha.SiempreEncima = f.SiempreEncima || !_ficha.Fija;
        _ficha.R.SiempreEncima = f.SiempreEncima;
        _ficha.R.Estilo = f.Estilo;
        _ficha.R.Contenido = _ajustes.Contenido;
        _ficha.R.Umbrales = _ajustes.Umbrales;
    }

    void EmpezarHover(Resumen inst)
    {
        _origenHover = inst;
        _hoverResumenDesde = Environment.TickCount64;
        _raton.Start();
    }

    void Mostrar(Rectangle? desdeResumen)
    {
        // Cada sesion hover empieza en la pestaña por defecto.
        _ficha.R.Filtro = _ajustes.Ficha.PestanaInicial;
        _ficha.R.EquipoFoco = null;
        _ficha.SiempreEncima = true;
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

    void Fijar(bool fijar, bool activar = false, Rectangle? desdeResumen = null, bool desdeIcono = false, bool usarGuardada = false)
    {
        bool estabaVisible = _ficha.Visible;
        _ficha.FinalizarSesionHover();
        _ficha.Fija = fijar;
        if (_ajustes.Ficha.Fija != fijar) { _ajustes.Ficha.Fija = fijar; Guardar(); }
        if (fijar)
        {
            if (!estabaVisible) { _ficha.R.Filtro = _ajustes.Ficha.PestanaInicial; _ficha.R.EquipoFoco = null; }
            _ficha.SiempreEncima = _ajustes.Ficha.SiempreEncima;
            Point? guardada = usarGuardada ? Guardada(_ajustes.Ficha.X, _ajustes.Ficha.Y) : null;
            Rectangle? ancla = desdeResumen
                             ?? (desdeIcono || guardada != null ? null
                                 : _origenHover is { Visible: true } h ? h.Bounds
                                 : _barra.Visible ? _barra.Bounds
                                 : _tira.Visible ? _tira.Bounds : null);
            _ficha.Recolocar(Cursor.Position, guardada, encimaDe: ancla, anclarEmergente: desdeIcono);
            if (!_ficha.Visible) _ficha.Show();
            if (activar) _ficha.Activate();   // Esc y rueda sin tener que pulsarla antes
            _hoverResumenDesde = 0;
            _raton.Stop();
        }
        else Ocultar();
    }

    void VerBarra(bool ver, bool guardar = true)
    {
        _ajustes.Barra.Visible = ver;
        if (guardar) Guardar();
        if (ver) { _barraOcultaPorSistema = false; _barra.Recolocar(null); _barra.Show(); }
        else _barra.Hide();
    }

    void VerTira(bool ver, bool guardar = true)
    {
        _ajustes.Tira.Visible = ver;
        if (guardar) Guardar();
        if (ver) { _tira.Recolocar(Guardada(_ajustes.Tira.X, _ajustes.Tira.Y)); _tira.Show(); }
        else _tira.Hide();
    }

    void AbrirPreferencias()
    {
        if (_preferencias is { IsDisposed: false })
        {
            _preferencias.Activate();
            return;
        }
        _preferencias = new PreferenciasForm(_ajustes.Clonar(), () => _datos, AplicarPreferencias);
        _preferencias.FormClosed += (_, _) => _preferencias = null;
        _preferencias.Show();
        _preferencias.Activate();
    }

    /// Aplica las preferencias en tiempo real (guardar=false) o las persiste al
    /// aceptar (guardar=true), refrescando barra, tira, ficha e icono al instante.
    void AplicarPreferencias(Ajustes nuevo, bool guardar)
    {
        if (_cerrando) return;
        // Las posiciones y el estado «fija» siguen siendo los de la sesion.
        nuevo.Ficha.Fija = _ajustes.Ficha.Fija;
        (nuevo.Ficha.X, nuevo.Ficha.Y, nuevo.Tira.X, nuevo.Tira.Y) = (_ajustes.Ficha.X, _ajustes.Ficha.Y, _ajustes.Tira.X, _ajustes.Tira.Y);
        bool barraAntes = _ajustes.Barra.Visible, tiraAntes = _ajustes.Tira.Visible;
        string pestanaAntes = _ajustes.Ficha.PestanaInicial;
        _ajustes.Barra = nuevo.Barra;
        _ajustes.Tira = nuevo.Tira;
        _ajustes.Ficha = nuevo.Ficha;
        _ajustes.Contenido = nuevo.Contenido;
        _ajustes.Umbrales = nuevo.Umbrales;
        _ajustes.Globos = nuevo.Globos;
        _ajustes.Distro = nuevo.Distro;
        _ajustes.Normalizar();
        if (guardar) Guardar();

        AplicarAjustesFicha();
        Reevaluar();
        if (_ajustes.Barra.Visible != barraAntes || _ajustes.Barra.Visible) VerBarra(_ajustes.Barra.Visible, guardar: false);
        if (_ajustes.Tira.Visible != tiraAntes || _ajustes.Tira.Visible) VerTira(_ajustes.Tira.Visible, guardar: false);
        if (_ficha.Visible)
        {
            if (_ficha.Fija)
            {
                if (_ajustes.Ficha.PestanaInicial != pestanaAntes)
                {
                    _ficha.R.Filtro = _ajustes.Ficha.PestanaInicial;
                    _ficha.R.EquipoFoco = null;
                }
                _ficha.SiempreEncima = _ajustes.Ficha.SiempreEncima;
                _ficha.Recolocar(null);
            }
            else Ocultar();
        }
    }

    void Programar()
    {
        _refresco.Stop();
        _refresco.Start();
        _proxima = Environment.TickCount64 + _refresco.Interval;
        _ficha.R.ProximaTick = _proxima;
        foreach (var r in Resumenes) r.ProximaTick = _proxima;
    }

    void Pulso()
    {
        _tickPulso++;
        _ficha.R.Leyendo = _leyendo;
        foreach (var r in Resumenes) r.Leyendo = _leyendo;

        if (_ajustes.Barra.Visible && _tickPulso % 2 == 0)
        {
            bool ocultar = Flotante.HayPantallaCompleta();
            if (!ocultar && Flotante.BarraAutoOculta())
            {
                var geo = Flotante.GeometriaBarraPrincipal();
                ocultar = geo is null || !geo.Value.visible;
            }
            if (ocultar && _barra.Visible) { _barra.Hide(); _barraOcultaPorSistema = true; }
            else if (!ocultar && _barraOcultaPorSistema) { _barraOcultaPorSistema = false; _barra.Recolocar(null); _barra.Show(); }
        }
        if (_barra.Visible && _tickPulso % 5 == 0) { _barra.Recolocar(null); _barra.ReafirmarEncima(); }

        // La antigüedad de las cuotas cambia con el reloj aunque no haya lecturas,
        // y los silencios vencen solos.
        if (_tickPulso % 30 == 0)
        {
            if (Silencios.Limpiar(_ajustes.Silenciados, RelojSistema.Instancia.Ahora)) Guardar();
            Reevaluar();
        }

        // Solo se repinta lo que muestra un tiempo que cambia cada segundo.
        if (_tira.Visible && _tira.MuestraCuentaAtras) _tira.Invalidate();
        if (_ficha.Visible)
        {
            _ficha.Invalidate();
            if (_tickPulso % 5 == 0) _ficha.ReafirmarEncima();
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
        // Con un menu contextual abierto la ficha emergente no se cierra.
        if (ahora < _graciaHasta || _menuContextual is { Visible: true } || _menu.Menu.Visible) { _fueraDesde = 0; return; }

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

    /// Lanza una lectura desde un evento sin dejar escapar excepciones.
    async void LeerSeguro()
    {
        try { await Leer(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_cerrando) _error = ex.Message;
        }
    }

    async Task Leer()
    {
        if (_leyendo || _cerrando) return;
        _leyendo = true;
        _ficha.R.Leyendo = true;
        foreach (var r in Resumenes) r.Leyendo = true;
        if (_ficha.Visible) _ficha.Invalidate();
        try
        {
            var estado = await ClienteRecolector.Leer(_ajustes.Distro, _cierre.Token);
            if (_cerrando) return;
            _datos = estado;
            _error = null;
            _histRecursos.Registrar(estado);
            _histSucio |= _histCuotas.Registrar(estado, RelojSistema.Instancia.Ahora);
            GuardarHistorial(forzar: false);
            Reevaluar();
            _notificador.Procesar(_avisos, _ajustes.Globos);
        }
        catch (OperationCanceledException) when (_cierre.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_cerrando) return;
            _error = ex.Message;
            Reevaluar();
        }
        finally
        {
            _leyendo = false;
            if (!_cerrando)
            {
                _ficha.R.Leyendo = false;
                foreach (var r in Resumenes) r.Leyendo = false;
                Programar();
                if (_ficha.Visible) _ficha.Recolocar(null);
                if (_barra.Visible) _barra.Recolocar(null);
                if (_tira.Visible) _tira.Recolocar(null);
                if (_releer) { _releer = false; LeerSeguro(); }
            }
        }
    }

    /// Una sola evaluacion de avisos para todas las superficies y el icono.
    void Reevaluar()
    {
        _avisos = Avisos.Evaluar(_datos, _ajustes.Umbrales, _historial, RelojSistema.Instancia, _ajustes.Silenciados);
        _ficha.R.Datos = _datos;
        _ficha.R.Avisos = _avisos;
        _ficha.R.Error = _error;
        foreach (var r in Resumenes) { r.Datos = _datos; r.Avisos = _avisos; r.Error = _error; r.Invalidate(); }
        if (_ficha.Visible) _ficha.Invalidate();
        PonerIcono();
    }

    void PonerIcono() => _dibujoIcono.Poner(_datos, _avisos, gris: _datos is null, _ajustes.Contenido, _ajustes.Umbrales);

    /// Guarda el historial de cuotas como mucho cada 5 min (o al salir).
    void GuardarHistorial(bool forzar)
    {
        long ahora = RelojSistema.Instancia.Ahora;
        if (!_histSucio || (!forzar && ahora - _histGuardado < 300)) return;
        if (_histCuotas.Guardar(HistorialCuotas.RutaPorDefecto)) { _histSucio = false; _histGuardado = ahora; }
    }

    // ---- Menus contextuales de la ficha -----------------------------------------
    void AbrirMenuContextual(string? tipo, string? id, Point pantalla)
    {
        ContextMenuStrip? m = null;
        if (tipo == "equipo" && _datos?.Equipos.FirstOrDefault(q => q.Nombre == id) is { } q) m = MenuEquipo(q);
        else if (tipo == "aviso" && _avisos.Todos.FirstOrDefault(a => a.Clave == id) is { } a) m = MenuAviso(a);
        if (m is null) { _menu.Menu.Show(pantalla); return; }
        _menuContextual?.Dispose();
        _menuContextual = m;
        m.Closed += (_, _) => _ficha.BeginInvoke(() => { if (_menuContextual == m) _menuContextual = null; m.Dispose(); });
        m.Show(pantalla);
    }

    ContextMenuStrip MenuEquipo(Equipo q) => MenusFicha.Equipo(q,
        cerrar: (nombre, n, acceso) => CerrarColgados(nombre, n, acceso),
        copiar: texto => Proteger(() => { _ficha.R.CopiarTexto(texto); _ficha.Invalidate(); }),
        procesos: (nombre, orden) => Proteger(() => AbrirInspector(nombre, orden)),
        ocupado: _acciones.Contains(q.Nombre));

    void AbrirInspector(string nombreEquipo, OrdenProcesos? orden)
    {
        var q = _datos?.Equipos.FirstOrDefault(x => string.Equals(x.Nombre, nombreEquipo, StringComparison.OrdinalIgnoreCase));
        if (q is null || q.Acceso is not ("local" or "ssh")) return;
        if (!_ficha.Fija && _ficha.Visible) Ocultar();
        if (_inspector is { IsDisposed: false })
        {
            _inspector.MostrarEquipo(q, orden);
            return;
        }
        _inspector = new InspectorProcesosForm(_ajustes.Distro, q, orden ?? OrdenProcesos.Cpu, inst =>
        {
            _cacheProcesos[inst.Clave] = inst;
            if (_ficha.Visible) _ficha.Invalidate();
        });
        _inspector.FormClosed += (_, _) => _inspector = null;
        _inspector.Show();
        _inspector.Activate();
    }

    InstantaneaProcesos? ObtenerProcesosRecientes(string nombreEquipo)
    {
        long ahora = RelojSistema.Instancia.Ahora;
        var q = _datos?.Equipos.FirstOrDefault(x => string.Equals(x.Nombre, nombreEquipo, StringComparison.OrdinalIgnoreCase));
        string preferido = q?.EsLinux == true ? "linux" : "windows";
        return _cacheProcesos.Values
            .Where(i => i.Ok
                        && string.Equals(i.Equipo, nombreEquipo, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(i.Origen, preferido, StringComparison.OrdinalIgnoreCase)
                        && i.Capturado <= ahora + 30
                        && ahora - i.Capturado <= AnalisisProcesos.MaxEdadTooltipSeg)
            .OrderByDescending(i => i.Capturado)
            .FirstOrDefault();
    }

    ContextMenuStrip MenuAviso(Aviso a) => MenusFicha.Aviso(a, RelojSistema.Instancia.Ahora,
        quitar: clave => Proteger(() => { Silencios.Quitar(_ajustes.Silenciados, clave); Guardar(); Reevaluar(); }),
        silenciar: (clave, horas) => Proteger(() =>
        {
            Silencios.Silenciar(_ajustes.Silenciados, clave, horas, RelojSistema.Instancia.Ahora);
            Guardar();
            Reevaluar();
        }));

    /// Cierra los PowerShell colgados de un equipo (accion.sh), tras confirmarlo.
    async void CerrarColgados(string nombre, int n, string acceso)
    {
        if (!_acciones.Add(nombre)) return;
        try
        {
            DialogResult r;
            using (var dueno = new Form { TopMost = true, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None,
                                          StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), Size = new Size(1, 1) })
            {
                dueno.Show();
                r = MessageBox.Show(dueno,
                    $"¿Cerrar {n} PowerShell colgados en {nombre}?\n\n" +
                    "Solo se cierran los powershell.exe de la sesión 0 con más de 10 min cuyo cmd.exe padre ya no tiene padre vivo, " +
                    "ese cmd.exe y sus conhost.exe. Ningún otro proceso.",
                    "Agent Fleet Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            }
            if (r != DialogResult.Yes || _cerrando) return;
            // Se cierran como mucho los n confirmados y solo si el acceso sigue siendo el que se vio.
            var res = await ClienteRecolector.Accion(_ajustes.Distro, _cierre.Token,
                "cerrar-colgados", nombre, n.ToString(System.Globalization.CultureInfo.InvariantCulture), acceso);
            if (_cerrando) return;
            if (res["ok"]?.GetValue<bool>() == true)
            {
                int Num(string k) => res[k] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out int x) ? x : 0;
                int cerrados = Num("cerrados"), fallidos = Num("fallidos"), elegidos = Num("elegidos"), omitidos = Num("omitidos");
                string t = $"{PanelEquipos.Texto.Plural(elegidos, "PowerShell colgado", "PowerShell colgados")} · {cerrados} procesos cerrados"
                    + (fallidos > 0 ? $" · {fallidos} no se pudieron cerrar" : "")
                    + (omitidos > 0 ? $" · {omitidos} sin señas de ser una sonda, no se tocan" : "");
                _icono.ShowBalloonTip(6000, nombre, t, fallidos > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
            }
            else
                _icono.ShowBalloonTip(6000, nombre, "No se pudieron cerrar: " + (res["error"]?.GetValue<string>() ?? "error desconocido"), ToolTipIcon.Warning);
            LeerDespues();
        }
        catch (OperationCanceledException) when (_cierre.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_cerrando) _icono.ShowBalloonTip(6000, nombre, "No se pudieron cerrar: " + ex.Message, ToolTipIcon.Warning);
        }
        finally { _acciones.Remove(nombre); }
    }

    /// Lee ya o, si hay una lectura en curso, en cuanto termine (para no ver datos de antes).
    void LeerDespues()
    {
        if (_leyendo) _releer = true;
        else LeerSeguro();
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

    /// Cierre ordenado: cancela la lectura en curso (y mata su proceso), para
    /// y libera los temporizadores, y no vuelve a tocar ninguna ventana.
    void Salir()
    {
        if (_cerrando) return;
        _cerrando = true;
        _cierre.Cancel();
        SystemEvents.UserPreferenceChanged -= AlCambiarPreferenciasSistema;
        SystemEvents.DisplaySettingsChanged -= AlCambiarPantallas;
        foreach (var t in new[] { _refresco, _raton, _pulso }) { t.Stop(); t.Dispose(); }
        _preferencias?.Close();
        _inspector?.Close();
        GuardarHistorial(forzar: true);
        _menuContextual?.Dispose();
        _icono.Visible = false;
        _barra.Close();
        _tira.Close();
        _ficha.Close();
        _icono.Dispose();
        _dibujoIcono.Dispose();
        _menu.Dispose();
        ExitThread();
    }
}
