namespace PanelEquipos;

public enum TramoIcono { Gris, Verde, Amarillo, Naranja, Rojo }

/// Color del icono de la bandeja: el tramo de la cuota que manda (verde < 50,
/// amarillo 50-69, naranja 70-84, rojo >= 85) y, por encima, el peor aviso
/// activo no silenciado: Atencion lo pone naranja (salvo que ya sea rojo) y
/// Critico rojo. Sin cuota ni avisos, gris.
public static class EstadoIcono
{
    public static TramoIcono Tramo(double? pct, Severidad? peorAviso)
    {
        TramoIcono t = pct is double m
            ? (m >= 85 ? TramoIcono.Rojo : m >= 70 ? TramoIcono.Naranja : m >= 50 ? TramoIcono.Amarillo : TramoIcono.Verde)
            : peorAviso switch { Severidad.Critico => TramoIcono.Rojo, Severidad.Atencion => TramoIcono.Naranja, _ => TramoIcono.Gris };
        if (peorAviso == Severidad.Critico) return TramoIcono.Rojo;
        if (peorAviso == Severidad.Atencion && t != TramoIcono.Rojo) return TramoIcono.Naranja;
        return t;
    }
}
