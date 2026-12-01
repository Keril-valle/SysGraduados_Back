using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using SysGraduados_Back.Importaciones;

namespace SysGraduados_Back.Graduados;

public enum TipoCatalogo { Ofertas, Carreras, Grados }

public sealed record FilaCatalogo(string Clave, string Nombre, string? Carrera, string? Grado, string? Sede);
public sealed record PaginaCatalogo(IReadOnlyList<FilaCatalogo> Filas, int Total, int TamanoPagina);
public sealed record OpcionCatalogo(string Clave, string Nombre);
public sealed record OpcionesCatalogo(IReadOnlyList<OpcionCatalogo> Carreras, IReadOnlyList<OpcionCatalogo> Grados,
    IReadOnlyList<OpcionCatalogo> Sedes);
public sealed record NuevaOferta(string CodigoTitulo, string Titulo, int IdCarrera, int IdGrado, string CodigoUnidad);
public enum AltaCatalogo { Creada, Duplicada, DatosRelacionadosInvalidos }

public sealed class CatalogosAcademicos(EtlSql sql)
{
    private const int TamanoPagina = 10;
    private const string SedesRegistrables = "(nombre LIKE N'%Nicoya%' OR nombre LIKE N'%Liberia%')";

    public async Task<PaginaCatalogo> ListarAsync(TipoCatalogo tipo, string busqueda, int pagina, CancellationToken ct)
    {
        var origen = tipo switch
        {
            TipoCatalogo.Ofertas => """
                SELECT o.codigo_titulo AS Clave, t.descripcion_oficial AS Nombre, c.nombre AS Carrera,
                    g.nombre AS Grado, u.nombre AS Sede
                FROM dbo.oferta_titulo o
                JOIN dbo.titulo t ON t.id_titulo = o.id_titulo
                JOIN dbo.carrera c ON c.id_carrera = t.id_carrera
                JOIN dbo.grado_academico g ON g.id_grado = t.id_grado
                JOIN dbo.unidad_academica u ON u.codigo_unidad = o.codigo_unidad
                """,
            TipoCatalogo.Carreras => """
                SELECT CONVERT(nvarchar(64), id_carrera) AS Clave, nombre AS Nombre,
                    CAST(NULL AS nvarchar(256)) AS Carrera, CAST(NULL AS nvarchar(256)) AS Grado,
                    CAST(NULL AS nvarchar(256)) AS Sede FROM dbo.carrera
                """,
            TipoCatalogo.Grados => """
                SELECT CONVERT(nvarchar(64), id_grado) AS Clave, nombre AS Nombre,
                    CAST(NULL AS nvarchar(256)) AS Carrera, CAST(NULL AS nvarchar(256)) AS Grado,
                    CAST(NULL AS nvarchar(256)) AS Sede FROM dbo.grado_academico
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(tipo))
        };
        await using var conexion = await sql.Conectar(ct);
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT Clave, Nombre, Carrera, Grado, Sede
            INTO #catalogo
            FROM ({origen}) catalogo
            WHERE @busqueda = N'' OR
                CHARINDEX(@busqueda, CONCAT_WS(N' ', Clave, Nombre, Carrera, Grado, Sede)
                    COLLATE Latin1_General_100_CI_AI) > 0;
            SELECT COUNT(*) FROM #catalogo;
            SELECT Clave, Nombre, Carrera, Grado, Sede FROM #catalogo
            ORDER BY Nombre, Clave OFFSET @desplazamiento ROWS FETCH NEXT @tamano ROWS ONLY;
            DROP TABLE #catalogo;
            """, new { busqueda, desplazamiento = (pagina - 1L) * TamanoPagina, tamano = TamanoPagina },
            cancellationToken: ct));
        var total = await resultado.ReadSingleAsync<int>();
        return new PaginaCatalogo((await resultado.ReadAsync<FilaCatalogo>()).AsList(), total, TamanoPagina);
    }

    public async Task<OpcionesCatalogo> OpcionesAsync(CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT CONVERT(nvarchar(64), id_carrera) AS Clave, nombre FROM dbo.carrera ORDER BY nombre, id_carrera;
            SELECT CONVERT(nvarchar(64), id_grado) AS Clave, nombre FROM dbo.grado_academico ORDER BY nombre, id_grado;
            SELECT codigo_unidad AS Clave, nombre FROM dbo.unidad_academica
            WHERE {SedesRegistrables} ORDER BY nombre, codigo_unidad;
            """, cancellationToken: ct));
        return new OpcionesCatalogo((await resultado.ReadAsync<OpcionCatalogo>()).AsList(),
            (await resultado.ReadAsync<OpcionCatalogo>()).AsList(), (await resultado.ReadAsync<OpcionCatalogo>()).AsList());
    }

    public async Task<AltaCatalogo> CrearNombreAsync(TipoCatalogo tipo, string nombre, int actor, CancellationToken ct)
    {
        var (tabla, id, operacion) = tipo switch
        {
            TipoCatalogo.Carreras => ("carrera", "id_carrera", "crear_carrera"),
            TipoCatalogo.Grados => ("grado_academico", "id_grado", "crear_grado"),
            _ => throw new ArgumentOutOfRangeException(nameof(tipo))
        };
        await using var conexion = await sql.Conectar(ct);
        await using var tx = (SqlTransaction)await conexion.BeginTransactionAsync(ct);
        try
        {
            var recurso = await conexion.ExecuteScalarAsync<int?>(new CommandDefinition($"""
                IF NOT EXISTS (SELECT 1 FROM dbo.{tabla} WITH (UPDLOCK, HOLDLOCK) WHERE nombre = @nombre)
                    INSERT dbo.{tabla}(nombre) OUTPUT inserted.{id} VALUES (@nombre);
                """, new { nombre }, tx, cancellationToken: ct));
            if (recurso is null) return AltaCatalogo.Duplicada;

            await AuditarAsync(conexion, tx, actor, operacion, recurso.Value, null, ct);
            await tx.CommitAsync(ct);
            return AltaCatalogo.Creada;
        }
        catch (SqlException fallo) when (fallo.Number is 2601 or 2627)
        {
            return AltaCatalogo.Duplicada;
        }
    }

    public async Task<AltaCatalogo> CrearOfertaAsync(NuevaOferta oferta, int actor, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        await using var tx = (SqlTransaction)await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var estado = await conexion.QuerySingleAsync<int>(new CommandDefinition($"""
                IF EXISTS (SELECT 1 FROM dbo.oferta_titulo WITH (UPDLOCK, HOLDLOCK) WHERE codigo_titulo = @CodigoTitulo)
                    SELECT 0;
                ELSE IF NOT EXISTS (SELECT 1 FROM dbo.carrera WHERE id_carrera = @IdCarrera)
                    OR NOT EXISTS (SELECT 1 FROM dbo.grado_academico WHERE id_grado = @IdGrado)
                    OR NOT EXISTS (SELECT 1 FROM dbo.unidad_academica WHERE codigo_unidad = @CodigoUnidad
                        AND {SedesRegistrables})
                    SELECT -1;
                ELSE
                BEGIN
                    DECLARE @idTitulo int = (
                        SELECT MIN(id_titulo) FROM dbo.titulo WITH (UPDLOCK, HOLDLOCK)
                        WHERE descripcion_oficial = @Titulo AND id_grado = @IdGrado AND id_carrera = @IdCarrera
                    );
                    IF @idTitulo IS NULL
                    BEGIN
                        INSERT dbo.titulo(descripcion_oficial, id_grado, id_carrera) VALUES (@Titulo, @IdGrado, @IdCarrera);
                        SET @idTitulo = CONVERT(int, SCOPE_IDENTITY());
                    END;
                    INSERT dbo.oferta_titulo(codigo_titulo, codigo_unidad, id_titulo)
                    VALUES (@CodigoTitulo, @CodigoUnidad, @idTitulo);
                    SELECT @idTitulo;
                END;
                """, oferta, tx, cancellationToken: ct));
            if (estado == 0) return AltaCatalogo.Duplicada;
            if (estado == -1) return AltaCatalogo.DatosRelacionadosInvalidos;

            await AuditarAsync(conexion, tx, actor, "crear_oferta", estado, oferta.CodigoTitulo, ct);
            await tx.CommitAsync(ct);
            return AltaCatalogo.Creada;
        }
        catch (SqlException fallo) when (fallo.Number is 2601 or 2627)
        {
            return AltaCatalogo.Duplicada;
        }
    }

    private static Task AuditarAsync(SqlConnection conexion, SqlTransaction tx, int actor, string operacion,
        int recurso, string? codigo, CancellationToken ct) =>
        conexion.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.auditoria_administrativa(id_usuario, operacion, id_recurso, instante_utc, codigo_recurso)
            VALUES (@actor, @operacion, @recurso, SYSUTCDATETIME(), @codigo);
            """, new { actor, operacion, recurso, codigo }, tx, cancellationToken: ct));
}
