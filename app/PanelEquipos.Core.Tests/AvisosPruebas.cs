namespace PanelEquipos.Pruebas;

/// Reglas de Avisos.Evaluar: una sola fuente de verdad para barra, tira,
/// ficha, icono y globos.
public class AvisosPruebas
{
    const long Ahora = 1_800_000_000;
    static readonly RelojFijo Reloj = new(Ahora);

    static Equipo ConRecursos(string nombre, double ramTot = 32, double ramLibre = 20, double discoTot = 1000, double discoLibre = 500,
        double cpu = 10, Gpu? gpu = null, double? es = 2) => new()
    {
        Nombre = nombre, Acceso = "ssh", SshAlias = nombre.ToLowerInvariant(), Sonda = "ok", LecturaActual = true, UbuntuActivo = true,
        Tailscale = new Tailscale { Online = true },
        Recursos = new Recursos
        {
            Cpu = cpu, RamTot = ramTot, RamLibre = ramLibre, DiscoTot = discoTot, DiscoLibre = discoLibre,
            DiscoActivo = es, Gpu = gpu, EncendidoS = 3600, Ubuntu = true,
        },
    };

    static Ventana V(double pct, long hace, long? resetDentro = 86400) =>
        new() { Pct = pct, At = Ahora - hace, Reset = resetDentro is long r ? Ahora + r : null, Fuente = "vivo" };

    static ResultadoAvisos Evaluar(Estado e, Umbrales? u = null, HistorialAvisos? h = null) =>
        Avisos.Evaluar(e, u ?? new Umbrales(), h, Reloj);

    static Estado Flota(params Equipo[] eqs)
    {
        var e = new Estado { Generado = Ahora - 10 };
        e.Equipos.AddRange(eqs);
        return e;
    }

    /// Reproduce (anonimizado) el «Avisos 4» real: 4 equipos marcados por la
    /// regla antigua y solo 2 con causas reales en la nueva.
    static Estado CasoReal()
    {
        var a = ConRecursos("Estación A", ramTot: 16, ramLibre: 1.44, discoTot: 1000, discoLibre: 190);
        var b = ConRecursos("Portátil B");
        b.Codex = new CuentaCodex { Email = "codex@example.com", Semanal = V(91, 79 * 60) };
        b.Claude = new CuentaClaude { Email = "claude@example.com", Semanal = V(30, 60) };
        var c = ConRecursos("Sobremesa C");
        c.Claude = new CuentaClaude { Email = "otra@example.com", Semanal = V(0, 23 * 3600) };
        var d = new Equipo
        {
            Nombre = "Mini D", Acceso = "ssh", SshAlias = "mini", Sonda = "omitida", LecturaActual = false,
            Tailscale = new Tailscale { Online = false },
        };
        return Flota(a, b, c, d);
    }

    /// Regla anterior (Analisis.TieneAviso de d719771), para documentar el cambio.
    static bool TeniaAvisoAntes(Equipo q)
    {
        bool enLinea = q.Tailscale?.Online == true || q.Recursos != null || q.Claude != null || q.Codex != null;
        if (!enLinea) return true;
        var r = q.Recursos;
        if (r != null && new[] { r.Cpu, r.RamPct, r.DiscoPct, r.DiscoActivo }.Any(v => v >= 70)) return true;
        var cl = Analisis.PeorClaude(q.Claude, Ahora);
        var cx = Analisis.PeorCodex(q.Codex, Ahora);
        return (cl is { } x && (x.Pct >= 85 || x.Viejo)) || (cx is { } y && (y.Pct >= 85 || y.Viejo));
    }

