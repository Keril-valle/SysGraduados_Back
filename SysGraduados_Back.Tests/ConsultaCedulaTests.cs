using System.Net;
using System.Text;
using SysGraduados_Back.Graduados;

namespace SysGraduados_Back.Tests;

public sealed class ConsultaCedulaTests
{
    [Theory]
    [InlineData("MARÍA  JOSÉ MUÑOZ SOLÍS", "María José", "Muñoz", "Solís")]
    [InlineData("JOSÉ SOLÍS", "José", "Solís", "")]
    public async Task SeparaElNombreSugerido(string completo, string nombre, string primero, string segundo)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new { nombre = completo });
        using var cliente = Cliente(HttpStatusCode.OK, json);
        var resultado = await new ConsultaCedula(cliente).BuscarAsync("000000000", default);
        Assert.Equal(new DatosCedula(nombre, primero, segundo), resultado);
    }

    [Fact]
    public async Task DistingueLaAusenciaDeUnFalloDelProveedor()
    {
        using var vacio = Cliente(HttpStatusCode.OK, """{"resultcount":0}""");
        Assert.Null(await new ConsultaCedula(vacio).BuscarAsync("000000000", default));
        using var caido = Cliente(HttpStatusCode.TooManyRequests, "{}");
        await Assert.ThrowsAsync<ProveedorCedulaNoDisponibleException>(
            () => new ConsultaCedula(caido).BuscarAsync("000000000", default));
    }

    private static HttpClient Cliente(HttpStatusCode estado, string cuerpo) =>
        new(new ProveedorPrueba(estado, cuerpo)) { BaseAddress = new Uri("https://ejemplo.test/") };

    private sealed class ProveedorPrueba(HttpStatusCode estado, string cuerpo) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/cedulas/000000000", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(estado)
            {
                Content = new StringContent(cuerpo, Encoding.UTF8, "application/json")
            });
        }
    }
}
