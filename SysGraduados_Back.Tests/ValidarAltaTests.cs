using System.Globalization;
using SysGraduados_Back.Graduados;

namespace SysGraduados_Back.Tests;

public sealed class ValidarAltaTests
{
    private static readonly DateTimeOffset Ahora = new(2025, 3, 1, 3, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(false, null, 1, "idPersona")]
    [InlineData(true, 1, 1, "idPersona")]
    [InlineData(false, 0, 1, "idPersona")]
    [InlineData(true, null, 0, "titulaciones")]
    [InlineData(true, null, 1, null)]
    [InlineData(false, 1, 20, null)]
    [InlineData(false, 1, 21, "titulaciones")]
    public void ValidaDestinoYCantidad(bool nueva, int? id, int cantidad, string? campo)
    {
        var entrada = new AltaGraduados(nueva ? Persona() : null, id,
            Enumerable.Repeat<TitulacionNueva?>(new("T1", "2024-02-29"), cantidad).ToArray());
        var alta = ValidarAlta.Validar(entrada, Ahora, out var errores);
        if (campo is null)
            Assert.NotNull(alta);
        else
            Assert.Contains(campo, errores.Keys);
    }

    [Fact]
    public void IndicaLaPosicionDelElementoNulo()
    {
        Assert.Null(ValidarAlta.Validar(new(null, 1, [new("T1", "2024-02-29"), null]), Ahora, out var errores));
        Assert.Contains("titulaciones[1]", errores.Keys);
    }

    [Fact]
    public void NormalizaIdentidadSinPerderAcentosYCeros()
    {
        var persona = Persona() with
        {
            Nombre = "  Mari\u0301a   José-Ana  ",
            PrimerApellido = "D’Ávila",
            SegundoApellido = "D'Angelo-𠮷",
            Telefonos = ["8888-1111", "88881111"],
            SexoRegistrado = "F"
        };
        var alta = ValidarAlta.Validar(Entrada(persona), Ahora, out var errores);
        Assert.Empty(errores);
        Assert.Equal("001234567", alta!.Persona!.Cedula);
        Assert.Equal("María José-Ana", alta.Persona.Nombre);
        Assert.Equal("D’Ávila", alta.Persona.PrimerApellido);
        Assert.Equal("D'Angelo-𠮷", alta.Persona.SegundoApellido);
        Assert.Equal("88881111", Assert.Single(alta.Persona.Telefonos!));
        Assert.Null(alta.Persona.CorreoElectronico);
    }

    [Theory]
    [InlineData("0-0123-456A", "María", null, null, "persona.cedula")]
    [InlineData("001234567", "Ana7", null, null, "persona.nombre")]
    [InlineData("001234567", "<marcado>", null, null, "persona.nombre")]
    [InlineData("001234567", "Ana\nMaría", null, null, "persona.nombre")]
    [InlineData("001234567", "-'", null, null, "persona.nombre")]
    [InlineData("001234567", " ", null, null, "persona.nombre")]
    [InlineData("001234567", "María", "correo", null, "persona.correoElectronico")]
    [InlineData("001234567", "María", null, "Z", "persona.sexoRegistrado")]
    public void RechazaValoresInvalidos(string cedula, string nombre, string? correo, string? sexo, string campo)
    {
        var persona = Persona() with { Cedula = cedula, Nombre = nombre, CorreoElectronico = correo, SexoRegistrado = sexo };
        Assert.Null(ValidarAlta.Validar(Entrada(persona), Ahora, out var errores));
        Assert.Contains(campo, errores.Keys);
    }

    [Theory]
    [InlineData(256, true)]
    [InlineData(257, false)]
    public void LimitaLongitudDelNombre(int longitud, bool valida)
    {
        var entrada = Entrada(Persona() with { Nombre = new string('á', longitud) });
        Assert.Equal(valida, ValidarAlta.Validar(entrada, Ahora, out _) is not null);
    }

    [Theory]
    [InlineData("es-CR", "America/Costa_Rica", "2024-02-29", true)]
    [InlineData("en-US", "America/New_York", "2024-02-29", true)]
    [InlineData("es-CR", "America/Costa_Rica", "2025-02-28", true)]
    [InlineData("en-US", "America/New_York", "2025-03-01", false)]
    [InlineData("es-CR", "America/Costa_Rica", "2025-02-29", false)]
    [InlineData("en-US", "America/New_York", "03/04/2025", false)]
    [InlineData("es-CR", "America/Costa_Rica", "2025-02-28T13:00:00-06:00", false)]
    public void ValidaLaFechaCivilBajoDistintasCulturas(string cultura, string zona, string fecha, bool valida)
    {
        var anterior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultura);
            var ahora = TimeZoneInfo.ConvertTime(Ahora, TimeZoneInfo.FindSystemTimeZoneById(zona));
            var entrada = new AltaGraduados(null, 1, [new("T1", "2024-02-28"), new("T2", fecha)]);
            var alta = ValidarAlta.Validar(entrada, ahora, out var errores);
            if (valida)
                Assert.Equal(fecha, alta!.Eventos[1].Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            else
                Assert.Contains("titulaciones[1].fechaJuramentacion", errores.Keys);
        }
        finally { CultureInfo.CurrentCulture = anterior; }
    }

    private static PersonaNueva Persona() => new("0-0123-4567", "María", "Muñoz");
    private static AltaGraduados Entrada(PersonaNueva persona) => new(persona, null, [new("T1", "2024-02-29")]);
}