    [Fact]
    public void CasoReal_DeCuatroEquiposConAvisoADos_SinFalsosPositivos()
    {
        var e = CasoReal();
        Assert.Equal(4, e.Equipos.Count(TeniaAvisoAntes));

        var r = Evaluar(e);
        Assert.Equal(2, r.EquiposAfectados);
        Assert.Equal(new[] { "Estación A", "Portátil B" }, r.Activos.SelectMany(a => a.Afectados).Distinct().OrderBy(x => x));
        // Sin falsos rojos: el 0 % antiguo y el equipo apagado quedan como Info.
        Assert.DoesNotContain(r.Activos, a => a.Afectados.Contains("Sobremesa C") || a.Afectados.Contains("Mini D"));
        Assert.Contains(r.Informativos, a => a.Equipo == "Sobremesa C" && a.Titulo.Contains("último 0 %"));
        Assert.Contains(r.Informativos, a => a.Equipo == "Mini D" && a.Titulo == "Desconectado");

        // Cada causa explica su motivo.
        Assert.Contains(r.Activos, a => a.Titulo == "RAM al 91 %" && a.Severidad == Severidad.Atencion);
        Assert.Contains(r.Activos, a => a.Titulo == "Disco con 19 % libre" && a.Severidad == Severidad.Atencion);
        var codex = Assert.Single(r.Activos, a => a.Categoria == CategoriaAviso.Cuota);
        Assert.Equal("Codex semanal al 91 %", codex.Titulo);
        Assert.True(codex.Antiguo);
        Assert.StartsWith("puede seguir alta · hace 79 min", codex.Detalle);
        Assert.Equal("3 avisos · 2 equipos", r.Encabezado);
    }

    [Fact]
    public void CuotaCompartida_UnSoloAvisoConTodosLosEquipos()
    {
        var a = ConRecursos("Uno");
        a.Codex = new CuentaCodex { Email = "Codex@Example.com", Semanal = V(92, 60) };
        var b = ConRecursos("Dos");
        b.Codex = new CuentaCodex { Email = "codex@example.com", Semanal = V(92, 30) };
        var r = Evaluar(Flota(a, b));
        var aviso = Assert.Single(r.Activos);
        Assert.Equal(new[] { "Uno", "Dos" }, aviso.Afectados);
        Assert.Contains("en Uno y Dos", aviso.Detalle);
        Assert.Equal(2, r.EquiposAfectados);
        Assert.Equal(1, r.Cuenta);
        Assert.Equal(Severidad.Atencion, r.MaximaDe("Dos"));
    }

    [Fact]
    public void CuotaFresca_UmbralesAtencionYCritico()
    {
        Ventana? Uno(double p) => V(p, 60);
        Severidad? Sev(double p)
        {
            var q = ConRecursos("Q");
            q.Claude = new CuentaClaude { Email = "c@example.com", Semanal = Uno(p) };
            return Evaluar(Flota(q)).Maxima;
        }
        Assert.Null(Sev(84));
        Assert.Equal(Severidad.Atencion, Sev(85));
        Assert.Equal(Severidad.Atencion, Sev(94));
        Assert.Equal(Severidad.Critico, Sev(95));
    }

    [Fact]
    public void CuotaAntigua_MenorQue85_EsInfo_Mayor_EsAtencion()
    {
        var q = ConRecursos("Q");
        q.Claude = new CuentaClaude { Email = "c@example.com", Semanal = V(60, 2 * 3600) };
        var r = Evaluar(Flota(q));
        Assert.Empty(r.Activos);
        Assert.Single(r.Informativos, a => a.Categoria == CategoriaAviso.Datos && a.Antiguo);

        q.Claude.Semanal = V(88, 2 * 3600);
        r = Evaluar(Flota(q));
        var a = Assert.Single(r.Activos);
        Assert.True(a.Antiguo);
        Assert.Contains("puede seguir alta · hace 2 h", a.Detalle);

        // Configurable: subiendo el umbral de antiguas, vuelve a Info.
        r = Evaluar(Flota(q), new Umbrales { CuotaAntiguaAtencion = 90 });
        Assert.Empty(r.Activos);
    }

