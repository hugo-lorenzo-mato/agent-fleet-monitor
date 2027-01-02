namespace PanelEquipos;

public enum Severidad { Info = 0, Atencion = 1, Critico = 2 }

public enum CategoriaAviso { Cuota = 0, Recursos = 1, Conexion = 2, Datos = 3, Sesiones = 4, Mision = 5 }

/// Una CAUSA concreta con su motivo. La barra, la tira, la ficha (insignia y
/// pestaña «Avisos»), el icono de la bandeja y los globos cuentan lo mismo: los
/// avisos con severidad >= Atencion. Los Info son estado de datos (antiguos,
/// desconectados), sesiones olvidadas y pendientes de la mision, y nunca suben
/// el contador. Un aviso silenciado (Silencios) tampoco cuenta mientras dure.
public sealed record Aviso(
    string Equipo, string? Cuenta, CategoriaAviso Categoria, Severidad Severidad,
    string Titulo, string Detalle, long? Desde)
{
    /// Todos los equipos afectados (una cuota compartida afecta a varios).
    public IReadOnlyList<string> Afectados { get; init; } = Array.Empty<string>();
    /// Identidad estable para deduplicar globos entre lecturas.
    public string Clave { get; init; } = "";
    /// Basado en un dato antiguo («puede seguir alta»).
    public bool Antiguo { get; init; }
    /// Texto corto para cápsulas y tablas: «RAM 91%», «Codex 91%».
    public string Corto { get; init; } = "";
    /// «Claude» o «Codex» en avisos de cuota.
    public string? Servicio { get; init; }
    /// Silenciado por el usuario hasta este epoch (null si no lo esta).
    public long? SilenciadoHasta { get; init; }

    public bool Silenciado => SilenciadoHasta != null;
    public bool Activo => Severidad >= Severidad.Atencion && !Silenciado;
}

/// Resultado de una evaluacion: lista ordenada (mas grave primero).
public sealed class ResultadoAvisos
{
    public static readonly ResultadoAvisos Vacio = new(Array.Empty<Aviso>(), 0);

    public ResultadoAvisos(IEnumerable<Aviso> avisos, long ahora)
    {
        Todos = avisos
            .OrderByDescending(a => a.Severidad)
            .ThenBy(a => a.Categoria)
            .ThenBy(a => a.Antiguo)
            .ThenBy(a => a.Equipo, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        Activos = Todos.Where(a => a.Activo).ToList();
        Informativos = Todos.Where(a => !a.Activo && !a.Silenciado).ToList();
        Silenciados = Todos.Where(a => a.Silenciado).ToList();
        Ahora = ahora;
    }

    public IReadOnlyList<Aviso> Todos { get; }
    /// Severidad >= Atencion y sin silenciar: lo unico que cuenta.
    public IReadOnlyList<Aviso> Activos { get; }
    /// Info sin silenciar.
    public IReadOnlyList<Aviso> Informativos { get; }
    /// Silenciados por el usuario (de cualquier severidad).
    public IReadOnlyList<Aviso> Silenciados { get; }
    public long Ahora { get; }

    /// Numero de causas activas (lo que muestran la insignia y la barra).
    public int Cuenta => Activos.Count;

    public int EquiposAfectados => Activos.SelectMany(a => a.Afectados).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    public Severidad? Maxima => Activos.Count == 0 ? null : Activos.Max(a => a.Severidad);

    public IEnumerable<Aviso> DeEquipo(string nombre, bool incluirInfo = false) =>
        (incluirInfo ? Todos : Activos).Where(a => a.Afectados.Contains(nombre, StringComparer.OrdinalIgnoreCase));

    public Severidad? MaximaDe(string nombre)
    {
        var l = DeEquipo(nombre).ToList();
        return l.Count == 0 ? null : l.Max(a => a.Severidad);
    }

    /// «2 avisos · 1 equipo» o «Sin avisos activos».
    public string Encabezado => Cuenta == 0
        ? "Sin avisos activos"
        : $"{Texto.Plural(Cuenta, "aviso", "avisos")} · {Texto.Plural(EquiposAfectados, "equipo", "equipos")}";
}

/// Rachas de lecturas por encima del umbral (histeresis). Cada lectura del
/// recolector (Estado.Generado) cuenta UNA vez aunque se evalue muchas veces.
/// Un salto temporal grande (lecturas perdidas) o una observacion ausente corta
/// la racha para no unir dos picos separados en el tiempo.
public sealed class HistorialAvisos
{
    readonly Dictionary<string, (long generado, int racha)> _rachas = new();

