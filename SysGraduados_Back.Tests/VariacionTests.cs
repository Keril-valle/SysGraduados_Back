using SysGraduados_Back.Estadisticas;

namespace SysGraduados_Back.Tests;

public sealed class VariacionTests
{
    [Fact]
    public void BaseCeroDevuelveDiferenciaSinPorcentaje() =>
        Assert.Equal(new Variacion(5, null), Variacion.Calcular(5, 0));

    [Theory]
    [InlineData(2, 3, -33.33)]
    [InlineData(5, 4, 25)]
    [InlineData(0, 4, -100)]
    public void CalculaCambioRespectoAlPeriodoPrevio(long actual, long previo, double esperado) =>
        Assert.Equal(new Variacion(actual - previo, (decimal)esperado), Variacion.Calcular(actual, previo));
}