    [Fact]
    public void ReinicioVencido_NoAvisaNiFabricaUnCero()
    {
        var q = ConRecursos("Q");
        q.Claude = new CuentaClaude { Email = "c@example.com", Semanal = V(97, 3 * 3600, resetDentro: -60) };
        var r = Evaluar(Flota(q));
        Assert.Empty(r.Todos.Where(a => a.Categoria is CategoriaAviso.Cuota or CategoriaAviso.Datos));

        var peor = Analisis.PeorClaude(q.Claude, Ahora);
        Assert.NotNull(peor);
        Assert.True(peor!.Value.Reiniciada);
        Assert.Equal(97, peor.Value.Pct);   // el dato original se conserva
        Assert.False(peor.Value.Viejo);

        // Con otra ventana vigente, manda la vigente.
        q.Claude.Cinco = V(40, 60, 3600);
        var vigente = Analisis.PeorClaude(q.Claude, Ahora)!.Value;
        Assert.False(vigente.Reiniciada);
        Assert.Equal(40, vigente.Pct);
        Assert.True(vigente.EsCinco);
    }

    [Fact]
    public void ReinicioCumplido_MarcaDelRecolector()
    {
        string json = """
            {"generado": AHORA, "equipos": [{"nombre": "Q", "acceso": "local",
              "claude": {"email": "c@example.com",
                "semanal": {"pct": 99, "reset": RESET, "at": AT, "reinicio_cumplido": true}}}]}
            """;
        var e = Estado.Leer(json.Replace("AHORA", $"{Ahora}").Replace("RESET", $"{Ahora + 600}").Replace("AT", $"{Ahora - 7200}"))!;
        Assert.True(Analisis.ReinicioCumplido(e.Equipos[0].Claude!.Semanal, Ahora));
        Assert.Empty(Evaluar(e).Activos);
    }

    [Fact]
    public void CodexSoloCincoHoras()
    {
        var q = ConRecursos("Q");
        q.Codex = new CuentaCodex { Email = "x@example.com", Semanal = null, Cinco = V(96, 60, 3600) };
        var peor = Analisis.PeorCodex(q.Codex, Ahora)!.Value;
        Assert.True(peor.EsCinco);
        var a = Assert.Single(Evaluar(Flota(q)).Activos);
        Assert.Equal("Codex 5 h al 96 %", a.Titulo);
        Assert.Equal(Severidad.Critico, a.Severidad);
        Assert.Equal("Codex 96% 5h", a.Corto);
        // Sin la ventana de 5 h (Contenido.Cinco = false) no queda nada que mostrar.
        Assert.Null(Analisis.PeorCodex(q.Codex, Ahora, incluirCinco: false));
    }

    [Fact]
    public void Histeresis_CpuNecesitaDosLecturas_RamEsInmediata()
    {
        var h = new HistorialAvisos();
        var q = ConRecursos("Q", cpu: 97, ramTot: 32, ramLibre: 2.5);   // RAM 92 %
        var e1 = Flota(q);

        var r1 = Evaluar(e1, h: h);
        Assert.DoesNotContain(r1.Activos, a => a.Titulo.StartsWith("CPU"));
        Assert.Contains(r1.Activos, a => a.Titulo.StartsWith("RAM"));

        // Evaluar varias veces la MISMA lectura no cuenta como lecturas nuevas.
        Evaluar(e1, h: h);
        Assert.DoesNotContain(Evaluar(e1, h: h).Activos, a => a.Titulo.StartsWith("CPU"));

        var e2 = Flota(q); e2.Generado = e1.Generado + 60;
        var r2 = Evaluar(e2, h: h);
        var cpu = Assert.Single(r2.Activos, a => a.Titulo.StartsWith("CPU"));
        Assert.Equal("CPU al 97 % sostenido", cpu.Titulo);

        // Un pico aislado tras bajar no avisa.
        q.Recursos!.Cpu = 20;
        var e3 = Flota(q); e3.Generado = e2.Generado + 60;
        Assert.DoesNotContain(Evaluar(e3, h: h).Activos, a => a.Titulo.StartsWith("CPU"));
        q.Recursos.Cpu = 99;
        var e4 = Flota(q); e4.Generado = e3.Generado + 60;
        Assert.DoesNotContain(Evaluar(e4, h: h).Activos, a => a.Titulo.StartsWith("CPU"));

        // RAM con histeresis configurada a 2 lecturas.
        var h2 = new HistorialAvisos();
        var u = new Umbrales { LecturasRam = 2 };
        Assert.DoesNotContain(Evaluar(e1, u, h2).Activos, a => a.Titulo.StartsWith("RAM"));
        Assert.Contains(Evaluar(e2, u, h2).Activos, a => a.Titulo.StartsWith("RAM"));
    }

