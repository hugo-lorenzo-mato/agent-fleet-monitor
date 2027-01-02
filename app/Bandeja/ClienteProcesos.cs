using System.Diagnostics;

namespace PanelEquipos;

/// Cliente bajo demanda para procesos.sh (separado de ClienteRecolector).
/// Timeout corto (18 s), cancelacion inmediata con cierre del arbol de procesos
/// y lectura tolerante de la instantanea JSON.
internal static class ClienteProcesos
{
    public const string Script = ".local/share/panel-equipos/procesos.sh";
    public static readonly TimeSpan Limite = TimeSpan.FromSeconds(24);

    public static async Task<InstantaneaProcesos> Leer(
        string distroLocal, string equipo, string ambito, string? distroObjetivo, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-d");
        psi.ArgumentList.Add(distroLocal);
        psi.ArgumentList.Add("--cd");
        psi.ArgumentList.Add("~");
        psi.ArgumentList.Add("--exec");
        psi.ArgumentList.Add("bash");
        psi.ArgumentList.Add(Script);
        psi.ArgumentList.Add(equipo);
        psi.ArgumentList.Add(ambito);
        if (!string.IsNullOrWhiteSpace(distroObjetivo))
            psi.ArgumentList.Add(distroObjetivo);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("no se pudo lanzar wsl.exe");
        var salida = proc.StandardOutput.ReadToEndAsync(ct);
        var errores = proc.StandardError.ReadToEndAsync(ct);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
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
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException($"la lectura de procesos tardó más de {Limite.TotalSeconds:0} s");
        }

        string linea = (await salida).Split('\n').Select(z => z.Trim()).LastOrDefault(z => z.StartsWith('{')) ?? "";
        string err = (await errores).Trim();
        InstantaneaProcesos? inst = null;
        try { inst = InstantaneaProcesos.Leer(linea); }
        catch (System.Text.Json.JsonException) { }
        if (inst is not null) return inst;
        string det = string.IsNullOrWhiteSpace(err) ? "" : ": " + err.Split('\n')[0];
        throw new InvalidDataException($"respuesta no válida de procesos.sh (código {proc.ExitCode}){det}");
    }
}
