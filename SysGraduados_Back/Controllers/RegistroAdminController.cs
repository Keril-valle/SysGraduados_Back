using System.ComponentModel.DataAnnotations;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SysGraduados_Back.Graduados;
using SysGraduados_Back.Importaciones;
using SysGraduados_Back.Seguridad;

namespace SysGraduados_Back.Controllers;

[ApiController]
[Authorize(Roles = CuentasAdmin.Rol)]
[AutoValidateAntiforgeryToken]
[ErroresEntradaPrivada]
[FalloSqlPrivado]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/admin")]
public sealed class RegistroAdminController(EtlSql sql) : ControllerBase
{
    [HttpGet("catalogos/registro")]
    public async Task<ActionResult<CatalogosRegistro>> Catalogos(CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT o.codigo_titulo AS CodigoTitulo, t.descripcion_oficial AS Titulo, u.nombre AS Sede,
                g.id_grado AS IdGrado, g.nombre AS Grado
            FROM dbo.oferta_titulo o
            JOIN dbo.titulo t ON t.id_titulo=o.id_titulo
            JOIN dbo.unidad_academica u ON u.codigo_unidad=o.codigo_unidad
            JOIN dbo.grado_academico g ON g.id_grado=t.id_grado
            ORDER BY t.descripcion_oficial, u.nombre, o.codigo_titulo;
            SELECT codigo_pais AS CodigoPais, nombre FROM dbo.pais ORDER BY nombre, codigo_pais;
            """, cancellationToken: ct));
        var ofertas = (await resultado.ReadAsync<OfertaRegistro>()).AsList();
        var paises = (await resultado.ReadAsync<PaisRegistro>()).AsList();
        return Ok(new CatalogosRegistro(ofertas, paises));
    }

    [HttpPost("personas/buscar")]
    [RequestSizeLimit(4096)]
    public async Task<ActionResult<IReadOnlyList<PersonaRegistro>>> Buscar(BusquedaPersona entrada, CancellationToken ct)
    {
        var cedula = ValidarAlta.NormalizarCedula(entrada.Cedula);
        if (cedula is null)
        {
            ModelState.AddModelError("cedula", "Indique una cédula de nueve dígitos.");
            return ValidationProblem(ModelState);
        }

        await using var conexion = await sql.Conectar(ct);
        var personas = await conexion.QueryAsync<PersonaRegistro>(new CommandDefinition("""
            SELECT id_persona AS IdPersona, tipo_identificacion AS TipoIdentificacion,
                CONCAT_WS(N' ', nombre, primer_apellido, NULLIF(segundo_apellido, N'')) AS Nombre
            FROM dbo.persona WHERE numero_identificacion=@cedula
            ORDER BY tipo_identificacion, id_persona;
            """, new { cedula = new DbString { Value = cedula, Length = 64 } }, cancellationToken: ct));
        return Ok(personas.AsList());
    }

    [HttpPost("personas/consultar-cedula")]
    [RequestSizeLimit(4096)]
    public async Task<ActionResult<DatosCedula>> ConsultarCedula(BusquedaPersona entrada,
        [FromServices] ConsultaCedula consulta, CancellationToken ct)
    {
        var cedula = ValidarAlta.NormalizarCedula(entrada.Cedula);
        if (cedula is null)
        {
            ModelState.AddModelError("cedula", "Indique una cédula de nueve dígitos.");
            return ValidationProblem(ModelState);
        }

        try
        {
            var datos = await consulta.BuscarAsync(cedula, ct);
            return datos is null ? NotFound() : Ok(datos);
        }
        catch (ProveedorCedulaNoDisponibleException)
        {
            return Problem(statusCode: 503, title: "La consulta de cédulas no está disponible.");
        }
    }

    public sealed record BusquedaPersona([Required, StringLength(64)] string Cedula);
    public sealed record CatalogosRegistro(IReadOnlyList<OfertaRegistro> Ofertas, IReadOnlyList<PaisRegistro> Paises);
    public sealed record OfertaRegistro(string CodigoTitulo, string Titulo, string Sede, int IdGrado, string Grado);
    public sealed record PaisRegistro(string CodigoPais, string Nombre);
    public sealed record PersonaRegistro(int IdPersona, string TipoIdentificacion, string Nombre);
}
