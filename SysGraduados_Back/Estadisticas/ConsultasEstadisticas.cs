using System.Data;
using System.Diagnostics;
using Dapper;
using Microsoft.Data.SqlClient;

namespace SysGraduados_Back.Estadisticas;

public sealed class ConsultasEstadisticas(IConfiguration configuracion, ILogger<ConsultasEstadisticas> logger)
{
    private const string Conteos = "COUNT_BIG(*) AS Titulaciones, COUNT_BIG(DISTINCT id_persona) AS PersonasGraduadas";

    public async Task<ResumenEstadistico> Resumen(FiltrosEstadisticas filtros)
    {
        var (origen, parametros) = ConsultaFiltrada(filtros);
        await using var conexion = NuevaConexion();
        await conexion.OpenAsync();
        var inicio = Stopwatch.GetTimestamp();
        var resultado = await conexion.QuerySingleAsync<ResumenEstadistico>(
            $"SELECT {Conteos} {origen}", parametros);
        logger.LogDebug("Consulta de resumen ejecutada en {DuracionMs} ms", Stopwatch.GetElapsedTime(inicio).TotalMilliseconds);
        return resultado;
    }

    public async Task<IReadOnlyList<GrupoEstadistico>?> Distribucion(string dimension, FiltrosEstadisticas filtros)
    {
        var grupo = Dimension.Buscar(dimension);
        if (grupo is null)
            return null;

        var (origen, parametros) = ConsultaFiltrada(filtros);
        var conteos = Conteos;
        if (dimension == "sexo")
            (origen, conteos) = AgruparAntesDeSexo(origen, porCampus: false);
        var orden = dimension == "anio" ? "g.Id" : "Titulaciones DESC, Clave";
        var sql = $"""
            WITH grupos AS (
                SELECT {grupo.Clave} AS Id, {conteos} {origen}
                GROUP BY {grupo.Clave}
            )
            SELECT CONVERT(nvarchar(256), g.Id) AS Clave, {grupo.Etiqueta("g.Id", "d")} AS Etiqueta,
                   g.Titulaciones, g.PersonasGraduadas
            FROM grupos AS g {grupo.Catalogo("g.Id", "d")}
            ORDER BY {orden}
            """;
        await using var conexion = NuevaConexion();
        await conexion.OpenAsync();
        var inicio = Stopwatch.GetTimestamp();
        var grupos = await conexion.QueryAsync<GrupoEstadistico>(sql, parametros);
        logger.LogDebug("Distribución {Dimension} ejecutada en {DuracionMs} ms", dimension,
            Stopwatch.GetElapsedTime(inicio).TotalMilliseconds);
        return grupos.AsList();
    }

    public async Task<IReadOnlyList<CeldaEstadistica>?> Cruce(string cruce, FiltrosEstadisticas filtros)
    {
        var (primera, segunda) = cruce switch
        {
            "anio-grado" => ("anio", "grado"),
            "campus-sexo" => ("campus", "sexo"),
            "carrera-campus" => ("carrera", "campus"),
            _ => default
        };
        if (primera is null)
            return null;
        var fila = Dimension.Buscar(primera)!;
        var columna = Dimension.Buscar(segunda!)!;
        var (origen, parametros) = ConsultaFiltrada(filtros);
        var conteos = Conteos;
        if (segunda == "sexo")
            (origen, conteos) = AgruparAntesDeSexo(origen, porCampus: true);
        var sql = $"""
            WITH celdas AS (
                SELECT {fila.Clave} AS Fila, {columna.Clave} AS Columna, {conteos}
                {origen} GROUP BY {fila.Clave}, {columna.Clave}
            ), totales AS (
                SELECT *, SUM(Titulaciones) OVER (PARTITION BY Fila) AS TotalFila FROM celdas
            )
            SELECT CONVERT(nvarchar(256), t.Fila) AS ClaveFila, {fila.Etiqueta("t.Fila", "f")} AS EtiquetaFila,
                   CONVERT(nvarchar(256), t.Columna) AS ClaveColumna, {columna.Etiqueta("t.Columna", "c")} AS EtiquetaColumna,
                   t.Titulaciones, t.PersonasGraduadas, t.TotalFila,
                   CAST(100.0 * t.Titulaciones / t.TotalFila AS decimal(6,2)) AS PorcentajeFila
            FROM totales AS t {fila.Catalogo("t.Fila", "f")} {columna.Catalogo("t.Columna", "c")}
            ORDER BY t.Fila, t.Columna
            """;
        await using var conexion = NuevaConexion();
        return (await conexion.QueryAsync<CeldaEstadistica>(sql, parametros)).AsList();
    }