    [Theory]
    [InlineData(1000, 95, Severidad.Critico)]     // 9,5 % libre
    [InlineData(100, 14, Severidad.Critico)]      // 14 % libre pero < 15 GB
    [InlineData(1000, 150, Severidad.Atencion)]   // 15 % libre
    [InlineData(1000, 199, Severidad.Atencion)]   // 19,9 % libre
    [InlineData(1000, 250, null)]                 // 25 % libre
    [InlineData(4000, 820, null)]                 // 79,5 % usado: no avisa
    public void Disco_PorEspacioLibre(double total, double libre, Severidad? esperado)
    {
        var r = Evaluar(Flota(ConRecursos("Q", discoTot: total, discoLibre: libre)));
        Assert.Equal(esperado, r.Activos.FirstOrDefault(a => a.Titulo.StartsWith("Disco"))?.Severidad);
    }

    [Fact]
    public void Gpu_TemperaturaYSoloDedicadas()
    {
        var caliente = ConRecursos("Q", gpu: new Gpu { Pct = 50, Temp = 88, VramTot = 24, VramUsada = 23.5, Dedicada = true });
        var r = Evaluar(Flota(caliente));
        Assert.Contains(r.Activos, a => a.Titulo == "GPU a 88 °C" && a.Severidad == Severidad.Critico);
        Assert.Contains(r.Activos, a => a.Titulo == "VRAM al 98 %" && a.Severidad == Severidad.Critico);

        var integrada = ConRecursos("I", gpu: new Gpu { Pct = 99, Dedicada = false });
        Assert.Empty(Evaluar(Flota(integrada)).Activos);
        // Sin campo «dedicada», el uso > 0 no basta para considerarla dedicada.
        Assert.False(new Gpu { Pct = 80 }.EsDedicada);
        Assert.True(new Gpu { VramTot = 8 }.EsDedicada);
    }

    [Fact]
    public void TemperaturaCpu_SostenidaYSinDatoNoAvisa()
    {
        var h = new HistorialAvisos();
        var q = ConRecursos("Q");
        q.Recursos!.Temp = new Temperaturas { Cpu = 92, CpuFuente = "hp" };
        var e1 = Flota(q);
        // Un pico de una lectura no avisa (LecturasCarga = 2 por defecto).
        Assert.DoesNotContain(Evaluar(e1, h: h).Activos, a => a.Clave == "rec|Q|tempcpu");
        Assert.DoesNotContain(Evaluar(e1, h: h).Activos, a => a.Clave == "rec|Q|tempcpu");
        var e2 = Flota(q); e2.Generado = e1.Generado + 60;
        var a2 = Assert.Single(Evaluar(e2, h: h).Activos, a => a.Clave == "rec|Q|tempcpu");
        Assert.Equal("CPU a 92 °C", a2.Titulo);
        Assert.Equal(Severidad.Atencion, a2.Severidad);
        Assert.Equal("2 lecturas seguidas ≥ 90 °C", a2.Detalle);

        // Critico a partir de 97 °C; al bajar desaparece en la siguiente lectura.
        q.Recursos.Temp.Cpu = 98;
        var e3 = Flota(q); e3.Generado = e2.Generado + 60;
        var a3 = Assert.Single(Evaluar(e3, h: h).Activos, a => a.Clave == "rec|Q|tempcpu");
        Assert.Equal(Severidad.Critico, a3.Severidad);
        Assert.Equal("2 lecturas seguidas ≥ 90 °C · la última ≥ 97 °C", a3.Detalle);
        q.Recursos.Temp.Cpu = 70;
        var e4 = Flota(q); e4.Generado = e3.Generado + 60;
        Assert.DoesNotContain(Evaluar(e4, h: h).Activos, a => a.Clave == "rec|Q|tempcpu");

        // Sin dato (fuente no fiable) no hay aviso, nunca un valor inventado.
        q.Recursos.Temp = new Temperaturas { Cpu = null, Disco = null };
        var e5 = Flota(q); e5.Generado = e4.Generado + 60;
        Assert.DoesNotContain(Evaluar(e5, h: h).Activos, a => a.Clave.Contains("|temp"));
    }

