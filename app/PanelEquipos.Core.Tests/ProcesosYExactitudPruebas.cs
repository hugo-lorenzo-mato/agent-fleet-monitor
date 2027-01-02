namespace PanelEquipos.Pruebas;

/// Pruebas de contrato de exactitud (rachas, huecos en graficas, procesos reales
/// frente a sesiones, Linux nativo, ritmo semanal) y del inspector de procesos.
public class ProcesosYExactitudPruebas
{
    const long Ahora = 1_800_000_000;

    static Equipo Eq(string nombre, string sistema = "windows") => new()
    {
        Nombre = nombre, Acceso = "ssh", SshAlias = nombre.ToLowerInvariant(), Sistema = sistema,
        Sonda = "ok", LecturaActual = true, UbuntuActivo = true,
        Tailscale = new Tailscale { Online = true },
        Recursos = new Recursos { Cpu = 10, RamTot = 32, RamLibre = 20, DiscoTot = 1024, DiscoLibre = 512, Ubuntu = true },
        Lectura = Ahora - 10,
    };

    [Fact]
    public void ProcesosEfectivos_RespetaValorRealInferiorASesionesYCero()
    {
        var e = Estado.Leer("""
            {"generado": 1800000000, "equipos": [
              {"nombre": "AppServer", "sesiones": {"codex": 2, "codex_activas": 2, "codex_procesos": 1}},
              {"nombre": "Cero", "sesiones": {"claude": 1, "claude_procesos": 0}},
              {"nombre": "Antiguo", "sesiones": {"codex": 3}}
            ]}
            """)!;
        Assert.Equal(1, e.Equipos[0].Sesiones!.CodexProcesosEfectivos);
        Assert.Equal(0, e.Equipos[1].Sesiones!.ClaudeProcesosEfectivos);
        Assert.Equal(3, e.Equipos[2].Sesiones!.CodexProcesosEfectivos);
    }

    [Fact]
    public void EsEquipoConAgentes_IncluyeSesionesVivasSinCorreo()
    {
        var q = Eq("ApiKey");
        q.Sesiones = new Sesiones { Claude = 2, ClaudeActivas = 1, ClaudeProcesos = 2 };
        var e = new Estado { Generado = Ahora - 10, Equipos = { q } };
        Assert.True(q.TieneAgentes);
        Assert.True(Analisis.EsEquipoConAgentes(q, new Contenido(), e, Ahora));
        // Si la lectura es vieja/cache, no debe colar un equipo sin cuenta como activo.
        q.LecturaActual = false;
        Assert.False(Analisis.EsEquipoConAgentes(q, new Contenido(), e, Ahora));
    }

    [Fact]
    public void Rachas_SeCortanAnteLecturaAusenteOSaltoTemporal()
    {
        var h = new HistorialAvisos();
        var u = new Umbrales { CargaAtencion = 85, LecturasCarga = 2 };
        var q = Eq("PC");

        // Lectura 1: CPU 95 % -> racha 1 (todavia sin aviso)
        q.Recursos!.Cpu = 95;
        var e1 = new Estado { Generado = Ahora, Equipos = { q } };
        Assert.Empty(Avisos.Evaluar(e1, u, h, new RelojFijo(Ahora)).Activos);

        // Lectura 2: sin recursos -> corta la racha
        q.Recursos = null;
        var e2 = new Estado { Generado = Ahora + 60, Equipos = { q } };
        Avisos.Evaluar(e2, u, h, new RelojFijo(Ahora + 60));

        // Lectura 3: CPU 96 % -> nueva racha 1 (NO debe disparar aviso)
        q.Recursos = new Recursos { Cpu = 96, RamTot = 32, RamLibre = 20, DiscoTot = 1024, DiscoLibre = 512 };
        var e3 = new Estado { Generado = Ahora + 120, Equipos = { q } };
        Assert.Empty(Avisos.Evaluar(e3, u, h, new RelojFijo(Ahora + 120)).Activos);

        // Lectura 4 tras salto de 10 min (> maxSalto): tampoco debe contar como consecutiva
        var e4 = new Estado { Generado = Ahora + 720, Equipos = { q } };
        Assert.Empty(Avisos.Evaluar(e4, u, h, new RelojFijo(Ahora + 720)).Activos);

        // Lectura 5 a los 60 s: ahora si son 2 consecutivas -> salta aviso
        var e5 = new Estado { Generado = Ahora + 780, Equipos = { q } };
        Assert.Single(Avisos.Evaluar(e5, u, h, new RelojFijo(Ahora + 780)).Activos);
    }

    [Fact]
    public void HistorialRecursos_RegistraVramYRedTxYParteHuecos()
    {
        var h = new HistorialRecursos();
        var q = Eq("GPU");
        q.Recursos!.Gpu = new Gpu { Pct = 0, VramTot = 24, VramUsada = 22.8, Dedicada = true };
        q.Recursos.RedRx = 1000;
        q.Recursos.RedTx = 50_000_000;
        h.Registrar(new Estado { Generado = Ahora, Equipos = { q } });
        h.Registrar(new Estado { Generado = Ahora + 60, Equipos = { q } });
        // Hueco de 10 min -> segundo segmento separado
        h.Registrar(new Estado { Generado = Ahora + 660, Equipos = { q } });
        h.Registrar(new Estado { Generado = Ahora + 720, Equipos = { q } });

        var vram = h.Serie("GPU", "vram", Ahora + 720);
        Assert.Equal(4, vram.Count);
        Assert.Equal(95.0, vram[0].V, 1);

        var tx = h.Serie("GPU", "red_tx", Ahora + 720);
        Assert.Equal(50_000_000, tx[^1].V);

        var segs = h.Segmentos("GPU", "cpu", Ahora + 720);
        Assert.Equal(2, segs.Count);
        Assert.Equal(2, segs[0].Count);
        Assert.Equal(2, segs[1].Count);
    }

