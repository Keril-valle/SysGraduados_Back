using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SysGraduados_Back.Controllers;
using SysGraduados_Back.Importaciones;
using SysGraduados_Back.Estadisticas;

namespace SysGraduados_Back.Tests;

public sealed class GraduadosEtlTests
{
    private const string Ruta = "/api/importaciones/graduados";

    [Fact]
    public void ExtraeHojaConsolidadaYConservaTexto()
    {
        using var libro = Libro(NuevaFila("T1", "31/01/22"));
        var fila = Assert.Single(ExcelGraduados.Leer(libro, "CR"));
        Assert.Equal(2, fila.numero_fila);
        Assert.Equal("0-0123-4567", fila.datos_originales["CEDULA"]);
        Assert.Null(fila.detalle_incidencias);
        var json = System.Text.Json.JsonSerializer.SerializeToElement(fila.datos_normalizados);
        Assert.Equal("001234567", json.GetProperty("numero_identificacion").GetString());
        Assert.Equal("2022-01-31", json.GetProperty("fecha_juramentacion").GetString());
        Assert.Equal("88881111", Assert.Single(json.GetProperty("telefonos").EnumerateArray()).GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, json.GetProperty("correo_electronico").ValueKind);
    }

    [Fact]
    public void ReportaFechaInvalidaSinPerderLaFila()
    {
        using var libro = Libro(NuevaFila("T1", "31/02/2022"));
        var fila = Assert.Single(ExcelGraduados.Leer(libro, "CR"));
        Assert.Contains(fila.detalle_incidencias!, e => e.campo == "FECHA_JURAMENTACION");
        Assert.Equal("31/02/2022", fila.datos_originales["FECHA_JURAMENTACION"]);
    }