    public int Observar(string clave, long generado, bool supera, long maxSalto = 300)
    {
        bool habia = _rachas.TryGetValue(clave, out var ant);
        if (habia && ant.generado == generado) return ant.racha;
        bool continua = habia && generado > ant.generado && (maxSalto <= 0 || generado - ant.generado <= maxSalto);
        int racha = supera ? (continua ? ant.racha : 0) + 1 : 0;
        _rachas[clave] = (generado, racha);
        return racha;
    }

    /// Corta cualquier racha asociada a la clave en esta lectura (equipo o sensor ausente).
    public void Cortar(string clave, long generado) => Observar(clave, generado, false, 0);

    public int Cuantas => _rachas.Count;
}

public static class Avisos
{
    // --- Niveles inmediatos (para colorear celdas y cifras) ------------------
    public static Severidad? NivelCuota(double pct, Umbrales u)
    {
        if (!u.AvisarCuotas) return null;
        double p = Math.Round(pct);
        return p >= u.CuotaCritico ? Severidad.Critico : p >= u.CuotaAtencion ? Severidad.Atencion : null;
    }

    public static Severidad? NivelRam(double? pct, Umbrales u) =>
        pct is not double p ? null : p >= u.RamCritico ? Severidad.Critico : p >= u.RamAtencion ? Severidad.Atencion : null;

    public static Severidad? NivelCarga(double? pct, Umbrales u) =>
        pct is double p && p >= u.CargaAtencion ? Severidad.Atencion : null;

    public static Severidad? NivelTemp(double? t, Umbrales u) =>
        t is not double x ? null : x >= u.TempGpuCritico ? Severidad.Critico : x >= u.TempGpuAtencion ? Severidad.Atencion : null;

    public static Severidad? NivelTempCpu(double? t, Umbrales u) =>
        t is not double x ? null : x >= u.TempCpuCritico ? Severidad.Critico : x >= u.TempCpuAtencion ? Severidad.Atencion : null;

    public static Severidad? NivelTempDisco(double? t, Umbrales u) =>
        t is not double x ? null : x >= u.TempDiscoCritico ? Severidad.Critico : x >= u.TempDiscoAtencion ? Severidad.Atencion : null;

    public static Severidad? NivelDisco(Recursos? r, Umbrales u)
    {
        if (r?.DiscoLibrePct is not double lp || r.DiscoLibre is not double gb) return null;
        if (lp < u.DiscoLibreCriticoPct || gb < u.DiscoLibreCriticoGb) return Severidad.Critico;
        if (lp < u.DiscoLibreAtencionPct) return Severidad.Atencion;
        return null;
    }

    static Severidad? Max(Severidad? a, Severidad? b) => a is null ? b : b is null ? a : (Severidad)Math.Max((int)a, (int)b);

    // --- Evaluacion completa -------------------------------------------------
    public static ResultadoAvisos Evaluar(Estado? e, Umbrales u, HistorialAvisos? historial, IReloj reloj,
        IReadOnlyDictionary<string, long>? silencios = null)
    {
        long ahora = reloj.Ahora;
        var l = new List<Aviso>();
        if (e is null) return new ResultadoAvisos(l, ahora);
        u ??= new Umbrales();

        // Sin historial (vista previa, capturas) se asume que la condicion persiste.
        long maxSalto = Math.Max(180, u.DatosViejosSeg + 60L);
        int Racha(string clave, bool supera) =>
            historial is null ? (supera ? int.MaxValue : 0) : historial.Observar(clave, e.Generado, supera, maxSalto);
        void Cortar(string clave) => historial?.Cortar(clave, e.Generado);

        Cuotas(e, u, ahora, l, silencios, "Claude", q => q.Claude != null, q => q.Claude?.Email,
            q => Analisis.VentanasClaude(q.Claude, ahora, true, u.CuotaAntiguaSeg));
        Cuotas(e, u, ahora, l, silencios, "Codex", q => q.Codex != null, q => q.Codex?.Email,
            q => Analisis.VentanasCodex(q.Codex, ahora, true, u.CuotaAntiguaSeg));

        foreach (var q in e.Equipos)
        {
            RecursosDe(q, u, l, Racha, Cortar, e.Generado);
            ConexionDe(q, u, l, Racha, ahora);
            OlvidadasDe(q, e, u, l, ahora);
            MisionDe(q, l);
        }

        long edad = Analisis.EdadDatos(e, ahora);
        if (edad > u.DatosViejosSeg)
            l.Add(new Aviso("Monitor", null, CategoriaAviso.Datos, Severidad.Info,
                $"Datos de hace {Texto.Edad(edad)}", "la última lectura del recolector falló o sigue en curso", e.Generado)
            { Clave = "datos|monitor", Corto = $"⚠ {Texto.Edad(edad)}" });

        return new ResultadoAvisos(Silencios.Aplicar(l, silencios, ahora), ahora);
    }

