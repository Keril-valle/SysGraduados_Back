using System.Net;
using System.Net.Http.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using SysGraduados_Back.Controllers;
using SysGraduados_Back.Graduados;

namespace SysGraduados_Back.Tests;

public sealed class CatalogosAcademicosTests
{
    [EntornoFact("ETL_TEST_SQL")]
    public async Task AdminCreaYPaginaCatalogosYRegistraConLaNuevaOferta()
    {
        await using var basePrueba = await BaseAltaPruebas.CrearAsync();
        await using var app = basePrueba.Aplicacion();
        using var admin = await BaseAltaPruebas.AdminAsync(app);
        using var visitante = BaseAltaPruebas.Cliente(app);
        await using var db = new SqlConnection(basePrueba.Conexion);
        const string ruta = "/api/admin/catalogos";

        Assert.Equal(HttpStatusCode.Unauthorized, (await visitante.GetAsync(ruta + "/ofertas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitante.PostAsJsonAsync(ruta + "/carreras", new { nombre = "Óptica" })).StatusCode);
        var csrf = admin.DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").Single();
        admin.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(ruta + "/carreras", new { nombre = "Óptica" })).StatusCode);
        admin.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf);

        var altas = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            admin.PostAsJsonAsync(ruta + "/carreras", new { nombre = "Óptica" })));
        Assert.Contains(altas, respuesta => respuesta.StatusCode == HttpStatusCode.Created);
        Assert.Contains(altas, respuesta => respuesta.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync(ruta + "/grados", new { nombre = "Maestría" })).StatusCode);

        var opciones = (await admin.GetFromJsonAsync<OpcionesCatalogo>(ruta + "/opciones"))!;
        var idCarrera = int.Parse(Assert.Single(opciones.Carreras, opcion => opcion.Nombre == "Óptica").Clave);
        var idGrado = int.Parse(Assert.Single(opciones.Grados, opcion => opcion.Nombre == "Maestría").Clave);
        Assert.Equal(2, opciones.Sedes.Count);

        var oferta = new NuevaOferta("000001", "Maestría en Óptica", idCarrera, idGrado, "N");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(ruta + "/ofertas", oferta with { IdGrado = 9999 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(ruta + "/ofertas", oferta with { CodigoTitulo = "000001\n" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync(ruta + "/ofertas", oferta)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(ruta + "/ofertas", oferta with { Titulo = "Distinto" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync(ruta + "/ofertas",
            oferta with { CodigoTitulo = "000002", CodigoUnidad = "L" })).StatusCode);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.titulo WHERE id_carrera = @idCarrera;", new { idCarrera }));
        Assert.Equal(2, await db.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.auditoria_administrativa WHERE operacion = 'crear_oferta' AND codigo_recurso IN ('000001','000002');"));

        await db.ExecuteAsync("""
            INSERT dbo.carrera(nombre)
            SELECT CONCAT(N'Carrera de control ', n)
            FROM (VALUES (1),(2),(3),(4),(5),(6),(7),(8),(9),(10)) numeros(n);
            """);
        var primera = (await admin.GetFromJsonAsync<PaginaCatalogo>(ruta + "/carreras"))!;
        var segunda = (await admin.GetFromJsonAsync<PaginaCatalogo>(ruta + "/carreras?pagina=2"))!;
        Assert.Equal(12, primera.Total);
        Assert.Equal(10, primera.Filas.Count);
        Assert.Equal(2, segunda.Filas.Count);
        Assert.DoesNotContain(segunda.Filas, fila => primera.Filas.Any(item => item.Clave == fila.Clave));
        var filtradas = (await admin.GetFromJsonAsync<PaginaCatalogo>(ruta + "/ofertas?buscar=optica"))!;
        Assert.Equal(2, filtradas.Total);
        Assert.Contains(filtradas.Filas, fila => fila.Clave == "000001" && fila.Grado == "Maestría" && fila.Sede == "Nicoya");

        var registro = (await admin.GetFromJsonAsync<RegistroAdminController.CatalogosRegistro>(ruta + "/registro"))!;
        Assert.Contains(registro.Ofertas, fila => fila.CodigoTitulo == "000001" && fila.IdGrado == idGrado && fila.Grado == "Maestría");
        var alta = await RegistroManualTests.CrearAsync(admin, RegistroManualTests.Nueva("000000001", [new("000001", "2024-04-05")]));
        Assert.Single(alta.IdsTitulaciones);
    }
}
