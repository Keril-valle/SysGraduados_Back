using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json.Serialization;
using Dapper;
using SysGraduados_Back.Importaciones;

namespace SysGraduados_Back.Graduados;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PersonaEditada(
    [property: JsonRequired] string? Cedula,
    [property: JsonRequired] string? Nombre,
    [property: JsonRequired] string? PrimerApellido,
    [property: JsonRequired] string? SegundoApellido,
    [property: JsonRequired] string? CorreoElectronico,
    [property: JsonRequired] string?[]? Telefonos,
    [property: JsonRequired] string? Carnet,
    [property: JsonRequired] string? SexoRegistrado,
    [property: JsonRequired] string? CodigoPais);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TitulacionEditada(string? CodigoTitulo, string? FechaJuramentacion, int IdEstado);

public sealed record ExpedientePersona(int IdPersona, string TipoIdentificacion, string Cedula,
    string Nombre, string PrimerApellido, string? SegundoApellido, string? CorreoElectronico,
    string? Carnet, string? SexoRegistrado, string? CodigoPais, [property: JsonIgnore] byte[] Version)
{
    public string[] Telefonos { get; init; } = [];
}

public sealed record ExpedienteTitulacion(int IdTitulacion, int IdPersona, string CodigoTitulo, string Titulo,
    string Campus, int IdEstado, string Estado, string Origen, [property: JsonIgnore] DateTime Fecha,
    [property: JsonIgnore] byte[] Version)
{
    public DateOnly FechaJuramentacion => DateOnly.FromDateTime(Fecha);
}

internal sealed record Edicion<T>(int Estado, T? Datos = default, Dictionary<string, string[]>? Errores = null);

public sealed class EditarExpedientes(EtlSql sql, TimeProvider reloj)
{
    private const string PersonaSql = """
        SELECT id_persona AS IdPersona,tipo_identificacion AS TipoIdentificacion,numero_identificacion AS Cedula,
               nombre,primer_apellido AS PrimerApellido,segundo_apellido AS SegundoApellido,
               correo_electronico AS CorreoElectronico,carnet,sexo_registrado AS SexoRegistrado,
               codigo_pais AS CodigoPais,version_edicion AS Version
        FROM dbo.persona WHERE id_persona=@id;
        SELECT numero FROM dbo.persona_telefono WHERE id_persona=@id ORDER BY numero;
        """;
    private const string TitulacionesSql = """
        SELECT t.id_titulacion AS IdTitulacion,t.id_persona AS IdPersona,o.codigo_titulo AS CodigoTitulo,
               a.descripcion_oficial AS Titulo,u.nombre AS Campus,e.id_estado AS IdEstado,e.nombre AS Estado,
               t.origen_registro AS Origen,t.fecha_juramentacion AS Fecha,t.version_edicion AS Version
        FROM dbo.titulacion t
        JOIN dbo.oferta_titulo o ON o.codigo_titulo=t.codigo_titulo
        JOIN dbo.titulo a ON o.id_titulo=a.id_titulo
        JOIN dbo.unidad_academica u ON o.codigo_unidad=u.codigo_unidad
        JOIN dbo.estado_titulacion e ON e.id_estado=t.id_estado
        """;

