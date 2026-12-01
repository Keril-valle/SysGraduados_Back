using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SysGraduados_Back.Seguridad;
using SysGraduados_Back.Graduados;

namespace SysGraduados_Back.Controllers;

[ApiController]
[FalloSqlPrivado]
[ErroresEntradaPrivada]
[Route("api/auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AuthController : ControllerBase
{
    [HttpGet("csrf")]
    public IActionResult Csrf([FromServices] IAntiforgery antifalsificacion) =>
        Ok(new { token = antifalsificacion.GetAndStoreTokens(HttpContext).RequestToken });

    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(4096)]
    public async Task<ActionResult<IdentidadAdmin>> Login(Credenciales entrada, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated == true)
            return Problem(statusCode: 409, title: "Cerrá la sesión actual antes de volver a iniciar sesión.");

        var cuentas = HttpContext.RequestServices.GetRequiredService<CuentasAdmin>();
        var ip = HttpContext.Connection.RemoteIpAddress;
        var origen = ip is { IsIPv4MappedToIPv6: true } ? ip.MapToIPv4().ToString() : ip?.ToString() ?? "local";
        var (cuenta, reintentar) = await cuentas.AutenticarAsync(entrada.Usuario, entrada.Contrasena, origen, ct);
        if (reintentar is int espera)
        {
            Response.Headers.RetryAfter = espera.ToString(CultureInfo.InvariantCulture);
            return Problem(statusCode: 429, title: "Demasiados intentos. Intentá más tarde.");
        }
        if (cuenta is null)
            return Problem(statusCode: 401, title: "Usuario o contraseña incorrectos.");

        var identidad = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, cuenta.IdUsuario.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name, cuenta.Usuario),
            new Claim(ClaimTypes.Role, cuenta.Rol)
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        try
        {
            await HttpContext.SignInAsync(new ClaimsPrincipal(identidad));
        }
        catch (CuentaDesactivadaException)
        {
            return Problem(statusCode: 401, title: "Usuario o contraseña incorrectos.");
        }
        return Ok(cuenta);
    }

    [Authorize(Roles = CuentasAdmin.Rol)]
    [HttpGet("sesion")]
    public ActionResult<IdentidadAdmin> Sesion() => Ok(CuentasAdmin.Identidad(User));

    [Authorize(Roles = CuentasAdmin.Rol)]
    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return NoContent();
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Credenciales(string? Usuario, string? Contrasena);
}
