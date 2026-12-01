using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SysGraduados_Back.Graduados;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AltaGraduados(PersonaNueva? Persona, int? IdPersona, TitulacionNueva?[]? Titulaciones);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PersonaNueva(string? Cedula, string? Nombre, string? PrimerApellido,
    string? SegundoApellido = null, string? CorreoElectronico = null, string?[]? Telefonos = null,
    string? Carnet = null, string? SexoRegistrado = null, string? CodigoPais = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TitulacionNueva(string? CodigoTitulo, string? FechaJuramentacion);

public sealed record AltaConfirmada(int IdPersona, bool PersonaCreada, int[] IdsTitulaciones);

internal sealed record EventoNuevo(string Codigo, DateOnly Fecha);

internal sealed record AltaValidada(PersonaNueva? Persona, int? IdPersona, EventoNuevo[] Eventos);

internal sealed record ErrorAlta(int Estado, string Codigo, string Mensaje, string? Campo = null, int? IdPersona = null)
{
    public static ErrorAlta CampoInvalido(string campo, string mensaje) =>
        new(400, "datos_invalidos", mensaje, campo);
}

internal static partial class ValidarAlta
{
    private static readonly TimeZoneInfo CostaRica = TimeZoneInfo.FindSystemTimeZoneById("America/Costa_Rica");

    public static AltaValidada? Validar(AltaGraduados entrada, DateTimeOffset ahora,
        out Dictionary<string, string[]> errores)
    {
        var problemas = new Dictionary<string, string[]>();
        errores = problemas;
        if ((entrada.Persona is null) == (entrada.IdPersona is null) || entrada.IdPersona is <= 0)
            problemas["idPersona"] = ["Indique una persona nueva o un identificador de expediente positivo."];
        var persona = entrada.Persona is { } datos ? ValidarPersona(datos, problemas) : null;

        if (entrada.Titulaciones is not { Length: >= 1 and <= 20 } titulos)
        {
            problemas["titulaciones"] = ["Indique entre una y veinte titulaciones."];
            return null;
        }

        var eventos = new EventoNuevo[titulos.Length];
        for (int i = 0; i < titulos.Length; i++)
        {
            var campo = $"titulaciones[{i}]";
            if (titulos[i] is not { } titulo)
            {
                problemas[campo] = ["Indique los datos de la titulación."];
                continue;
            }

            var codigo = Texto(titulo.CodigoTitulo, $"{campo}.codigoTitulo", 64, problemas);
            if (codigo is null)
                problemas.TryAdd($"{campo}.codigoTitulo", ["Indique el código de oferta."]);
            if (!FechaValida(titulo.FechaJuramentacion, ahora, out var fecha))
                problemas[$"{campo}.fechaJuramentacion"] = ["Indique una fecha válida (AAAA-MM-DD) hasta hoy en Costa Rica."];
            eventos[i] = new(codigo ?? "", fecha);
        }

        return problemas.Count == 0 ? new(persona, entrada.IdPersona, eventos) : null;
    }

    internal static bool FechaValida(string? valor, DateTimeOffset ahora, out DateOnly fecha) =>
        DateOnly.TryParseExact(valor, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out fecha)
        && fecha <= DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ahora, CostaRica).DateTime);

    internal static string? NormalizarCedula(string? cedula)
    {
        if (cedula is null || cedula.Length > 64 ||
            cedula.Any(c => !char.IsAsciiDigit(c) && c is not (' ' or '-')))
            return null;
        var digitos = string.Concat(cedula.Where(char.IsAsciiDigit));
        return digitos.Length == 9 ? digitos : null;
    }

    internal static PersonaNueva ValidarPersona(PersonaNueva datos, Dictionary<string, string[]> problemas,
        PersonaNueva? previa = null, string prefijo = "persona.")
    {
        string Campo(string nombre) => prefijo + nombre;
        var cedula = datos.Cedula;
        if (previa is null || cedula != previa.Cedula)
        {
            cedula = NormalizarCedula(datos.Cedula);
            if (cedula is null)
                problemas[Campo("cedula")] = ["Indique una cédula de nueve dígitos."];
        }

        string? ValidarNombre(string? valor, string? anterior, string campo, bool requerido) =>
            previa is not null && valor == anterior ? valor : Nombre(valor, Campo(campo), requerido, problemas);
        string? ValidarTexto(string? valor, string? anterior, string campo, int maximo) =>
            previa is not null && valor == anterior ? valor : Texto(valor, Campo(campo), maximo, problemas);
        var nombre = ValidarNombre(datos.Nombre, previa?.Nombre, "nombre", true);
        var apellido = ValidarNombre(datos.PrimerApellido, previa?.PrimerApellido, "primerApellido", true);
        var segundo = ValidarNombre(datos.SegundoApellido, previa?.SegundoApellido, "segundoApellido", false);
        var correo = ValidarTexto(datos.CorreoElectronico, previa?.CorreoElectronico, "correoElectronico", 256);
        if (correo is not null && (previa is null || correo != previa.CorreoElectronico) &&
            (!MailAddress.TryCreate(correo, out var direccion) || direccion.Address != correo))
            problemas[Campo("correoElectronico")] = ["Indique una dirección de correo válida."];

        var carnet = ValidarTexto(datos.Carnet, previa?.Carnet, "carnet", 256);
        var pais = ValidarTexto(datos.CodigoPais, previa?.CodigoPais, "codigoPais", 64);
        var sexo = ValidarTexto(datos.SexoRegistrado, previa?.SexoRegistrado, "sexoRegistrado", 1);
        if ((previa is null || sexo != previa.SexoRegistrado) && sexo is not (null or "M" or "F"))
            problemas[Campo("sexoRegistrado")] = ["Indique M, F o deje el campo vacío."];

        var telefonos = previa?.Telefonos is { } existentes && datos.Telefonos?.SequenceEqual(existentes) == true
            ? existentes : Telefonos(datos.Telefonos, problemas, Campo("telefonos"));
        return new(cedula, nombre, apellido, segundo, correo, telefonos, carnet, sexo, pais);
    }

    internal static string? Texto(string? original, string campo, int maximo, Dictionary<string, string[]> errores)
    {
        if (original is null)
            return null;
        var valor = original.Trim();
        if (valor.Length > maximo || original.Any(c => char.IsControl(c) || c is '<' or '>'))
        {
            errores[campo] = ["Indique un texto válido dentro de la longitud admitida."];
            return null;
        }

        return valor.Length == 0 ? null : valor;
    }

    private static string? Nombre(string? original, string campo, bool requerido, Dictionary<string, string[]> errores)
    {
        var valor = Texto(original, campo, int.MaxValue, errores);
        if (valor is not null)
        {
            valor = Espacios().Replace(valor.Normalize(NormalizationForm.FormC), " ");
            if (valor.Length <= 256 && NombreValido(valor))
                return valor;
        }

        if (requerido || valor is not null)
            errores.TryAdd(campo, ["Indique un nombre o apellido válido de hasta 256 caracteres."]);
        return null;
    }

    private static string[] Telefonos(string?[]? entrada, Dictionary<string, string[]> errores, string campo)
    {
        if (entrada is null)
            return [];
        if (entrada.Length > 3)
        {
            errores[campo] = ["Indique hasta tres teléfonos."];
            return [];
        }

        var telefonos = new List<string>();
        for (int i = 0; i < entrada.Length; i++)
        {
            var original = entrada[i];
            var canonico = original is null ? "" : SeparadoresTelefono().Replace(original, "");
            if (original is null || original.Length > 64 || !TelefonoValido().IsMatch(canonico))
                errores[$"{campo}[{i}]"] = ["Indique un teléfono válido."];
            else
                telefonos.Add(canonico);
        }
        return telefonos.Distinct(StringComparer.Ordinal).ToArray();
    }

    [GeneratedRegex(@"\p{Zs}+")]
    private static partial Regex Espacios();

    private static bool NombreValido(string valor)
    {
        var necesitaLetra = true;
        foreach (var caracter in valor.EnumerateRunes())
        {
            if (Rune.IsLetter(caracter))
                necesitaLetra = false;
            else if (necesitaLetra)
                return false;
            else if (caracter.Value is ' ' or '\'' or '’' or '-')
                necesitaLetra = true;
            else if (Rune.GetUnicodeCategory(caracter) is not (UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
                return false;
        }
        return !necesitaLetra;
    }

    [GeneratedRegex(@"[ ().\-\p{Zs}]")]
    private static partial Regex SeparadoresTelefono();

    [GeneratedRegex(@"\A\+?[0-9]{1,63}\z")]
    private static partial Regex TelefonoValido();
}
