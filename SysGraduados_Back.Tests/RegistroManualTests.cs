using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SysGraduados_Back.Controllers;
using SysGraduados_Back.Estadisticas;
using SysGraduados_Back.Graduados;
using SysGraduados_Back.Importaciones;

namespace SysGraduados_Back.Tests;

public sealed class RegistroManualTests
{
    internal const string Ruta = "/api/graduados";

    [EntornoFact("ETL_TEST_SQL")]
    public async Task BusquedaPaginaPersonasSinSepararSusTitulaciones()
    {
        await using var datos = await BaseAltaPruebas.CrearAsync();
        await using var app = datos.Aplicacion();
        using var publico = BaseAltaPruebas.Cliente(app);
        await using var db = new SqlConnection(datos.Conexion);
        await db.ExecuteAsync("""
            WITH numeros AS (
                SELECT 1 AS numero
                UNION ALL SELECT numero + 1 FROM numeros WHERE numero < 6
            )
            INSERT dbo.persona(tipo_identificacion, numero_identificacion, nombre, primer_apellido)
            SELECT N'CR', CONVERT(nvarchar(2), numero), N'Consulta', CONCAT(N'Paginada ', 100 + numero)
            FROM numeros;

            INSERT dbo.titulacion(id_persona, codigo_titulo, id_estado, fecha_juramentacion, origen_registro)
            SELECT p.id_persona, o.codigo_titulo, e.id_estado, '20240101', N'prueba'
            FROM dbo.persona p CROSS JOIN dbo.estado_titulacion e CROSS JOIN dbo.oferta_titulo o
            WHERE e.nombre = N'VIGENTE' AND p.numero_identificacion <> N'1';
            """);

        const string buscar = Ruta + "/buscar";
        using var primera = await publico.PostAsJsonAsync(buscar, new { tipo = "nombre", consulta = "Consulta" });
        using var segunda = await publico.PostAsJsonAsync(buscar, new { tipo = "nombre", consulta = "Consulta", pagina = 2 });
        using var invalida = await publico.PostAsJsonAsync(buscar, new { tipo = "nombre", consulta = "Consulta", pagina = 0 });
        primera.EnsureSuccessStatusCode();
        segunda.EnsureSuccessStatusCode();
        var inicial = (await primera.Content.ReadFromJsonAsync<GraduadosController.ResultadoBusqueda>())!;
        var final = (await segunda.Content.ReadFromJsonAsync<GraduadosController.ResultadoBusqueda>())!;
        Assert.Equal(Enumerable.Range(102, 4).Select(n => $"Consulta Paginada {n}"), inicial.Personas.Select(p => p.Nombre));
        Assert.Equal("Consulta Paginada 106", Assert.Single(final.Personas).Nombre);
        Assert.All(inicial.Personas.Concat(final.Personas), p => Assert.Equal(2, p.Titulaciones.Length));
        Assert.True(inicial.HayMas);
        Assert.False(final.HayMas);
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
    }