    [Theory]
    [InlineData(45, null)]
    [InlineData(60, Severidad.Atencion)]
    [InlineData(69, Severidad.Atencion)]
    [InlineData(70, Severidad.Critico)]
    public void TemperaturaDisco_EnLaPrimeraLectura(double grados, Severidad? esperado)
    {
        var q = ConRecursos("Q");
        q.Recursos!.Temp = new Temperaturas { Disco = grados };
        var a = Evaluar(Flota(q)).Activos.FirstOrDefault(x => x.Clave == "rec|Q|tempdisco");
        Assert.Equal(esperado, a?.Severidad);
        if (a != null) Assert.Equal($"Disco {grados}°C", a.Corto);
    }

    [Fact]
    public void Desconectados_InfoPorDefecto_AtencionSiSePide()
    {
        var off = new Equipo { Nombre = "Off", Acceso = "ssh", Tailscale = new Tailscale { Online = false }, Sonda = "omitida" };
        Assert.Equal(Severidad.Info, Assert.Single(Evaluar(Flota(off)).Todos).Severidad);
        var r = Evaluar(Flota(off), new Umbrales { ContarDesconectados = true });
        Assert.Equal(Severidad.Atencion, Assert.Single(r.Activos).Severidad);
    }

    [Fact]
    public void SshFallando_AtencionTrasDosLecturas()
    {
        var q = new Equipo { Nombre = "S", Acceso = "ssh", SshAlias = "s", Sonda = "fallo", Tailscale = new Tailscale { Online = true } };
        var h = new HistorialAvisos();
        var e1 = Flota(q);
        Assert.Empty(Evaluar(e1, h: h).Activos);
        var e2 = Flota(q); e2.Generado += 60;
        var a = Assert.Single(Evaluar(e2, h: h).Activos);
        Assert.Equal("SSH sin respuesta", a.Titulo);
        // Un equipo sin cuentas de agentes no entra en «Con agentes» aunque le falle el SSH.
        Assert.False(Analisis.EsEquipoConAgentes(q));
    }

    [Fact]
    public void RespaldoWslSinPowerShell_NoEsSshFallandoYEmiteInfo()
    {
        var q = new Equipo
        {
            Nombre = "Asus", Acceso = "ssh", SshAlias = "asus", Sonda = "fallo",
            Tailscale = new Tailscale { Online = true },
            Recursos = null, LecturaActual = true, Lectura = Ahora - 5,
            Claude = new CuentaClaude { Email = "c@example.com", Semanal = V(10, 60) },
            Sesiones = new Sesiones { Codex = 12, CodexActivas = 12 },
        };
        Assert.False(q.SshFallando);
        Assert.True(Analisis.EsEquipoConAgentes(q));
        var e = Flota(q);
        Assert.NotNull(Analisis.SesionesVivas(q, e, Ahora));
        var r = Evaluar(e);
        Assert.Empty(r.Activos);
        Assert.Contains(r.Informativos, a => a.Clave == "datos|Asus|win" && a.Titulo == "Windows sin respuesta");
    }