    [Fact]
    public void ProgresoSemanal_SoloParaVentana7dValida()
    {
        long mitad = Ahora + (long)(3.5 * 86400);
        var sem = new Ventana { Pct = 40, At = Ahora - 60, Reset = mitad, VentanaMin = 10080 };
        Assert.Equal(0.5, Analisis.ProgresoSemanal(sem, Ahora)!.Value, 2);

        // Ventana de 24 h no es semanal
        var dia = new Ventana { Pct = 40, At = Ahora - 60, Reset = Ahora + 43200, VentanaMin = 1440 };
        Assert.Null(Analisis.ProgresoSemanal(dia, Ahora));

        // Ya reiniciada -> null
        var rein = new Ventana { Pct = 40, At = Ahora - 60, Reset = Ahora - 10, ReinicioCumplido = true };
        Assert.Null(Analisis.ProgresoSemanal(rein, Ahora));
    }

    [Fact]
    public void LinuxNativo_NoGeneraAvisoUbuntuApagadoYUsaMensajesLinux()
    {
        var q = Eq("Workstation", sistema: "linux");
        q.UbuntuActivo = false;
        q.Claude = new CuentaClaude { Email = "a@example.com" };
        q.Recursos = null;
        q.Sonda = "fallo";
        var e = new Estado { Generado = Ahora, Equipos = { q } };
        var avs = Avisos.Evaluar(e, new Umbrales(), null, new RelojFijo(Ahora));
        Assert.DoesNotContain(avs.Todos, a => a.Titulo == "Ubuntu apagado");
        Assert.Contains(avs.Todos, a => a.Titulo == "Recursos sin respuesta");
    }

    [Fact]
    public void Procesos_OrdenaConNulosAlFinalYFiltraYTopReciente()
    {
        var inst = InstantaneaProcesos.Leer("""
            {"ok": true, "version": 1, "equipo": "MSI", "origen": "windows", "capturado": 1800000000, "muestra_ms": 520, "cpu_logicas": 20,
             "capacidades": {"cpu": true, "ram": "working_set_private", "vram": "wddm", "gpu": true, "io": "process_total", "red": "tcp_connections"},
             "procesos": [
               {"pid": 10, "inicio": "t1", "nombre": "python.exe", "cpu_pct": 32.5, "ram_bytes": 4000000000, "vram_bytes": 8000000000, "io_lectura_bps": 1000, "io_escritura_bps": 500, "tcp_establecidas": 2},
               {"pid": 20, "inicio": "t2", "nombre": "vmmemWSL", "cpu_pct": 12.0, "ram_bytes": 12000000000, "vram_bytes": null, "io_lectura_bps": null, "io_escritura_bps": null, "tcp_establecidas": 0},
               {"pid": 30, "inicio": "t3", "nombre": "nuevo.exe", "cpu_pct": null, "ram_bytes": 100000000, "vram_bytes": 1000000000, "io_lectura_bps": 0, "io_escritura_bps": 0, "tcp_establecidas": 5}
             ]}
            """)!;
        Assert.True(inst.Ok);
        Assert.Equal(3, inst.Procesos.Count);

        // Descendente por CPU: nulos al final
        var porCpuDesc = AnalisisProcesos.FiltrarYOrdenar(inst.Procesos, null, OrdenProcesos.Cpu, descendente: true);
        Assert.Equal(new[] { 10, 20, 30 }, porCpuDesc.Select(p => p.Pid));
        // Ascendente por CPU: nulos TAMBIEN al final
        var porCpuAsc = AnalisisProcesos.FiltrarYOrdenar(inst.Procesos, null, OrdenProcesos.Cpu, descendente: false);
        Assert.Equal(new[] { 20, 10, 30 }, porCpuAsc.Select(p => p.Pid));

        // Filtro por nombre y por PID
        Assert.Single(AnalisisProcesos.FiltrarYOrdenar(inst.Procesos, "vmmem", OrdenProcesos.Ram));
        Assert.Single(AnalisisProcesos.FiltrarYOrdenar(inst.Procesos, "30", OrdenProcesos.Ram));

        // Top reciente: respeta ventana de 30 s
        var topVram = AnalisisProcesos.TopReciente(inst, OrdenProcesos.Vram, Ahora + 10, 3);
        Assert.Equal(new[] { 10, 30 }, topVram.Select(p => p.Pid));
        Assert.Empty(AnalisisProcesos.TopReciente(inst, OrdenProcesos.Vram, Ahora + 60, 3));

        // Casillas: DISCO no abre procesos por E/S
        Assert.Equal(OrdenProcesos.Ram, AnalisisProcesos.OrdenDeCasilla("RAM"));
        Assert.Equal(OrdenProcesos.Vram, AnalisisProcesos.OrdenDeCasilla("GPU"));
        Assert.Null(AnalisisProcesos.OrdenDeCasilla("DISCO"));

        // Formato Bytes
        Assert.Equal("—", Texto.Bytes(null));
        Assert.Equal("512 KB", Texto.Bytes(512 * 1024));
        Assert.Equal("2 GB", Texto.Bytes(2L * 1024 * 1024 * 1024));
    }
}
