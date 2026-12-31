using System.Text.Json.Nodes;

namespace PanelEquipos.Pruebas;

public class ModeloPruebas
{
    [Fact]
    public void Deserializacion_ToleraNulosTextosYCamposDesconocidos()
    {
        var e = Estado.Leer("""
            {"generado": "1800000000", "desconocido": {"x": 1},
             "equipos": [
               {"nombre": "A", "acceso": "ssh", "lectura": null, "lectura_actual": null, "ubuntu_activo": "true",
                "recursos": {"cpu": null, "ram_tot": "16", "ram_libre": 4, "disco_tot": 0, "disco_libre": null,
                             "red_rx": "x", "gpu": {"pct": 80, "temp": null}, "ubuntu": null},
                "sesiones": {"claude": null, "codex": "2", "claude_activas": 1.0},
                "claude": {"email": "a@example.com", "semanal": {"pct": 50, "at": 1800000000000, "reset": null},
                           "modelos": [null, {"nombre": "Opus", "pct": null}]},
                "codex": null},
               null
             ]}
            """)!;
        Assert.Equal(1_800_000_000, e.Generado);
        var q = Assert.Single(e.Equipos);
        Assert.Null(q.LecturaActual);
        Assert.True(q.UbuntuActivo);
        var r = q.Recursos!;
        Assert.Null(r.Cpu);                // nunca un 0 % inventado
        Assert.Equal(75, r.RamPct);
        Assert.Null(r.DiscoPct);           // total 0 -> sin porcentaje
        Assert.Null(r.RedRx);
        Assert.False(r.Gpu!.EsDedicada);
        Assert.Equal(0, q.Sesiones!.Claude);
        Assert.Equal(2, q.Sesiones.Codex);
        Assert.Equal(1_800_000_000, q.Claude!.Semanal!.At);   // milisegundos normalizados
        Assert.NotNull(Analisis.PeorClaude(q.Claude, 1_800_000_000));
    }

    [Fact]
    public void Deserializacion_Temperaturas()
    {
        var e = Estado.Leer("""
            {"generado": 1, "equipos": [
              {"nombre": "A", "recursos": {"temp": {"cpu": "63", "cpu_fuente": "hp", "disco": null}}},
              {"nombre": "B", "recursos": {"temp": "sin dato"}},
              {"nombre": "C", "recursos": {"temp": {}}},
              {"nombre": "D", "recursos": {"cpu": 5}}
            ]}
            """)!;
        Assert.Equal(63, e.Equipos[0].Recursos!.Temp!.Cpu);
        Assert.Equal("hp", e.Equipos[0].Recursos!.Temp!.CpuFuente);
        Assert.Null(e.Equipos[0].Recursos!.Temp!.Disco);
        Assert.Null(e.Equipos[1].Recursos!.Temp);          // otra forma: se ignora sin romper el estado
        Assert.Null(e.Equipos[2].Recursos!.Temp!.Cpu);
        Assert.Null(e.Equipos[3].Recursos!.Temp);          // sondas anteriores: sin campo
    }

    [Fact]
    public void Deserializacion_Procesador()
    {
        var e = Estado.Leer("""
            {"generado": 1, "equipos": [
              {"nombre": "A", "recursos": {"cpu": 23, "cpu_nombre": "12th Gen Intel(R) Core(TM) i7-1280P", "cpu_nucleos": 14, "cpu_hilos": "20"}},
              {"nombre": "B", "recursos": {"cpu": 5, "cpu_nombre": null, "cpu_nucleos": null, "cpu_hilos": null}},
              {"nombre": "C", "recursos": {"cpu": 5}}
            ]}
            """)!;
        var r = e.Equipos[0].Recursos!;
        Assert.Equal(14, r.CpuNucleos);
        Assert.Equal(20, r.CpuHilos);
        Assert.Equal("i7-1280P", Texto.CpuCorta(r.CpuNombre));
        foreach (var q in e.Equipos.Skip(1))    // sin dato o sondas anteriores: nunca un total inventado
        {
            Assert.Null(q.Recursos!.CpuHilos);
            Assert.Null(q.Recursos.CpuNucleos);
            Assert.Null(Texto.CpuCorta(q.Recursos.CpuNombre));
        }
    }

