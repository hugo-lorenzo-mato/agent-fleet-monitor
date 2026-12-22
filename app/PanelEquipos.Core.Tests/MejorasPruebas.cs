namespace PanelEquipos.Pruebas;

/// Pendientes de la mision, sesiones olvidadas, silencios, prevision de
/// agotamiento, historiales, color del icono y lectura tolerante de los campos nuevos.
public class MejorasPruebas
{
    const long Ahora = 1_800_000_000;
    static readonly RelojFijo Reloj = new(Ahora);

    static Equipo Vivo(string nombre) => new()
    {
        Nombre = nombre, Acceso = "ssh", SshAlias = nombre.ToLowerInvariant(), Sonda = "ok", LecturaActual = true, UbuntuActivo = true,
        Tailscale = new Tailscale { Online = true },
        Recursos = new Recursos { Cpu = 10, RamTot = 32, RamLibre = 20, DiscoTot = 1000, DiscoLibre = 500, Ubuntu = true },
        Lectura = Ahora - 10,
    };

    static Estado Flota(params Equipo[] eqs)
    {
        var e = new Estado { Generado = Ahora - 10 };
        e.Equipos.AddRange(eqs);
        return e;
    }

    static SeccionMision S(int n, string titulo, string inicio = "") => new() { N = n, Titulo = titulo, Inicio = inicio };

    // ---- Pendientes de la mision ------------------------------------------------
    [Theory]
    [InlineData("Disco lleno", "**Qué pasa.** Falta espacio", true)]
    [InlineData("(Hecho a las 18:33) Despliegue", "", false)]
    [InlineData("(Retirado a las 13:19) Tarea A", "", false)]
    [InlineData("(Cerrado a las 15:57) Tarea B", "", false)]
    [InlineData("(Resuelto a las 15:37) Tarea C", "", false)]
    [InlineData("(Respondido a las 10:22: B) Tarea D", "", false)]
    [InlineData("(RESPONDIDO a las 13:11) Tarea E", "", false)]
    [InlineData("Algo (hecho a medias)", "", false)]
    [InlineData("RESUELTO el día 3 (opción B) · Tarea F", "**Qué pasa.**", false)]
    [InlineData("Cerrado el acceso de pruebas: ¿lo reabro?", "", true)]
    [InlineData("RESUELTOS varios", "", true)]
    [InlineData("Tarea G", "**RESUELTO a la 01:45: A.**", false)]
    [InlineData("Tarea H", "**RESPONDIDO a las 21:10: A.**", false)]
    [InlineData("Tarea I", "**ACTUALIZADO a las 02:17", true)]
    [InlineData("Tarea J", "_Abierto: 2026-12-10T07:38_", true)]
    [InlineData("Minúsculas", "**resuelto a medias", true)]
    public void Pendiente_segun_titulo_y_primer_parrafo(string titulo, string inicio, bool pendiente) =>
        Assert.Equal(pendiente, Pendientes.EsPendiente(S(1, titulo, inicio)));

    [Fact]
    public void Pendientes_en_orden_sin_repetir_y_nada_si_no_existe()
    {
        var f = new FuentePendientes
        {
            Archivo = "P.md", Existe = true,
            Secciones = { S(0, "Uno"), S(1, "(Hecho) Dos"), S(5, "Tres"), S(5, "Tres repetido"), S(7, "Cuatro", "**RESUELTO") },
        };
        Assert.Equal(new[] { 0, 5 }, Pendientes.De(f).Select(s => s.N));
        f.Existe = false;
        Assert.Empty(Pendientes.De(f));
        Assert.Empty(Pendientes.De(null));
    }

    [Fact]
    public void Etiqueta_recorta_con_elipsis()
    {
        Assert.Equal("§3 Corto", Pendientes.Etiqueta(S(3, "Corto")));
        string largo = Pendientes.Etiqueta(S(12, new string('x', 200)), 30);
        Assert.Equal(30, largo.Length);
        Assert.EndsWith("…", largo);
    }

