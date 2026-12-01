using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using SysGraduados_Back.Seguridad;

namespace SysGraduados_Back.Tests;

internal sealed class BaseAltaPruebas : IAsyncDisposable
{
    public const string Token = "operador-fixture-manual";
    public const string TokenRevisor = "revisor-fixture-manual";
    private readonly string nombre = $"SysGraduadosManualTest_{Guid.NewGuid():N}";
    private readonly string admin;

    private BaseAltaPruebas(string servidor)
    {
        var cadena = new SqlConnectionStringBuilder(servidor) { InitialCatalog = "master", Pooling = false };
        admin = cadena.ConnectionString;
        cadena.InitialCatalog = nombre;
        cadena.Pooling = true;
        Conexion = cadena.ConnectionString;
    }

    public string Conexion { get; }

    public static async Task<BaseAltaPruebas> CrearAsync(bool migrarAcceso = true)
    {
        var servidor = Environment.GetEnvironmentVariable("ETL_TEST_SQL")
            ?? throw new InvalidOperationException("Defina ETL_TEST_SQL para SQL Server de pruebas.");
        var scripts = Environment.GetEnvironmentVariable("ETL_TEST_SCRIPTS")
            ?? throw new InvalidOperationException("Defina ETL_TEST_SCRIPTS con la carpeta database.");
        var basePruebas = new BaseAltaPruebas(servidor);
        try
        {
            await using var admin = new SqlConnection(basePruebas.admin);
            await admin.OpenAsync();
            var inicial = await File.ReadAllTextAsync(Path.Combine(scripts, "001_inicial.sql"));
            await EjecutarBloquesAsync(admin, inicial.Replace("SysGraduados", basePruebas.nombre, StringComparison.Ordinal));
            await using var db = new SqlConnection(basePruebas.Conexion);
            await db.OpenAsync();
            foreach (var ruta in Directory.GetFiles(scripts, "*.sql").Order(StringComparer.Ordinal))
                if (Path.GetFileName(ruta) != "001_inicial.sql" &&
                    (migrarAcceso || Path.GetFileName(ruta) is not ("011_acceso_administrativo.sql" or "012_auditoria_catalogos.sql")))
                    await EjecutarBloquesAsync(db, await File.ReadAllTextAsync(ruta));

            await db.ExecuteAsync("""
                INSERT dbo.grado_academico(nombre) VALUES (N'Bachillerato');
                INSERT dbo.carrera(nombre) VALUES (N'Carrera de pruebas');
                INSERT dbo.unidad_academica(codigo_unidad,nombre) VALUES (N'N',N'Nicoya'),(N'L',N'Liberia');
                INSERT dbo.titulo(descripcion_oficial,id_grado,id_carrera) VALUES (N'Título de pruebas',1,1);
                INSERT dbo.oferta_titulo(codigo_titulo,codigo_unidad,id_titulo) VALUES (N'T1',N'N',1),(N'T2',N'L',1);
                INSERT dbo.pais(codigo_pais,nombre) VALUES (N'CR',N'Costa Rica');
                """);
            return basePruebas;
        }
        catch
        {
            await basePruebas.DisposeAsync();
            throw;
        }
    }

    public async Task MigrarAccesoAsync()
    {
        var scripts = Environment.GetEnvironmentVariable("ETL_TEST_SCRIPTS")!;
        await using var db = new SqlConnection(Conexion);
        await db.OpenAsync();
        await EjecutarBloquesAsync(db, await File.ReadAllTextAsync(Path.Combine(scripts, "011_acceso_administrativo.sql")));
        await EjecutarBloquesAsync(db, await File.ReadAllTextAsync(Path.Combine(scripts, "012_auditoria_catalogos.sql")));
    }

    public WebApplicationFactory<Program> Aplicacion(X509Certificate2? certificado = null, ILoggerProvider? logs = null,
        TimeProvider? reloj = null)
    {
        var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment(certificado is null ? "Development" : "Production");
            host.ConfigureAppConfiguration((_, builder) => builder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Graduados"] = Conexion,
                ["Etl:TipoIdentificacion"] = "CR",
                ["Logging:LogLevel:Default"] = logs is null ? "Warning" : "Debug",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = logs is null ? "Error" : "Debug"
            }));
            if (logs is not null)
                host.ConfigureLogging(logging => logging.ClearProviders().AddProvider(logs));
            if (reloj is not null)
                host.ConfigureServices(servicios => servicios.AddSingleton(reloj));
        });
        if (certificado is not null)
            app.UseKestrel(opciones => opciones.Listen(System.Net.IPAddress.Loopback, 0, listener => listener.UseHttps(certificado)));
        return app;
    }

    public static HttpClient Cliente(WebApplicationFactory<Program> app, string? token = null)
    {
        var cliente = app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        if (token is not null)
            cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    public const string Usuario = "admin-fixture";
    public const string Contrasena = "frase-sintetica-fixture-42!";

    public static async Task<HttpClient> AdminAsync(WebApplicationFactory<Program> app)
    {
        await AprovisionarAsync(app);
        var cliente = Cliente(app);
        await EntrarAsync(cliente);
        return cliente;
    }

    public static async Task AprovisionarAsync(WebApplicationFactory<Program> app) =>
        await app.Services.GetRequiredService<CuentasAdmin>().AprovisionarAsync(Usuario, Contrasena, CancellationToken.None);

    public static async Task<string> CsrfAsync(HttpClient cliente) =>
        (await cliente.GetFromJsonAsync<JsonElement>("/api/auth/csrf")).GetProperty("token").GetString()!;

    public static async Task EntrarAsync(HttpClient cliente)
    {
        cliente.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        cliente.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await CsrfAsync(cliente));
        using var respuesta = await cliente.PostAsJsonAsync("/api/auth/login", new { usuario = Usuario, contrasena = Contrasena });
        respuesta.EnsureSuccessStatusCode();
        cliente.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        cliente.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await CsrfAsync(cliente));
    }

    public async ValueTask DisposeAsync()
    {
        using var pool = new SqlConnection(Conexion);
        SqlConnection.ClearPool(pool);
        await using var db = new SqlConnection(admin);
        await db.ExecuteAsync($"IF DB_ID(N'{nombre}') IS NOT NULL DROP DATABASE [{nombre}];");
    }

    private static async Task EjecutarBloquesAsync(SqlConnection db, string sql)
    {
        foreach (var bloque in Regex.Split(sql, @"(?im)^\s*GO[ \t]*\r?$"))
            if (!string.IsNullOrWhiteSpace(bloque))
                await db.ExecuteAsync(bloque);
    }
}