    [Theory]
    [InlineData("12th Gen Intel(R) Core(TM) i7-1280P", "i7-1280P")]
    [InlineData("Intel(R) Core(TM) i5-4690 CPU @ 3.50GHz", "i5-4690")]
    [InlineData("Intel(R) Core(TM) Ultra 9 285HX", "Ultra 9 285HX")]
    [InlineData("Intel(R) Core(TM) 7 150U", "Core 7 150U")]
    [InlineData("Intel(R) Xeon(R) CPU E5-2670 v3 @ 2.30GHz", "Xeon E5-2670 v3")]
    [InlineData("AMD Ryzen Threadripper PRO 9985WX 64-Cores", "Threadripper PRO 9985WX")]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor            ", "Ryzen 9 7950X")]
    [InlineData("AMD Ryzen 7 5800H with Radeon Graphics", "Ryzen 7 5800H")]
    [InlineData("AMD EPYC 7763 64-Core Processor", "EPYC 7763")]
    [InlineData("   ", null)]
    public void CpuCorta_QuitaMarcaYRelleno(string nombre, string? corto) => Assert.Equal(corto, Texto.CpuCorta(nombre));

    [Fact]
    public void Deserializacion_EquiposNulos()
    {
        var e = Estado.Leer("""{"generado": 5, "equipos": null}""")!;
        Assert.Empty(e.Equipos);
        Assert.Null(Estado.Leer("   "));
        Assert.Empty(Avisos.Evaluar(e, new Umbrales(), null, new RelojFijo(10)).Todos);
    }

    [Fact]
    public void Texto_FormatosBasicos()
    {
        Assert.Equal("91%", Texto.Pct(90.6));
        Assert.Equal("—", Texto.Pct(null));
        Assert.Equal("hace 79 min", Texto.Hace(1000, 1000 + 79 * 60));
        Assert.Equal("en 2 h 10 min", Texto.Falta(2 * 3600 + 600));
        Assert.Equal("A, B y C", Texto.Lista(new[] { "A", "B", "C" }));
        Assert.Equal("14,6", Texto.Num(14.56, "0.#"));
    }
}

