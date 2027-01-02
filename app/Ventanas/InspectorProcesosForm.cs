namespace PanelEquipos;

/// Inspector de procesos oscuro, independiente, redimensionable y de solo lectura.
/// Consulta bajo demanda un unico equipo y ambito (Windows / WSL2 / Linux),
/// ordena y filtra en memoria sobre un ListView virtual con doble buffer, y se
/// pausa automaticamente al minimizarse o cerrarse.
internal sealed class InspectorProcesosForm : Form
{
    readonly string _distroLocal;
    readonly Action<InstantaneaProcesos>? _onInstantanea;
    readonly ListViewDobleBuffer _lista = new();
    readonly TextBox _buscar = new();
    readonly Button _btnWin = new(), _btnWsl = new(), _btnRefrescar = new();
    readonly CheckBox _chkAuto = new();
    readonly Label _lblTitulo = new(), _lblEstado = new(), _lblPie = new(), _lblNota = new();
    readonly System.Windows.Forms.Timer _timerAuto = new() { Interval = 5000 };
    readonly System.Windows.Forms.Timer _timerReloj = new() { Interval = 1000 };
    readonly ContextMenuStrip _menuFila = new();

    Equipo _equipo;
    string _ambito;
    OrdenProcesos _orden;
    bool _descendente = true;
    InstantaneaProcesos? _instantanea;
    List<ProcesoInfo> _visibles = new();
    string? _identidadSeleccionada;
    CancellationTokenSource? _cts;
    int _generacion;
    bool _leyendo;
    string? _error;

    static readonly (string Titulo, OrdenProcesos Orden, int Ancho, HorizontalAlignment Alineacion)[] Columnas =
    {
        ("Proceso", OrdenProcesos.Nombre, 210, HorizontalAlignment.Left),
        ("PID", OrdenProcesos.Pid, 72, HorizontalAlignment.Right),
        ("CPU", OrdenProcesos.Cpu, 78, HorizontalAlignment.Right),
        ("RAM", OrdenProcesos.Ram, 92, HorizontalAlignment.Right),
        ("VRAM", OrdenProcesos.Vram, 92, HorizontalAlignment.Right),
        ("GPU", OrdenProcesos.Gpu, 72, HorizontalAlignment.Right),
        ("E/S", OrdenProcesos.Io, 130, HorizontalAlignment.Right),
        ("TCP", OrdenProcesos.Tcp, 60, HorizontalAlignment.Right),
    };