    [Fact]
    public void DatosGlobalesViejos_SonInfo()
    {
        var e = Flota(ConRecursos("Q"));
        e.Generado = Ahora - 900;
        var r = Evaluar(e);
        Assert.Empty(r.Activos);
        Assert.Contains(r.Informativos, a => a.Titulo == "Datos de hace 15 min");
        Assert.Equal(900, Analisis.EdadDatos(e, Ahora));
    }

    [Fact]
    public void EquipoConCuentasEnCache_NoCuentaComoEnLinea()
    {
        var q = new Equipo
        {
            Nombre = "Cache", Acceso = "ssh", Sonda = "omitida", LecturaActual = false,
            Claude = new CuentaClaude { Email = "c@example.com", Semanal = V(10, 60) },
        };
        Assert.False(Analisis.EnLinea(q));
        Assert.True(Analisis.EsEquipoConAgentes(q));
        Assert.Null(Analisis.SesionesVivas(q, Flota(q), Ahora));
    }

    [Fact]
    public void EstadoDeEjemplo_NoTieneDatosPersonalesYAvisa()
    {
        var e = EstadoEjemplo.Crear(Ahora);
        Assert.All(e.Equipos.Select(q => q.Claude?.Email ?? q.Codex?.Email).Where(x => x != null),
            correo => Assert.EndsWith("@example.com", correo));
        var r = Evaluar(e);
        Assert.Contains(r.Activos, a => a.Equipo == "Oficina" && a.Titulo.StartsWith("RAM"));
        Assert.Contains(r.Informativos, a => a.Equipo == "Móvil");
    }

    [Fact]
    public void AvisarCuotasDesactivado_NoGeneraAvisosActivosNiFrescosNiAntiguos()
    {
        var a = new Equipo
        {
            Nombre = "A", Acceso = "local", Sonda = "ok",
            Claude = new CuentaClaude { Email = "a@example.com", Semanal = V(98, 30) },
            Codex = new CuentaCodex { Email = "b@example.com", Semanal = V(92, 7200) },
        };
        var u = new Umbrales { AvisarCuotas = false };
        var r = Evaluar(Flota(a), u);
        Assert.Empty(r.Activos);
        Assert.Null(Avisos.NivelCuota(99, u));
        // La cuota antigua sigue apareciendo solo como Info (estado de datos).
        Assert.Single(r.Informativos, av => av.Categoria == CategoriaAviso.Datos && av.Servicio == "Codex");
    }

    [Fact]
    public void UmbralCuotaPersonalizado95_SoloAvisaDesde95()
    {
        var q92 = new Equipo { Nombre = "Q92", Acceso = "local", Sonda = "ok", Codex = new CuentaCodex { Email = "a@example.com", Semanal = V(92, 30) } };
        var q95 = new Equipo { Nombre = "Q95", Acceso = "local", Sonda = "ok", Codex = new CuentaCodex { Email = "b@example.com", Semanal = V(95, 30) } };
        var u = new Umbrales { CuotaAtencion = 95, CuotaCritico = 95 };
        var r = Evaluar(Flota(q92, q95), u);
        var av = Assert.Single(r.Activos);
        Assert.Equal("Q95", av.Equipo);
        Assert.Equal(Severidad.Critico, av.Severidad);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(19, null)]
    [InlineData(20, Severidad.Atencion)]
    [InlineData(100, Severidad.Critico)]
    public void PowerShellColgados_AvisaPorUmbral(int colgados, Severidad? esperada)
    {
        var q = ConRecursos("Equipo C");
        q.Recursos!.Colgados = colgados;
        var r = Evaluar(Flota(q));
        var av = r.Activos.SingleOrDefault(a => a.Clave == "rec|Equipo C|colgados");
        Assert.Equal(esperada, av?.Severidad);
        if (av != null) Assert.Contains($"{colgados} PowerShell colgados", av.Titulo);
    }
}
