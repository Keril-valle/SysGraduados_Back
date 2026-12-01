using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Dapper;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using SysGraduados_Back.Graduados;
using Xunit.Abstractions;

namespace SysGraduados_Back.Tests;

public sealed class MedicionAltaTests(ITestOutputHelper salida)
{
    private const int Calentamiento = 10;
    private const int Muestras = 100;

    [EntornoFact("ALTA_MEDIR")]
    public async Task MideAltaHttpYCompruebaPersistencia()
    {
        await using var datos = await BaseAltaPruebas.CrearAsync();
        using var db = new SqlConnection(datos.Conexion);
        await SembrarAsync(db);
        using var clave = RSA.Create(2048);
        var solicitud = new CertificateRequest("CN=localhost", clave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        solicitud.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        using var emitido = solicitud.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        using var certificado = X509CertificateLoader.LoadPkcs12(emitido.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.UserKeySet);
        await using var app = datos.Aplicacion(certificado);
        var servidor = app.Services.GetRequiredService<IServer>();
        var direccion = Assert.Single(servidor.Features.Get<IServerAddressesFeature>()!.Addresses);
        HttpClient Cliente() => new(new HttpClientHandler { AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, certificadoRemoto, _, _) => certificadoRemoto?.Thumbprint == certificado.Thumbprint })
            { BaseAddress = new Uri(direccion) };
        using var cliente = Cliente();
        using var clienteLogin = Cliente();
        await BaseAltaPruebas.AprovisionarAsync(app);
        await BaseAltaPruebas.EntrarAsync(cliente);
        var motor = await db.ExecuteScalarAsync<string>("SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ProductVersion'))");
        salida.WriteLine($"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC | {RuntimeInformation.OSDescription} | {RuntimeInformation.FrameworkDescription} | {Environment.ProcessorCount} CPU lógicas | SQL {motor}");
        salida.WriteLine("Kestrel local | 4420 personas | 5986 titulaciones | 10 calentamientos + 100 mediciones por escenario");
        salida.WriteLine("Escenario | C | p50 ms | p95 ms | Máx. ms | req/s | 201 | 409 | Otros");
        Assert.NotEqual(80, cliente.BaseAddress!.Port);
        await MedirLoginYEdicionAsync(cliente, clienteLogin);

        foreach (var concurrencia in new[] { 1, 8 })
        {
            int serie = concurrencia == 1 ? 0 : 1;
            await MedirAsync(cliente, "Persona nueva + 1", concurrencia, HttpStatusCode.Created, i =>
                RegistroManualTests.Nueva(Cedula(serie, i), [new("T2", "2024-01-01")]), 250);
            await MedirAsync(cliente, "Persona existente + 1", concurrencia, HttpStatusCode.Created, i =>
                new(null, serie * 110 + i + 1, [new("T2", "2024-01-01")]), 250);
            await MedirAsync(cliente, "Persona nueva + 20", concurrencia, HttpStatusCode.Created, i =>
                RegistroManualTests.Nueva(Cedula(serie + 2, i), Enumerable.Range(1, 20)
                    .Select(dia => new TitulacionNueva("T2", $"2024-02-{dia:00}")).ToArray()), 500);
            await MedirAsync(cliente, "Titulación duplicada", concurrencia, HttpStatusCode.Conflict, i =>
                new(null, i + 1, [new("T1", "2020-01-01")]));
        }

        var competencia = RegistroManualTests.Nueva("299999999", [new("T2", "2024-02-29")]);
        var estados = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var respuesta = await cliente.PostAsJsonAsync(RegistroManualTests.Ruta, competencia);
            await respuesta.Content.LoadIntoBufferAsync();
            return respuesta.StatusCode;
        }));
        Assert.Equal(1, estados.Count(x => x == HttpStatusCode.Created));
        Assert.Equal(7, estados.Count(x => x == HttpStatusCode.Conflict));
        var personas = await RegistroManualTests.CantidadAsync(db, "persona");
        var eventos = await RegistroManualTests.CantidadAsync(db, "titulacion");
        Assert.Equal(4420 + 2 * (Calentamiento + Muestras) * 2 + 1, personas);
        Assert.Equal(5986 + 22 * (Calentamiento + Muestras) * 2 + 1, eventos);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM (
                SELECT id_persona,codigo_titulo,fecha_juramentacion FROM dbo.titulacion
                GROUP BY id_persona,codigo_titulo,fecha_juramentacion HAVING COUNT(*) > 1
            ) d
            """));
        Assert.Equal(2 * (Calentamiento + Muestras) * 2 + 1, await RegistroManualTests.CantidadAsync(db, "persona_telefono"));
        salida.WriteLine($"Carrera dirigida: 1 alta y 7 conflictos. Persistencia verificada: {personas} personas y {eventos} titulaciones.");
    }

    private async Task MedirLoginYEdicionAsync(HttpClient admin, HttpClient login)
    {
        const string ruta = "/api/admin/personas/1";
        const int muestras = 30;
        var tiemposLogin = new List<double>();
        var tiemposSesion = new List<double>();
        var tiemposEdicion = new List<double>();
        for (int i = -Calentamiento; i < muestras; i++)
        {
            login.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
            login.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await BaseAltaPruebas.CsrfAsync(login));
            var inicio = Stopwatch.GetTimestamp();
            using var acceso = await login.PostAsJsonAsync("/api/auth/login", new
            {
                usuario = BaseAltaPruebas.Usuario,
                contrasena = BaseAltaPruebas.Contrasena
            });
            var duracionLogin = Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
            Assert.Equal(HttpStatusCode.OK, acceso.StatusCode);
            login.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
            login.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await BaseAltaPruebas.CsrfAsync(login));
            using var salidaLogin = await login.PostAsync("/api/auth/logout", null);
            Assert.Equal(HttpStatusCode.NoContent, salidaLogin.StatusCode);

            inicio = Stopwatch.GetTimestamp();
            using var sesion = await admin.GetAsync("/api/auth/sesion");
            var duracionSesion = Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
            Assert.Equal(HttpStatusCode.OK, sesion.StatusCode);

            using var recurso = await admin.GetAsync(ruta);
            using var editar = new HttpRequestMessage(HttpMethod.Put, ruta)
            {
                Content = JsonContent.Create(new PersonaEditada("100000001", i % 2 == 0 ? "Persona" : "Ana", "Sintética",
                    null, null, [], null, null, null))
            };
            editar.Headers.IfMatch.Add(recurso.Headers.ETag!);
            inicio = Stopwatch.GetTimestamp();
            using var editada = await admin.SendAsync(editar);
            var duracionEdicion = Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
            Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
            if (i >= 0)
            {
                tiemposLogin.Add(duracionLogin);
                tiemposSesion.Add(duracionSesion);
                tiemposEdicion.Add(duracionEdicion);
            }
        }

        foreach (var (nombre, tiempos) in new[] { ("Login", tiemposLogin), ("Consulta de sesión", tiemposSesion),
                     ("Edición de persona", tiemposEdicion) })
        {
            var ordenados = tiempos.Order().ToArray();
            salida.WriteLine(FormattableString.Invariant(
                $"{nombre} | n={muestras} | p50={(ordenados[14] + ordenados[15]) / 2:F2} ms | p95={ordenados[28]:F2} ms"));
        }
    }

    private async Task MedirAsync(HttpClient cliente, string nombre, int concurrencia, HttpStatusCode esperado,
        Func<int, AltaGraduados> entrada, int? limiteMs = null)
    {
        async Task<(HttpStatusCode Codigo, double Ms)> EnviarAsync(int indice)
        {
            var cuerpo = entrada(indice);
            var inicio = Stopwatch.GetTimestamp();
            using var respuesta = await cliente.PostAsJsonAsync(RegistroManualTests.Ruta, cuerpo);
            var ms = Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
            if (respuesta.StatusCode == HttpStatusCode.Created)
            {
                var alta = await respuesta.Content.ReadFromJsonAsync<AltaConfirmada>();
                Assert.Equal(cuerpo.Titulaciones!.Length, alta!.IdsTitulaciones.Length);
            }
            return (respuesta.StatusCode, ms);
        }

        for (int i = 0; i < Calentamiento; i++)
            Assert.Equal(esperado, (await EnviarAsync(i)).Codigo);

        var resultados = new (HttpStatusCode Codigo, double Ms)[Muestras];
        var inicio = Stopwatch.GetTimestamp();
        await Parallel.ForEachAsync(Enumerable.Range(0, resultados.Length),
            new ParallelOptions { MaxDegreeOfParallelism = concurrencia },
            async (i, _) => resultados[i] = await EnviarAsync(i + Calentamiento));
        var total = Stopwatch.GetElapsedTime(inicio);
        var medidas = resultados.Select(x => x.Ms).Order().ToArray();
        var p50 = (medidas[49] + medidas[50]) / 2;
        var p95 = medidas[94];
        var exitos = resultados.Count(x => x.Codigo == HttpStatusCode.Created);
        var conflictos = resultados.Count(x => x.Codigo == HttpStatusCode.Conflict);
        var otros = resultados.Length - exitos - conflictos;
        salida.WriteLine(FormattableString.Invariant(
            $"{nombre} | {concurrencia} | {p50:F2} | {p95:F2} | {medidas[^1]:F2} | {resultados.Length / total.TotalSeconds:F1} | {exitos} | {conflictos} | {otros}"));
        Assert.All(resultados, resultado => Assert.Equal(esperado, resultado.Codigo));
        if (concurrencia == 1 && limiteMs is int limite)
            Assert.InRange(p95, 0, limite);
    }

    private static string Cedula(int serie, int i) => (200000000 + serie * 1000 + i).ToString(CultureInfo.InvariantCulture);

    private static Task SembrarAsync(SqlConnection db) => db.ExecuteAsync("""
        WITH numeros AS (
            SELECT TOP (4420) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
            FROM sys.all_objects a CROSS JOIN sys.all_objects b
        )
        INSERT dbo.persona (tipo_identificacion,numero_identificacion,nombre,primer_apellido)
        SELECT N'CR',CONVERT(nvarchar(9), 100000000 + n),N'Persona',N'Sintética'
        FROM numeros ORDER BY n;

        DECLARE @vigente int = (SELECT id_estado FROM dbo.estado_titulacion WHERE nombre=N'VIGENTE');
        INSERT dbo.titulacion(id_persona,codigo_titulo,id_estado,fecha_juramentacion,origen_registro)
        SELECT id_persona,N'T1',@vigente,DATEFROMPARTS(2020,1,1),N'prueba' FROM dbo.persona;
        INSERT dbo.titulacion(id_persona,codigo_titulo,id_estado,fecha_juramentacion,origen_registro)
        SELECT TOP (1566) id_persona,N'T2',@vigente,DATEFROMPARTS(2021,1,1),N'prueba'
        FROM dbo.persona ORDER BY id_persona;
        """);
}
