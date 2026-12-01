using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SysGraduados_Back.Graduados;
using SysGraduados_Back.Seguridad;

namespace SysGraduados_Back.Controllers;

[ApiController]
[FalloSqlPrivado]
[Authorize(Roles = CuentasAdmin.Rol)]
[AutoValidateAntiforgeryToken]
[ErroresEntradaPrivada]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/admin")]
public sealed class ExpedientesAdminController(EditarExpedientes servicio) : ControllerBase
{
    [HttpGet("personas/{id:int}")]
    public async Task<ActionResult<ExpedientePersona>> Persona(int id, CancellationToken ct)
    {
        var persona = await servicio.PersonaAsync(id, ct);
        return persona is null ? NotFound() : ConVersion(persona, persona.Version);
    }

    [HttpGet("personas/{id:int}/titulaciones")]
    public async Task<ActionResult<IReadOnlyList<ExpedienteTitulacion>>> Titulaciones(int id, CancellationToken ct)
    {
        var titulos = await servicio.TitulacionesAsync(id, ct);
        return titulos is null ? NotFound() : Ok(titulos);
    }

    [HttpGet("titulaciones/{id:int}")]
    public async Task<ActionResult<ExpedienteTitulacion>> Titulacion(int id, CancellationToken ct)
    {
        var titulo = await servicio.TitulacionAsync(id, ct);
        return titulo is null ? NotFound() : ConVersion(titulo, titulo.Version);
    }

    [HttpPut("personas/{id:int}")]
    [RequestSizeLimit(32 * 1024)]
    public async Task<ActionResult<ExpedientePersona>> EditarPersona(int id, PersonaEditada entrada, CancellationToken ct)
    {
        var (version, error) = VersionSolicitada();
        if (error is not null)
            return error;
        var resultado = await servicio.CambiarPersonaAsync(id, version!, entrada, CuentasAdmin.Identidad(User).IdUsuario, ct);
        return Resolver(resultado, persona => persona.Version, "La identificación ya pertenece a otra persona.");
    }

    [HttpPut("titulaciones/{id:int}")]
    [RequestSizeLimit(4096)]
    public async Task<ActionResult<ExpedienteTitulacion>> EditarTitulacion(int id, TitulacionEditada entrada, CancellationToken ct)
    {
        var (version, error) = VersionSolicitada();
        if (error is not null)
            return error;
        var resultado = await servicio.CambiarTitulacionAsync(id, version!, entrada, CuentasAdmin.Identidad(User).IdUsuario, ct);
        return Resolver(resultado, titulo => titulo.Version, "La oferta y fecha coinciden con otra titulación de esta persona.");
    }

    private (byte[]? Version, ObjectResult? Error) VersionSolicitada()
    {
        var valor = Request.Headers.IfMatch.ToString();
        if (valor.Length == 0)
            return (null, Problem(statusCode: 428, title: "Enviá la versión del recurso en If-Match."));
        var bytes = new byte[8];
        if (valor.Length != 14 || valor[0] != '"' || valor[^1] != '"' ||
            !Convert.TryFromBase64Chars(valor.AsSpan(1, 12), bytes, out var escritos) || escritos != bytes.Length ||
            Convert.ToBase64String(bytes) != valor[1..^1])
            return (null, Problem(statusCode: 400, title: "If-Match debe contener la versión exacta del recurso."));
        return (bytes, null);
    }

    private ActionResult<T> Resolver<T>(Edicion<T> resultado, Func<T, byte[]> version, string conflicto)
    {
        if (resultado.Datos is { } datos)
            return ConVersion(datos, version(datos));
        if (resultado.Errores is not null)
            return ValidationProblem(new ValidationProblemDetails(resultado.Errores) { Status = 400 });
        var titulo = resultado.Estado switch
        {
            409 => conflicto,
            412 => "El recurso cambió. Volvé a consultarlo antes de guardar.",
            _ => "No se encontró el recurso."
        };
        return Problem(statusCode: resultado.Estado, title: titulo);
    }

    private OkObjectResult ConVersion(object datos, byte[] version)
    {
        Response.Headers.ETag = $@"""{Convert.ToBase64String(version)}""";
        return Ok(datos);
    }
}
