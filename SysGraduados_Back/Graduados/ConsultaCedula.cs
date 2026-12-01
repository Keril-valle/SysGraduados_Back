using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace SysGraduados_Back.Graduados;

public sealed record DatosCedula(string Nombre, string PrimerApellido, string SegundoApellido);

public sealed class ConsultaCedula(HttpClient cliente)
{
    public async Task<DatosCedula?> BuscarAsync(string cedula, CancellationToken ct)
    {
        try
        {
            using var respuesta = await cliente.GetAsync("cedulas/" + cedula, ct);
            if (respuesta.StatusCode == HttpStatusCode.NotFound)
                return null;
            respuesta.EnsureSuccessStatusCode();

            var datos = await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            if (datos.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            if (!datos.TryGetProperty("nombre", out var nombre) || nombre.ValueKind != JsonValueKind.String)
            {
                if (datos.TryGetProperty("resultcount", out var cantidad) &&
                    cantidad.ValueKind == JsonValueKind.Number && cantidad.TryGetInt32(out var total) && total == 0)
                    return null;
                throw new JsonException();
            }

            var partes = nombre.GetString()!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (partes.Length < 2)
                return null;

            var apellidos = partes.Length == 2 ? 1 : 2;
            var inicioApellidos = partes.Length - apellidos;
            var cultura = CultureInfo.GetCultureInfo("es-CR");
            string Formatear(string valor) => valor == valor.ToUpper(cultura)
                ? cultura.TextInfo.ToTitleCase(valor.ToLower(cultura)) : valor;
            return new(Formatear(string.Join(' ', partes.Take(inicioApellidos))), Formatear(partes[inicioApellidos]),
                apellidos == 2 ? Formatear(partes[^1]) : "");
        }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is HttpRequestException or JsonException or OperationCanceledException)
        {
            throw new ProveedorCedulaNoDisponibleException();
        }
    }
}

internal sealed class ProveedorCedulaNoDisponibleException : Exception;
