using System.Diagnostics;

namespace PanelEquipos;

/// Lanza recolector.sh en WSL y devuelve el Estado. Se cancela al salir de la
/// aplicacion (y mata el proceso) o al superar el limite de tiempo.
internal static class ClienteRecolector
{
    public const string Recolector = "$HOME/.local/share/panel-equipos/recolector.sh";
    /// El recolector se autolimita a < 70 s; este es solo el limite de seguridad.
    public static readonly TimeSpan Limite = TimeSpan.FromSeconds(90);

    public static async Task<Estado> Leer(string distro, CancellationToken cierre)
    {
        var psi = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[] { "-d", distro, "--exec", "bash", "-c", Recolector }) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("no se pudo lanzar wsl.exe");
        var salida = proc.StandardOutput.ReadToEndAsync(cierre);
        var errores = proc.StandardError.ReadToEndAsync(cierre);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cierre);
        limite.CancelAfter(Limite);
        try
        {
            await proc.WaitForExitAsync(limite.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            cierre.ThrowIfCancellationRequested();
            throw new TimeoutException($"el recolector tardó más de {Limite.TotalSeconds:0} s");
        }

        string json = (await salida).Trim();
        string err = await errores;
        if (proc.ExitCode != 0 && json.Length == 0)
            throw new InvalidDataException($"el recolector terminó con código {proc.ExitCode}{Resumir(err)}");
        Estado estado;
        try { estado = Estado.Leer(json) ?? throw new InvalidDataException("respuesta vacía" + Resumir(err)); }
        catch (System.Text.Json.JsonException ex) { throw new InvalidDataException("respuesta no válida: " + ex.Message); }
        if (estado.Equipos.Count == 0) throw new InvalidDataException("sin equipos" + Resumir(err));
        return estado;
    }

    /// accion.sh, relativo al HOME de Linux (--cd ~): asi los argumentos (nombres
    /// con espacios o tildes) viajan sin comillas incrustadas.
    public const string Acciones = ".local/share/panel-equipos/accion.sh";
    public static readonly TimeSpan LimiteAccion = TimeSpan.FromSeconds(90);

    /// Ejecuta una accion sobre un equipo (accion.sh) y devuelve su JSON.
    public static async Task<System.Text.Json.Nodes.JsonObject> Accion(string distro, CancellationToken cierre, params string[] argumentos)
    {
        var psi = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[] { "-d", distro, "--cd", "~", "--exec", "bash", Acciones }.Concat(argumentos)) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("no se pudo lanzar wsl.exe");
        var salida = proc.StandardOutput.ReadToEndAsync(cierre);
        var errores = proc.StandardError.ReadToEndAsync(cierre);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cierre);
        limite.CancelAfter(LimiteAccion);
        try { await proc.WaitForExitAsync(limite.Token); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            cierre.ThrowIfCancellationRequested();
            throw new TimeoutException($"la acción tardó más de {LimiteAccion.TotalSeconds:0} s");
        }
        string linea = (await salida).Split('\n').Select(z => z.Trim()).LastOrDefault(z => z.StartsWith('{')) ?? "";
        string err = await errores;
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(linea) is System.Text.Json.Nodes.JsonObject o) return o;
        }
        catch (System.Text.Json.JsonException) { }
        throw new InvalidDataException($"respuesta no válida de accion.sh (código {proc.ExitCode}){Resumir(err)}");
    }

    static string Resumir(string err) => string.IsNullOrWhiteSpace(err) ? "" : ": " + err.Trim().Split('\n')[0];
}
