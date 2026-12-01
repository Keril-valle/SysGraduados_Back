using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SysGraduados_Back.Controllers;
using SysGraduados_Back.Estadisticas;
using SysGraduados_Back.Graduados;
using SysGraduados_Back.Seguridad;

namespace SysGraduados_Back.Tests;

public sealed class AccesoAdministrativoTests
{
    [EntornoFact("ETL_TEST_SQL")]
    public async Task AdminConsultaOfertasYEncuentraPersonasSinTitulaciones()
    {
        await using var basePrueba = await BaseAltaPruebas.CrearAsync();
        await using var app = basePrueba.Aplicacion();
        using var admin = await BaseAltaPruebas.AdminAsync(app);
        using var visitante = BaseAltaPruebas.Cliente(app);
        using var db = new SqlConnection(basePrueba.Conexion);
        await db.ExecuteAsync("""
            INSERT dbo.persona(tipo_identificacion,numero_identificacion,nombre,primer_apellido)
            VALUES(N'CR', N'001234567', N'Ana', N'Ejemplo');
            """);
        const string catalogos = "/api/admin/catalogos/registro";
        const string buscar = "/api/admin/personas/buscar";
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitante.GetAsync(catalogos)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitante.PostAsJsonAsync(buscar, new { cedula = "001234567" })).StatusCode);
        var datos = (await admin.GetFromJsonAsync<RegistroAdminController.CatalogosRegistro>(catalogos))!;
        Assert.Contains(datos.Ofertas, oferta => oferta.CodigoTitulo == "T2" && oferta.Sede == "Liberia");
        Assert.Contains(datos.Paises, pais => pais.CodigoPais == "CR");
        using var respuesta = await admin.PostAsJsonAsync(buscar, new { cedula = "0-0123-4567" });
        respuesta.EnsureSuccessStatusCode();
        var persona = Assert.Single((await respuesta.Content.ReadFromJsonAsync<RegistroAdminController.PersonaRegistro[]>())!);
        Assert.Equal("Ana Ejemplo", persona.Nombre);
        var confirmada = await RegistroManualTests.CrearAsync(admin, new(null, persona.IdPersona, [new("T2", "2024-02-29")]));
        Assert.Equal(persona.IdPersona, confirmada.IdPersona);
        Assert.False(confirmada.PersonaCreada);
    }

    [EntornoFact("ETL_TEST_SQL")]
    public async Task MigracionConservaElOrigenYPermiteEditarExpedienteImportado()
    {
        await using var basePrueba = await BaseAltaPruebas.CrearAsync(migrarAcceso: false);
        await RegistroManualTests.ImportarAsync(basePrueba, "001234567", "T1", new(2024, 1, 1));
        await basePrueba.MigrarAccesoAsync();
        await basePrueba.MigrarAccesoAsync();

        await using var app = basePrueba.Aplicacion();
        using var admin = await BaseAltaPruebas.AdminAsync(app);
        using var segundo = await BaseAltaPruebas.AdminAsync(app);
        using var visitante = BaseAltaPruebas.Cliente(app);
        using var db = new SqlConnection(basePrueba.Conexion);

        var idPersona = await db.ExecuteScalarAsync<int>("SELECT id_persona FROM dbo.persona;");
        var idTitulo = await db.ExecuteScalarAsync<int>("SELECT id_titulacion FROM dbo.registro_origen;");
        var filaOriginal = await db.ExecuteScalarAsync<string>("SELECT datos_originales FROM dbo.stg_titulacion;");
        var rutaPersona = $"/api/admin/personas/{idPersona}";
        var rutaTitulo = $"/api/admin/titulaciones/{idTitulo}";
        var vigente = await db.ExecuteScalarAsync<int>("SELECT id_estado FROM dbo.estado_titulacion WHERE nombre=N'VIGENTE';");
        var anulado = await db.ExecuteScalarAsync<int>("SELECT id_estado FROM dbo.estado_titulacion WHERE nombre=N'ANULADO';");

        using var origenPersona = await admin.GetAsync(rutaPersona);
        Assert.Equal(HttpStatusCode.OK, origenPersona.StatusCode);
        var etagPersona = origenPersona.Headers.ETag!.Tag;
        using var origenTitulo = await admin.GetAsync(rutaTitulo);
        Assert.Equal(HttpStatusCode.OK, origenTitulo.StatusCode);
        var etagTitulo = origenTitulo.Headers.ETag!.Tag;

        Assert.Equal(HttpStatusCode.Unauthorized, (await visitante.GetAsync(rutaPersona)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/admin/personas/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/admin/titulaciones/999999")).StatusCode);

        var nueva = await RegistroManualTests.CrearAsync(admin, RegistroManualTests.Nueva("987654321", [new("T1", "2024-02-29")]));
        var anexo = await RegistroManualTests.CrearAsync(admin, new(null, idPersona, [new("T2", "2024-02-29")]));
        Assert.Equal(idPersona, anexo.IdPersona);
        const string cedulaNueva = "0-1234-5678";
        var edicion = new PersonaEditada(cedulaNueva, "Ana María", "Histórica", null, null, ["8888-1111"], null, null, null);

        using var sinVersion = await EnviarAsync(admin, rutaPersona, null, edicion);
        Assert.Equal((HttpStatusCode)428, sinVersion.StatusCode);
        using var campoAjeno = await EnviarAsync(admin, rutaPersona, etagPersona, new { idPersona });
        Assert.Equal(HttpStatusCode.BadRequest, campoAjeno.StatusCode);
        using var cedulaDuplicada = await EnviarAsync(admin, rutaPersona, etagPersona, edicion with { Cedula = "987654321" });
        Assert.Equal(HttpStatusCode.Conflict, cedulaDuplicada.StatusCode);

        await RegistroManualTests.ImportarAsync(basePrueba, "001234567", "T1", new(2024, 2, 1), "88882222");
        using var cambioEtl = await EnviarAsync(admin, rutaPersona, etagPersona, edicion);
        Assert.Equal(HttpStatusCode.PreconditionFailed, cambioEtl.StatusCode);
        using var actual = await admin.GetAsync(rutaPersona);
        etagPersona = actual.Headers.ETag!.Tag;

        await db.ExecuteAsync("""
            CREATE TRIGGER dbo.probar_rollback_edicion ON dbo.persona_telefono AFTER INSERT
            AS
            IF EXISTS(SELECT 1 FROM inserted WHERE numero=N'88881111')
                THROW 51123,'Fallo sintético de edición',1;
            """);
        using var reversion = await EnviarAsync(admin, rutaPersona, etagPersona, edicion);
        Assert.Equal(HttpStatusCode.InternalServerError, reversion.StatusCode);
        Assert.DoesNotContain("Fallo sintético", await reversion.Content.ReadAsStringAsync());
        Assert.Equal("001234567", await db.ExecuteScalarAsync<string>(
            "SELECT numero_identificacion FROM dbo.persona WHERE id_persona=@idPersona;", new { idPersona }));
        await db.ExecuteAsync("DROP TRIGGER dbo.probar_rollback_edicion;");

        using var personaActualizada = await EnviarAsync(admin, rutaPersona, etagPersona, edicion);
        Assert.Equal(HttpStatusCode.OK, personaActualizada.StatusCode);
        var datos = await personaActualizada.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("012345678", datos.GetProperty("cedula").GetString());
        Assert.Equal("88881111", Assert.Single(datos.GetProperty("telefonos").EnumerateArray()).GetString());
        using var personaObsoleta = await EnviarAsync(segundo, rutaPersona, etagPersona, edicion);
        Assert.Equal(HttpStatusCode.PreconditionFailed, personaObsoleta.StatusCode);

        using var tituloDuplicado = await EnviarAsync(admin, rutaTitulo, etagTitulo, new TitulacionEditada("T2", "2024-02-29", vigente));
        Assert.Equal(HttpStatusCode.Conflict, tituloDuplicado.StatusCode);
        using var tituloActualizado = await EnviarAsync(admin, rutaTitulo, etagTitulo, new TitulacionEditada("T2", "2024-03-01", vigente));
        Assert.Equal(HttpStatusCode.OK, tituloActualizado.StatusCode);
        Assert.Equal(idTitulo, await db.ExecuteScalarAsync<int>("SELECT id_titulacion FROM dbo.registro_origen WHERE id_titulacion=@idTitulo;", new { idTitulo }));
        Assert.Equal(filaOriginal, await db.ExecuteScalarAsync<string>("SELECT TOP(1) datos_originales FROM dbo.stg_titulacion ORDER BY id_staging;"));

        using var buscar = await visitante.PostAsJsonAsync("/api/graduados/buscar", new { tipo = "cedula", consulta = cedulaNueva });
        var resultado = (await buscar.Content.ReadFromJsonAsync<GraduadosController.ResultadoBusqueda>())!;
        Assert.Contains(Assert.Single(resultado.Personas).Titulaciones, t =>
            t.Id == idTitulo && t.Sede == "Liberia" && t.FechaJuramentacion == new DateOnly(2024, 3, 1));
        using var anular = await EnviarAsync(admin, rutaTitulo, tituloActualizado.Headers.ETag!.Tag, new TitulacionEditada("T2", "2024-03-01", anulado));
        Assert.Equal(HttpStatusCode.OK, anular.StatusCode);
        var titulos = await admin.GetFromJsonAsync<JsonElement>(rutaPersona + "/titulaciones");
        Assert.Contains(titulos.EnumerateArray(), t => t.GetProperty("estado").GetString() == "ANULADO");
        Assert.Equal(new ResumenEstadistico(3, 2),
            await visitante.GetFromJsonAsync<ResumenEstadistico>("/api/estadisticas/resumen"));

        Assert.Equal(6, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.auditoria_administrativa;"));
        Assert.Single(await db.QueryAsync<int>("SELECT DISTINCT id_usuario FROM dbo.auditoria_administrativa;"));
        Assert.True(nueva.PersonaCreada);
        using var salida = await admin.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, salida.StatusCode);
        using var escrituraRechazada = await admin.PostAsJsonAsync(RegistroManualTests.Ruta,
            RegistroManualTests.Nueva("987654322", [new("T1", "2024-02-29")]));
        Assert.Equal(HttpStatusCode.Unauthorized, escrituraRechazada.StatusCode);
    }

    [EntornoFact("ETL_TEST_SQL")]
    public async Task LoginAplicaLimitesCsrfCaducidadYRevocacion()
    {
        await using var basePrueba = await BaseAltaPruebas.CrearAsync();
        var reloj = new RelojPrueba(DateTimeOffset.UtcNow);
        await using var app = basePrueba.Aplicacion(reloj: reloj);
        using var cliente = BaseAltaPruebas.Cliente(app);
        var cuentas = app.Services.GetRequiredService<CuentasAdmin>();
        Assert.True(await cuentas.AprovisionarAsync(BaseAltaPruebas.Usuario, BaseAltaPruebas.Contrasena, default));
        Assert.False(await cuentas.AprovisionarAsync(BaseAltaPruebas.Usuario.ToUpperInvariant(), "otra-clave-fixture-segura", default));
        using var db = new SqlConnection(basePrueba.Conexion);
        var hash = await db.ExecuteScalarAsync<string>("SELECT hash_contrasena FROM dbo.usuario_administrativo;");
        Assert.NotEqual(BaseAltaPruebas.Contrasena, hash);

        using var sinCsrf = await LoginAsync(cliente, BaseAltaPruebas.Usuario, BaseAltaPruebas.Contrasena, null);
        Assert.Equal(HttpStatusCode.BadRequest, sinCsrf.StatusCode);
        var csrf = await BaseAltaPruebas.CsrfAsync(cliente);
        using var desconocido = await LoginAsync(cliente, "inexistente", BaseAltaPruebas.Contrasena, csrf);
        Assert.Equal(HttpStatusCode.Unauthorized, desconocido.StatusCode);
        for (int intento = 0; intento < 5; intento++)
        {
            using var fallo = await LoginAsync(cliente, BaseAltaPruebas.Usuario, "clave-ficticia-incorrecta", csrf);
            Assert.Equal(HttpStatusCode.Unauthorized, fallo.StatusCode);
            Assert.Equal("Usuario o contraseña incorrectos.", (await fallo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        }
        using var bloqueado = await LoginAsync(cliente, BaseAltaPruebas.Usuario, BaseAltaPruebas.Contrasena, csrf);
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueado.StatusCode);
        Assert.NotNull(bloqueado.Headers.RetryAfter);
        reloj.Avanzar(TimeSpan.FromMinutes(16));

        using var login = await LoginAsync(cliente, BaseAltaPruebas.Usuario, BaseAltaPruebas.Contrasena, csrf);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith("__Secure-SysGraduados.Admin=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        var sesion = await cliente.GetFromJsonAsync<IdentidadAdmin>("/api/auth/sesion");
        Assert.Equal("Admin", sesion!.Rol);

        using var relogin = await LoginAsync(cliente, BaseAltaPruebas.Usuario, BaseAltaPruebas.Contrasena,
            await BaseAltaPruebas.CsrfAsync(cliente));
        Assert.Equal(HttpStatusCode.Conflict, relogin.StatusCode);

        using var falloCsrf = await cliente.PostAsJsonAsync(RegistroManualTests.Ruta,
            RegistroManualTests.Nueva("987654321", [new("T1", "2024-01-01")]));
        Assert.Equal(HttpStatusCode.BadRequest, falloCsrf.StatusCode);
        cliente.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await BaseAltaPruebas.CsrfAsync(cliente));
        using var salida = await cliente.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, salida.StatusCode);
        using var repeticion = app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false });
        repeticion.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await repeticion.GetAsync("/api/auth/sesion")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.PostAsJsonAsync(RegistroManualTests.Ruta, new { })).StatusCode);

        await BaseAltaPruebas.EntrarAsync(cliente);
        reloj.Avanzar(TimeSpan.FromHours(9));
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync("/api/auth/sesion")).StatusCode);
        await BaseAltaPruebas.EntrarAsync(cliente);
        Assert.True(await cuentas.DesactivarAsync(BaseAltaPruebas.Usuario, default));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.sesion_administrativa;"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync("/api/auth/sesion")).StatusCode);
        using var desactivado = await LoginAsync(cliente, BaseAltaPruebas.Usuario, BaseAltaPruebas.Contrasena,
            await BaseAltaPruebas.CsrfAsync(cliente));
        Assert.Equal(HttpStatusCode.Unauthorized, desactivado.StatusCode);
    }

    [Fact]
    public async Task UnaIdentidadSinRolAdminNoPuedeConsultarNiEscribir()
    {
        using var app = new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>()
            .WithWebHostBuilder(host => host.ConfigureServices(servicios => servicios.AddAuthentication("prueba")
                .AddScheme<AuthenticationSchemeOptions, SinRol>("prueba", _ => { })));
        using var cliente = BaseAltaPruebas.Cliente(app);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync("/api/admin/personas/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.PostAsJsonAsync(RegistroManualTests.Ruta, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync("/api/importaciones/graduados/1/conciliacion")).StatusCode);
    }

    private static async Task<HttpResponseMessage> EnviarAsync(HttpClient cliente, string ruta, string? etag, object cuerpo)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Put, ruta) { Content = JsonContent.Create(cuerpo) };
        if (etag is not null)
            solicitud.Headers.Add("If-Match", etag);
        return await cliente.SendAsync(solicitud);
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient cliente, string usuario, string contrasena, string? csrf)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { usuario, contrasena }) };
        if (csrf is not null)
            solicitud.Headers.Add("X-CSRF-TOKEN", csrf);
        return await cliente.SendAsync(solicitud);
    }

    private sealed class RelojPrueba(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
        public void Avanzar(TimeSpan periodo) => ahora += periodo;
    }

    private sealed class SinRol(IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var persona = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "identidad-prueba")], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(persona, Scheme.Name)));
        }
    }
}