    public InspectorProcesosForm(string distroLocal, Equipo equipo, OrdenProcesos ordenInicial, Action<InstantaneaProcesos>? onInstantanea)
    {
        _distroLocal = distroLocal;
        _equipo = equipo;
        _ambito = equipo.EsLinux ? "linux" : "windows";
        _orden = ordenInicial;
        _onInstantanea = onInstantanea;

        Text = $"Procesos · {equipo.Nombre}";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(880, 560);
        MinimumSize = new Size(640, 380);
        BackColor = Formato.Fondo;
        ForeColor = Formato.Texto;
        Font = new Font(Formato.Sans, 9.5f);
        KeyPreview = true;
        ShowInTaskbar = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch (ArgumentException) { }
        catch (IOException) { }

        ConstruirUi();
        ConfigurarMenuFila();
        ActualizarBotonesAmbito();
        ActualizarCabecerasColumnas();

        _timerAuto.Tick += (_, _) =>
        {
            _timerAuto.Stop();
            if (Visible && WindowState != FormWindowState.Minimized && _chkAuto.Checked && !_leyendo)
                _ = CargarAsync();
        };
        _timerReloj.Tick += (_, _) => ActualizarEstado();
        _timerReloj.Start();

        Load += (_, _) =>
        {
            TemaOscuro.AplicarBarraTitulo(this);
            _ = CargarAsync();
        };
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized) _timerAuto.Stop();
            else if (_chkAuto.Checked && !_leyendo && !_timerAuto.Enabled) _timerAuto.Start();
        };
        FormClosing += (_, _) =>
        {
            _timerAuto.Stop();
            _timerReloj.Stop();
            CancelarEnCurso();
        };
    }

    public void MostrarEquipo(Equipo equipo, OrdenProcesos? orden = null)
    {
        bool mismoEquipo = string.Equals(_equipo.Nombre, equipo.Nombre, StringComparison.OrdinalIgnoreCase);
        _equipo = equipo;
        if (!mismoEquipo)
        {
            _ambito = equipo.EsLinux ? "linux" : "windows";
            _instantanea = null;
            _visibles.Clear();
            _lista.VirtualListSize = 0;
            _identidadSeleccionada = null;
            _buscar.Text = "";
        }
        if (orden is { } o)
        {
            _orden = o;
            _descendente = o != OrdenProcesos.Nombre && o != OrdenProcesos.Pid;
        }
        Text = $"Procesos · {equipo.Nombre}";
        _lblTitulo.Text = $"Procesos · {equipo.Nombre}";
        ActualizarBotonesAmbito();
        ActualizarCabecerasColumnas();
        AplicarFiltroYOrden();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        _ = CargarAsync();
    }

    void ConstruirUi()
    {
        var sup = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Formato.Tarjeta, Padding = new Padding(14, 10, 14, 8) };
        sup.Paint += (_, e) =>
        {
            using var p = new Pen(Formato.Linea);
            e.Graphics.DrawLine(p, 0, sup.Height - 1, sup.Width, sup.Height - 1);
        };

        _lblTitulo.Text = $"Procesos · {_equipo.Nombre}";
        _lblTitulo.Font = new Font(Formato.SansDisplay, 12.5f, FontStyle.Bold);
        _lblTitulo.ForeColor = Formato.Texto;
        _lblTitulo.AutoSize = true;
        _lblTitulo.Location = new Point(14, 9);

        _lblEstado.Font = new Font(Formato.Sans, 8.8f);
        _lblEstado.ForeColor = Formato.Tenue;
        _lblEstado.AutoSize = true;
        _lblEstado.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _lblEstado.Location = new Point(620, 13);

        var barra = new FlowLayoutPanel
        {
            Location = new Point(12, 42), Height = 32, Width = 850,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Formato.Tarjeta, WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty,
        };

        EstiloBoton(_btnWin, "Windows", () => CambiarAmbito("windows"));
        EstiloBoton(_btnWsl, "Ubuntu · WSL2", () => CambiarAmbito("wsl"));

        _buscar.PlaceholderText = "Buscar proceso o PID… (Ctrl+F)";
        _buscar.Width = 230;
        _buscar.BackColor = Formato.Celda;
        _buscar.ForeColor = Formato.Texto;
        _buscar.BorderStyle = BorderStyle.FixedSingle;
        _buscar.Margin = new Padding(10, 3, 10, 0);
        _buscar.TextChanged += (_, _) => AplicarFiltroYOrden();

        EstiloBoton(_btnRefrescar, "↻ Actualizar", () => _ = CargarAsync());
        _btnRefrescar.Margin = new Padding(4, 1, 8, 0);

        _chkAuto.Text = "Auto 5 s";
        _chkAuto.Checked = true;
        _chkAuto.AutoSize = true;
        _chkAuto.ForeColor = Formato.Tenue;
        _chkAuto.Margin = new Padding(4, 5, 0, 0);
        _chkAuto.CheckedChanged += (_, _) =>
        {
            if (_chkAuto.Checked && !_leyendo) _timerAuto.Start();
            else _timerAuto.Stop();
        };

        barra.Controls.AddRange(new Control[] { _btnWin, _btnWsl, _buscar, _btnRefrescar, _chkAuto });
        sup.Controls.AddRange(new Control[] { _lblTitulo, _lblEstado, barra });
        sup.Resize += (_, _) => _lblEstado.Location = new Point(Math.Max(220, sup.ClientSize.Width - _lblEstado.Width - 14), 13);

        var pie = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Formato.Tarjeta, Padding = new Padding(14, 6, 14, 6) };
        pie.Paint += (_, e) =>
        {
            using var p = new Pen(Formato.Linea);
            e.Graphics.DrawLine(p, 0, 0, pie.Width, 0);
        };
        _lblPie.Dock = DockStyle.Top;
        _lblPie.Height = 18;
        _lblPie.Font = new Font(Formato.Sans, 8.5f);
        _lblPie.ForeColor = Formato.Texto;

        _lblNota.Dock = DockStyle.Bottom;
        _lblNota.Height = 16;
        _lblNota.Font = new Font(Formato.Sans, 8.0f);
        _lblNota.ForeColor = Formato.Tenue;
        pie.Controls.Add(_lblPie);
        pie.Controls.Add(_lblNota);

        _lista.Dock = DockStyle.Fill;
        _lista.View = View.Details;
        _lista.VirtualMode = true;
        _lista.FullRowSelect = true;
        _lista.MultiSelect = false;
        _lista.HideSelection = false;
        _lista.BorderStyle = BorderStyle.None;
        _lista.BackColor = Formato.Fondo;
        _lista.ForeColor = Formato.Texto;
        _lista.Font = new Font(Formato.Mono, 9.2f);
        _lista.OwnerDraw = true;
        _lista.ContextMenuStrip = _menuFila;

        foreach (var (titulo, _, ancho, alin) in Columnas)
            _lista.Columns.Add(new ColumnHeader { Text = titulo, Width = ancho, TextAlign = alin });

        _lista.RetrieveVirtualItem += (_, e) => e.Item = CrearItem(e.ItemIndex);
        _lista.ColumnClick += (_, e) =>
        {
            if (e.Column < 0 || e.Column >= Columnas.Length) return;
            var nueva = Columnas[e.Column].Orden;
            if (_orden == nueva) _descendente = !_descendente;
            else { _orden = nueva; _descendente = nueva != OrdenProcesos.Nombre && nueva != OrdenProcesos.Pid; }
            ActualizarCabecerasColumnas();
            AplicarFiltroYOrden();
        };
        _lista.SelectedIndexChanged += (_, _) =>
        {
            if (_lista.SelectedIndices.Count > 0 && _lista.SelectedIndices[0] is int idx && idx >= 0 && idx < _visibles.Count)
                _identidadSeleccionada = _visibles[idx].Identidad;
        };
        _lista.DrawColumnHeader += DibujarCabeceraColumna;
        _lista.DrawItem += (_, _) => { };
        _lista.DrawSubItem += DibujarSubItem;

        Controls.Add(_lista);
        Controls.Add(sup);
        Controls.Add(pie);
    }

    void EstiloBoton(Button b, string texto, Action click)
    {
        b.Text = texto;
        b.AutoSize = true;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Formato.Borde;
        b.FlatAppearance.BorderSize = 1;
        b.BackColor = Formato.Boton;
        b.ForeColor = Formato.Texto;
        b.Padding = new Padding(6, 2, 6, 2);
        b.Margin = new Padding(0, 1, 6, 0);
        b.Cursor = Cursors.Hand;
        b.Click += (_, _) => click();
    }

    void ConfigurarMenuFila()
    {
        _menuFila.Items.Add(new ToolStripMenuItem("Copiar nombre del proceso", null, (_, _) => CopiarSeleccion(p => p.Nombre)));
        _menuFila.Items.Add(new ToolStripMenuItem("Copiar PID", null, (_, _) => CopiarSeleccion(p => p.Pid.ToString())));
        _menuFila.Items.Add(new ToolStripMenuItem("Copiar fila", null, (_, _) => CopiarSeleccion(FormatearFila)));
        _menuFila.Opening += (_, e) =>
        {
            bool hay = SeleccionActual() != null;
            foreach (ToolStripItem it in _menuFila.Items) it.Enabled = hay;
            TemaOscuro.Aplicar(_menuFila);
        };
        TemaOscuro.Aplicar(_menuFila);
    }

    ProcesoInfo? SeleccionActual() =>
        _lista.SelectedIndices.Count > 0 && _lista.SelectedIndices[0] is int idx && idx >= 0 && idx < _visibles.Count
            ? _visibles[idx] : null;

    void CopiarSeleccion(Func<ProcesoInfo, string> sel)
    {
        if (SeleccionActual() is not { } p) return;
        try { Clipboard.SetText(sel(p)); _lblNota.Text = $"Copiado: {sel(p)}"; }
        catch (System.Runtime.InteropServices.ExternalException) { }
    }

    static string FormatearFila(ProcesoInfo p) =>
        $"{p.Nombre}\tPID {p.Pid}\tCPU {FormatearPct(p.CpuPct)}\tRAM {Texto.Bytes(p.RamBytes)}\tVRAM {FormatearVram(p)}\tE/S {FormatearIo(p)}\tTCP {(p.TcpEstablecidas?.ToString() ?? "—")}";

    void CambiarAmbito(string nuevo)
    {
        if (_ambito == nuevo) return;
        _ambito = nuevo;
        _instantanea = null;
        _visibles.Clear();
        _lista.VirtualListSize = 0;
        _identidadSeleccionada = null;
        ActualizarBotonesAmbito();
        _ = CargarAsync();
    }

    void ActualizarBotonesAmbito()
    {
        if (_equipo.EsLinux)
        {
            _btnWin.Visible = true;
            _btnWin.Text = "Linux";
            _btnWin.Enabled = false;
            _btnWin.BackColor = Formato.PestanaActiva;
            _btnWsl.Visible = false;
            return;
        }
        _btnWin.Visible = true;
        _btnWin.Text = "Windows";
        _btnWin.Enabled = true;
        string dNom = _equipo.Recursos?.DistroActiva ?? _equipo.Distro ?? "Ubuntu";
        _btnWsl.Visible = true;
        _btnWsl.Text = $"{dNom} · WSL2";
        bool wslApagado = _equipo.UbuntuActivo == false;
        _btnWsl.Enabled = !wslApagado;
        _btnWin.BackColor = _ambito == "windows" ? Formato.PestanaActiva : Formato.Boton;
        _btnWin.ForeColor = _ambito == "windows" ? Formato.Texto : Formato.Tenue;
        _btnWsl.BackColor = _ambito == "wsl" ? Formato.PestanaActiva : Formato.Boton;
        _btnWsl.ForeColor = wslApagado ? Formato.Gris : _ambito == "wsl" ? Formato.Texto : Formato.Tenue;
    }

    void ActualizarCabecerasColumnas()
    {
        for (int i = 0; i < Columnas.Length; i++)
        {
            string baseTit = Columnas[i].Titulo;
            if (Columnas[i].Orden == _orden)
                _lista.Columns[i].Text = baseTit + (_descendente ? " ↓" : " ↑");
            else
                _lista.Columns[i].Text = baseTit;
        }
        _lista.Invalidate();
    }

    void CancelarEnCurso()
    {
        _generacion++;
        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
        _cts?.Dispose();
        _cts = null;
    }

    async Task CargarAsync()
    {
        CancelarEnCurso();
        int gen = _generacion;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _leyendo = true;
        _error = null;
        _btnRefrescar.Enabled = false;
        _timerAuto.Stop();
        ActualizarEstado();

        string eq = _equipo.Nombre;
        string amb = _ambito;
        string? distroObj = amb == "wsl" ? (_equipo.Recursos?.DistroActiva ?? _equipo.Distro) : null;

        try
        {
            var inst = await ClienteProcesos.Leer(_distroLocal, eq, amb, distroObj, ct);
            if (IsDisposed || gen != _generacion) return;
            if (!inst.Ok)
            {
                _error = inst.Error ?? "No se pudo obtener la lista de procesos";
                _instantanea = null;
                _visibles.Clear();
                _lista.VirtualListSize = 0;
            }
            else
            {
                _instantanea = inst;
                _error = null;
                _onInstantanea?.Invoke(inst);
                AplicarFiltroYOrden();
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (IsDisposed || gen != _generacion) return;
            _error = ex.Message;
        }
        finally
        {
            if (!IsDisposed && gen == _generacion)
            {
                _leyendo = false;
                _btnRefrescar.Enabled = true;
                ActualizarEstado();
                if (_chkAuto.Checked && Visible && WindowState != FormWindowState.Minimized)
                    _timerAuto.Start();
            }
        }
    }

    void AplicarFiltroYOrden()
    {
        if (_instantanea is null)
        {
            _visibles.Clear();
            _lista.VirtualListSize = 0;
            ActualizarEstado();
            return;
        }
        _visibles = AnalisisProcesos.FiltrarYOrdenar(_instantanea.Procesos, _buscar.Text, _orden, _descendente);
        _lista.BeginUpdate();
        try
        {
            _lista.VirtualListSize = _visibles.Count;
            _lista.SelectedIndices.Clear();
            if (_identidadSeleccionada != null)
            {
                int idx = _visibles.FindIndex(p => p.Identidad == _identidadSeleccionada);
                if (idx >= 0) _lista.SelectedIndices.Add(idx);
            }
        }
        finally
        {
            _lista.EndUpdate();
            _lista.Invalidate();
        }
        ActualizarEstado();
    }

    void ActualizarEstado()
    {
        if (_leyendo)
        {
            _lblEstado.Text = "Leyendo procesos…";
            _lblEstado.ForeColor = Formato.Codex;
        }
        else if (_error != null)
        {
            _lblEstado.Text = "Error en la lectura";
            _lblEstado.ForeColor = Formato.Rojo;
            _lblPie.Text = _error;
            _lblPie.ForeColor = Formato.Rojo;
            _lblNota.Text = "Comprueba la conexión SSH o si la distribución WSL está encendida.";
            return;
        }
        else if (_instantanea is { } ins)
        {
            long edad = Math.Max(0, Formato.Ahora - ins.Capturado);
            _lblEstado.Text = $"Actualizado hace {Texto.Edad(edad)}";
            _lblEstado.ForeColor = edad > 30 ? Formato.Amarillo : Formato.Tenue;
            string orig = ins.Origen == "windows" ? "Windows"
                        : ins.Origen == "wsl" ? $"WSL ({ins.Distro ?? "Ubuntu"})" : "Linux";
            string ramTipo = ins.Capacidades?.Ram switch
            {
                "working_set_private" => "RAM privada",
                "working_set" => "RAM residente",
                "vm_rss" => "RAM RSS",
                _ => "RAM",
            };
            string ioTipo = ins.Capacidades?.Io == "process_total" ? "E/S total del proceso (ficheros/red/disp.)" : "E/S de disco (/proc)";
            string filtroInfo = string.IsNullOrWhiteSpace(_buscar.Text) ? $"{ins.Procesos.Count} procesos" : $"{_visibles.Count} de {ins.Procesos.Count} procesos";
            _lblPie.Text = $"{orig} · {filtroInfo} · CPU sobre {ins.CpuLogicas} hilos (muestra {ins.MuestraMs} ms) · {ramTipo}"
                + (ins.SinPermisoIo > 0 ? $" · {ins.SinPermisoIo} sin permiso de E/S" : "");
            _lblPie.ForeColor = Formato.Texto;
            if (ins.Origen == "wsl")
                _lblNota.Text = $"Solo lectura · {ioTipo} · La RAM de vmmemWSL incluye caché Linux y kernel no atribuible a procesos individuales.";
            else if (ins.Origen == "windows" && _visibles.Any(p => p.Nombre.Contains("vmmem", StringComparison.OrdinalIgnoreCase)))
                _lblNota.Text = $"Solo lectura · {ioTipo} · Usa la pestaña WSL2 para ver los procesos dentro de Ubuntu (espacios de memoria distintos).";
            else
                _lblNota.Text = $"Solo lectura · {ioTipo} · TCP indica conexiones establecidas, no caudal · Clic derecho para copiar.";
        }
        else
        {
            _lblEstado.Text = "Sin datos";
            _lblEstado.ForeColor = Formato.Tenue;
            _lblPie.Text = "Esperando lectura…";
            _lblNota.Text = "";
        }
        if (_lblEstado.Parent is Control p)
            _lblEstado.Location = new Point(Math.Max(220, p.ClientSize.Width - _lblEstado.Width - 14), 13);
    }

    static string FormatearPct(double? v) => v is double d ? $"{d.ToString("0.0", Formato.Es)}%" : "—";

    static string FormatearVram(ProcesoInfo p)
    {
        if (p.VramBytes is not long v || v <= 0)
            return p.VramCompartidaBytes is long sh && sh > 0 ? $"~{Texto.Bytes(sh)}" : "—";
        return Texto.Bytes(v);
    }

    static string FormatearIo(ProcesoInfo p)
    {
        if (p.IoLecturaBps is null && p.IoEscrituraBps is null) return "—";
        long l = p.IoLecturaBps ?? 0, e = p.IoEscrituraBps ?? 0;
        if (l == 0 && e == 0) return "0";
        return $"L {Formato.TasaCorta(l)} E {Formato.TasaCorta(e)}";
    }

    ListViewItem CrearItem(int index)
    {
        if (index < 0 || index >= _visibles.Count) return new ListViewItem(new string[Columnas.Length]);
        var p = _visibles[index];
        return new ListViewItem(new[]
        {
            p.Nombre,
            p.Pid.ToString(),
            FormatearPct(p.CpuPct),
            Texto.Bytes(p.RamBytes),
            FormatearVram(p),
            FormatearPct(p.GpuPct),
            FormatearIo(p),
            p.TcpEstablecidas?.ToString() ?? "—",
        });
    }

    void DibujarCabeceraColumna(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using var bg = new SolidBrush(Formato.TarjetaCab);
        e.Graphics.FillRectangle(bg, e.Bounds);
        using var pen = new Pen(Formato.Linea);
        e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
            | (e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
        var rect = Rectangle.Inflate(e.Bounds, -8, 0);
        bool activa = e.ColumnIndex >= 0 && e.ColumnIndex < Columnas.Length && Columnas[e.ColumnIndex].Orden == _orden;
        using var f = new Font(Formato.SansSemi, 8.8f, FontStyle.Bold);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", f, rect, activa ? Formato.Codex : Formato.Tenue, flags);
    }

    void DibujarSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        bool sel = e.Item?.Selected == true;
        Color fondo = sel ? Formato.PestanaActiva : (e.ItemIndex % 2 == 1 ? Formato.Celda : Formato.Fondo);
        using (var b = new SolidBrush(fondo)) e.Graphics.FillRectangle(b, e.Bounds);

        string txt = e.SubItem?.Text ?? "";
        Color fg = txt == "—" || txt == "0" ? Formato.Gris : Formato.Texto;
        if (e.ItemIndex >= 0 && e.ItemIndex < _visibles.Count)
        {
            var p = _visibles[e.ItemIndex];
            if (e.ColumnIndex == 0 && p.Nombre.Contains("vmmem", StringComparison.OrdinalIgnoreCase))
                fg = Formato.Codex;
            else if (e.ColumnIndex == 2 && p.CpuPct is >= 25)
                fg = p.CpuPct >= 60 ? Formato.Rojo : Formato.Naranja;
            else if (e.ColumnIndex == 3 && p.RamBytes is >= 4L * 1024 * 1024 * 1024)
                fg = p.RamBytes >= 16L * 1024 * 1024 * 1024 ? Formato.Rojo : Formato.Amarillo;
            else if (e.ColumnIndex == 4 && p.VramBytes is > 0)
                fg = p.VramBytes >= 8L * 1024 * 1024 * 1024 ? Formato.Naranja : Formato.Antigravity;
            else if (e.ColumnIndex == 5 && p.GpuPct is >= 50)
                fg = p.GpuPct >= 85 ? Formato.Rojo : Formato.Amarillo;
        }

        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
            | (Columnas[e.ColumnIndex].Alineacion == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
        var rect = Rectangle.Inflate(e.Bounds, -8, 0);
        TextRenderer.DrawText(e.Graphics, txt, _lista.Font, rect, fg, fondo, flags);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == Keys.F5) { if (!_leyendo) _ = CargarAsync(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { _buscar.Focus(); _buscar.SelectAll(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timerAuto.Stop();
            _timerAuto.Dispose();
            _timerReloj.Stop();
            _timerReloj.Dispose();
            CancelarEnCurso();
            _menuFila.Dispose();
        }
        base.Dispose(disposing);
    }

    sealed class ListViewDobleBuffer : ListView
    {
        public ListViewDobleBuffer() => DoubleBuffered = true;
    }
}
