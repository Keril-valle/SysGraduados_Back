namespace SysGraduados_Back.Estadisticas;

public sealed record PeriodoAnual(int Anio, long Titulaciones, long PersonasGraduadas);
public sealed record Variacion(long Diferencia, decimal? Porcentaje)
{
    public static Variacion Calcular(long actual, long previo) =>
        new(actual - previo, previo == 0 ? null : decimal.Round(100m * (actual - previo) / previo, 2, MidpointRounding.AwayFromZero));
}

public sealed record ComparacionAnual(DateOnly CorteActual, DateOnly CorteAnterior, PeriodoAnual Actual,
    PeriodoAnual Anterior, Variacion CambioTitulaciones, Variacion CambioPersonas)
{
    public DateOnly InicioActual { get; init; } = new(CorteActual.Year, 1, 1);
    public DateOnly InicioAnterior { get; init; } = new(CorteAnterior.Year, 1, 1);
}

public sealed record CeldaEstadistica(string ClaveFila, string EtiquetaFila, string? ClaveColumna, string EtiquetaColumna,
    long Titulaciones, long PersonasGraduadas, long TotalFila, decimal PorcentajeFila);
