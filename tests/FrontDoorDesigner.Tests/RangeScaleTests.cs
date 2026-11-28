using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Шкала диапазона под полем размера: доля шкалы ↔ размер с шагом 10 мм в пределах диапазона.</summary>
public class RangeScaleTests
{
    // Ловит: точка на шкале не там, где значение; значение вне диапазона рисуется за краем
    [Theory]
    [InlineData(680, 680, 1200, 0.0)]
    [InlineData(940, 680, 1200, 0.5)]
    [InlineData(1200, 680, 1200, 1.0)]
    [InlineData(500, 680, 1200, 0.0)]
    [InlineData(1500, 680, 1200, 1.0)]
    public void Fraction_ClampedToTrack(double value, double min, double max, double expected) =>
        Assert.Equal(expected, RangeScale.Fraction(value, min, max), 6);

    // Ловит: протягивание даёт 943 мм вместо круглых 940; выход за пределы диапазона
    [Theory]
    [InlineData(0.5, 680, 1200, 940)]
    [InlineData(0.503, 680, 1200, 940)]
    [InlineData(0.0, 1900, 2300, 1900)]
    [InlineData(-0.2, 1900, 2300, 1900)]
    [InlineData(1.3, 1900, 2300, 2300)]
    [InlineData(0.37, 1900, 2300, 2050)]
    public void ValueAt_SnapsTo10AndClamps(double fraction, int min, int max, int expected) =>
        Assert.Equal(expected, RangeScale.ValueAt(fraction, min, max));
}
