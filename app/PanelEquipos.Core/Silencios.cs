namespace PanelEquipos;

/// Avisos silenciados por el usuario (pestaña Avisos): clave del aviso → hasta
/// cuando (epoch). Se guardan en ajustes.json. Un aviso silenciado no cuenta en
/// la barra, la tira, la insignia, el icono ni los globos; en la pestaña Avisos
/// aparece atenuado con «silenciado hasta …».
public static class Silencios
{
    /// Duraciones que ofrece el menú.
    public static readonly int[] Horas = { 1, 8, 24 };
    /// Tope de entradas guardadas (las claves de cuota cambian con cada reinicio).
    public const int Maximo = 200;

    public static void Silenciar(IDictionary<string, long> d, string clave, int horas, long ahora)
    {
        if (string.IsNullOrEmpty(clave) || horas <= 0) return;
        d[clave] = ahora + horas * 3600L;
        Limpiar(d, ahora);
    }

    public static bool Quitar(IDictionary<string, long> d, string clave) => d.Remove(clave);

    /// Quita los vencidos y, si sobran, los que antes vencen. Devuelve si cambio algo.
    public static bool Limpiar(IDictionary<string, long> d, long ahora)
    {
        var fuera = d.Where(kv => kv.Value <= ahora || string.IsNullOrEmpty(kv.Key)).Select(kv => kv.Key).ToList();
        if (d.Count - fuera.Count > Maximo)
            fuera.AddRange(d.Where(kv => kv.Value > ahora).OrderBy(kv => kv.Value).Take(d.Count - fuera.Count - Maximo).Select(kv => kv.Key));
        foreach (var k in fuera) d.Remove(k);
        return fuera.Count > 0;
    }

    /// Marca los avisos silenciados (vigentes a «ahora»).
    public static IEnumerable<Aviso> Aplicar(IEnumerable<Aviso> avisos, IReadOnlyDictionary<string, long>? d, long ahora) =>
        d is null || d.Count == 0
            ? avisos
            : avisos.Select(a => d.TryGetValue(a.Clave, out long h) && h > ahora ? a with { SilenciadoHasta = h } : a);
}