    [EntornoFact("ETL_TEST_SQL")]
    public async Task AltaInicialYAnexionAparecenEnBuscadorYEstadisticas()
    {
        await using var datos = await BaseAltaPruebas.CrearAsync();
        await using var app = datos.Aplicacion();
        using var operador = await BaseAltaPruebas.AdminAsync(app);
        using var publico = BaseAltaPruebas.Cliente(app);
        using var db = new SqlConnection(datos.Conexion);
        var entrada = new AltaGraduados(new("0-0123-4567", "María José", "D’Ávila",
            CorreoElectronico: "persona@example.test", Telefonos: ["88-88-1111", "88881111"], CodigoPais: "CR"), null,
            [new("T2", "2024-02-29"), new("T1", "2024-02-28")]);
        var alta = await CrearAsync(operador, entrada);
        Assert.True(alta.PersonaCreada);
        Assert.Equal(2, alta.IdsTitulaciones.Length);
        Assert.Equal(["T2", "T1"], (await db.QueryAsync<string>("SELECT codigo_titulo FROM dbo.titulacion ORDER BY id_titulacion")).ToArray());
        Assert.Equal(alta.IdsTitulaciones, await db.QueryAsync<int>("SELECT id_titulacion FROM dbo.titulacion ORDER BY id_titulacion"));
        Assert.Equal(["manual", "manual"], await db.QueryAsync<string>("SELECT origen_registro FROM dbo.titulacion ORDER BY id_titulacion"));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.registro_origen"));
        Assert.Equal("88881111", await db.ExecuteScalarAsync<string>("SELECT numero FROM dbo.persona_telefono"));
        Assert.Equal(new DateTime(2024, 2, 29), await db.ExecuteScalarAsync<DateTime>(
            "SELECT fecha_juramentacion FROM dbo.titulacion WHERE codigo_titulo=N'T2'"));

        using var busqueda = await publico.PostAsJsonAsync(Ruta + "/buscar", new { tipo = "cedula", consulta = "001234567" });
        var persona = Assert.Single((await busqueda.Content.ReadFromJsonAsync<GraduadosController.ResultadoBusqueda>())!.Personas);
        Assert.Equal("María José D’Ávila", persona.Nombre);
        Assert.Equal(["Liberia", "Nicoya"], persona.Titulaciones.Select(t => t.Sede));
        Assert.Equal(new DateOnly(2024, 2, 29), persona.Titulaciones[0].FechaJuramentacion);
        await VerificarResumenAsync(publico, 2, 1);

        var historica = await ImportarAsync(datos, "001234568", "T1", new(2024, 3, 1));
        Assert.Equal(1, historica.nuevas);
        var idHistorica = await db.ExecuteScalarAsync<int>("SELECT id_persona FROM dbo.persona WHERE numero_identificacion=N'001234568'");
        var anexo = await CrearAsync(operador, new(null, idHistorica, [new("T2", "2024-03-01")]));
        Assert.False(anexo.PersonaCreada);
        Assert.Equal(idHistorica, anexo.IdPersona);
        Assert.Equal("Ana|Histórica|historia@example.test|1234",
            await db.ExecuteScalarAsync<string>("""
                SELECT CONCAT(p.nombre,N'|',p.primer_apellido,N'|',p.correo_electronico,N'|',t.numero)
                FROM dbo.persona p JOIN dbo.persona_telefono t ON p.id_persona=t.id_persona WHERE p.id_persona=@idHistorica
                """, new { idHistorica }));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.registro_origen"));
        await VerificarResumenAsync(publico, 4, 2);
    }

