using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Options;
using SysGraduados_Back.Controllers;

namespace SysGraduados_Back.Graduados;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
internal sealed class ErroresEntradaPrivadaAttribute : Attribute, IActionFilter, IOrderedFilter
{
    // Localizar los errores del alta antes de la respuesta automática de ApiController.
    public int Order => -2100;

    public void OnActionExecuting(ActionExecutingContext contexto)
    {
        if (contexto.ModelState.IsValid)
            return;

        var problemas = new Dictionary<string, string[]>();
        foreach (var (campo, estado) in contexto.ModelState)
            if (estado.Errors.Count > 0)
                problemas[campo is "" or "entrada" ? "solicitud" : campo] = ["Revise el formato y los campos admitidos."];
        var detalle = new ValidationProblemDetails(problemas)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Revise los datos del alta."
        };
        contexto.Result = new BadRequestObjectResult(detalle) { ContentTypes = { "application/problem+json" } };
    }

    public void OnActionExecuted(ActionExecutedContext contexto) { }
}

internal sealed partial class EntradaAltaGraduados : TextInputFormatter
{
    public EntradaAltaGraduados()
    {
        SupportedMediaTypes.Add("application/json");
        SupportedEncodings.Add(Encoding.UTF8);
    }

    protected override bool CanReadType(Type type) => type == typeof(AltaGraduados)
        || type == typeof(AuthController.Credenciales)
        || type == typeof(RegistroAdminController.BusquedaPersona)
        || type == typeof(PersonaEditada) || type == typeof(TitulacionEditada)
        || type == typeof(ImportacionesGraduadosController.Revision);

    public override async Task<InputFormatterResult> ReadRequestBodyAsync(InputFormatterContext contexto, Encoding encoding)
    {
        var http = contexto.HttpContext;
        var opciones = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        try
        {
            var entrada = await JsonSerializer.DeserializeAsync(http.Request.Body, contexto.ModelType, opciones, http.RequestAborted);
            if (entrada is not null)
                return await InputFormatterResult.SuccessAsync(entrada);
        }
        catch (JsonException error)
        {
            var campo = error.Path is { } ruta && CampoConocido().IsMatch(ruta) ? ruta[2..] : "solicitud";
            contexto.ModelState.TryAddModelError(campo, "Revise el formato y los campos admitidos.");
            return await InputFormatterResult.FailureAsync();
        }

        contexto.ModelState.TryAddModelError("solicitud", "Indique los datos del alta.");
        return await InputFormatterResult.FailureAsync();
    }

    [GeneratedRegex(@"\A\$\.(?:idPersona|persona(?:\.(?:cedula|nombre|primerApellido|segundoApellido|correoElectronico|telefonos(?:\[[0-9]+\])?|carnet|sexoRegistrado|codigoPais))?|titulaciones(?:\[[0-9]+\](?:\.(?:codigoTitulo|fechaJuramentacion))?)?)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CampoConocido();
}
