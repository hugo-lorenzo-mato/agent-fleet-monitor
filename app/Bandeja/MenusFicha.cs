namespace PanelEquipos;

/// Menus contextuales de la ficha (clic derecho): el de un equipo y el de un
/// aviso. Sin acciones (null) sirven para las capturas.
internal static class MenusFicha
{
    static ToolStripMenuItem Titulo(string t) =>
        new(t.Length > 60 ? t[..59] + "…" : t) { Enabled = false };

    /// Nombre de distro seguro para un comando (letras, cifras, «.», «-» y «_»).
    static string? Distro(string? d) =>
        !string.IsNullOrWhiteSpace(d) && d.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_') ? d : null;

    /// Comandos que se ofrecen para copiar: «ssh alias» y, con sesiones de tmux,
    /// el de engancharse a ellas. El SSH de Windows abre cmd.exe, asi que para tmux
    /// hay que entrar en su WSL con wsl.exe.
    public static List<(string etiqueta, string texto)> Comandos(Equipo q)
    {
        string distro = Distro(q.Recursos?.DistroActiva) ?? Distro(q.Distro) ?? "Ubuntu";
        var l = new List<(string, string)>();
        if (!string.IsNullOrEmpty(q.SshAlias))
        {
            l.Add(($"Copiar «ssh {q.SshAlias}»", $"ssh {q.SshAlias}"));
            if (q.SesionesTmux > 0)
                l.Add(($"Copiar «ssh -t {q.SshAlias} … tmux attach»", $"ssh -t {q.SshAlias} wsl.exe -d {distro} tmux attach"));
        }
        else if (q.Acceso == "local" && q.SesionesTmux > 0)
            l.Add(("Copiar «wsl.exe … tmux attach»", $"wsl.exe -d {distro} tmux attach"));
        return l;
    }

    /// cerrar(nombre, cuantos, acceso): acceso es «local» o el alias SSH que se vio.
    public static ContextMenuStrip Equipo(Equipo q, Action<string, int, string>? cerrar, Action<string>? copiar, bool ocupado = false)
    {
        var m = new ContextMenuStrip();
        m.Items.Add(Titulo(q.Nombre));
        m.Items.Add(new ToolStripSeparator());
        int col = q.Recursos?.Colgados ?? 0;
        string nombre = q.Nombre;
        string acceso = q.Acceso == "local" ? "local" : q.SshAlias ?? "";
        string etiquetaCierre = ocupado ? "Cerrando PowerShell colgados…"
            : col > 0 ? $"Cerrar {col} PowerShell colgados…" : "Cerrar PowerShell colgados (ninguno)";
        m.Items.Add(new ToolStripMenuItem(etiquetaCierre, null, (_, _) => cerrar?.Invoke(nombre, col, acceso))
        { Enabled = !ocupado && col > 0 && acceso.Length > 0 && q.Acceso is "local" or "ssh" });
        var comandos = Comandos(q);
        if (comandos.Count > 0) m.Items.Add(new ToolStripSeparator());
        foreach (var (etiqueta, texto) in comandos)
            m.Items.Add(new ToolStripMenuItem(etiqueta, null, (_, _) => copiar?.Invoke(texto)) { ToolTipText = texto });
        return m;
    }

    public static ContextMenuStrip Aviso(Aviso a, long ahora, Action<string>? quitar, Action<string, int>? silenciar)
    {
        var m = new ContextMenuStrip();
        m.Items.Add(Titulo(a.Titulo));
        m.Items.Add(new ToolStripSeparator());
        string clave = a.Clave;
        if (a.SilenciadoHasta is long hasta)
        {
            m.Items.Add(Titulo($"Silenciado hasta {PanelEquipos.Texto.DiaHora(hasta, ahora)}"));
            m.Items.Add(new ToolStripMenuItem("Quitar el silencio", null, (_, _) => quitar?.Invoke(clave)));
            m.Items.Add(new ToolStripSeparator());
        }
        foreach (int h in Silencios.Horas)
        {
            int horas = h;
            m.Items.Add(new ToolStripMenuItem($"Silenciar {horas} h", null, (_, _) => silenciar?.Invoke(clave, horas)));
        }
        return m;
    }
}
