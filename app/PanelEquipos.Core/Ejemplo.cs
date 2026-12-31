namespace PanelEquipos;

/// Flota de ejemplo, anonima, para la vista previa de Preferencias cuando aun
/// no hay datos reales y para las pruebas. Solo nombres genericos y correos
/// de example.com.
public static class EstadoEjemplo
{
    public static Estado Crear(long ahora)
    {
        static Ventana V(double pct, long at, long reset) => new() { Pct = pct, At = at, Reset = reset, Fuente = "vivo" };
        static Recursos R(double cpu, double ramTot, double ramLibre, double discoTot, double discoLibre, Gpu? gpu = null, Temperaturas? temp = null) => new()
        {
            Cpu = cpu, RamTot = ramTot, RamLibre = ramLibre, DiscoTot = discoTot, DiscoLibre = discoLibre,
            CpuNombre = "13th Gen Intel(R) Core(TM) i7-13700H", CpuNucleos = 14, CpuHilos = 20,
            EncendidoS = 3 * 86400 + 5 * 3600, DiscoActivo = 4, DiscoLee = 120_000, DiscoEsc = 64_000,
            RedRx = 45_000, RedTx = 12_000, RedBw = 1_000_000_000,
            DiscoInfo = new DiscoInfo { Nombre = "SSD NVMe", Bus = "nvme", Gen = 4, Carriles = 4, Unidades = 1 }, Gpu = gpu, Temp = temp, Ubuntu = true,
        };
        var compartida = new CuentaCodex
        {
            Email = "codex1@example.com", Plan = "plus",
            Semanal = V(62, ahora - 120, ahora + 3 * 86400), Cinco = V(18, ahora - 120, ahora + 2 * 3600),
        };
        return new Estado
        {
            Generado = ahora - 20,
            Equipos =
            {
                new Equipo
                {
                    Nombre = "Portátil", Acceso = "local", Sonda = "ok", UbuntuActivo = true, Lectura = ahora - 20, LecturaActual = true,
                    Tailscale = new Tailscale { Online = true, Propio = true, Ip = "100.64.0.1" },
                    Recursos = R(23, 32, 14, 1000, 420, temp: new Temperaturas { Cpu = 64, CpuFuente = "hp" }),
                    Antigravity = new CuentaAntigravity { Instalado = true },
                    Sesiones = new Sesiones
                    {
                        Claude = 3, ClaudeActivas = 2, ClaudeAgentes = 1, ClaudeProcesos = 4, ClaudeWorkers = 1,
                        Codex = 2, CodexActivas = 1, CodexProcesos = 4, CodexWorkers = 1,
                        Agy = 2, AgyActivas = 1, AgyProcesos = 2,
                        ClaudeOlvidadas = 1, ClaudeOlvidadaS = 2 * 86400 + 3600,
                    },
                    Tmux = new Tmux { Ubuntu = 1 },
                    Claude = new CuentaClaude
                    {
                        Email = "claude1@example.com", Plan = "Max",
                        Semanal = V(41, ahora - 60, ahora + 4 * 86400), Cinco = V(72, ahora - 60, ahora + 3 * 3600),
                    },
                    Codex = compartida,
                },
                new Equipo
                {
                    Nombre = "Sobremesa", Acceso = "ssh", SshAlias = "sobremesa", Sonda = "ok", UbuntuActivo = true, Lectura = ahora - 25, LecturaActual = true,
                    Tailscale = new Tailscale { Online = true, Ip = "100.64.0.2", Direccion = "192.168.1.20:41641" },
                    Recursos = R(12, 64, 5, 2000, 900, new Gpu { Nombre = "GPU", Pct = 35, VramUsada = 9.5, VramTot = 24, Temp = 61, TempMargen = 26, Vatios = 95, VatiosMax = 175, Dedicada = true },
                        new Temperaturas { Cpu = 52, CpuFuente = "zona", Disco = 41 }),
                    Sesiones = new Sesiones { Codex = 2, CodexActivas = 0 },
                    Midiendo = true,
                    Codex = new CuentaCodex
                    {
                        Email = "codex1@example.com", Plan = "plus",
                        Semanal = V(62, ahora - 120, ahora + 3 * 86400), Cinco = V(18, ahora - 120, ahora + 2 * 3600),
                    },
                },
                new Equipo
                {
                    Nombre = "Estación GPU", Acceso = "ssh", SshAlias = "estacion", Sonda = "omitida", UbuntuActivo = null, Lectura = ahora - 23 * 3600, LecturaActual = false,
                    Tailscale = new Tailscale { Online = false, Visto = DateTimeOffset.FromUnixTimeSeconds(ahora - 5 * 3600).ToString("O") },
                    Claude = new CuentaClaude
                    {
                        Email = "claude2@example.com", Plan = "Pro",
                        Semanal = new Ventana { Pct = 0, At = ahora - 23 * 3600, Reset = ahora + 2 * 86400, Fuente = "copia" },
                    },
                },
                new Equipo
                {
                    Nombre = "Oficina", Acceso = "ssh", SshAlias = "oficina", Sonda = "ok", UbuntuActivo = false, LecturaActual = false,
                    Tailscale = new Tailscale { Online = true, Ip = "100.64.0.4" },
                    Recursos = R(18, 16, 1.4, 1000, 190),
                },
                new Equipo
                {
                    Nombre = "Móvil", Acceso = "sin acceso", Sonda = "omitida",
                    Tailscale = new Tailscale { Online = false },
                },
            },
        };
    }
}