    public async Task<ExpedientePersona?> PersonaAsync(int id, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);
        // La cédula puede haber cambiado entre la lectura y el bloqueo de su clave.
        bool? bloqueo;
        do { bloqueo = await BloquearAsync(conexion, tx, id, ct); }
        while (bloqueo == false);
        return bloqueo is null ? null : await LeerPersonaAsync(conexion, tx, id, ct);
    }

    public async Task<IReadOnlyList<ExpedienteTitulacion>?> TitulacionesAsync(int id, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        if (!await conexion.QuerySingleAsync<bool>(new CommandDefinition("""
            SELECT CONVERT(bit,CASE WHEN EXISTS (SELECT 1 FROM dbo.persona WHERE id_persona=@id) THEN 1 ELSE 0 END);
            """, new { id }, cancellationToken: ct)))
            return null;
        var eventos = await conexion.QueryAsync<ExpedienteTitulacion>(new CommandDefinition(
            TitulacionesSql + "\nWHERE t.id_persona=@id ORDER BY t.fecha_juramentacion DESC, t.id_titulacion;",
            new { id }, cancellationToken: ct));
        return eventos.AsList();
    }

    public async Task<ExpedienteTitulacion?> TitulacionAsync(int id, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        return await LeerTitulacionAsync(conexion, null, id, ct);
    }

    internal async Task<Edicion<ExpedientePersona>> CambiarPersonaAsync(int id, byte[] version, PersonaEditada entrada,
        int actor, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);
        var bloqueo = await BloquearAsync(conexion, tx, id, ct);
        if (bloqueo is null)
            return new(404);
        if (bloqueo == false)
            return new(412);
        var previa = (await LeerPersonaAsync(conexion, tx, id, ct))!;
        if (!version.AsSpan().SequenceEqual(previa.Version))
            return new(412);

        var errores = new Dictionary<string, string[]>();
        if (entrada.Telefonos is null)
            errores["telefonos"] = ["Indique una lista de teléfonos, que puede estar vacía."];
        var propuesta = new PersonaNueva(entrada.Cedula, entrada.Nombre, entrada.PrimerApellido, entrada.SegundoApellido,
            entrada.CorreoElectronico, entrada.Telefonos, entrada.Carnet, entrada.SexoRegistrado, entrada.CodigoPais);
        var anterior = new PersonaNueva(previa.Cedula, previa.Nombre, previa.PrimerApellido, previa.SegundoApellido,
            previa.CorreoElectronico, previa.Telefonos, previa.Carnet, previa.SexoRegistrado, previa.CodigoPais);
        var datos = ValidarAlta.ValidarPersona(propuesta, errores, anterior, "");
        if (errores.Count > 0)
            return new(400, Errores: errores);

        if (datos.CodigoPais is { } pais && pais != previa.CodigoPais &&
            !await conexion.QuerySingleAsync<bool>(new CommandDefinition("""
                SELECT CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.pais WHERE codigo_pais=@pais) THEN 1 ELSE 0 END);
                """, new { pais }, tx, cancellationToken: ct)))
            return new(400, Errores: new() { ["codigoPais"] = ["El país no existe en el catálogo."] });

        try
        {
            await conexion.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.persona SET numero_identificacion=@Cedula,nombre=@Nombre,primer_apellido=@PrimerApellido,
                    segundo_apellido=@SegundoApellido,correo_electronico=@CorreoElectronico,carnet=@Carnet,
                    sexo_registrado=@SexoRegistrado,codigo_pais=@CodigoPais
                WHERE id_persona=@id;
                """, new { id, datos.Cedula, datos.Nombre, datos.PrimerApellido, datos.SegundoApellido,
                    datos.CorreoElectronico, datos.Carnet, datos.SexoRegistrado, datos.CodigoPais },
                tx, cancellationToken: ct));
        }
        catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number is 2601 or 2627)
        {
            return new(409);
        }

        if (!previa.Telefonos.SequenceEqual(datos.Telefonos!))
        {
            await conexion.ExecuteAsync(new CommandDefinition("DELETE dbo.persona_telefono WHERE id_persona=@id;",
                new { id }, tx, cancellationToken: ct));
            foreach (var numero in datos.Telefonos!)
                await conexion.ExecuteAsync(new CommandDefinition("""
                    INSERT dbo.persona_telefono (id_persona,numero) VALUES(@id,@numero);
                    """, new { id, numero }, tx, cancellationToken: ct));
        }

        await AuditarAsync(conexion, tx, actor, "editar_persona", id, ct);
        var guardada = await LeerPersonaAsync(conexion, tx, id, ct);
        await tx.CommitAsync(ct);
        return new(200, guardada);
    }

    internal async Task<Edicion<ExpedienteTitulacion>> CambiarTitulacionAsync(int id, byte[] version,
        TitulacionEditada entrada, int actor, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);
        var persona = await conexion.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
            "SELECT id_persona FROM dbo.titulacion WHERE id_titulacion=@id;", new { id }, tx, cancellationToken: ct));
        if (persona is null)
            return new(404);
        var bloqueo = await BloquearAsync(conexion, tx, persona.Value, ct);
        if (bloqueo is null)
            return new(404);
        if (bloqueo == false)
            return new(412);
        var previa = (await LeerTitulacionAsync(conexion, tx, id, ct))!;
        if (!version.AsSpan().SequenceEqual(previa.Version))
            return new(412);

        var errores = new Dictionary<string, string[]>();
        var codigo = ValidarAlta.Texto(entrada.CodigoTitulo, "codigoTitulo", 64, errores);
        if (codigo is null)
            errores.TryAdd("codigoTitulo", ["Indique el código de oferta."]);
        var fecha = previa.FechaJuramentacion;
        if (entrada.FechaJuramentacion != fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) &&
            !ValidarAlta.FechaValida(entrada.FechaJuramentacion, reloj.GetUtcNow(), out fecha))
            errores["fechaJuramentacion"] = ["Indique una fecha válida (AAAA-MM-DD) hasta hoy en Costa Rica."];
        if (errores.Count > 0)
            return new(400, Errores: errores);

        var oferta = await conexion.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT codigo_titulo FROM dbo.oferta_titulo WHERE codigo_titulo=@codigo;",
            new { codigo }, tx, cancellationToken: ct));
        if (oferta is null)
            errores["codigoTitulo"] = ["La oferta no existe en el catálogo."];
        if (!await conexion.QuerySingleAsync<bool>(new CommandDefinition("""
            SELECT CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.estado_titulacion WHERE id_estado=@IdEstado) THEN 1 ELSE 0 END);
            """, new { entrada.IdEstado }, tx, cancellationToken: ct)))
            errores["idEstado"] = ["El estado no existe en el catálogo."];
        if (errores.Count > 0)
            return new(400, Errores: errores);

        var parametros = new DynamicParameters(new { id, persona, oferta, entrada.IdEstado });
        parametros.Add("fecha", fecha.ToDateTime(TimeOnly.MinValue), DbType.Date);
        if ((fecha != previa.FechaJuramentacion || oferta != previa.CodigoTitulo) &&
            await conexion.QuerySingleAsync<bool>(new CommandDefinition("""
                SELECT CONVERT(bit,CASE WHEN EXISTS(
                    SELECT 1 FROM dbo.titulacion
                    WHERE id_persona=@persona AND codigo_titulo=@oferta AND fecha_juramentacion=@fecha AND id_titulacion<>@id
                ) THEN 1 ELSE 0 END);
                """, parametros, tx, cancellationToken: ct)))
            return new(409);

        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.titulacion SET codigo_titulo=@oferta, fecha_juramentacion=@fecha,id_estado=@IdEstado
            WHERE id_titulacion=@id;
            """, parametros, tx, cancellationToken: ct));
        await AuditarAsync(conexion, tx, actor, "editar_titulacion", id, ct);
        var guardada = await LeerTitulacionAsync(conexion, tx, id, ct);
        await tx.CommitAsync(ct);
        return new(200, guardada);
    }

    private static async Task<bool?> BloquearAsync(DbConnection conexion, DbTransaction tx, int id, CancellationToken ct)
    {
        // El ETL y el alta toman primero el bloqueo por identidad documental.
        var identidad = await conexion.QuerySingleOrDefaultAsync<Identidad>(new CommandDefinition("""
            SELECT tipo_identificacion AS Tipo,numero_identificacion AS Numero FROM dbo.persona WHERE id_persona=@id;
            """, new { id }, tx, cancellationToken: ct));
        if (identidad is null)
            return null;
        var bloqueada = await conexion.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            SELECT id_persona FROM dbo.persona WITH (UPDLOCK,HOLDLOCK)
            WHERE tipo_identificacion=@Tipo AND numero_identificacion=@Numero;
            """, identidad, tx, cancellationToken: ct));
        return bloqueada == id;
    }

    private static async Task<ExpedientePersona?> LeerPersonaAsync(DbConnection conexion, DbTransaction tx, int id,
        CancellationToken ct)
    {
        using var respuesta = await conexion.QueryMultipleAsync(new CommandDefinition(PersonaSql, new { id }, tx, cancellationToken: ct));
        var persona = await respuesta.ReadSingleOrDefaultAsync<ExpedientePersona>();
        var telefonos = (await respuesta.ReadAsync<string>()).ToArray();
        return persona is null ? null : persona with { Telefonos = telefonos };
    }

    private static Task<ExpedienteTitulacion?> LeerTitulacionAsync(DbConnection conexion, DbTransaction? tx, int id,
        CancellationToken ct) => conexion.QuerySingleOrDefaultAsync<ExpedienteTitulacion>(new CommandDefinition(
            TitulacionesSql + "\nWHERE t.id_titulacion=@id;", new { id }, tx, cancellationToken: ct));

    private static Task AuditarAsync(DbConnection conexion, DbTransaction tx, int actor, string operacion, int id,
        CancellationToken ct) => conexion.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.auditoria_administrativa (id_usuario,operacion,id_recurso,instante_utc)
            VALUES(@actor,@operacion,@id,SYSUTCDATETIME());
            """, new { actor, operacion, id }, tx, cancellationToken: ct));

    private sealed record Identidad(string Tipo, string Numero);
}
