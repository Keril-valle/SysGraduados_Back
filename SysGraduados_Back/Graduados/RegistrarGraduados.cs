using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using SysGraduados_Back.Importaciones;

namespace SysGraduados_Back.Graduados;

public sealed class RegistrarGraduados(EtlSql sql, IConfiguration configuracion)
{
    internal async Task<(AltaConfirmada? Confirmada, ErrorAlta? Error)> EjecutarAsync(AltaValidada alta, int actor, CancellationToken ct)
    {
        var tipo = configuracion["Etl:TipoIdentificacion"]?.Trim();
        if (alta.Persona is not null && (string.IsNullOrEmpty(tipo) || tipo.Length > 64))
            return (null, ConfiguracionIncompleta());

        await using var conexion = await sql.Conectar(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        CommandDefinition Comando(string texto, object? parametros = null) =>
            new(texto, parametros, transaccion, cancellationToken: ct);

        var numero = alta.Persona?.Cedula;
        if (alta.IdPersona is int id)
        {
            var identidad = await conexion.QuerySingleOrDefaultAsync<Identidad>(Comando("""
                SELECT tipo_identificacion AS Tipo, numero_identificacion AS Numero
                FROM dbo.persona WHERE id_persona = @id
                """, new { id }));
            if (identidad is null)
                return (null, PersonaNoEncontrada());

            (tipo, numero) = (identidad.Tipo, identidad.Numero);
        }

        // Usar la misma clave y el mismo orden de bloqueo que dbo.etl_confirmar_fila.
        var personaId = await conexion.QuerySingleOrDefaultAsync<int?>(Comando("""
            SELECT id_persona FROM dbo.persona WITH (UPDLOCK, HOLDLOCK)
            WHERE tipo_identificacion = @tipo AND numero_identificacion = @numero
            """, new { tipo = TextoSql(tipo, 64), numero = TextoSql(numero, 64) }));

        if (alta.IdPersona is not null && personaId != alta.IdPersona)
            return (null, PersonaNoEncontrada());
        if (alta.Persona is not null && personaId is not null)
            return (null, new(409, "persona_existente", "La cédula ya tiene un expediente.", IdPersona: personaId));

        var estado = await conexion.QuerySingleOrDefaultAsync<int?>(Comando("""
            SELECT id_estado FROM dbo.estado_titulacion WHERE nombre = N'VIGENTE'
            """));
        if (estado is null)
            return (null, ConfiguracionIncompleta());

        if (alta.Persona?.CodigoPais is { } pais && !await conexion.QuerySingleAsync<bool>(Comando("""
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.pais WHERE codigo_pais = @pais)
                THEN 1 ELSE 0 END AS bit)
            """, new { pais = TextoSql(pais, 64) })))
            return (null, ErrorAlta.CampoInvalido("persona.codigoPais", "El país no existe en el catálogo."));

        var eventos = new EventoNuevo[alta.Eventos.Length];
        var vistos = new HashSet<EventoNuevo>();
        int? repetido = null;
        for (int i = 0; i < alta.Eventos.Length; i++)
        {
            var evento = alta.Eventos[i];
            var parametros = ParametrosEvento(evento, personaId);
            var oferta = await conexion.QuerySingleOrDefaultAsync<Oferta>(Comando("""
                SELECT o.codigo_titulo AS Codigo,
                       CAST(CASE WHEN EXISTS (
                           SELECT 1 FROM dbo.titulacion t
                           WHERE t.id_persona = @persona AND t.codigo_titulo = o.codigo_titulo
                             AND t.fecha_juramentacion = @fecha
                       ) THEN 1 ELSE 0 END AS bit) AS YaRegistrada
                FROM dbo.oferta_titulo o WHERE o.codigo_titulo = @codigo
                """, parametros));
            if (oferta is null)
                return (null, ErrorAlta.CampoInvalido($"titulaciones[{i}].codigoTitulo", "La oferta no existe en el catálogo."));
            eventos[i] = new(oferta.Codigo, evento.Fecha);
            if (!vistos.Add(eventos[i]))
                return (null, ErrorAlta.CampoInvalido($"titulaciones[{i}]", "La titulación está repetida en la solicitud."));
            if (oferta.YaRegistrada)
                repetido ??= i;
        }

        if (repetido is int indice)
            return (null, new(409, "titulacion_existente", "La titulación ya está registrada.",
                $"titulaciones[{indice}]"));

        if (alta.Persona is { } nueva)
        {
            personaId = await conexion.QuerySingleAsync<int>(Comando("""
                INSERT dbo.persona (tipo_identificacion, numero_identificacion, nombre, primer_apellido,
                    segundo_apellido, correo_electronico, carnet, sexo_registrado, codigo_pais)
                VALUES (@tipo, @numero, @nombre, @primerApellido, @segundoApellido, @correo, @carnet, @sexo, @pais);
                SELECT CONVERT(int, SCOPE_IDENTITY());
                """, new
            {
                tipo = TextoSql(tipo, 64),
                numero = TextoSql(numero, 64),
                nombre = TextoSql(nueva.Nombre, 256),
                primerApellido = TextoSql(nueva.PrimerApellido, 256),
                segundoApellido = TextoSql(nueva.SegundoApellido, 256),
                correo = TextoSql(nueva.CorreoElectronico, 256),
                carnet = TextoSql(nueva.Carnet, 256),
                sexo = TextoSql(nueva.SexoRegistrado, 256),
                pais = TextoSql(nueva.CodigoPais, 64)
            }));

            foreach (var telefono in nueva.Telefonos!)
                await conexion.ExecuteAsync(Comando("""
                    INSERT dbo.persona_telefono (id_persona, numero) VALUES (@personaId, @telefono)
                    """, new { personaId, telefono = TextoSql(telefono, 64) }));

            await conexion.ExecuteAsync(Comando("""
                INSERT dbo.auditoria_administrativa (id_usuario,operacion,id_recurso,instante_utc)
                VALUES (@actor,'crear_persona',@personaId,SYSUTCDATETIME());
                """, new { actor, personaId }));
        }

        var ids = new int[eventos.Length];
        for (int i = 0; i < eventos.Length; i++)
        {
            var parametros = ParametrosEvento(eventos[i], personaId);
            parametros.Add("estado", estado, DbType.Int32);
            parametros.Add("actor", actor, DbType.Int32);
            ids[i] = await conexion.QuerySingleAsync<int>(Comando("""
                INSERT dbo.titulacion (id_persona, codigo_titulo, id_estado, fecha_juramentacion, origen_registro)
                VALUES (@persona, @codigo, @estado, @fecha, N'manual');
                DECLARE @id int=CONVERT(int,SCOPE_IDENTITY());
                INSERT dbo.auditoria_administrativa (id_usuario,operacion,id_recurso,instante_utc)
                VALUES (@actor,'crear_titulacion',@id,SYSUTCDATETIME());
                SELECT @id;
                """, parametros));
        }

        ct.ThrowIfCancellationRequested();
        await transaccion.CommitAsync(CancellationToken.None);
        return (new(personaId!.Value, alta.Persona is not null, ids), null);
    }

    private static DynamicParameters ParametrosEvento(EventoNuevo evento, int? persona)
    {
        var parametros = new DynamicParameters();
        parametros.Add("codigo", evento.Codigo, DbType.String, size: 64);
        parametros.Add("fecha", evento.Fecha.ToDateTime(TimeOnly.MinValue), DbType.Date);
        parametros.Add("persona", persona, DbType.Int32);
        return parametros;
    }

    private static DbString TextoSql(string? valor, int longitud) => new() { Value = valor, Length = longitud };
    private static ErrorAlta ConfiguracionIncompleta() =>
        new(503, "registro_no_configurado", "El registro manual requiere configurar sus catálogos y el tipo de identificación.");
    private static ErrorAlta PersonaNoEncontrada() =>
        new(404, "persona_no_encontrada", "El expediente no existe.");

    private sealed record Identidad(string Tipo, string Numero);
    private sealed record Oferta(string Codigo, bool YaRegistrada);
}
