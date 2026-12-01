using System.ComponentModel.DataAnnotations;
using SysGraduados_Back.Estadisticas;

namespace SysGraduados_Back.Tests;

public sealed class FiltrosEstadisticasTests
{
    [Theory]
    [InlineData(1, 9998, true)]
    [InlineData(2022, 2022, true)]
    [InlineData(2023, 2022, false)]
    [InlineData(0, 2022, false)]
    [InlineData(2022, 9999, false)]
    public void ValidaElRangoDeAnios(int desde, int hasta, bool esperado)
    {
        var filtro = new FiltrosEstadisticas { AnioDesde = desde, AnioHasta = hasta };
        Assert.Equal(esperado, Validator.TryValidateObject(filtro, new ValidationContext(filtro), null, true));
    }
}