    [EntornoFact("ETL_TEST_SQL")]
    public async Task FallosSeComunicanSinGuardarNiExponerValores()
    {
        await using var datos = await BaseAltaPruebas.CrearAsync();
        using var logs = new Logs();
        await using var app = datos.Aplicacion(logs: logs);
        using var operador = await BaseAltaPruebas.AdminAsync(app);
        using var anonimo = BaseAltaPruebas.Cliente(app);
        using var revisor = BaseAltaPruebas.Cliente(app, BaseAltaPruebas.TokenRevisor);
        using var tokenAntiguo = BaseAltaPruebas.Cliente(app, BaseAltaPruebas.Token);
        using var invalido = BaseAltaPruebas.Cliente(app, "credencial-invalida-fixture");
        using var db = new SqlConnection(datos.Conexion);
        var nueva = Nueva("987654323", [new("T1", "2024-02-29")]);

        foreach (var cliente in new[] { anonimo, revisor, tokenAntiguo, invalido })
            await EstadoAsync(cliente, nueva, HttpStatusCode.Unauthorized);
        using var sinPermiso = await anonimo.PostAsync(Ruta, new StringContent("{", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, sinPermiso.StatusCode);
        await EstadoAsync(operador, new(null, 9, [new("T1", "2024-02-29")]), HttpStatusCode.NotFound);
        await CampoAsync(operador, nueva with { Persona = nueva.Persona! with { CodigoPais = "ausente" } }, "persona.codigoPais");
        await CampoAsync(operador, nueva with { Persona = nueva.Persona! with { Telefonos = ["abc"] } }, "persona.telefonos[0]");
        await CampoAsync(operador, nueva with { Persona = nueva.Persona! with { Nombre = "<marca-inerte>" } }, "persona.nombre");
        await CampoAsync(operador, nueva with { Titulaciones = [new("T1", "2024-02-29"), new("ausente", "2024-02-29")] }, "titulaciones[1].codigoTitulo");
        await CampoAsync(operador, nueva with { Titulaciones = [new("T1", "2024-02-29"), new("t1", "2024-02-29")] }, "titulaciones[1]");
        foreach (var cuerpo in new[]
        {
            "",
            """{"idPersona":"dato-privado-fixture","titulaciones":[]}""",
            """{"idPersona":1,"titulaciones":[{"idEstado":"dato-privado-fixture"}]}""",
            """{"idPersona":1,"titulaciones":[{"origenRegistro":"dato-privado-fixture"}]}""",
            """{"idPersona":1,"dato-privado-fixture":true}""",
            """{"persona":{"nombre":"dato-privado-fixture"},"titulaciones":["""
        })
        {
            using var contenido = new StringContent(cuerpo, Encoding.UTF8, "application/json");
            using var respuesta = await operador.PostAsync(Ruta, contenido);
            var json = await respuesta.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
            Assert.DoesNotContain("dato-privado-fixture", json);
            Assert.Contains("errors", json);
            Assert.Contains("Revise los datos del alta.", json);
        }

        await db.ExecuteAsync("DELETE dbo.estado_titulacion WHERE nombre=N'VIGENTE'");
        await EstadoAsync(operador, nueva, HttpStatusCode.ServiceUnavailable);
        Assert.Equal(0, await CantidadAsync(db, "persona"));
        Assert.Equal(0, await CantidadAsync(db, "titulacion"));
        await db.ExecuteAsync("INSERT dbo.estado_titulacion (nombre) VALUES(N'VIGENTE')");

        await db.ExecuteAsync("""
            CREATE TRIGGER dbo.fallo_manual_prueba ON dbo.titulacion AFTER INSERT AS
            IF EXISTS (SELECT 1 FROM inserted WHERE codigo_titulo=N'T2')
                THROW 51100, 'detalle-sql-del-fixture', 1;
            """);
        var conFallo = nueva with { Titulaciones = [new("T1", "2024-02-29"), new("T2", "2024-02-29")] };
        using var respuestaSql = await operador.PostAsJsonAsync(Ruta, conFallo);
        Assert.Equal(HttpStatusCode.InternalServerError, respuestaSql.StatusCode);
        Assert.DoesNotContain("detalle-sql-del-fixture", await respuestaSql.Content.ReadAsStringAsync());
        Assert.Equal(0, await CantidadAsync(db, "persona"));
        Assert.Equal(0, await CantidadAsync(db, "persona_telefono"));
        Assert.Equal(0, await CantidadAsync(db, "titulacion"));

        Assert.Contains(logs.Mensajes, mensaje => mensaje.Contains("Fallo SQL en alta manual", StringComparison.Ordinal));
        foreach (var secreto in new[] { "dato-privado-fixture", "987654323", "detalle-sql-del-fixture",
            BaseAltaPruebas.Token, BaseAltaPruebas.TokenRevisor, BaseAltaPruebas.Contrasena, "credencial-invalida-fixture", "<marca-inerte>" })
            Assert.DoesNotContain(logs.Mensajes, mensaje => mensaje.Contains(secreto, StringComparison.Ordinal));

        using var openApi = await anonimo.GetAsync("/openapi/v1.json");
        var documento = await openApi.Content.ReadFromJsonAsync<JsonElement>();
        var registro = documento.GetProperty("paths").GetProperty(Ruta).GetProperty("post");
        Assert.True(registro.TryGetProperty("requestBody", out _));
        Assert.True(registro.GetProperty("responses").TryGetProperty("201", out _));
    }

    [EntornoFact("ETL_TEST_SQL")]
    public async Task ConcurrentesYReenviosRespetanIdentidadYFlujoDelExcel()
    {
        await using var datos = await BaseAltaPruebas.CrearAsync();
        await using var app = datos.Aplicacion();
        using var operador = await BaseAltaPruebas.AdminAsync(app);
        using var db = new SqlConnection(datos.Conexion);
        var entrada = Nueva("987654300", [new("T1", "2024-02-29")]);
        var carrera = await Task.WhenAll(operador.PostAsJsonAsync(Ruta, entrada), operador.PostAsJsonAsync(Ruta, entrada));
        Array.Sort(carrera, (a, b) => a.StatusCode.CompareTo(b.StatusCode));
        using var creada = carrera[0];
        using var duplicada = carrera[1];
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var alta = (await creada.Content.ReadFromJsonAsync<AltaConfirmada>())!;
        await ConflictoAsync(duplicada, "persona_existente", alta.IdPersona);
        using var mismoDocumento = await operador.PostAsJsonAsync(Ruta, entrada with { Persona = entrada.Persona! with { Nombre = "Otro" } });
        await ConflictoAsync(mismoDocumento, "persona_existente", alta.IdPersona);

        var posteriores = await Task.WhenAll(
            CrearAsync(operador, new(null, alta.IdPersona, [new("T1", "2024-03-01")])),
            CrearAsync(operador, new(null, alta.IdPersona, [new("T2", "2024-03-01")])));
        Assert.Equal(2, posteriores.SelectMany(x => x.IdsTitulaciones).Distinct().Count());
        await db.ExecuteAsync("""
            UPDATE dbo.titulacion SET id_estado=(SELECT id_estado FROM dbo.estado_titulacion WHERE nombre=N'ANULADO')
            WHERE id_titulacion=@id
            """, new { id = alta.IdsTitulaciones[0] });
        using var yaExiste = await operador.PostAsJsonAsync(Ruta, new AltaGraduados(null, alta.IdPersona,
            [new("T2", "2024-02-29"), new("T1", "2024-02-29")]));
        await ConflictoAsync(yaExiste, "titulacion_existente");
        Assert.Equal(3, await CantidadAsync(db, "titulacion"));

        var manualPrimero = await ImportarAsync(datos, "987654300", "T1", new(2024, 3, 1));
        Assert.Equal(1, manualPrimero.pendientes);
        Assert.Equal(1, await CantidadAsync(db, "revision_duplicado"));

        var excelPrimero = await ImportarAsync(datos, "987654301", "T1", new(2024, 3, 1));
        Assert.Equal(1, excelPrimero.nuevas);
        var idExcel = await db.ExecuteScalarAsync<int>("SELECT id_persona FROM dbo.persona WHERE numero_identificacion=N'987654301'");
        using var historica = await operador.PostAsJsonAsync(Ruta, new AltaGraduados(null, idExcel, [new("T1", "2024-03-01")]));
        await ConflictoAsync(historica, "titulacion_existente");

        var excel = ImportarAsync(datos, "987654302", "T1", new(2024, 3, 1));
        var manual = operador.PostAsJsonAsync(Ruta, Nueva("987654302", [new("T1", "2024-03-01")]));
        await Task.WhenAll(excel, manual);
        using var respuesta = await manual;
        var lote = await excel;
        if (respuesta.StatusCode == HttpStatusCode.Created)
            Assert.Equal(1, lote.pendientes);
        else
        {
            await ConflictoAsync(respuesta, "persona_existente");
            Assert.Equal(1, lote.nuevas);
        }
        Assert.Equal(3, await CantidadAsync(db, "persona"));
        Assert.Equal(5, await CantidadAsync(db, "titulacion"));
    }

    [EntornoFact("ETL_TEST_SQL")]
    public async Task CancelacionDuranteSegundaInsercionRevierteTodo()
    {
        await using var datos = await BaseAltaPruebas.CrearAsync();
        using var db = new SqlConnection(datos.Conexion);
        await db.ExecuteAsync("""
            CREATE TRIGGER dbo.pausa_manual_prueba ON dbo.titulacion AFTER INSERT AS
            IF EXISTS (SELECT 1 FROM inserted WHERE codigo_titulo=N'T2')
                WAITFOR DELAY '00:00:20';
            """);
        var configuracion = Configuracion(datos);
        var servicio = new RegistrarGraduados(new EtlSql(configuracion), configuracion);
        var alta = ValidarAlta.Validar(Nueva("987654324", [new("T1", "2024-02-29"), new("T2", "2024-02-29")]),
            DateTimeOffset.UtcNow, out _)!;
        using var cancelacion = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var cuenta = new SysGraduados_Back.Seguridad.CuentasAdmin(new EtlSql(configuracion), TimeProvider.System);
        await cuenta.AprovisionarAsync(BaseAltaPruebas.Usuario, BaseAltaPruebas.Contrasena, CancellationToken.None);
        var actor = await db.ExecuteScalarAsync<int>("SELECT id_usuario FROM dbo.usuario_administrativo");
        var registro = servicio.EjecutarAsync(alta, actor, cancelacion.Token);

        using var observacion = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            while (await db.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id=DB_ID() AND wait_type=N'WAITFOR'
                """, cancellationToken: observacion.Token)) == 0)
                await Task.Delay(25, observacion.Token);
        }
        finally
        {
            await cancelacion.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                try { await registro; }
                catch (SqlException) when (cancelacion.IsCancellationRequested)
                { throw new OperationCanceledException(cancelacion.Token); }
            });
        }

        Assert.Equal(0, await CantidadAsync(db, "persona"));
        Assert.Equal(0, await CantidadAsync(db, "persona_telefono"));
        Assert.Equal(0, await CantidadAsync(db, "titulacion"));
    }

    internal static AltaGraduados Nueva(string cedula, TitulacionNueva[] titulos) =>
        new(new(cedula, "Ana", "Ejemplo", Telefonos: ["88881111"]), null, titulos);

    internal static async Task<AltaConfirmada> CrearAsync(HttpClient cliente, AltaGraduados entrada)
    {
        using var respuesta = await cliente.PostAsJsonAsync(Ruta, entrada);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<AltaConfirmada>())!;
    }

    internal static Task<int> CantidadAsync(SqlConnection db, string tabla) =>
        db.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM dbo.{tabla}");

    private static async Task VerificarResumenAsync(HttpClient cliente, long titulaciones, long personas)
    {
        var resumen = await cliente.GetFromJsonAsync<ResumenEstadistico>("/api/estadisticas/resumen");
        Assert.Equal(titulaciones, resumen!.Titulaciones);
        Assert.Equal(personas, resumen.PersonasGraduadas);
    }

    private static async Task CampoAsync(HttpClient cliente, AltaGraduados entrada, string campo)
    {
        using var respuesta = await cliente.PostAsJsonAsync(Ruta, entrada);
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var json = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(campo, out _), json.ToString());
    }

    private static async Task EstadoAsync(HttpClient cliente, AltaGraduados entrada, HttpStatusCode estado)
    {
        using var respuesta = await cliente.PostAsJsonAsync(Ruta, entrada);
        Assert.Equal(estado, respuesta.StatusCode);
    }

    private static async Task ConflictoAsync(HttpResponseMessage respuesta, string codigo, int? id = null)
    {
        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        var json = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(codigo, json.GetProperty("codigo").GetString());
        if (id is not null)
            Assert.Equal(id, json.GetProperty("idPersona").GetInt32());
    }

    private static IConfiguration Configuracion(BaseAltaPruebas datos) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Graduados"] = datos.Conexion,
            ["Etl:TipoIdentificacion"] = "CR"
        }).Build();

    internal static async Task<ResumenLote> ImportarAsync(BaseAltaPruebas datos, string numero, string codigo, DateOnly fecha,
        string telefono = "1234")
    {
        var normalizados = new
        {
            tipo_identificacion = "CR",
            numero_identificacion = numero,
            nombre = "Ana",
            primer_apellido = "Histórica",
            correo_electronico = "historia@example.test",
            fecha_juramentacion = fecha,
            codigo_titulo = codigo,
            codigo_unidad = "N",
            telefonos = new[] { telefono }
        };
        var sql = new EtlSql(Configuracion(datos));
        var hash = Convert.ToHexStringLower(SHA256.HashData(Guid.NewGuid().ToByteArray()));
        var id = await sql.Importar("prueba.xlsx", hash, [new(2, fecha.Year, new(), normalizados, null)],
            CancellationToken.None);
        return (await sql.Resumen(id, CancellationToken.None))!;
    }

    private sealed class Logs : ILoggerProvider
    {
        public ConcurrentQueue<string> Mensajes { get; } = new();
        public void Dispose() { }
        public ILogger CreateLogger(string categoryName) => new Capturador(Mensajes);

        private sealed class Capturador(ConcurrentQueue<string> mensajes) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => mensajes.Enqueue(formatter(state, exception) + exception);
        }
    }
}