    /// Sesiones en espera sin actividad desde hace mas de 24 h (Info, una por servicio).
    static void OlvidadasDe(Equipo q, Estado e, Umbrales u, List<Aviso> l, long ahora)
    {
        if (Analisis.SesionesVivas(q, e, ahora, u.DatosViejosSeg) is not { } s) return;
        void Add(string servicio, int n, long edad)
        {
            if (n <= 0) return;
            string quien = n == 1 ? $"1 sesión de {servicio} olvidada" : $"{n} sesiones de {servicio} olvidadas";
            l.Add(new Aviso(q.Nombre, null, CategoriaAviso.Sesiones, Severidad.Info, quien,
                $"en espera y sin actividad desde hace {Texto.Edad(edad)} · {(n == 1 ? "ciérrala" : "ciérralas")} si ya no la{(n == 1 ? "" : "s")} usas",
                null)
            { Afectados = new[] { q.Nombre }, Clave = $"ses|{q.Nombre}|{servicio}|olvidadas", Corto = Texto.Olvidadas(n, edad), Servicio = servicio });
        }
        Add("Claude", s.ClaudeOlvidadas, s.ClaudeOlvidadaS);
        Add("Codex", s.CodexOlvidadas, s.CodexOlvidadaS);
        Add("Antigravity", s.AgyOlvidadas, s.AgyOlvidadaS);
    }

    /// Pendientes de la mision (Info): una entrada por seccion sin responder.
    static void MisionDe(Equipo q, List<Aviso> l)
    {
        var f = q.Pendientes;
        if (f is null || (!f.Existe && string.IsNullOrWhiteSpace(f.Archivo))) return;
        string archivo = string.IsNullOrWhiteSpace(f.Archivo) ? "fichero de pendientes" : f.Archivo!;
        if (!f.Existe)
        {
            l.Add(new Aviso(q.Nombre, null, CategoriaAviso.Mision, Severidad.Info, $"No se encuentra {archivo}",
                $"revisa «pendientes» en equipos.json · {q.Nombre}", null)
            { Afectados = new[] { q.Nombre }, Clave = $"mision|{q.Nombre}|archivo", Corto = "sin fichero" });
            return;
        }
        foreach (var s in Pendientes.De(f))
            l.Add(new Aviso(q.Nombre, null, CategoriaAviso.Mision, Severidad.Info, Pendientes.Etiqueta(s),
                $"pendiente de respuesta · {archivo} en {q.Nombre}", null)
            { Afectados = new[] { q.Nombre }, Clave = $"mision|{q.Nombre}|{s.N}|{(s.Titulo ?? "").Trim()}", Corto = $"§{s.N}" });
    }

    static string NombreVentana(CuotaDom d) => d.EsCinco ? "5 h" : d.Etiqueta == "7d" ? "semanal" : d.Etiqueta;

    static string EnEquipos(IReadOnlyList<string> eqs) => "en " + Texto.Lista(eqs);

