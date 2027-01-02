using System.Drawing.Drawing2D;

namespace PanelEquipos;

/// Ventana «Preferencias…»: pestañas Barra · Tira flotante · Ficha · Contenido ·
/// Avisos con los controles a la izquierda y, a la derecha, una vista previa
/// pintada con los MISMOS renderizadores que la aplicacion sobre el ultimo
/// estado leido (o un estado de ejemplo si aun no hay datos).
internal sealed class PreferenciasForm : Form
{
    readonly Ajustes _a;
    readonly Ajustes _original;
    readonly Func<Estado?> _datos;
    readonly Action<Ajustes, bool> _aplicar;
    readonly Fuentes _fuentes = new();
    readonly TabControl _pestanas = new() { Dock = DockStyle.Fill };
    readonly Panel _vista = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = ColorTranslator.FromHtml("#1F2328") };
    readonly PictureBox _imagen = new() { SizeMode = PictureBoxSizeMode.AutoSize, Location = new Point(16, 40) };
    readonly Label _titulo = new() { AutoSize = true, Location = new Point(16, 12), ForeColor = Color.Gainsboro };
    readonly List<Action> _sincronizar = new();
    readonly System.Windows.Forms.Timer _retraso = new() { Interval = 80 };
    bool _cargando;
    bool _pendienteEnVivo;
    bool _aceptado;

    public PreferenciasForm(Ajustes copia, Func<Estado?> datos, Action<Ajustes, bool> aplicar)
    {
        _a = copia;
        _original = copia.Clonar();
        _datos = datos;
        _aplicar = aplicar;

        Text = "Agent Fleet Monitor · Preferencias";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(1180, 680);
        MinimumSize = new Size(820, 520);
        ShowInTaskbar = true;
        KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch (ArgumentException) { }
        catch (IOException) { }

        _titulo.Font = new Font("Segoe UI Semibold", 9.5f);
        _vista.Controls.Add(_titulo);
        _vista.Controls.Add(_imagen);

        _pestanas.TabPages.Add(PestanaBarra());
        _pestanas.TabPages.Add(PestanaTira());
        _pestanas.TabPages.Add(PestanaFicha());
        _pestanas.TabPages.Add(PestanaContenido());
        _pestanas.TabPages.Add(PestanaAvisos());
        _pestanas.SelectedIndexChanged += (_, _) => Previsualizar();

        var pie = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, ColumnCount = 2, AutoSize = true,
            Padding = new Padding(10, 6, 8, 6),
        };
        pie.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pie.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var avisoVivo = new Label
        {
            Text = "Los cambios se ven en tiempo real · Cancelar deshace todo",
            AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText,
        };
        var botones = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Anchor = AnchorStyles.Right,
            WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty,
        };
        var cancelar = new Button { Text = "Cancelar", AutoSize = true, DialogResult = DialogResult.Cancel };
        var aceptar = new Button { Text = "Aceptar", AutoSize = true };
        cancelar.Click += (_, _) => Close();
        aceptar.Click += (_, _) => Aceptar();
        botones.Controls.AddRange(new Control[] { cancelar, aceptar });
        pie.Controls.Add(avisoVivo, 0, 0);
        pie.Controls.Add(botones, 1, 0);
        AcceptButton = aceptar;
        CancelButton = cancelar;

        var division = new SplitContainer
        {
            Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6,
        };
        division.Panel1.Controls.Add(_pestanas);
        division.Panel2.Controls.Add(_vista);
        Controls.Add(division);
        Controls.Add(pie);
        Load += (_, _) =>
        {
            TemaOscuro.AplicarBarraTitulo(this);
            division.SplitterDistance = (int)(430 * DeviceDpi / 96.0);
            Sincronizar();
            Previsualizar();
        };

        _retraso.Tick += (_, _) =>
        {
            _retraso.Stop();
            PintarVista();
            if (_pendienteEnVivo)
            {
                _pendienteEnVivo = false;
                var vivo = _a.Clonar();
                vivo.Normalizar();
                _aplicar(vivo, false);
            }
        };
    }

    // ---- Pestañas ---------------------------------------------------------------

    TabPage PestanaBarra()
    {
        var (p, t) = Pagina("Barra");
        Casilla(t, "Mostrar el resumen en la barra de Windows", () => _a.Barra.Visible, v => _a.Barra.Visible = v);
        Combo(t, "Estilo", new[] { ("Cápsulas", EstiloBarra.Capsulas), ("Tabla compacta", EstiloBarra.TablaCompacta), ("Mínimo", EstiloBarra.Minimo) },
            () => _a.Barra.Estilo, v => { _a.Barra.Estilo = v; Sincronizar(); });
        var (lblDisp, cbDisp) = ComboConControles(t, "Disposición (cápsulas)", Disposiciones, () => _a.Barra.Disposicion, v => _a.Barra.Disposicion = v);
        _sincronizar.Add(() => { bool on = _a.Barra.Estilo == EstiloBarra.Capsulas; lblDisp.Enabled = cbDisp.Enabled = on; });
        Combo(t, "Tamaño", new[] { ("Pequeño", Tamano.Pequeno), ("Normal", Tamano.Normal), ("Grande", Tamano.Grande) },
            () => _a.Barra.Tamano, v => _a.Barra.Tamano = v);
        Numero(t, "Ancho máximo (px, 0 = automático)", 0, 4000, 0, 20, () => _a.Barra.AnchoMaximo, v => _a.Barra.AnchoMaximo = (int)v);
        Nota(t, "Si no caben todos los equipos se muestra «+N equipos». Las cápsulas con avisos activos se resaltan.");
        return p;
    }

    TabPage PestanaTira()
    {
        var (p, t) = Pagina("Tira flotante");
        Casilla(t, "Mostrar la tira flotante movible", () => _a.Tira.Visible, v => _a.Tira.Visible = v);
        Combo(t, "Estilo", new[] { ("Tabla clásica (v1)", EstiloTira.TablaClasica), ("Cápsulas", EstiloTira.Capsulas) },
            () => _a.Tira.Estilo, v => { _a.Tira.Estilo = v; Sincronizar(); });
        var (lblDisp, cbDisp) = ComboConControles(t, "Disposición (cápsulas)", Disposiciones, () => _a.Tira.Disposicion, v => _a.Tira.Disposicion = v);
        _sincronizar.Add(() => { bool on = _a.Tira.Estilo == EstiloTira.Capsulas; lblDisp.Enabled = cbDisp.Enabled = on; });
        Combo(t, "Tamaño", Tamanos, () => _a.Tira.Tamano, v => _a.Tira.Tamano = v);
        Nota(t, "Se mueve arrastrándola; la posición se recuerda.");
        return p;
    }

    TabPage PestanaFicha()
    {
        var (p, t) = Pagina("Ficha");
        Combo(t, "Estilo", new[] { ("Tarjetas", EstiloFicha.Tarjetas), ("Lista compacta", EstiloFicha.ListaCompacta) },
            () => _a.Ficha.Estilo, v => { _a.Ficha.Estilo = v; Sincronizar(); });
        Combo(t, "Tamaño", Tamanos, () => _a.Ficha.Tamano, v => _a.Ficha.Tamano = v);
        Combo(t, "Pestaña al abrir", new[] { ("Con agentes", "agentes"), ("Todos", "todos"), ("Avisos", "avisos"), ("Red / Tailscale", "red") },
            () => _a.Ficha.PestanaInicial, v => _a.Ficha.PestanaInicial = v);
        var (lblCols, cbCols) = ComboConControles(t, "Columnas", new[] { ("Automático", 0), ("1", 1), ("2", 2), ("3", 3) },
            () => _a.Ficha.Columnas, v => _a.Ficha.Columnas = v);
        _sincronizar.Add(() => { bool on = _a.Ficha.Estilo != EstiloFicha.ListaCompacta; lblCols.Enabled = cbCols.Enabled = on; });
        Casilla(t, "Ficha fija siempre encima de las demás ventanas", () => _a.Ficha.SiempreEncima, v => _a.Ficha.SiempreEncima = v);
        Nota(t, "Lo que no cabe a lo alto se desplaza con la rueda o el teclado. Esc cierra la ficha fija.");
        return p;
    }

    TabPage PestanaContenido()
    {
        var (p, t) = Pagina("Contenido");
        Combo(t, "Perfil", new[]
            {
                ("Solo cuotas", PresetContenido.SoloCuotas), ("Agentes (recomendado)", PresetContenido.Agentes),
                ("Completo", PresetContenido.Completo), ("Personalizado", PresetContenido.Personalizado),
            },
            () => _a.Contenido.Preset,
            v => { if (v != PresetContenido.Personalizado) _a.Contenido.AplicarPreset(v); else _a.Contenido.Preset = v; Sincronizar(); });
        void C(string texto, Func<bool> get, Action<bool> set) =>
            Casilla(t, texto, get, v => { set(v); _a.Contenido.Preset = _a.Contenido.Detectar(); Sincronizar(); });
        C("Cuotas de Claude", () => _a.Contenido.Claude, v => _a.Contenido.Claude = v);
        C("Cuotas de Codex", () => _a.Contenido.Codex, v => _a.Contenido.Codex = v);
        C("Sesiones de Antigravity (AGY)", () => _a.Contenido.Antigravity, v => _a.Contenido.Antigravity = v);
        C("Ventana de 5 h", () => _a.Contenido.Cinco, v => _a.Contenido.Cinco = v);
        C("Sesiones de agentes", () => _a.Contenido.Sesiones, v => _a.Contenido.Sesiones = v);
        C("Subagentes", () => _a.Contenido.Subagentes, v => _a.Contenido.Subagentes = v);
        Combo(t, "Recursos del equipo", new[] { ("Nunca", ModoRecursos.Nunca), ("Solo si hay problemas", ModoRecursos.SoloProblemas), ("Siempre", ModoRecursos.Siempre) },
            () => _a.Contenido.Recursos, v => { _a.Contenido.Recursos = v; _a.Contenido.Preset = _a.Contenido.Detectar(); Sincronizar(); });
        C("Equipos sin agentes", () => _a.Contenido.SinAgentes, v => _a.Contenido.SinAgentes = v);
        C("Equipos desconectados", () => _a.Contenido.Desconectados, v => _a.Contenido.Desconectados = v);
        Combo(t, "Cuotas antiguas", new[] { ("Atenuar", ModoAntiguos.Atenuar), ("Mostrar la edad", ModoAntiguos.MostrarEdad), ("Ocultar", ModoAntiguos.Ocultar) },
            () => _a.Contenido.DatosAntiguos, v => { _a.Contenido.DatosAntiguos = v; _a.Contenido.Preset = _a.Contenido.Detectar(); Sincronizar(); });
        C("Cuenta atrás hasta la próxima lectura", () => _a.Contenido.CuentaAtras, v => _a.Contenido.CuentaAtras = v);
        return p;
    }

    TabPage PestanaAvisos()
    {
        var (p, t) = Pagina("Avisos");
        Umbrales U() => _a.Umbrales;
        Casilla(t, "Globos de Windows para avisos nuevos", () => _a.Globos, v => _a.Globos = v);
        Titulo(t, "Cuotas");
        var controlesCuota = new List<Control>();
        Casilla(t, "Generar avisos por cuota", () => U().AvisarCuotas, v => { U().AvisarCuotas = v; foreach (var c in controlesCuota) c.Enabled = v; });
        void NumCuota(string et, decimal min, decimal max, decimal paso, Func<double> get, Action<double> set)
        {
            var (lbl, num) = NumeroConControles(t, et, min, max, 0, paso, get, set);
            controlesCuota.Add(lbl);
            controlesCuota.Add(num);
        }
        NumCuota("Atención desde (%)", 1, 100, 1, () => U().CuotaAtencion, v => { U().CuotaAtencion = v; if (U().CuotaCritico < v) { U().CuotaCritico = v; Sincronizar(); } });
        NumCuota("Crítico desde (%)", 1, 100, 1, () => U().CuotaCritico, v => { U().CuotaCritico = v; if (U().CuotaAtencion > v) { U().CuotaAtencion = v; Sincronizar(); } });
        Numero(t, "Cuota antigua tras (min)", 5, 1440, 0, 5, () => U().CuotaAntiguaMin, v => U().CuotaAntiguaMin = (int)v);
        NumCuota("Antigua: Atención desde (%)", 1, 100, 1, () => U().CuotaAntiguaAtencion, v => U().CuotaAntiguaAtencion = v);
        _sincronizar.Add(() => { bool on = U().AvisarCuotas; foreach (var c in controlesCuota) c.Enabled = on; });
        Titulo(t, "Recursos");
        Numero(t, "RAM/VRAM: Atención (%)", 1, 100, 0, 1, () => U().RamAtencion, v => { U().RamAtencion = v; if (U().RamCritico < v) { U().RamCritico = v; Sincronizar(); } });
        Numero(t, "RAM/VRAM: Crítico (%)", 1, 100, 0, 1, () => U().RamCritico, v => { U().RamCritico = v; if (U().RamAtencion > v) { U().RamAtencion = v; Sincronizar(); } });
        Numero(t, "CPU/GPU/E-S: Atención (%)", 1, 100, 0, 1, () => U().CargaAtencion, v => U().CargaAtencion = v);
        Numero(t, "Lecturas seguidas (carga)", 1, 10, 0, 1, () => U().LecturasCarga, v => U().LecturasCarga = (int)v);
        Numero(t, "Temperatura GPU: Atención (°C)", 31, 129, 0, 1, () => U().TempGpuAtencion, v => { U().TempGpuAtencion = v; if (U().TempGpuCritico < v) { U().TempGpuCritico = v; Sincronizar(); } });
        Numero(t, "Temperatura GPU: Crítico (°C)", 31, 129, 0, 1, () => U().TempGpuCritico, v => { U().TempGpuCritico = v; if (U().TempGpuAtencion > v) { U().TempGpuAtencion = v; Sincronizar(); } });
        Numero(t, "Temperatura CPU: Atención (°C)", 31, 124, 0, 1, () => U().TempCpuAtencion, v => { U().TempCpuAtencion = v; if (U().TempCpuCritico < v) { U().TempCpuCritico = v; Sincronizar(); } });
        Numero(t, "Temperatura CPU: Crítico (°C)", 31, 124, 0, 1, () => U().TempCpuCritico, v => { U().TempCpuCritico = v; if (U().TempCpuAtencion > v) { U().TempCpuAtencion = v; Sincronizar(); } });
        Numero(t, "Temperatura disco: Atención (°C)", 31, 99, 0, 1, () => U().TempDiscoAtencion, v => { U().TempDiscoAtencion = v; if (U().TempDiscoCritico < v) { U().TempDiscoCritico = v; Sincronizar(); } });
        Numero(t, "Temperatura disco: Crítico (°C)", 31, 99, 0, 1, () => U().TempDiscoCritico, v => { U().TempDiscoCritico = v; if (U().TempDiscoAtencion > v) { U().TempDiscoAtencion = v; Sincronizar(); } });
        Numero(t, "PowerShell colgados: Atención", 1, 10000, 0, 5, () => U().ColgadosAtencion, v => { U().ColgadosAtencion = (int)v; if (U().ColgadosCritico < (int)v) { U().ColgadosCritico = (int)v; Sincronizar(); } });
        Numero(t, "PowerShell colgados: Crítico", 1, 10000, 0, 10, () => U().ColgadosCritico, v => { U().ColgadosCritico = (int)v; if (U().ColgadosAtencion > (int)v) { U().ColgadosAtencion = (int)v; Sincronizar(); } });
        Numero(t, "Disco libre: Crítico (%)", 1, 100, 0, 1, () => U().DiscoLibreCriticoPct, v => { U().DiscoLibreCriticoPct = v; if (U().DiscoLibreAtencionPct < v) { U().DiscoLibreAtencionPct = v; Sincronizar(); } });
        Numero(t, "Disco libre: Crítico (GB)", 0, 10000, 0, 5, () => U().DiscoLibreCriticoGb, v => U().DiscoLibreCriticoGb = v);
        Numero(t, "Disco libre: Atención (%)", 1, 100, 0, 1, () => U().DiscoLibreAtencionPct, v => { U().DiscoLibreAtencionPct = v; if (U().DiscoLibreCriticoPct > v) { U().DiscoLibreCriticoPct = v; Sincronizar(); } });
        Titulo(t, "Conexión");
        Casilla(t, "Equipos desconectados cuentan como Atención", () => U().ContarDesconectados, v => U().ContarDesconectados = v);
        Numero(t, "Fallos SSH seguidos para avisar", 1, 10, 0, 1, () => U().LecturasSsh, v => U().LecturasSsh = (int)v);
        Numero(t, "Datos del monitor viejos tras (s)", 90, 3600, 0, 30, () => U().DatosViejosSeg, v => U().DatosViejosSeg = (int)v);
        Texto(t, "Distribución WSL del recolector", () => _a.Distro, v => _a.Distro = v);
        var defecto = new Button { Text = "Valores por defecto", AutoSize = true, Margin = new Padding(3, 12, 3, 3) };
        defecto.Click += (_, _) => { _a.Umbrales = new Umbrales(); Sincronizar(); AlCambiar(); };
        t.Controls.Add(defecto);
        t.SetColumnSpan(defecto, 2);
        return p;
    }

    // ---- Construccion de controles ----------------------------------------------

    static readonly (string, DisposicionBarra)[] Disposiciones =
    {
        ("Automática", DisposicionBarra.Auto), ("1 fila", DisposicionBarra.UnaFila),
        ("2 filas", DisposicionBarra.DosFilas), ("Compacta", DisposicionBarra.Compacta),
    };

    static readonly (string, Tamano)[] Tamanos =
    {
        ("Pequeño", Tamano.Pequeno), ("Normal", Tamano.Normal), ("Grande", Tamano.Grande), ("Muy grande", Tamano.MuyGrande),
    };

    static (TabPage, TableLayoutPanel) Pagina(string titulo)
    {
        var p = new TabPage(titulo) { AutoScroll = true, Padding = new Padding(10) };
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 4, 8, 8) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        p.Controls.Add(t);
        return (p, t);
    }

    static Label Etiqueta(string texto) => new() { Text = texto, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };

    static void Titulo(TableLayoutPanel t, string texto)
    {
        var l = Etiqueta(texto);
        l.Font = new Font("Segoe UI Semibold", 9.5f);
        l.Margin = new Padding(3, 12, 3, 2);
        t.Controls.Add(l);
        t.SetColumnSpan(l, 2);
    }

    static void Nota(TableLayoutPanel t, string texto)
    {
        var l = new Label { Text = texto, AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 12, 3, 3) };
        t.Controls.Add(l);
        t.SetColumnSpan(l, 2);
    }

    void Casilla(TableLayoutPanel t, string texto, Func<bool> get, Action<bool> set)
    {
        var c = new CheckBox { Text = texto, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
        c.CheckedChanged += (_, _) => { if (_cargando) return; set(c.Checked); AlCambiar(); };
        _sincronizar.Add(() => c.Checked = get());
        t.Controls.Add(c);
        t.SetColumnSpan(c, 2);
    }

    void Combo<T>(TableLayoutPanel t, string etiqueta, (string texto, T valor)[] opciones, Func<T> get, Action<T> set) =>
        ComboConControles(t, etiqueta, opciones, get, set);

    (Label, ComboBox) ComboConControles<T>(TableLayoutPanel t, string etiqueta, (string texto, T valor)[] opciones, Func<T> get, Action<T> set)
    {
        var l = Etiqueta(etiqueta);
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        foreach (var o in opciones) c.Items.Add(o.texto);
        c.SelectedIndexChanged += (_, _) =>
        {
            if (_cargando || c.SelectedIndex < 0) return;
            set(opciones[c.SelectedIndex].valor);
            AlCambiar();
        };
        _sincronizar.Add(() =>
        {
            var actual = get();
            c.SelectedIndex = Math.Max(0, Array.FindIndex(opciones, o => EqualityComparer<T>.Default.Equals(o.valor, actual)));
        });
        t.Controls.Add(l);
        t.Controls.Add(c);
        return (l, c);
    }

    void Numero(TableLayoutPanel t, string etiqueta, decimal min, decimal max, int decimales, decimal paso, Func<double> get, Action<double> set) =>
        NumeroConControles(t, etiqueta, min, max, decimales, paso, get, set);

    (Label, NumericUpDown) NumeroConControles(TableLayoutPanel t, string etiqueta, decimal min, decimal max, int decimales, decimal paso, Func<double> get, Action<double> set)
    {
        var l = Etiqueta(etiqueta);
        var n = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = decimales, Increment = paso, Dock = DockStyle.Fill };
        n.ValueChanged += (_, _) => { if (_cargando) return; set((double)n.Value); AlCambiar(); };
        _sincronizar.Add(() => n.Value = Math.Clamp((decimal)get(), min, max));
        t.Controls.Add(l);
        t.Controls.Add(n);
        return (l, n);
    }

    void Texto(TableLayoutPanel t, string etiqueta, Func<string> get, Action<string> set)
    {
        var x = new TextBox { Dock = DockStyle.Fill };
        x.TextChanged += (_, _) => { if (_cargando) return; if (!string.IsNullOrWhiteSpace(x.Text)) set(x.Text.Trim()); };
        _sincronizar.Add(() => x.Text = get());
        t.Controls.Add(Etiqueta(etiqueta));
        t.Controls.Add(x);
    }

    /// Vuelca el modelo en los controles sin disparar sus eventos.
    void Sincronizar()
    {
        if (_cargando) return;
        _cargando = true;
        try { foreach (var s in _sincronizar) s(); }
        finally { _cargando = false; }
    }

    void Aceptar()
    {
        _retraso.Stop();
        _pendienteEnVivo = false;
        _aceptado = true;
        _a.Normalizar();
        _aplicar(_a.Clonar(), true);
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _retraso.Stop();
        if (!_aceptado) _aplicar(_original.Clonar(), false);
        base.OnFormClosing(e);
    }

    // ---- Vista previa y aplicacion en vivo -------------------------------------

    void AlCambiar()
    {
        if (_cargando || !IsHandleCreated) return;
        _pendienteEnVivo = true;
        _retraso.Stop();
        _retraso.Start();
    }

    void Previsualizar()
    {
        if (_cargando || !IsHandleCreated) return;
        _retraso.Stop();
        _retraso.Start();
    }

    void PintarVista()
    {
        if (IsDisposed) return;
        long ahora = Formato.Ahora;
        var datos = _datos() ?? EstadoEjemplo.Crear(ahora);
        var umbrales = _a.Umbrales.Clonar().Normalizar();
        var avisos = Avisos.Evaluar(datos, umbrales, null, RelojSistema.Instancia, _a.Silenciados);
        float dpi = DeviceDpi / 96f;
        string titulo;
        Bitmap bmp;
        switch (_pestanas.SelectedIndex)
        {
            case 0:
            {
                bool clara = Formato.BarraClara();
                var c = new ContextoResumen
                {
                    Datos = datos, Avisos = avisos, Contenido = _a.Contenido, Umbrales = umbrales, EnBarra = true, Clara = clara,
                    Alto = (int)Math.Round(46 * dpi), Disposicion = _a.Barra.Disposicion,
                    AnchoMaximo = (int)Math.Round((_a.Barra.AnchoMaximo > 0 ? _a.Barra.AnchoMaximo : 1400) * dpi),
                    ProximaTick = Environment.TickCount64 + 42_000,
                };
                bmp = SeleccionResumen.Bitmap(SeleccionResumen.Barra(_a.Barra.Estilo), c, (float)(dpi * Ajustes.ZoomBarra(_a.Barra.Tamano)), _fuentes);
                titulo = "Barra de Windows (vista previa)";
                break;
            }
            case 1:
            {
                var c = new ContextoResumen
                {
                    Datos = datos, Avisos = avisos, Contenido = _a.Contenido, Umbrales = umbrales, EnBarra = false,
                    Disposicion = _a.Tira.Disposicion, AnchoMaximo = (int)Math.Round(1600 * dpi),
                    ProximaTick = Environment.TickCount64 + 42_000,
                };
                bmp = SeleccionResumen.Bitmap(SeleccionResumen.Tira(_a.Tira.Estilo), c, (float)(dpi * Ajustes.ZoomTira(_a.Tira.Tamano)), _fuentes);
                titulo = "Tira flotante (vista previa)";
                break;
            }
            default:
            {
                string filtro = _pestanas.SelectedIndex == 4 ? "avisos" : _a.Ficha.PestanaInicial;
                bmp = Ficha(datos, avisos, umbrales, filtro, (float)(dpi * Ajustes.ZoomFicha(_a.Ficha.Tamano)));
                titulo = _pestanas.SelectedIndex == 4 ? $"Ficha · pestaña Avisos · {avisos.Encabezado}" : "Ficha (vista previa)";
                break;
            }
        }
        if (_datos() is null) titulo += " · datos de ejemplo";
        _titulo.Text = titulo;
        var anterior = _imagen.Image;
        _imagen.Image = bmp;
        anterior?.Dispose();
    }

    Bitmap Ficha(Estado datos, ResultadoAvisos avisos, Umbrales umbrales, string filtro, float escala)
    {
        var r = new FichaRender
        {
            Datos = datos, Avisos = avisos, Contenido = _a.Contenido, Umbrales = umbrales, Estilo = _a.Ficha.Estilo,
            Filtro = filtro, Columnas = _a.Ficha.Estilo == EstiloFicha.ListaCompacta ? 1 : Math.Max(1, _a.Ficha.Columnas), SiempreEncima = _a.Ficha.SiempreEncima,
            ProximaTick = Environment.TickCount64 + 42_000,
        };
        var med = new Lienzo(null, escala, _fuentes, Formato.Fondo);
        int w = r.Ancho(med), h = Math.Max(1, r.Componer(med).total);
        var bmp = new Bitmap(Math.Max(1, w), h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Formato.Fondo);
        r.Componer(new Lienzo(g, escala, _fuentes, Formato.Fondo));
        return bmp;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _retraso.Dispose();
            _imagen.Image?.Dispose();
            _fuentes.Dispose();
        }
        base.Dispose(disposing);
    }
}
