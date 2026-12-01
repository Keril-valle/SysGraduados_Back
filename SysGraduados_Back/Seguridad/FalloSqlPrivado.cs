using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.SqlClient;

namespace SysGraduados_Back.Seguridad;

[AttributeUsage(AttributeTargets.Class)]
internal sealed class FalloSqlPrivadoAttribute : Attribute, IExceptionFilter
{
    public void OnException(ExceptionContext contexto)
    {
        if (contexto.Exception is not SqlException || contexto.HttpContext.RequestAborted.IsCancellationRequested)
            return;

        var http = contexto.HttpContext;
        http.RequestServices.GetRequiredService<ILogger<FalloSqlPrivadoAttribute>>()
            .LogError("Falló la operación administrativa. Correlación {Correlacion}", http.TraceIdentifier);
        contexto.Result = new ObjectResult(new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "No se pudo completar la operación."
        }) { StatusCode = StatusCodes.Status500InternalServerError, ContentTypes = { "application/problem+json" } };
        contexto.ExceptionHandled = true;
    }
}