    /// Un aviso por cuenta (servicio + correo sin mayusculas, o por equipo si no hay correo),
    /// con todos sus equipos.
    static void Cuotas(Estado e, Umbrales u, long ahora, List<Aviso> l, IReadOnlyDictionary<string, long>? silencios,
        string servicio, Func<Equipo, bool> tiene, Func<Equipo, string?> correo, Func<Equipo, List<CuotaDom>> ventanas)
    {
        var grupos = e.Equipos
            .Where(tiene)
            .GroupBy(q => !string.IsNullOrWhiteSpace(correo(q))
                ? correo(q)!.Trim().ToLowerInvariant()
                : $"equipo:{q.Nombre.Trim().ToLowerInvariant()}");
        foreach (var g in grupos)
        {
            var eqs = g.Select(q => q.Nombre).Distinct().ToList();
            // La lectura mas reciente de cada ventana entre todos los equipos de la cuenta.
            var vs = g.SelectMany(ventanas)
                .GroupBy(d => d.Etiqueta)
                .Select(z => z.OrderByDescending(d => d.At ?? long.MinValue).First())
                .Where(d => !d.Reiniciada)
                .ToList();
            if (vs.Count == 0) continue;

            var evaluadas = vs.Select(d =>
            {
                Severidad? sev = !u.AvisarCuotas ? null
                    : d.Viejo ? (Math.Round(d.Pct) >= u.CuotaAntiguaAtencion ? Severidad.Atencion : null)
                    : NivelCuota(d.Pct, u);
                return (d, sev);
            }).ToList();

            string? cuenta = correo(g.First());
            if (string.IsNullOrWhiteSpace(cuenta)) cuenta = null;
            // Tolerancia de 1 h en el reinicio (como HistorialCuotas) para que pequeñas diferencias
            // de redondeo entre fuentes no repitan globos ni rompan un silencio activo.
            string clave(CuotaDom d) => $"cuota|{servicio}|{g.Key}|{d.Etiqueta}|{(d.Reset is long r ? ((r + 1800) / 3600).ToString() : "")}";

            Aviso AvisoDe(CuotaDom d, Severidad sev)
            {
                string detalle = d.Viejo
                    ? $"puede seguir alta · {(d.At is long at ? Texto.Hace(at, ahora) : "sin fecha")} · {EnEquipos(eqs)}"
                    : EnEquipos(eqs) + (d.Reset is long r && r > ahora ? $" · reinicia {Texto.Falta(r - ahora)}" : "");
                string sufijo = d.EsCinco ? " 5h" : d.EsModelo ? $" {d.Etiqueta}" : "";
                return new Aviso(eqs[0], cuenta, CategoriaAviso.Cuota, sev,
                    $"{servicio} {NombreVentana(d)} al {Texto.PctEsp(d.Pct)}", detalle, d.At)
                {
                    Afectados = eqs, Clave = clave(d), Antiguo = d.Viejo, Servicio = servicio,
                    Corto = $"{servicio} {Texto.Pct(d.Pct)}{sufijo}",
                };
            }
            // Cada ventana se silencia por separado: la que manda se elige entre las NO
            // silenciadas, y las silenciadas quedan aparte (atenuadas en la pestaña).
            bool Silenciada(CuotaDom d) => silencios != null && silencios.TryGetValue(clave(d), out long h) && h > ahora;
            var conSev = evaluadas.Where(z => z.sev != null)
                .OrderByDescending(z => z.sev).ThenBy(z => z.d.Viejo).ThenByDescending(z => z.d.Pct).ThenByDescending(z => z.d.EsCinco)
                .ToList();
            foreach (var z in conSev.Where(z => Silenciada(z.d)))
                l.Add(AvisoDe(z.d, z.sev!.Value));
            var activa = conSev.Where(z => !Silenciada(z.d)).Select(z => ((CuotaDom d, Severidad sev)?)(z.d, z.sev!.Value)).FirstOrDefault();
            if (activa is { } a)
            {
                l.Add(AvisoDe(a.d, a.sev));
                continue;
            }
            if (conSev.Count > 0) continue;

            // Sin causa activa: si hay datos antiguos, quedan como estado de datos (Info).
            var vieja = evaluadas.Where(z => z.d.Viejo).OrderByDescending(z => z.d.Pct).Select(z => (CuotaDom?)z.d).FirstOrDefault();
            if (vieja is { } v)
                l.Add(new Aviso(eqs[0], cuenta, CategoriaAviso.Datos, Severidad.Info,
                    $"{servicio} {NombreVentana(v)} · último {Texto.PctEsp(v.Pct)}",
                    $"dato {(v.At is long at ? Texto.Hace(at, ahora) : "sin fecha")} · {EnEquipos(eqs)}", v.At)
                {
                    Afectados = eqs, Clave = clave(v) + "|antiguo", Antiguo = true, Servicio = servicio,
                    Corto = $"~{Texto.Pct(v.Pct)}",
                });
        }
    }

