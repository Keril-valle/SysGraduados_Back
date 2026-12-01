namespace SysGraduados_Back.Estadisticas;

// La lista cerrada define los únicos identificadores de SQL que se interpolan.
internal sealed record Dimension(string Clave, string? Tabla = null, string Nombre = "nombre")
{
    public static Dimension? Buscar(string dimension) => dimension switch
    {
        "anio" => new("YEAR(fecha_juramentacion)"),
        "sexo" => new("sexo"),
        "grado" => new("id_grado", "grado_academico"),
        "campus" => new("codigo_unidad", "unidad_academica"),
        "carrera" => new("id_carrera", "carrera"),
        "titulo" => new("id_titulo", "titulo", "descripcion_oficial"),
        "pais" => new("codigo_pais", "pais"),
        _ => null
    };

    public string Catalogo(string id, string alias) => Tabla is null ? "" :
        $"LEFT JOIN dbo.{Tabla} AS {alias} ON {alias}.{Clave} = {id}";

    public string Etiqueta(string id, string alias)
    {
        var valor = Tabla is null ? id : $"{alias}.{Nombre}";
        return $"COALESCE(CONVERT(nvarchar(256), {valor}), N'Sin registrar')";
    }
}
