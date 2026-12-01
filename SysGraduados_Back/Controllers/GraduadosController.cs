using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using SysGraduados_Back.Graduados;
using SysGraduados_Back.Importaciones;
using SysGraduados_Back.Seguridad;

namespace SysGraduados_Back.Controllers;

[ApiController]
[Route("api/graduados")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GraduadosController(EtlSql sql) : ControllerBase
{
    [HttpPost]
    [Consumes("application/json")]
    [RequestSizeLimit(32 * 1024)]
    [Authorize(Roles = CuentasAdmin.Rol)]
    [ValidateAntiForgeryToken]
    [ErroresEntradaPrivada]
    [ProducesResponseType<AltaConfirmada>(201)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    [ProducesResponseType<ProblemDetails>(500)]
    [ProducesResponseType<ProblemDetails>(503)]
    public async Task<ActionResult<AltaConfirmada>> Registrar(AltaGraduados entrada,
        [FromServices] RegistrarGraduados registrar, [FromServices] TimeProvider reloj,
        [FromServices] ILogger<GraduadosController> logger, CancellationToken ct)
    {
        var alta = ValidarAlta.Validar(entrada, reloj.GetUtcNow(), out var errores);
        if (alta is null)
            return ValidationProblem(new ValidationProblemDetails(errores)
                { Status = 400, Title = "Revise los datos del alta." });

        var inicio = Stopwatch.GetTimestamp();
        try
        {
            var (confirmada, error) = await registrar.EjecutarAsync(alta, CuentasAdmin.Identidad(User).IdUsuario, ct);
            logger.LogDebug("Alta manual {Resultado}, correlación {Correlacion}, {Titulaciones} titulaciones en {DuracionMs} ms",
                error?.Codigo ?? "creada", HttpContext.TraceIdentifier, alta.Eventos.Length,
                Stopwatch.GetElapsedTime(inicio).TotalMilliseconds);
            if (error is null)
                return StatusCode(StatusCodes.Status201Created, confirmada);

            if (error.Estado == 400)
                return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
                    { [error.Campo!] = [error.Mensaje] }) { Status = 400, Title = "Revise los datos del alta." });

            var extensiones = new Dictionary<string, object?> { ["codigo"] = error.Codigo };
            if (error.IdPersona is int id)
                extensiones["idPersona"] = id;
            if (error.Campo is not null)
                extensiones["campo"] = error.Campo;
            return Problem(statusCode: error.Estado, title: error.Mensaje, extensions: extensiones);
        }
        catch (SqlException) when (ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            throw;
        }
        catch (SqlException)
        {
            logger.LogError("Fallo SQL en alta manual. Correlación {Correlacion}, {Titulaciones} titulaciones",
                HttpContext.TraceIdentifier, alta.Eventos.Length);
            return Problem(statusCode: 500, title: "No se pudo guardar el alta.");
        }
    }

    [HttpPost("buscar")]
    [RequestSizeLimit(4096)]
    public async Task<ActionResult<ResultadoBusqueda>> Buscar(Busqueda entrada)
    {
        var terminos = entrada.Consulta.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var identificacion = string.Concat(terminos).Replace("-", "");
        var porCedula = identificacion.Length is > 0 and <= 64 && identificacion.All(char.IsAsciiDigit);
        if (entrada.Tipo is not ("cedula" or "nombre") ||
            (entrada.Tipo == "cedula" ? !porCedula : string.Concat(terminos).Count(char.IsLetter) < 3))
        {
            ModelState.AddModelError(nameof(entrada.Consulta), "Escriba una cédula con dígitos o un nombre de al menos tres letras.");
            return ValidationProblem(ModelState);
        }

        var condicion = entrada.Tipo == "cedula"
            ? "p.numero_identificacion = @identificacion"
            : """
              NOT EXISTS (
                  SELECT 1 FROM STRING_SPLIT(@patrones, N' ') AS termino
                  WHERE p.nombre COLLATE Latin1_General_100_CI_AI NOT LIKE termino.value ESCAPE N'~'
                    AND N' ' + p.nombre COLLATE Latin1_General_100_CI_AI NOT LIKE N'% ' + termino.value ESCAPE N'~'
                    AND p.primer_apellido COLLATE Latin1_General_100_CI_AI NOT LIKE termino.value ESCAPE N'~'
                    AND COALESCE(p.segundo_apellido, N'') COLLATE Latin1_General_100_CI_AI NOT LIKE termino.value ESCAPE N'~'
              )
              """;

        const int limite = 4;
        var consulta = $"""
            WITH personas AS (
                SELECT p.id_persona, p.primer_apellido, p.segundo_apellido, p.nombre AS nombre_base,
                       CONCAT_WS(N' ', p.nombre, p.primer_apellido, NULLIF(p.segundo_apellido, N'')) AS Nombre
                FROM dbo.persona AS p
                WHERE {condicion}
                  AND EXISTS (SELECT 1 FROM dbo.estadistica_titulacion_vigente t WHERE t.id_persona = p.id_persona)
                ORDER BY p.primer_apellido, p.segundo_apellido, p.nombre, p.id_persona
                OFFSET @desplazamiento ROWS FETCH NEXT @tope ROWS ONLY
            )
            SELECT p.id_persona AS PersonaId, p.Nombre, t.id_titulacion AS Id, t.titulo AS Titulo,
                   t.campus AS Sede, t.fecha_juramentacion AS FechaJuramentacion
            FROM personas p
            JOIN dbo.estadistica_titulacion_vigente t ON p.id_persona = t.id_persona
            ORDER BY p.primer_apellido, p.segundo_apellido, p.nombre_base, p.id_persona,
                     t.fecha_juramentacion DESC, t.id_titulacion
            """;

        var patrones = string.Join(' ', terminos.Select(t =>
            t.Replace("~", "~~").Replace("%", "~%").Replace("_", "~_").Replace("[", "~[") + "%"));
        var parametros = new
        {
            tope = limite + 1,
            desplazamiento = (entrada.Pagina - 1L) * limite,
            identificacion = new DbString { Value = identificacion, Length = 64 },
            patrones
        };
        await using var conexion = await sql.Conectar();
        var filas = await conexion.QueryAsync<Fila>(consulta, parametros);
        var personas = filas.GroupBy(f => f.PersonaId).Select(grupo =>
            new Persona(grupo.Key, grupo.First().Nombre, grupo.Select(f =>
                new Titulacion(f.Id, f.Titulo, f.Sede, DateOnly.FromDateTime(f.FechaJuramentacion))).ToArray())).ToArray();
        return Ok(new ResultadoBusqueda(personas.Take(limite).ToArray(), personas.Length > limite));
    }

    public sealed record Busqueda([Required] string Tipo, [Required, StringLength(160)] string Consulta,
        [Range(1, int.MaxValue)] int Pagina = 1);
    public sealed record ResultadoBusqueda(Persona[] Personas, bool HayMas);
    public sealed record Persona(int Id, string Nombre, Titulacion[] Titulaciones);
    public sealed record Titulacion(int Id, string Titulo, string Sede, DateOnly FechaJuramentacion);
    private sealed record Fila(int PersonaId, string Nombre, int Id, string Titulo, string Sede, DateTime FechaJuramentacion);
}
