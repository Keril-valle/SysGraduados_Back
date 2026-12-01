using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SysGraduados_Back.Graduados;
using SysGraduados_Back.Seguridad;

namespace SysGraduados_Back.Controllers;

[ApiController]
[Authorize(Roles = CuentasAdmin.Rol)]
[AutoValidateAntiforgeryToken]
[ErroresEntradaPrivada]
[FalloSqlPrivado]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/admin/catalogos")]
public sealed class CatalogosAdminController(CatalogosAcademicos catalogos) : ControllerBase
{
    private const string FormatoNombre = @"\A[^<>\p{Cc}]+\z";
    private const string FormatoCodigo = @"\A[A-Za-z0-9][A-Za-z0-9._/-]{0,63}\z";

    [HttpGet("{tipo:regex(^(ofertas|carreras|grados)$)}")]
    public async Task<PaginaCatalogo> Listar(TipoCatalogo tipo, CancellationToken ct,
        [FromQuery, StringLength(256)] string? buscar = null, [FromQuery, Range(1, int.MaxValue)] int pagina = 1) =>
        await catalogos.ListarAsync(tipo, buscar?.Trim() ?? "", pagina, ct);

    [HttpGet("opciones")]
    public Task<OpcionesCatalogo> Opciones(CancellationToken ct) => catalogos.OpcionesAsync(ct);

    [HttpPost("{tipo:regex(^(carreras|grados)$)}")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> CrearNombre(TipoCatalogo tipo, EntradaNombre entrada, CancellationToken ct)
    {
        var resultado = await catalogos.CrearNombreAsync(tipo, entrada.Nombre.Trim(), Actor, ct);
        return resultado == AltaCatalogo.Creada ? StatusCode(201, new { nombre = entrada.Nombre.Trim() }) :
            Problem(statusCode: 409, title: "Ya existe un registro con ese nombre.");
    }

    [HttpPost("ofertas")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> CrearOferta(EntradaOferta entrada, CancellationToken ct)
    {
        var oferta = new NuevaOferta(entrada.CodigoTitulo, entrada.Titulo.Trim(), entrada.IdCarrera, entrada.IdGrado,
            entrada.CodigoUnidad);
        return (await catalogos.CrearOfertaAsync(oferta, Actor, ct)) switch
        {
            AltaCatalogo.Creada => StatusCode(201, new { oferta.CodigoTitulo }),
            AltaCatalogo.Duplicada => Problem(statusCode: 409, title: "Ya existe una oferta con ese código."),
            _ => Problem(statusCode: 400, title: "Revisá la carrera, el grado y la sede seleccionados.")
        };
    }

    private int Actor => CuentasAdmin.Identidad(User).IdUsuario;

    public sealed record EntradaNombre([Required, StringLength(256), RegularExpression(FormatoNombre)] string Nombre);

    public sealed record EntradaOferta(
        [Required, RegularExpression(FormatoCodigo)] string CodigoTitulo,
        [Required, StringLength(256), RegularExpression(FormatoNombre)] string Titulo,
        [Range(1, int.MaxValue)] int IdCarrera,
        [Range(1, int.MaxValue)] int IdGrado,
        [Required, StringLength(64)] string CodigoUnidad);
}
