using Microsoft.AspNetCore.Mvc;
using SysGraduados_Back.Estadisticas;

namespace SysGraduados_Back.Controllers;

[ApiController]
[Route("api/estadisticas")]
[ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EstadisticasController(ConsultasEstadisticas consultas) : ControllerBase
{
    [HttpGet("comparacion-anual")]
    public async Task<ActionResult<ComparacionAnual>> Comparacion([FromQuery] DateOnly? fechaCorte,
        [FromQuery] DateOnly? fechaInicio, [FromQuery] FiltrosEstadisticas filtros)
    {
        if (fechaCorte is not { Year: >= 2 and <= 9998 } corte || filtros.AnioDesde.HasValue || filtros.AnioHasta.HasValue)
        {
            ModelState.AddModelError(nameof(fechaCorte), "Indique fechaCorte entre los años 2 y 9998 y omita anioDesde y anioHasta.");
            return ValidationProblem(ModelState);
        }
        var inicio = fechaInicio ?? new DateOnly(corte.Year, 1, 1);
        if (inicio.Year != corte.Year || inicio > corte)
        {
            ModelState.AddModelError(nameof(fechaInicio), "El inicio y el corte deben pertenecer al mismo año y el inicio no puede ser posterior al corte.");
            return ValidationProblem(ModelState);
        }

        return Ok(await consultas.Comparar(inicio, corte, filtros));
    }

    [HttpGet("cruces/{cruce}")]
    public async Task<ActionResult<IReadOnlyList<CeldaEstadistica>>> Cruce(string cruce,
        [FromQuery] FiltrosEstadisticas filtros)
    {
        var resultado = await consultas.Cruce(cruce, filtros);
        if (resultado is null)
        {
            ModelState.AddModelError(nameof(cruce), "Use anio-grado, campus-sexo o carrera-campus.");
            return ValidationProblem(ModelState);
        }
        return Ok(resultado);
    }

    [HttpGet("resumen")]
    public async Task<ActionResult<ResumenEstadistico>> Resumen([FromQuery] FiltrosEstadisticas filtros)
    {
        return Ok(await consultas.Resumen(filtros));
    }

    [HttpGet("personas-por-titulaciones")]
    public async Task<ActionResult<IReadOnlyList<GrupoPersonas>>> PersonasPorTitulaciones(
        [FromQuery] FiltrosEstadisticas filtros) =>
        Ok(await consultas.PersonasPorTitulaciones(filtros));

    [HttpGet("distribucion/{dimension}")]
    public async Task<ActionResult<IReadOnlyList<GrupoEstadistico>>> Distribucion(string dimension,
        [FromQuery] FiltrosEstadisticas filtros)
    {
        var resultado = await consultas.Distribucion(dimension, filtros);
        if (resultado is null)
        {
            ModelState.AddModelError(nameof(dimension), "Use anio, campus, grado, carrera, sexo, pais o titulo.");
            return ValidationProblem(ModelState);
        }

        return Ok(resultado);
    }
}