    static void RecursosDe(Equipo q, Umbrales u, List<Aviso> l, Func<string, bool, int> racha, Action<string> cortar, long generado)
    {
        string n = q.Nombre;
        var r = q.Recursos;
        if (r is null)
        {
            foreach (var m in new[] { "ram", "cpu", "es", "tempcpu", "gpu", "vram" }) cortar($"{n}|{m}");
            return;
        }
        void Add(Severidad sev, string metrica, string titulo, string detalle, string corto) =>
            l.Add(new Aviso(n, null, CategoriaAviso.Recursos, sev, titulo, detalle, generado)
            { Afectados = new[] { n }, Clave = $"rec|{n}|{metrica}", Corto = corto });

        // RAM
        var ram = NivelRam(r.RamPct, u);
        if (racha($"{n}|ram", ram != null) >= u.LecturasRam && ram is { } sr)
            Add(sr, "ram", $"RAM al {Texto.PctEsp(r.RamPct)}",
                $"{Texto.Num(r.RamUsada ?? 0, "0.#")} de {Texto.Num(r.RamTot ?? 0, "0")} GB en uso", $"RAM {Texto.Pct(r.RamPct)}");

        // Disco por espacio libre
        if (NivelDisco(r, u) is { } sd)
            Add(sd, "disco", $"Disco con {Texto.PctEsp(r.DiscoLibrePct)} libre",
                $"{Texto.Num(r.DiscoLibre ?? 0, "0")} GB libres de {Texto.Num(r.DiscoTot ?? 0, "0")} GB", $"Disco {Texto.Pct(r.DiscoPct)}");

        // Procesos colgados: cada uno retiene memoria hasta que alguien los cierra.
        if (r.Colgados is int col && col >= u.ColgadosAtencion)
            Add(col >= u.ColgadosCritico ? Severidad.Critico : Severidad.Atencion, "colgados",
                $"{col} PowerShell colgados",
                "Sesión 0 de Windows, más de 10 min y sin proceso padre vivo: ciérralos para liberar memoria",
                $"PS colgados {col}");

        // Carga sostenida: CPU, E/S y GPU
        void Carga(string metrica, string nombre, double? pct, string femenino = "")
        {
            var s = NivelCarga(pct, u);
            if (racha($"{n}|{metrica}", s != null) >= u.LecturasCarga && s is { } sv)
                Add(sv, metrica, $"{nombre} al {Texto.PctEsp(pct)} sostenid{(femenino.Length > 0 ? "a" : "o")}",
                    u.LecturasCarga > 1 ? $"{u.LecturasCarga} lecturas seguidas ≥ {Texto.PctEsp(u.CargaAtencion)}" : $"≥ {Texto.PctEsp(u.CargaAtencion)}",
                    $"{nombre} {Texto.Pct(pct)}");
        }
        Carga("cpu", "CPU", r.Cpu);
        Carga("es", "E/S de disco", r.DiscoActivo, "a");

        // Temperatura del procesador: sostenida, porque los picos de segundos son normales.
        var tc = NivelTempCpu(r.Temp?.Cpu, u);
        if (racha($"{n}|tempcpu", tc != null) >= u.LecturasCarga && tc is { } stc && r.Temp?.Cpu is double vc)
            // La racha cuenta lecturas sobre el umbral de atención; el crítico es solo la última.
            Add(stc, "tempcpu", $"CPU a {Texto.Num(vc)} °C",
                (u.LecturasCarga > 1 ? $"{u.LecturasCarga} lecturas seguidas " : "") + $"≥ {Texto.Num(u.TempCpuAtencion)} °C"
                    + (stc == Severidad.Critico ? $" · la última ≥ {Texto.Num(u.TempCpuCritico)} °C" : ""),
                $"CPU {Texto.Num(vc)}°C");
        // Temperatura del disco: cambia despacio, se avisa en la primera lectura.
        if (NivelTempDisco(r.Temp?.Disco, u) is { } std && r.Temp?.Disco is double vd)
            Add(std, "tempdisco", $"Disco a {Texto.Num(vd)} °C",
                $"≥ {Texto.Num(std == Severidad.Critico ? u.TempDiscoCritico : u.TempDiscoAtencion)} °C",
                $"Disco {Texto.Num(vd)}°C");

        if (r.Gpu is { EsDedicada: true } gp)
        {
            Carga("gpu", "GPU", gp.Pct);
            var vram = NivelRam(gp.VramPct, u);
            if (racha($"{n}|vram", vram != null) >= u.LecturasRam && vram is { } sv)
                Add(sv, "vram", $"VRAM al {Texto.PctEsp(gp.VramPct)}",
                    $"{Texto.Num(gp.VramUsada ?? 0, "0.#")} de {Texto.Num(gp.VramTot ?? 0, "0")} GB", $"VRAM {Texto.Pct(gp.VramPct)}");
            if (NivelTemp(gp.Temp, u) is { } st)
                Add(st, "temp", $"GPU a {Texto.Num(gp.Temp ?? 0)} °C",
                    st == Severidad.Critico ? $"≥ {Texto.Num(u.TempGpuCritico)} °C" : $"≥ {Texto.Num(u.TempGpuAtencion)} °C",
                    $"GPU {Texto.Num(gp.Temp ?? 0)}°C");
        }
        else
        {
            cortar($"{n}|gpu");
            cortar($"{n}|vram");
        }
    }

    static void ConexionDe(Equipo q, Umbrales u, List<Aviso> l, Func<string, bool, int> racha, long ahora)
    {
        string n = q.Nombre;
        bool fallo = q.SshFallando;
        int rs = racha($"{n}|ssh", fallo);
        if (fallo)
        {
            bool sostenido = rs >= u.LecturasSsh;
            string detalleFallo = q.EsLinux
                ? "en línea en Tailscale, pero el equipo Linux no responde por SSH"
                : "en línea en Tailscale, pero la sonda de Windows no responde";
            l.Add(new Aviso(n, null, CategoriaAviso.Conexion, sostenido ? Severidad.Atencion : Severidad.Info,
                "SSH sin respuesta", sostenido
                    ? detalleFallo
                    : "en línea en Tailscale; se reintenta en la próxima lectura", null)
            { Afectados = new[] { n }, Clave = $"con|{n}|ssh", Corto = "Sin SSH" });
            return;
        }

        if (!Analisis.EnLinea(q))
        {
            // Sin Tailscale ni acceso no se sabe nada de el: no es un estado.
            if (q.Acceso == "sin acceso" && q.Tailscale is null) return;
            long? visto = q.Tailscale?.VistoEpoch;
            string detalle = q.Tailscale is null
                ? (q.Sonda == "fallo" ? "no responde por SSH" : "sin datos de red")
                : visto is long v ? $"visto {Texto.Hace(v, ahora)}" : "apagado o fuera de la red";
            if (q.TieneAgentes && q.Lectura is long le) detalle += $" · cuentas leídas {Texto.Hace(le, ahora)}";
            l.Add(new Aviso(n, null, CategoriaAviso.Conexion, u.ContarDesconectados ? Severidad.Atencion : Severidad.Info,
                q.Tailscale is null && q.Sonda == "fallo" ? "Sin respuesta" : "Desconectado", detalle, visto ?? q.Lectura)
            { Afectados = new[] { n }, Clave = $"con|{n}|off", Corto = "Desconectado" });
            return;
        }

        if (!q.EsLinux && q.UbuntuActivo == false && q.TieneAgentes)
            l.Add(new Aviso(n, null, CategoriaAviso.Datos, Severidad.Info, "Ubuntu apagado",
                q.Lectura is long le ? $"cuentas leídas {Texto.Hace(le, ahora)}" : "sin datos de cuentas", q.Lectura)
            { Afectados = new[] { n }, Clave = $"datos|{n}|wsl", Corto = "WSL apagado" });

        if (q.Acceso == "ssh" && q.Recursos == null && q.LecturaActual == true && q.Sonda == "fallo")
            l.Add(new Aviso(n, null, CategoriaAviso.Datos, Severidad.Info,
                q.EsLinux ? "Recursos sin respuesta" : "Windows sin respuesta",
                q.EsLinux
                    ? "la sonda de recursos no respondió; cuotas y sesiones siguen activas"
                    : "la sonda de recursos no respondió; cuotas y sesiones siguen activas desde WSL",
                q.Lectura)
            { Afectados = new[] { n }, Clave = $"datos|{n}|win", Corto = "Sin CPU/RAM" });
    }
}