public class AjustesPruebas : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ajustes-" + Guid.NewGuid().ToString("N"));
    string Ruta => Path.Combine(_dir, "ajustes.json");

    public AjustesPruebas() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Migracion_V1AV2()
    {
        File.WriteAllText(Ruta, """
            {"Zoom": 1.5, "ZoomTira": 1.0, "Fija": true, "FijaX": 100, "FijaY": 200,
             "ResumenBarra": false, "ResumenTira": true, "TiraX": 10, "TiraY": 20, "Filtro": "avisos"}
            """);
        var a = AlmacenAjustes.Cargar(Ruta, out var problema);
        Assert.Null(problema);
        Assert.Equal(2, a.Version);
        Assert.Equal(Tamano.MuyGrande, a.Ficha.Tamano);
        Assert.Equal(Tamano.Normal, a.Tira.Tamano);
        Assert.True(a.Ficha.Fija);
        Assert.Equal((100, 200), (a.Ficha.X, a.Ficha.Y));
        Assert.False(a.Barra.Visible);
        Assert.True(a.Tira.Visible);
        Assert.Equal((10, 20), (a.Tira.X, a.Tira.Y));
        Assert.Equal("agentes", a.Ficha.PestanaInicial);       // decision: por defecto «Con agentes»
        Assert.Equal(EstiloTira.TablaClasica, a.Tira.Estilo);
        Assert.Equal(PresetContenido.Agentes, a.Contenido.Preset);
    }

    [Fact]
    public void Migracion_ClavesMuyAntiguas()
    {
        var a = AlmacenAjustes.Migrar(JsonNode.Parse("""{"Resumen": true, "EnBarra": false, "ResumenX": 5, "ResumenY": 6}"""));
        Assert.False(a.Barra.Visible);
        Assert.True(a.Tira.Visible);
        Assert.Equal((5, 6), (a.Tira.X, a.Tira.Y));
    }

    [Fact]
    public void Guardar_EsAtomicoYReversible()
    {
        var a = new Ajustes();
        a.Barra.Estilo = EstiloBarra.Minimo;
        a.Contenido.AplicarPreset(PresetContenido.Completo);
        a.Umbrales.RamAtencion = 80;
        Assert.True(AlmacenAjustes.Guardar(a, Ruta, out _));
        Assert.False(File.Exists(Ruta + ".tmp"));
        Assert.Contains("\"Minimo\"", File.ReadAllText(Ruta));   // enums como texto

        var b = AlmacenAjustes.Cargar(Ruta, out var problema);
        Assert.Null(problema);
        Assert.Equal(EstiloBarra.Minimo, b.Barra.Estilo);
        Assert.Equal(PresetContenido.Completo, b.Contenido.Preset);
        Assert.Equal(ModoRecursos.Siempre, b.Contenido.Recursos);
        Assert.Equal(80, b.Umbrales.RamAtencion);
    }

    [Fact]
    public void Cargar_FicheroDanado_ApartaCopiaYUsaFabrica()
    {
        File.WriteAllText(Ruta, "{\"Version\": 2, \"Barra\": ");
        var a = AlmacenAjustes.Cargar(Ruta, out var problema);
        Assert.NotNull(problema);
        Assert.True(File.Exists(Ruta + ".corrupto"));
        Assert.True(a.Barra.Visible);
    }

    [Fact]
    public void Normalizar_CorrigeValoresImposibles()
    {
        var a = AlmacenAjustes.Migrar(JsonNode.Parse("""
            {"Version": 2, "Ficha": {"PestanaInicial": "nada", "Columnas": 9}, "Barra": {"Tamano": "MuyGrande", "AnchoMaximo": -4},
             "Umbrales": {"RamAtencion": 300, "RamCritico": 50}, "Distro": "Ubuntu; rm -rf /"}
            """));
        Assert.Equal("agentes", a.Ficha.PestanaInicial);
        Assert.Equal(3, a.Ficha.Columnas);
        Assert.Equal(Tamano.Grande, a.Barra.Tamano);
        Assert.Equal(0, a.Barra.AnchoMaximo);
        Assert.Equal(85, a.Umbrales.RamAtencion);
        Assert.Equal(85, a.Umbrales.RamCritico);
        Assert.Equal("Ubuntu", a.Distro);

        var u = new Umbrales { TempCpuAtencion = double.NaN, TempCpuCritico = 20, TempDiscoAtencion = 75, TempDiscoCritico = 65 }.Normalizar();
        Assert.Equal(90, u.TempCpuAtencion);
        Assert.Equal(97, u.TempCpuCritico);
        Assert.Equal(75, u.TempDiscoAtencion);
        Assert.Equal(75, u.TempDiscoCritico);             // critico nunca por debajo de atencion
        // Fuera de lo que acepta la sonda: el aviso nunca saltaria, vuelve al valor por defecto.
        var v = new Umbrales { TempCpuAtencion = 125, TempCpuCritico = 129, TempDiscoAtencion = 100 }.Normalizar();
        Assert.Equal(90, v.TempCpuAtencion);
        Assert.Equal(97, v.TempCpuCritico);
        Assert.Equal(60, v.TempDiscoAtencion);
    }

    [Fact]
    public void Presets_SeDetectan()
    {
        var c = Contenido.DePreset(PresetContenido.SoloCuotas);
        Assert.Equal(ModoRecursos.Nunca, c.Recursos);
        Assert.False(c.Sesiones);
        Assert.Equal(PresetContenido.SoloCuotas, c.Detectar());
        c.Sesiones = true;
        Assert.Equal(PresetContenido.Personalizado, c.Detectar());
        Assert.Equal(PresetContenido.Agentes, new Contenido().Detectar());
    }

    [Fact]
    public void Clonar_EsIndependiente()
    {
        var a = new Ajustes();
        var b = a.Clonar();
        b.Umbrales.CuotaAtencion = 70;
        b.Barra.Visible = false;
        Assert.Equal(85, a.Umbrales.CuotaAtencion);
        Assert.True(a.Barra.Visible);
    }

    [Fact]
    public void ZoomFichaMinimo_NoLlegaAlTamanoInferior()
    {
        Assert.Equal(0, Ajustes.ZoomFichaMinimo(Tamano.Pequeno));
        foreach (var t in new[] { Tamano.Normal, Tamano.Grande, Tamano.MuyGrande })
        {
            Assert.True(Ajustes.ZoomFichaMinimo(t) > Ajustes.ZoomFicha(t - 1));
            Assert.True(Ajustes.ZoomFichaMinimo(t) < Ajustes.ZoomFicha(t));
        }
    }
}