    public async Task<ComparacionAnual> Comparar(DateOnly inicio, DateOnly corte, FiltrosEstadisticas filtros)
    {
        var anterior = corte.AddYears(-1);
        var inicioAnterior = inicio.AddYears(-1);
        const string periodos = """
            ((fecha_juramentacion >= @inicioActual AND fecha_juramentacion < @finActual)
             OR (fecha_juramentacion >= @inicioPrevio AND fecha_juramentacion < @finPrevio))
            """;
        var (origen, parametros) = ConsultaFiltrada(filtros, periodos);
        parametros.Add("inicioActual", inicio.ToDateTime(TimeOnly.MinValue), DbType.Date);
        parametros.Add("finActual", corte.AddDays(1).ToDateTime(TimeOnly.MinValue), DbType.Date);
        parametros.Add("inicioPrevio", inicioAnterior.ToDateTime(TimeOnly.MinValue), DbType.Date);
        parametros.Add("finPrevio", anterior.AddDays(1).ToDateTime(TimeOnly.MinValue), DbType.Date);
        var sql = $"""
            SELECT YEAR(fecha_juramentacion) AS Anio, {Conteos}
            {origen}
            GROUP BY YEAR(fecha_juramentacion)
            """;
        await using var conexion = NuevaConexion();
        var grupos = (await conexion.QueryAsync<PeriodoAnual>(sql, parametros))
            .ToDictionary(p => p.Anio);
        var actual = grupos.GetValueOrDefault(corte.Year) ?? new(corte.Year, 0, 0);
        var previo = grupos.GetValueOrDefault(anterior.Year) ?? new(anterior.Year, 0, 0);
        return new(corte, anterior, actual, previo, Variacion.Calcular(actual.Titulaciones, previo.Titulaciones),
            Variacion.Calcular(actual.PersonasGraduadas, previo.PersonasGraduadas))
        {
            InicioActual = inicio,
            InicioAnterior = inicioAnterior
        };
    }

    private static (string Origen, string Conteos) AgruparAntesDeSexo(string origen, bool porCampus)
    {
        var campus = porCampus ? ", codigo_unidad" : "";
        var sql = $"""
            FROM (
                SELECT NULLIF(TRIM(p.sexo_registrado), N'') AS sexo, eventos.*
                FROM (
                    SELECT id_persona{campus}, COUNT_BIG(*) AS cantidad
                    {origen} GROUP BY id_persona{campus}
                ) AS eventos
                JOIN dbo.persona AS p ON p.id_persona = eventos.id_persona
            ) AS personas
            """;
        return (sql, "SUM(cantidad) AS Titulaciones, COUNT_BIG(*) AS PersonasGraduadas");
    }

    public async Task<IReadOnlyList<GrupoPersonas>> PersonasPorTitulaciones(FiltrosEstadisticas filtros)
    {
        var (origen, parametros) = ConsultaFiltrada(filtros);
        var sql = $"""
            WITH personas AS (
                SELECT COUNT_BIG(*) AS TitulacionesPorPersona {origen} GROUP BY id_persona
            )
            SELECT TitulacionesPorPersona, COUNT_BIG(*) AS PersonasGraduadas
            FROM personas GROUP BY TitulacionesPorPersona ORDER BY TitulacionesPorPersona
            """;
        await using var conexion = NuevaConexion();
        return (await conexion.QueryAsync<GrupoPersonas>(sql, parametros)).AsList();
    }

    private SqlConnection NuevaConexion() => new(configuracion.GetConnectionString("Graduados")
        ?? throw new InvalidOperationException("Configure ConnectionStrings:Graduados."));

    private static (string Sql, DynamicParameters Parametros) ConsultaFiltrada(FiltrosEstadisticas filtros, string? periodo = null)
    {
        var parametros = new DynamicParameters();
        var condiciones = new List<string>();
        if (periodo is not null)
            condiciones.Add(periodo);

        void Agregar(string expresion, string nombre, object? valor, DbType tipo, int? longitud = null)
        {
            if (valor is null)
                return;
            condiciones.Add(expresion);
            parametros.Add(nombre, valor, tipo, size: longitud);
        }

        Agregar("fecha_juramentacion >= @desde", "desde",
            filtros.AnioDesde is int desde ? new DateTime(desde, 1, 1) : null, DbType.Date);
        Agregar("fecha_juramentacion < @hasta", "hasta",
            filtros.AnioHasta is int hasta ? new DateTime(hasta + 1, 1, 1) : null, DbType.Date);
        Agregar("codigo_unidad = @unidad", "unidad", filtros.CodigoUnidad, DbType.String, 64);
        Agregar("id_grado = @grado", "grado", filtros.IdGrado, DbType.Int32);
        Agregar("id_carrera = @carrera", "carrera", filtros.IdCarrera, DbType.Int32);
        Agregar("sexo = @sexo", "sexo", filtros.Sexo, DbType.String, 256);
        Agregar("codigo_pais = @pais", "pais", filtros.CodigoPais, DbType.String, 64);

        var donde = condiciones.Count == 0 ? "" : " WHERE " + string.Join(" AND ", condiciones);
        return ("FROM dbo.estadistica_titulacion_vigente" + donde, parametros);
    }
}