    [Fact]
    public async Task ApiYSqlServerProcesanReintentosEIncidencias()
    {
        var config = Environment.GetEnvironmentVariable("ETL_TEST_SQL");
        var scripts = Environment.GetEnvironmentVariable("ETL_TEST_SCRIPTS")
            ?? throw new InvalidOperationException("Defina ETL_TEST_SCRIPTS con la carpeta database del repo BD.");
        var nombre = $"SysGraduadosEtlTest_{Guid.NewGuid():N}";
        var cnn = new SqlConnectionStringBuilder(config) { InitialCatalog = "master", Pooling = false };
        await using var admin = new SqlConnection(cnn.ConnectionString);
        await admin.OpenAsync();
        try
        {
            var inicial = (await File.ReadAllTextAsync(Path.Combine(scripts, "001_inicial.sql")))
                .Replace("SysGraduados", nombre, StringComparison.Ordinal);
            foreach (var bloque in Regex.Split(inicial, @"(?im)^\s*GO[ \t]*\r?$"))
                if (!string.IsNullOrWhiteSpace(bloque))
                    await Ejecutar(admin, bloque);

            cnn.InitialCatalog = nombre;
            await using var basePrueba = new SqlConnection(cnn.ConnectionString);
            await basePrueba.OpenAsync();
            foreach (var migracion in new[] { "002_integridad_etl.sql", "003_lotes_etl.sql", "004_confirmar_fila_etl.sql", "005_estados_titulacion.sql",
                "006_estadisticas_graduacion.sql", "007_indice_estadisticas.sql", "008_titulo_estadisticas.sql",
                "009_conciliacion_graduados.sql", "010_indice_busqueda_persona.sql", "011_acceso_administrativo.sql" })
                foreach (var bloque in Regex.Split(await File.ReadAllTextAsync(Path.Combine(scripts, migracion)), @"(?im)^\s*GO[ \t]*\r?$"))
                    if (!string.IsNullOrWhiteSpace(bloque))
                        await Ejecutar(basePrueba, bloque);

            await Ejecutar(basePrueba, """
                INSERT dbo.grado_academico(nombre) VALUES(N'Bachillerato');
                INSERT dbo.carrera(nombre) VALUES(N'Carrera sintética');
                INSERT dbo.unidad_academica(codigo_unidad,nombre) VALUES(N'N',N'Nicoya');
                INSERT dbo.titulo(descripcion_oficial,id_grado,id_carrera) VALUES(N'Título de prueba',1,1);
                INSERT dbo.oferta_titulo(codigo_titulo,codigo_unidad,id_titulo) VALUES(N'T1',N'N',1),(N'T2',N'N',1);
                """);

            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
                host.ConfigureAppConfiguration((_, builder) => builder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Graduados"] = cnn.ConnectionString,
                    ["Etl:TipoIdentificacion"] = "CR"
                })));
            using var visitante = BaseAltaPruebas.Cliente(app);
            using var libro = Libro(NuevaFila("T1", "31/01/2022"), NuevaFila("T2", "31/01/2022"),
                NuevaFila("T1", "31/02/2022"), NuevaFila("T1", "31/01/2022"));
            var datos = libro.ToArray();

            Assert.Equal(HttpStatusCode.Unauthorized, (await Cargar(visitante, datos)).StatusCode);
            using var cliente = await BaseAltaPruebas.AdminAsync(app);
            using var archivoSinHoja = new XLWorkbook();
            archivoSinHoja.AddWorksheet("Otra").Cell("A1").Value = "Encabezado";
            using var sinHoja = new MemoryStream();
            archivoSinHoja.SaveAs(sinHoja);
            Assert.Equal(HttpStatusCode.BadRequest, (await Cargar(cliente, sinHoja.ToArray())).StatusCode);

            var respuesta = await Cargar(cliente, datos);
            Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
            var lote = (await respuesta.Content.ReadFromJsonAsync<ResumenLote>())!;
            Assert.Equal((4, 2, 1, 1), (lote.leidas, lote.nuevas, lote.pendientes, lote.rechazadas));
            Assert.Equal(lote, await cliente.GetFromJsonAsync<ResumenLote>($"{Ruta}/{lote.id_lote}"));
            Assert.Equal(lote, await (await Cargar(cliente, datos)).Content.ReadFromJsonAsync<ResumenLote>());

            var exportacion = await cliente.GetByteArrayAsync($"{Ruta}/{lote.id_lote}/incidencias.xlsx");
            using var corregido = new XLWorkbook(new MemoryStream(exportacion));
            corregido.Worksheet(ExcelGraduados.Hoja).Cell("H2").Value = "01/03/2022";
            using var correccion = new MemoryStream();
            corregido.SaveAs(correccion);
            var segundo = (await (await Cargar(cliente, correccion.ToArray())).Content.ReadFromJsonAsync<ResumenLote>())!;
            Assert.Equal(1, segundo.nuevas);
            Assert.NotEqual(lote.id_lote, segundo.id_lote);
            Assert.Equal(1, await Ejecutar(basePrueba, "SELECT COUNT(DISTINCT id_persona) FROM dbo.titulacion"));
            Assert.Equal(3, await Ejecutar(basePrueba, "SELECT COUNT(*) FROM dbo.titulacion"));
            Assert.Equal(3, await Ejecutar(basePrueba, "SELECT COUNT(*) FROM dbo.registro_origen"));
            // Una restricción en el último paso fuerza el rollback de la titulación recién insertada.
            await Ejecutar(basePrueba, """
                ALTER TABLE dbo.registro_origen WITH NOCHECK ADD CONSTRAINT CK_prueba_rollback CHECK (id_titulacion < 0);
                """);
            using var fallo = Libro(NuevaFila("T1", "02/03/2022"));
            var datosFallo = fallo.ToArray();
            using var respuestaFallo = await Cargar(cliente, datosFallo);
            Assert.Equal(HttpStatusCode.InternalServerError, respuestaFallo.StatusCode);
            Assert.Equal(0, await Ejecutar(basePrueba, "SELECT COUNT(*) FROM dbo.titulacion WHERE fecha_juramentacion='20220302'"));
            await Ejecutar(basePrueba, "ALTER TABLE dbo.registro_origen DROP CONSTRAINT CK_prueba_rollback;");
            using var otro = Libro(NuevaFila("T1", "02/03/2022"));
            using var variante = new XLWorkbook(otro);
            variante.Worksheet(ExcelGraduados.Hoja).Cell("S2").Value = "Variante de prueba";
            using var varianteBytes = new MemoryStream();
            variante.SaveAs(varianteBytes);
            var cargas = await Task.WhenAll(Cargar(cliente, datosFallo), Cargar(cliente, datosFallo),
                Cargar(cliente, varianteBytes.ToArray()));
            var lotes = await Task.WhenAll(cargas.Select(r => r.Content.ReadFromJsonAsync<ResumenLote>()));
            Assert.Equal(lotes[0], lotes[1]);
            Assert.NotEqual(lotes[0]!.id_lote, lotes[2]!.id_lote);
            Assert.Equal(1, lotes[0]!.nuevas + lotes[2]!.nuevas);
            Assert.Equal(1, lotes[0]!.pendientes + lotes[2]!.pendientes);

            var candidatas = await cliente.GetFromJsonAsync<System.Text.Json.JsonElement>($"{Ruta}/{lote.id_lote}/filas/5/candidatas");
            var candidata = Assert.Single(candidatas.EnumerateArray()).GetProperty("id_titulacion").GetInt32();
            var revision = await cliente.PostAsJsonAsync($"{Ruta}/{lote.id_lote}/filas/5/revision",
                new { decision = "vincular", justificacion = "Mismo evento", idCandidata = candidata });
            Assert.Equal(HttpStatusCode.OK, revision.StatusCode);
            Assert.Equal(1, (await revision.Content.ReadFromJsonAsync<ResumenLote>())!.vinculadas);
            Assert.Equal(BaseAltaPruebas.Usuario, await Ejecutar(basePrueba, """
                SELECT u.usuario FROM dbo.revision_duplicado r
                JOIN dbo.usuario_administrativo u ON u.id_usuario=r.id_usuario_revisor
                WHERE r.decision=N'vincular'
                """));
            await Ejecutar(basePrueba, """
                INSERT dbo.titulacion(id_persona,codigo_titulo,id_estado,fecha_juramentacion,origen_registro)
                SELECT p.id_persona,N'T1',e.id_estado,'20230101',N'prueba'
                FROM dbo.persona p CROSS JOIN dbo.estado_titulacion e WHERE e.nombre=N'VIGENTE';
                INSERT dbo.titulacion(id_persona,codigo_titulo,id_estado,fecha_juramentacion,origen_registro)
                SELECT p.id_persona,N'T1',e.id_estado,'20221231',N'prueba'
                FROM dbo.persona p CROSS JOIN dbo.estado_titulacion e WHERE e.nombre=N'ANULADO';
                """);
            const string estadisticas = "/api/estadisticas";
            var rutaConciliacion = $"{Ruta}/{lote.id_lote}/conciliacion";
            const string rutaBusqueda = "/api/graduados/buscar";
            var cedula = new { tipo = "cedula", consulta = "0-0123-4567" };
            var respuestaCedula = await visitante.PostAsJsonAsync(rutaBusqueda, cedula);
            respuestaCedula.EnsureSuccessStatusCode();
            var coincidencia = Assert.Single((await respuestaCedula.Content.ReadFromJsonAsync<GraduadosController.ResultadoBusqueda>())!.Personas);
            Assert.Equal("Persona Ejemplo", coincidencia.Nombre);
            Assert.DoesNotContain("001234567", await respuestaCedula.Content.ReadAsStringAsync());
            Assert.Equal(5, coincidencia.Titulaciones.Length);
            Assert.All(coincidencia.Titulaciones, t => Assert.False(string.IsNullOrWhiteSpace(t.Sede)));
            Assert.DoesNotContain(coincidencia.Titulaciones, t => t.FechaJuramentacion == new DateOnly(2022, 12, 31));
            var respuestaNombre = await cliente.PostAsJsonAsync(rutaBusqueda, new { tipo = "nombre", consulta = "Pérsona Ejem" });
            respuestaNombre.EnsureSuccessStatusCode();
            Assert.Equal(coincidencia.Id,
                Assert.Single((await respuestaNombre.Content.ReadFromJsonAsync<GraduadosController.ResultadoBusqueda>())!.Personas).Id);
            Assert.Equal(HttpStatusCode.Unauthorized, (await visitante.GetAsync(rutaConciliacion)).StatusCode);
            var conciliacion = await cliente.GetFromJsonAsync<FilaConciliacion[]>(rutaConciliacion);
            var bachillerato = Assert.Single(conciliacion!, f => f.Anio == 2022 && f.Grado == "Bachillerato");
            Assert.Equal(new FilaConciliacion(2022, "Bachillerato", 4, 1, 2, 324, 320), bachillerato);
            Assert.Contains(new FilaConciliacion(2025, "Maestría", 0, 0, 0, 5, 5), conciliacion!);
            Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync($"{Ruta}/999999/conciliacion")).StatusCode);
            var personas = $"{estadisticas}/personas-por-titulaciones";
            Assert.Equal(new GrupoPersonas(5, 1), Assert.Single((await cliente.GetFromJsonAsync<GrupoPersonas[]>(personas))!));
            Assert.Equal(new GrupoPersonas(1, 1), Assert.Single((await cliente.GetFromJsonAsync<GrupoPersonas[]>(
                $"{personas}?anioDesde=2023"))!));
            Assert.Empty((await cliente.GetFromJsonAsync<GrupoPersonas[]>($"{personas}?codigoUnidad=ausente"))!);
            var resumen = await cliente.GetFromJsonAsync<ResumenEstadistico>($"{estadisticas}/resumen");
            Assert.Equal(new ResumenEstadistico(5, 1), resumen);
            Assert.Equal(resumen!.Titulaciones, await Ejecutar(basePrueba, """
                SELECT COUNT_BIG(*) FROM dbo.titulacion t JOIN dbo.estado_titulacion e ON e.id_estado=t.id_estado
                WHERE e.nombre=N'VIGENTE';
                """));
            Assert.Equal(new ResumenEstadistico(4, 1), await cliente.GetFromJsonAsync<ResumenEstadistico>(
                $"{estadisticas}/resumen?anioDesde=2022&anioHasta=2022&codigoUnidad=N&idGrado=1&idCarrera=1"));
            Assert.Equal(new ResumenEstadistico(0, 0), await cliente.GetFromJsonAsync<ResumenEstadistico>(
                $"{estadisticas}/resumen?codigoUnidad=ausente"));
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync($"{estadisticas}/resumen?anioHasta=9999")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync($"{estadisticas}/resumen?anioDesde=2023&anioHasta=2022")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync($"{estadisticas}/distribucion/no-valida")).StatusCode);
            var ranking = await cliente.GetFromJsonAsync<GrupoEstadistico[]>($"{estadisticas}/distribucion/titulo");
            Assert.Equal(5L, ranking!.Sum(g => g.Titulaciones));
            foreach (var cruce in new[] { "anio-grado", "campus-sexo", "carrera-campus" })
            {
                var celdas = await cliente.GetFromJsonAsync<CeldaEstadistica[]>($"{estadisticas}/cruces/{cruce}");
                Assert.Equal(5L, celdas!.Sum(c => c.Titulaciones));
                foreach (var fila in celdas!.GroupBy(c => c.ClaveFila))
                {
                    var total = fila.Sum(x => x.Titulaciones);
                    Assert.All(fila, c =>
                    {
                        Assert.Equal(total, c.TotalFila);
                        Assert.Equal(decimal.Round(100m * c.Titulaciones / total, 2, MidpointRounding.AwayFromZero), c.PorcentajeFila);
                        Assert.Equal(1L, c.PersonasGraduadas);
                    });
                }
            }
            var comparacion = await cliente.GetFromJsonAsync<ComparacionAnual>($"{estadisticas}/comparacion-anual?fechaCorte=2023-12-31");
            Assert.Equal(1L, comparacion!.Actual.Titulaciones);
            Assert.Equal(4L, comparacion.Anterior.Titulaciones);
            Assert.Equal(-75m, comparacion.CambioTitulaciones.Porcentaje);
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync($"{estadisticas}/comparacion-anual")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync($"{estadisticas}/cruces/invalido")).StatusCode);
            var parcial = await cliente.GetFromJsonAsync<ComparacionAnual>($"{estadisticas}/comparacion-anual?fechaCorte=2023-01-01");
            Assert.Equal(1L, parcial!.Actual.Titulaciones);
            Assert.Equal(0L, parcial.Anterior.Titulaciones);
            Assert.Null(parcial.CambioPersonas.Porcentaje);
            var intervalo = await cliente.GetFromJsonAsync<ComparacionAnual>(
                $"{estadisticas}/comparacion-anual?fechaInicio=2023-02-01&fechaCorte=2023-12-31");
            Assert.Equal(new DateOnly(2023, 2, 1), intervalo!.InicioActual);
            Assert.Equal(new DateOnly(2022, 2, 1), intervalo.InicioAnterior);
            Assert.Equal(0L, intervalo.Actual.Titulaciones);
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync(
                $"{estadisticas}/comparacion-anual?fechaInicio=2022-01-01&fechaCorte=2023-12-31")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync(
                $"{estadisticas}/comparacion-anual?fechaInicio=2023-08-01&fechaCorte=2023-07-31")).StatusCode);
            var bisiesto = await cliente.GetFromJsonAsync<ComparacionAnual>($"{estadisticas}/comparacion-anual?fechaCorte=2024-02-29&codigoUnidad=ausente");
            Assert.Equal(new DateOnly(2023, 2, 28), bisiesto!.CorteAnterior);
            Assert.Equal(0L, bisiesto.Anterior.Titulaciones);
            Assert.Empty((await cliente.GetFromJsonAsync<CeldaEstadistica[]>($"{estadisticas}/cruces/anio-grado?codigoUnidad=ausente"))!);
            Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync($"{estadisticas}/comparacion-anual?fechaCorte=2023-02-01&anioDesde=2022")).StatusCode);
            var anios = await cliente.GetFromJsonAsync<GrupoEstadistico[]>($"{estadisticas}/distribucion/anio");
            Assert.Equal(new[] { "2022", "2023" }, anios!.Select(grupo => grupo.Clave));
            Assert.All(anios!, grupo => Assert.Equal(1, grupo.PersonasGraduadas));
            foreach (var dimension in new[] { "campus", "grado", "carrera", "sexo", "pais" })
            {
                var grupo = Assert.Single((await cliente.GetFromJsonAsync<GrupoEstadistico[]>($"{estadisticas}/distribucion/{dimension}"))!);
                Assert.Equal(5, grupo.Titulaciones);
                Assert.Equal(1, grupo.PersonasGraduadas);
                if (dimension is "pais" or "sexo")
                {
                    Assert.Null(grupo.Clave);
                    Assert.Equal("Sin registrar", grupo.Etiqueta);
                }
            }
            Assert.Empty((await cliente.GetFromJsonAsync<GrupoEstadistico[]>(
                $"{estadisticas}/distribucion/campus?codigoUnidad=ausente"))!);
        }
        finally
        {
            await Ejecutar(admin, $"USE master; IF DB_ID(N'{nombre}') IS NOT NULL DROP DATABASE [{nombre}];");
        }
    }

    [Fact]
    public void LeeElHistoricoCompletoSinPublicarDatosPersonales()
    {
        var ruta = Environment.GetEnvironmentVariable("ETL_TEST_XLSX");
        using var archivo = File.OpenRead(ruta!);
        var filas = ExcelGraduados.Leer(archivo, "CR");
        Assert.Equal(6137, filas.Count);
        Assert.True(filas.Count(fila => fila.detalle_incidencias is null) > 0, "El histórico debe contener filas válidas.");
    }

    private static async Task<HttpResponseMessage> Cargar(HttpClient cliente, byte[] datos)
    {
        using var contenido = new MultipartFormDataContent();
        contenido.Add(new ByteArrayContent(datos), "archivo", "graduados.xlsx");
        return await cliente.PostAsync(Ruta, contenido);
    }

    private static async Task<object?> Ejecutar(SqlConnection conexion, string sentencia)
    {
        await using var comando = new SqlCommand(sentencia, conexion);
        return await comando.ExecuteScalarAsync();
    }

    private static string[] NuevaFila(string titulo, string fecha) =>
    [
        "2022", "0010", "0-0123-4567", "Ejemplo", "", "Persona", "",
        fecha, titulo, "Título", "Bachillerato", "8888-1111", "88881111", "",
        "", "", "", "N", "Nicoya"
    ];

    private static MemoryStream Libro(params string[][] filas)
    {
        using var libro = new XLWorkbook();
        var hoja = libro.AddWorksheet(ExcelGraduados.Hoja);
        for (var i = 0; i < ExcelGraduados.Encabezados.Count; i++)
            hoja.Cell(1, i + 1).Value = ExcelGraduados.Encabezados[i];
        for (var f = 0; f < filas.Length; f++)
            for (var c = 0; c < filas[f].Length; c++)
                hoja.Cell(f + 2, c + 1).Value = filas[f][c];
        libro.AddWorksheet("2022").Cell("A1").Value = "Esta pestaña no forma parte de la carga";
        var stream = new MemoryStream();
        libro.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }
}

internal sealed class EntornoFactAttribute : FactAttribute
{
    public EntornoFactAttribute(string variable)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
            Skip = $"Defina {variable} para ejecutar esta prueba.";
    }
}