    [Fact]
    public void Pendientes_son_info_por_seccion_y_no_cuentan()
    {
        var q = Vivo("Estación");
        q.Pendientes = new FuentePendientes { Archivo = "P.md", Existe = true, Secciones = { S(2, "Decide algo"), S(3, "(Hecho) Ya"), S(9, "Otra") } };
        var r = Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj);
        var mision = r.Informativos.Where(a => a.Categoria == CategoriaAviso.Mision).ToList();
        Assert.Equal(new[] { "§2 Decide algo", "§9 Otra" }, mision.Select(a => a.Titulo));
        Assert.All(mision, a => Assert.Equal(Severidad.Info, a.Severidad));
        Assert.Equal(0, r.Cuenta);
        Assert.Null(r.Maxima);
    }

    [Fact]
    public void Fichero_de_pendientes_ausente_da_un_aviso_info()
    {
        var q = Vivo("Estación");
        q.Pendientes = new FuentePendientes { Archivo = "P.md", Existe = false };
        var a = Assert.Single(Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj).Informativos);
        Assert.Contains("P.md", a.Titulo);
    }

    // ---- Sesiones olvidadas -------------------------------------------------------
    [Fact]
    public void Sesiones_olvidadas_info_por_servicio_solo_con_lectura_viva()
    {
        var q = Vivo("Portátil");
        q.Sesiones = new Sesiones { Claude = 3, ClaudeOlvidadas = 1, ClaudeOlvidadaS = 2 * 86400 + 600, Codex = 2, CodexOlvidadas = 2, CodexOlvidadaS = 26 * 3600 };
        var r = Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj);
        var ol = r.Informativos.Where(a => a.Categoria == CategoriaAviso.Sesiones).ToList();
        Assert.Equal(2, ol.Count);
        var cl = ol.Single(a => a.Servicio == "Claude");
        Assert.Equal("1 sesión de Claude olvidada", cl.Titulo);
        Assert.Equal("1 olvidada · 2 d", cl.Corto);
        Assert.Equal("2 olvidadas · 1 d", ol.Single(a => a.Servicio == "Codex").Corto);
        Assert.Equal(0, r.Cuenta);

        q.LecturaActual = false;   // lectura en cache: no se afirma nada de sesiones
        Assert.DoesNotContain(Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj).Todos, a => a.Categoria == CategoriaAviso.Sesiones);
    }

    // ---- Silencios ----------------------------------------------------------------
    static Estado ConRamAlta()
    {
        var q = Vivo("Sobremesa");
        q.Recursos!.RamLibre = 1;   // 97 %: critico
        return Flota(q, Vivo("Otro"));
    }

    [Fact]
    public void Silenciado_no_cuenta_en_insignia_ni_icono_y_queda_aparte()
    {
        var sin = Avisos.Evaluar(ConRamAlta(), new Umbrales(), null, Reloj);
        var ram = Assert.Single(sin.Activos);
        Assert.Equal(Severidad.Critico, sin.Maxima);

        var silencios = new Dictionary<string, long>();
        Silencios.Silenciar(silencios, ram.Clave, 8, Ahora);
        var con = Avisos.Evaluar(ConRamAlta(), new Umbrales(), null, Reloj, silencios);
        Assert.Equal(0, con.Cuenta);
        Assert.Null(con.Maxima);
        Assert.Null(con.MaximaDe("Sobremesa"));
        Assert.Equal("Sin avisos activos", con.Encabezado);
        var s = Assert.Single(con.Silenciados);
        Assert.Equal(Ahora + 8 * 3600, s.SilenciadoHasta);
        Assert.False(s.Activo);
        Assert.DoesNotContain(s, con.Informativos);
        Assert.Contains(s, con.DeEquipo("Sobremesa", incluirInfo: true));
    }

    [Fact]
    public void Silencio_vencido_no_se_aplica_y_se_limpia()
    {
        var ram = Avisos.Evaluar(ConRamAlta(), new Umbrales(), null, Reloj).Activos[0];
        var silencios = new Dictionary<string, long> { [ram.Clave] = Ahora - 1, ["otro"] = Ahora + 60 };
        Assert.Equal(1, Avisos.Evaluar(ConRamAlta(), new Umbrales(), null, Reloj, silencios).Cuenta);
        Assert.True(Silencios.Limpiar(silencios, Ahora));
        Assert.Equal(new[] { "otro" }, silencios.Keys);
        Assert.True(Silencios.Quitar(silencios, "otro"));
        Assert.Empty(silencios);
    }

    [Fact]
    public void Silencios_acotados_conservan_los_que_mas_duran()
    {
        var d = new Dictionary<string, long>();
        for (int i = 0; i < Silencios.Maximo + 30; i++) d[$"k{i}"] = Ahora + 100 + i;
        Silencios.Silenciar(d, "nuevo", 24, Ahora);
        Assert.Equal(Silencios.Maximo, d.Count);
        Assert.Contains("nuevo", d.Keys);
        Assert.DoesNotContain("k0", d.Keys);
    }

    [Fact]
    public void Silenciados_se_guardan_en_ajustes()
    {
        string ruta = Path.Combine(Path.GetTempPath(), $"ajustes-{Guid.NewGuid():N}.json");
        try
        {
            var a = new Ajustes().Normalizar();
            Silencios.Silenciar(a.Silenciados, "rec|Sobremesa|ram", 1, Ahora);
            Assert.True(AlmacenAjustes.Guardar(a, ruta, out _));
            var b = AlmacenAjustes.Cargar(ruta, out var problema);
            Assert.Null(problema);
            Assert.Equal(Ahora + 3600, b.Silenciados["rec|Sobremesa|ram"]);
            // Un ajustes.json anterior (sin el campo) carga con la lista vacia.
            File.WriteAllText(ruta, "{\"Version\": 2, \"Globos\": false}");
            var c = AlmacenAjustes.Cargar(ruta, out _);
            Assert.NotNull(c.Silenciados);
            Assert.Empty(c.Silenciados);
        }
        finally { File.Delete(ruta); }
    }

    [Fact]
    public void Silenciar_una_ventana_de_cuota_no_oculta_otra_de_la_misma_cuenta()
    {
        var q = Vivo("Portátil");
        q.Claude = new CuentaClaude
        {
            Email = "c@example.com",
            Semanal = new Ventana { Pct = 98, At = Ahora - 60, Reset = Ahora + 86400 },
            Cinco = new Ventana { Pct = 96, At = Ahora - 60, Reset = Ahora + 3600 },
        };
        var sin = Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj);
        var semanal = Assert.Single(sin.Activos);
        Assert.Contains("semanal", semanal.Titulo);

        var silencios = new Dictionary<string, long> { [semanal.Clave] = Ahora + 3600 };
        var con = Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj, silencios);
        var cinco = Assert.Single(con.Activos);
        Assert.Contains("5 h", cinco.Titulo);
        Assert.Equal(Severidad.Critico, con.Maxima);
        Assert.Equal(semanal.Clave, Assert.Single(con.Silenciados).Clave);
    }

    // ---- Prevision de agotamiento -------------------------------------------------
    /// Lecturas cada 30 min durante «horas» terminando ahora, subiendo «ritmo» %/h.
    static List<MuestraCuota> Serie(double desde, double ritmo, int horas = 6)
    {
        var l = new List<MuestraCuota>();
        for (int i = 0; i <= horas * 2; i++)
            l.Add(new MuestraCuota { At = Ahora - (horas * 2 - i) * 1800L, Pct = desde + ritmo * i / 2.0 });
        return l;
    }

    [Fact]
    public void Se_agota_antes_del_reinicio_al_ritmo_reciente()
    {
        // 40 % → 70 % en 6 h (5 %/h): faltan 30 % → 6 h.
        var t = Prevision.Agotamiento(Serie(40, 5), Ahora + 3 * 86400, Ahora);
        Assert.Equal(Ahora + 6 * 3600, t);
    }

    [Fact]
    public void Nada_si_el_reinicio_llega_antes_o_no_sube()
    {
        Assert.Null(Prevision.Agotamiento(Serie(40, 5), Ahora + 5 * 3600, Ahora));   // reinicia antes de agotarse
        Assert.Null(Prevision.Agotamiento(Serie(40, 0), Ahora + 3 * 86400, Ahora));  // plano
        Assert.Null(Prevision.Agotamiento(Serie(60, -1), Ahora + 3 * 86400, Ahora)); // baja
        Assert.Null(Prevision.Agotamiento(Serie(40, 5), null, Ahora));
        Assert.Null(Prevision.Agotamiento(Serie(40, 5), Ahora - 1, Ahora));
    }

    [Fact]
    public void Nada_con_pocos_datos_viejos_o_ya_agotada()
    {
        Assert.Null(Prevision.Agotamiento(Serie(40, 5).TakeLast(3).ToList(), Ahora + 3 * 86400, Ahora)); // 3 lecturas
        Assert.Null(Prevision.Agotamiento(Serie(40, 5, horas: 2), Ahora + 3 * 86400, Ahora));           // solo 2 h
        Assert.Null(Prevision.Agotamiento(Serie(40, 5), Ahora + 3 * 86400, Ahora + 7 * 3600));          // ultima lectura de hace 7 h
        Assert.Null(Prevision.Agotamiento(Serie(90, 2), Ahora + 3 * 86400, Ahora));                     // ya en el 100 %
    }

    [Fact]
    public void Solo_cuenta_el_ritmo_de_las_ultimas_24_h()
    {
        // Muy rapido hace dos dias y lento hoy (1 %/h): 40 % restantes → 40 h, despues del reinicio a 30 h.
        var l = new List<MuestraCuota>
        {
            new() { At = Ahora - 50 * 3600, Pct = 0 }, new() { At = Ahora - 48 * 3600, Pct = 50 },
        };
        l.AddRange(Serie(54, 1));
        Assert.Null(Prevision.Agotamiento(l, Ahora + 30 * 3600, Ahora));
    }

    [Fact]
    public void Historial_espacia_reinicia_y_estima_por_cuenta()
    {
        var h = new HistorialCuotas();
        long reset = Ahora + 3 * 86400;
        Ventana V(double pct, long hace) => new() { Pct = pct, At = Ahora - hace, Reset = reset };
        string k = HistorialCuotas.Clave("Claude", "Persona@Example.com");
        for (int i = 12; i >= 0; i--) Assert.True(h.Registrar(k, V(70 - i * 2.5, i * 1800L), Ahora));
        Assert.False(h.Registrar(k, V(70, 0), Ahora));                 // misma lectura
        Assert.False(h.Registrar(k, V(70.5, -60), Ahora + 60));        // < 5 min despues
        Assert.Equal(13, h.Series[k].Muestras.Count);
        Assert.Equal(Ahora + 6 * 3600, h.Agota("Claude", "persona@example.com", V(70, 0), Ahora));
        Assert.Null(h.Agota("Codex", "persona@example.com", V(70, 0), Ahora));

        // Otro reinicio: ventana nueva.
        Assert.True(h.Registrar(k, new Ventana { Pct = 3, At = Ahora + 600, Reset = reset + 7 * 86400 }, Ahora + 600));
        Assert.Single(h.Series[k].Muestras);
        // Baja sin cambiar el reinicio: se empieza de nuevo.
        Assert.True(h.Registrar(k, new Ventana { Pct = 10, At = Ahora + 1200, Reset = reset + 7 * 86400 }, Ahora + 1200));
        Assert.Equal(2, h.Series[k].Muestras.Count);
        Assert.True(h.Registrar(k, new Ventana { Pct = 1, At = Ahora + 1800, Reset = reset + 7 * 86400 }, Ahora + 1800));
        Assert.Single(h.Series[k].Muestras);
    }

    [Fact]
    public void Prevision_usa_la_lectura_actual_y_caduca()
    {
        var h = new HistorialCuotas();
        long reset = Ahora + 3 * 86400;
        string k = HistorialCuotas.Clave("Codex", "x@example.com");
        for (int i = 12; i >= 1; i--) h.Registrar(k, new Ventana { Pct = 70 - i * 2.5, At = Ahora - i * 1800L, Reset = reset }, Ahora);
        // La guardada es del 67,5 %; la actual (sin guardar, < 5 min) ya esta al 100 %: nada.
        Assert.Null(h.Agota("Codex", "x@example.com", new Ventana { Pct = 100, At = Ahora - 60, Reset = reset }, Ahora));
        Assert.Null(h.Agota("Codex", "x@example.com", new Ventana { Pct = 70, At = Ahora, Reset = reset, ReinicioCumplido = true }, Ahora));
        Assert.NotNull(h.Agota("Codex", "x@example.com", new Ventana { Pct = 70, At = Ahora, Reset = reset }, Ahora));
        // Prevision ya pasada (habria llegado al 100 % hace rato): no se arrastra a «ahora».
        Assert.Equal(Ahora + 6 * 3600, Prevision.Agotamiento(Serie(40, 5), Ahora + 3 * 86400, Ahora + 6 * 3600 - 1));
        Assert.Null(Prevision.Agotamiento(Serie(40, 5), Ahora + 3 * 86400, Ahora + 6 * 3600));
    }

    [Fact]
    public void Historial_acotado_y_persistente()
    {
        var h = new HistorialCuotas();
        long reset = Ahora + 7 * 86400;
        for (int i = 0; i < HistorialCuotas.MaxMuestras + 50; i++)
            h.Registrar("Codex|a@example.com", new Ventana { Pct = i * 0.1, At = Ahora + i * 300L, Reset = reset }, Ahora + i * 300L);
        Assert.Equal(HistorialCuotas.MaxMuestras, h.Series["Codex|a@example.com"].Muestras.Count);
        for (int i = 0; i < HistorialCuotas.MaxSeries + 5; i++)
            h.Registrar($"Claude|c{i}@example.com", new Ventana { Pct = 1, At = Ahora + i, Reset = reset }, Ahora + i);
        h.Registrar(new Estado(), Ahora + 200_000);
        Assert.Equal(HistorialCuotas.MaxSeries, h.Series.Count);

        string ruta = Path.Combine(Path.GetTempPath(), $"historial-{Guid.NewGuid():N}.json");
        try
        {
            Assert.True(h.Guardar(ruta));
            var leido = HistorialCuotas.Cargar(ruta);
            Assert.Equal(h.Series.Count, leido.Series.Count);
            File.WriteAllText(ruta, "{ esto no es json");
            Assert.Empty(HistorialCuotas.Cargar(ruta).Series);
        }
        finally { File.Delete(ruta); }
    }

    [Fact]
    public void Historial_toma_la_semanal_de_cada_cuenta_del_estado()
    {
        var q = Vivo("Portátil");
        q.Claude = new CuentaClaude { Email = "c@example.com", Semanal = new Ventana { Pct = 30, At = Ahora - 60, Reset = Ahora + 86400 } };
        q.Codex = new CuentaCodex { Email = "x@example.com", Semanal = new Ventana { Pct = 50, At = Ahora - 60, Reset = Ahora + 86400, ReinicioCumplido = true } };
        var h = new HistorialCuotas();
        Assert.True(h.Registrar(Flota(q), Ahora));
        Assert.Equal(new[] { "Claude|c@example.com" }, h.Series.Keys);
    }

    // ---- Historial de recursos ----------------------------------------------------
    [Fact]
    public void Recursos_una_vez_por_lectura_y_solo_dos_horas()
    {
        var h = new HistorialRecursos();
        var q = Vivo("Sobremesa");
        for (int i = 0; i < 200; i++)
        {
            q.Recursos!.Cpu = i % 100;
            var e = Flota(q);
            e.Generado = Ahora + i * 60L;
            h.Registrar(e);
            h.Registrar(e);   // la misma lectura otra vez: no cuenta
        }
        long fin = Ahora + 199 * 60L;
        var cpu = h.Serie("Sobremesa", "cpu", fin);
        Assert.Equal(121, cpu.Count);   // 2 h a una lectura por minuto, ambos extremos
        Assert.True(cpu[0].T >= fin - HistorialRecursos.Ventana);
        Assert.Equal(Enumerable.Range(0, 121).Select(i => (double)((i + 79) % 100)), cpu.Select(p => p.V));
        Assert.Equal(121, h.Serie("Sobremesa", "ram", fin).Count);
        Assert.Empty(h.Serie("Nadie", "cpu", fin));
    }

    [Fact]
    public void Recursos_registra_gpu_disco_es_y_red_y_omite_lo_que_falta()
    {
        var h = new HistorialRecursos();
        var q = Vivo("Sobremesa");
        var r = q.Recursos!;
        r.Gpu = new Gpu { Pct = 40, VramTot = 8, VramUsada = 2 };
        r.DiscoActivo = 12; r.RedRx = 2_000_000;
        var e = Flota(q); e.Generado = Ahora; h.Registrar(e);
        Assert.Equal(40, Assert.Single(h.Serie("Sobremesa", "gpu", Ahora)).V);
        Assert.Equal(r.DiscoPct!.Value, Assert.Single(h.Serie("Sobremesa", "disco", Ahora)).V, 3);
        Assert.Equal(12, Assert.Single(h.Serie("Sobremesa", "es", Ahora)).V);
        Assert.Equal(2_000_000, Assert.Single(h.Serie("Sobremesa", "red", Ahora)).V);

        r.Gpu = null; r.RedRx = null;
        e = Flota(q); e.Generado = Ahora + 60; h.Registrar(e);
        Assert.Single(h.Serie("Sobremesa", "gpu", Ahora + 60));   // sin GPU: no añade punto
        Assert.Single(h.Serie("Sobremesa", "red", Ahora + 60));
        Assert.Equal(2, h.Serie("Sobremesa", "es", Ahora + 60).Count);
    }

    // ---- Icono de la bandeja ------------------------------------------------------
    [Theory]
    [InlineData(null, null, TramoIcono.Gris)]
    [InlineData(30.0, null, TramoIcono.Verde)]
    [InlineData(60.0, null, TramoIcono.Amarillo)]
    [InlineData(75.0, null, TramoIcono.Naranja)]
    [InlineData(90.0, null, TramoIcono.Rojo)]
    [InlineData(30.0, Severidad.Atencion, TramoIcono.Naranja)]
    [InlineData(90.0, Severidad.Atencion, TramoIcono.Rojo)]
    [InlineData(30.0, Severidad.Critico, TramoIcono.Rojo)]
    [InlineData(null, Severidad.Atencion, TramoIcono.Naranja)]
    public void Icono_sigue_la_cuota_y_el_peor_aviso(double? pct, Severidad? sev, TramoIcono esperado) =>
        Assert.Equal(esperado, EstadoIcono.Tramo(pct, sev));

    [Fact]
    public void Icono_ignora_avisos_silenciados()
    {
        var silencios = new Dictionary<string, long> { ["rec|Sobremesa|ram"] = Ahora + 3600 };
        var r = Avisos.Evaluar(ConRamAlta(), new Umbrales(), null, Reloj, silencios);
        Assert.Equal(TramoIcono.Verde, EstadoIcono.Tramo(20, r.Maxima));
    }

    // ---- Lectura tolerante --------------------------------------------------------
    [Fact]
    public void Campos_nuevos_raros_no_rompen_el_estado()
    {
        const string json = """
            {"generado": 1, "equipos": [
              {"nombre": "A", "tmux": 3, "pendientes": "texto", "midiendo": "si",
               "sesiones": {"claude": 1, "claude_olvidadas": "2", "claude_olvidada_s": null}},
              {"nombre": "B", "tmux": {"ubuntu": 2}, "midiendo": true,
               "pendientes": {"archivo": "P.md", "existe": true, "secciones": [{"n": 1, "titulo": "x"}, 5, null, "y"]}},
              {"nombre": "C", "pendientes": {"existe": true, "secciones": {"n": 1}}}
            ]}
            """;
        var e = Estado.Leer(json)!;
        Assert.Null(e.Equipos[0].Tmux);
        Assert.Null(e.Equipos[0].Pendientes);
        Assert.Equal(2, e.Equipos[0].Sesiones!.ClaudeOlvidadas);
        Assert.Equal(2, e.Equipos[1].SesionesTmux);
        Assert.Single(e.Equipos[1].Pendientes!.Secciones);
        Assert.Empty(e.Equipos[2].Pendientes!.Secciones);
    }

    [Fact]
    public void Texto_con_objeto_de_powershell_no_rompe_y_pendientes_vacios_no_avisan()
    {
        const string json = """
            {"generado": 1, "equipos": [
              {"nombre": "A", "recursos": {"cpu": 5, "salida": {}, "distro_activa": {}, "distro": 3}, "pendientes": {}}
            ]}
            """;
        var e = Estado.Leer(json)!;
        Assert.Null(e.Equipos[0].Recursos!.Salida);
        Assert.Null(e.Equipos[0].Recursos!.DistroActiva);
        Assert.Equal("3", e.Equipos[0].Recursos!.Distro);
        Assert.Empty(Avisos.Evaluar(e, new Umbrales(), null, new RelojFijo(1)).Todos.Where(a => a.Categoria == CategoriaAviso.Mision));
    }

    [Fact]
    public void Midiendo_caduca_con_datos_viejos()
    {
        var q = Vivo("A");
        q.Midiendo = true;
        var e = Flota(q);
        Assert.True(Analisis.Midiendo(q, e, Ahora));
        Assert.False(Analisis.Midiendo(q, e, Ahora + 3600));
    }

    [Fact]
    public void Midiendo_solo_con_lectura_actual()
    {
        var q = Vivo("A");
        q.Midiendo = true;
        Assert.True(q.MidiendoAhora);
        q.LecturaActual = false;
        Assert.False(q.MidiendoAhora);
        q.LecturaActual = true; q.Midiendo = null;
        Assert.False(q.MidiendoAhora);
    }

    [Fact]
    public void Dia_y_hora_de_la_prevision()
    {
        var local = DateTimeOffset.FromUnixTimeSeconds(Ahora).ToLocalTime();
        long hoy18 = new DateTimeOffset(local.Year, local.Month, local.Day, 18, 0, 0, local.Offset).ToUnixTimeSeconds();
        long base_ = hoy18 - 3600;
        Assert.Equal("hoy 18:00", Texto.DiaHora(hoy18, base_));
        Assert.Equal("mañana 18:00", Texto.DiaHora(hoy18 + 86400, base_));
        Assert.Matches(@"^[a-zé]{3} 18:00$", Texto.DiaHora(hoy18 + 3 * 86400, base_));
    }

    // ---- Alcance por modelo, redondeo, correo nulo y tooltip del icono ------------
    [Fact]
    public void Modelo_no_tapa_cuota_general_en_PeorClaude_y_se_nombra_si_va_solo()
    {
        var c = new CuentaClaude
        {
            Email = "c@example.com",
            Semanal = new Ventana { Pct = 78, At = Ahora - 60, Reset = Ahora + 86400 },
            Modelos = new() { new LimiteModelo { Nombre = "Fable", Pct = 100, At = Ahora - 7200, Reset = Ahora + 86400 } },
        };
        var peor = Analisis.PeorClaude(c, Ahora)!.Value;
        Assert.Equal("7d", peor.Etiqueta);
        Assert.Equal(78, peor.UsadoRedondeado);
        Assert.Equal(22, peor.QuedaRedondeado);
        Assert.False(peor.EsModelo);

        var mod = Analisis.PeorModeloClaude(c, Ahora)!.Value;
        Assert.True(mod.EsModelo);
        Assert.Equal("Fable", mod.Etiqueta);
        Assert.Equal(100, mod.UsadoRedondeado);

        // Si no hay ventana general, el modelo pasa a mandar.
        c.Semanal = null;
        var soloMod = Analisis.PeorClaude(c, Ahora)!.Value;
        Assert.True(soloMod.EsModelo);
        Assert.Equal("Fable", soloMod.Etiqueta);
    }

    [Fact]
    public void PeorClaude_y_PeorCodex_respetan_limite_antiguedad()
    {
        var c = new CuentaClaude { Email = "c@example.com", Semanal = new Ventana { Pct = 50, At = Ahora - 5400, Reset = Ahora + 86400 } };
        Assert.True(Analisis.PeorClaude(c, Ahora, limite: 3600)!.Value.Viejo);
        Assert.False(Analisis.PeorClaude(c, Ahora, limite: 7200)!.Value.Viejo);
    }

    [Fact]
    public void Codex_sin_correo_avisa_y_registra_historial_por_equipo()
    {
        var q = Vivo("Asus");
        q.Codex = new CuentaCodex { Email = null, Plan = "pro", Semanal = new Ventana { Pct = 92, At = Ahora - 60, Reset = Ahora + 86400 } };
        var r = Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj);
        var av = Assert.Single(r.Activos);
        Assert.Equal("Asus", av.Equipo);
        Assert.Null(av.Cuenta);
        Assert.Contains("Codex semanal al 92 %", av.Titulo);

        var h = new HistorialCuotas();
        Assert.True(h.Registrar(Flota(q), Ahora));
        Assert.Contains("Codex|equipo:asus", h.Series.Keys);
    }

    [Fact]
    public void Clave_cuota_tolera_desfase_menor_de_media_hora_en_reinicio()
    {
        var q1 = Vivo("A");
        q1.Claude = new CuentaClaude { Email = "c@example.com", Semanal = new Ventana { Pct = 90, At = Ahora - 60, Reset = Ahora + 86400 } };
        var q2 = Vivo("A");
        q2.Claude = new CuentaClaude { Email = "c@example.com", Semanal = new Ventana { Pct = 90, At = Ahora - 30, Reset = Ahora + 86400 + 120 } };
        var a1 = Assert.Single(Avisos.Evaluar(Flota(q1), new Umbrales(), null, Reloj).Activos);
        var a2 = Assert.Single(Avisos.Evaluar(Flota(q2), new Umbrales(), null, Reloj).Activos);
        Assert.Equal(a1.Clave, a2.Clave);
    }

    [Fact]
    public void Redondeo_coherente_en_aviso_tramo_y_queda()
    {
        var u = new Umbrales();
        Assert.Equal(Severidad.Atencion, Avisos.NivelCuota(84.6, u));
        Assert.Equal(TramoIcono.Rojo, EstadoIcono.Tramo(84.6, null));
        var d = new CuotaDom(84.6, false, false, Ahora, Ahora + 86400, false, "7d");
        Assert.Equal(85, d.UsadoRedondeado);
        Assert.Equal(15, d.QuedaRedondeado);
    }

    [Fact]
    public void Aviso_modelo_incluye_nombre_en_Corto()
    {
        var q = Vivo("A");
        q.Claude = new CuentaClaude
        {
            Email = "c@example.com",
            Semanal = new Ventana { Pct = 40, At = Ahora - 60, Reset = Ahora + 86400 },
            Modelos = new() { new LimiteModelo { Nombre = "Fable", Pct = 100, At = Ahora - 60, Reset = Ahora + 86400 } },
        };
        var av = Assert.Single(Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj).Activos);
        Assert.Equal("Claude 100% Fable", av.Corto);
    }

    [Fact]
    public void Tooltip_icono_dice_usado_y_respeta_63_caracteres()
    {
        var cl = new CuotaDom(78, false, false, Ahora, Ahora + 86400, false, "7d");
        var cx = new CuotaDom(66, false, false, Ahora, Ahora + 86400, false, "7d");
        string t = EstadoIcono.Tooltip(cl, cx, ResultadoAvisos.Vacio, gris: false);
        Assert.Contains("usada", t, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Claude 78%", t);
        Assert.Contains("Codex 66%", t);
        Assert.True(t.Length <= 63);

        var mod = new CuotaDom(100, true, false, Ahora - 7200, Ahora + 86400, false, "ModeloMuyLargo", EsModelo: true);
        var avs = new ResultadoAvisos(new[]
        {
            new Aviso("A", null, CategoriaAviso.Cuota, Severidad.Critico, "t1", "d", Ahora) { Afectados = new[] { "A" }, Clave = "1" },
            new Aviso("B", null, CategoriaAviso.Recursos, Severidad.Atencion, "t2", "d", Ahora) { Afectados = new[] { "B" }, Clave = "2" },
        }, Ahora);
        string t2 = EstadoIcono.Tooltip(mod, cx, avs, gris: false);
        Assert.True(t2.Length <= 63);
        Assert.Contains("usad", t2, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Umbrales_normaliza_colgados_y_no_serializa_CuotaAntiguaSeg()
    {
        var u = new Umbrales { ColgadosAtencion = 50, ColgadosCritico = 10 }.Normalizar();
        Assert.Equal(50, u.ColgadosAtencion);
        Assert.Equal(50, u.ColgadosCritico);
        var a = new Ajustes();
        string json = System.Text.Json.JsonSerializer.Serialize(a, Ajustes.OpcionesJson);
        Assert.DoesNotContain("CuotaAntiguaSeg", json);
    }

    [Fact]
    public void Antigravity_HaceQueElEquipoTengaAgentesYAvisaSiHayOlvidadas()
    {
        var q = Vivo("Estación");
        q.Antigravity = new CuentaAntigravity { Instalado = true };
        q.Sesiones = new Sesiones
        {
            Agy = 2, AgyActivas = 1, AgyProcesos = 2,
            AgyOlvidadas = 1, AgyOlvidadaS = 36 * 3600,
        };
        Assert.True(q.TieneAntigravity);
        Assert.True(q.TieneAgentes);
        Assert.True(Analisis.EsEquipoConAgentes(q));
        Assert.Equal(2, q.Sesiones.AgyProcesosEfectivos);

        var r = Avisos.Evaluar(Flota(q), new Umbrales(), null, Reloj);
        var av = Assert.Single(r.Informativos.Where(a => a.Categoria == CategoriaAviso.Sesiones));
        Assert.Equal("Antigravity", av.Servicio);
        Assert.Equal("1 sesión de Antigravity olvidada", av.Titulo);
        Assert.Equal(0, r.Cuenta);
    }

    [Fact]
    public void ProcesosEfectivos_CompatibilidadConJsonAntiguo()
    {
        var e = Estado.Leer("""
            {"generado": 1800000000, "equipos": [
              {"nombre": "Viejo", "sesiones": {"claude": 3, "codex": 4, "agy": 2}},
              {"nombre": "Nuevo", "antigravity": {"instalado": true},
               "sesiones": {"claude": 3, "claude_procesos": 5, "claude_workers": 1,
                            "codex": 4, "codex_procesos": 7, "codex_workers": 2,
                            "agy": 2, "agy_procesos": 3, "agy_workers": 1}}
            ]}
            """)!;
        var sViejo = e.Equipos[0].Sesiones!;
        Assert.Equal(3, sViejo.ClaudeProcesosEfectivos);
        Assert.Equal(4, sViejo.CodexProcesosEfectivos);
        Assert.Equal(2, sViejo.AgyProcesosEfectivos);

        var sNuevo = e.Equipos[1].Sesiones!;
        Assert.Equal(5, sNuevo.ClaudeProcesosEfectivos);
        Assert.Equal(1, sNuevo.ClaudeWorkers);
        Assert.Equal(7, sNuevo.CodexProcesosEfectivos);
        Assert.Equal(2, sNuevo.CodexWorkers);
        Assert.Equal(3, sNuevo.AgyProcesosEfectivos);
        Assert.True(e.Equipos[1].TieneAntigravity);
    }

    [Fact]
    public void AjustesV2SinAntigravity_ConservaPresetSoloCuotas()
    {
        var nodo = System.Text.Json.Nodes.JsonNode.Parse("""
            {"Version": 2, "Contenido": {
              "Preset": "SoloCuotas", "Claude": true, "Codex": true, "Cinco": true,
              "Sesiones": false, "Subagentes": false, "Recursos": "Nunca",
              "SinAgentes": false, "Desconectados": false, "DatosAntiguos": "Atenuar", "CuentaAtras": false
            }}
            """);
        var a = AlmacenAjustes.Migrar(nodo);
        Assert.Equal(PresetContenido.SoloCuotas, a.Contenido.Preset);
        Assert.False(a.Contenido.Antigravity);
    }

    [Fact]
    public void Antigravity_ActividadDesconocida_SeDeserializa()
    {
        var e = Estado.Leer("""
            {"generado": 1800000000, "equipos": [
              {"nombre": "A", "antigravity": {"instalado": true, "actividad": false},
               "sesiones": {"agy": 2, "agy_activas": 0, "agy_procesos": 2}}
            ]}
            """)!;
        var q = Assert.Single(e.Equipos);
        Assert.True(q.TieneAntigravity);
        Assert.False(q.Antigravity!.Actividad);
    }
}
