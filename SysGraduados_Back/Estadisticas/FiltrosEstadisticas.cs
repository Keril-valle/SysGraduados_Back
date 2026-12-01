using System.ComponentModel.DataAnnotations;

namespace SysGraduados_Back.Estadisticas;

public sealed class FiltrosEstadisticas : IValidatableObject
{
    [Range(1, 9998)] public int? AnioDesde { get; init; }
    [Range(1, 9998)] public int? AnioHasta { get; init; }
    [StringLength(64)] public string? CodigoUnidad { get; init; }
    [Range(1, int.MaxValue)] public int? IdGrado { get; init; }
    [Range(1, int.MaxValue)] public int? IdCarrera { get; init; }
    [StringLength(256)] public string? Sexo { get; init; }
    [StringLength(64)] public string? CodigoPais { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AnioDesde > AnioHasta)
            yield return new("El año inicial debe ser menor o igual que el año final.", [nameof(AnioDesde)]);
    }
}

public sealed record ResumenEstadistico(long Titulaciones, long PersonasGraduadas);
public sealed record GrupoPersonas(long TitulacionesPorPersona, long PersonasGraduadas);
public sealed record GrupoEstadistico(string? Clave, string Etiqueta, long Titulaciones, long PersonasGraduadas);
