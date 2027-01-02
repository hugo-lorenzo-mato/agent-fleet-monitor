namespace PanelEquipos;

/// Acciones del menu de la bandeja (las capturas lo crean sin acciones).
internal sealed record AccionesMenu(
    Action Actualizar, Action Fija, Action Barra, Action Tira, Action Preferencias, Action Inicio, Action Salir);

/// Menu del clic derecho, limpio y compartido con Capturas: las opciones de
/// estilo, tamaño y contenido viven en la ventana «Preferencias…».
internal sealed class MenuBandeja : IDisposable
{
    public ContextMenuStrip Menu { get; } = new();
    readonly ToolStripMenuItem _fija, _barra, _tira, _inicio;

    public MenuBandeja(AccionesMenu? a)
    {
        Menu.Items.Add(new ToolStripMenuItem("Actualizar ahora", null, (_, _) => a?.Actualizar()));
        Menu.Items.Add(new ToolStripSeparator());
        _fija = new ToolStripMenuItem("Ficha fija en pantalla", null, (_, _) => a?.Fija());
        _barra = new ToolStripMenuItem("Resumen en la barra de Windows", null, (_, _) => a?.Barra());
        _tira = new ToolStripMenuItem("Tira flotante movible", null, (_, _) => a?.Tira());
        Menu.Items.AddRange(new ToolStripItem[] { _fija, _barra, _tira, new ToolStripSeparator() });
        Menu.Items.Add(new ToolStripMenuItem("Preferencias…", null, (_, _) => a?.Preferencias()) { Font = new Font(Menu.Font, FontStyle.Bold) });
        _inicio = new ToolStripMenuItem("Iniciar con Windows", null, (_, _) => a?.Inicio());
        Menu.Items.Add(_inicio);
        Menu.Items.Add(new ToolStripSeparator());
        Menu.Items.Add(new ToolStripMenuItem("Salir", null, (_, _) => a?.Salir()));
        TemaOscuro.Aplicar(Menu);
    }

    public void Sincronizar(bool fija, bool barra, bool tira, bool inicio)
    {
        _fija.Checked = fija;
        _barra.Checked = barra;
        _tira.Checked = tira;
        _inicio.Checked = inicio;
        TemaOscuro.Aplicar(Menu);
    }

    public void Dispose() => Menu.Dispose();
}
