using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Лиштва (наличник, МДФ\Лиштва): ширина и толщина — по серии, длины — от эталона модели при 960×2050:
/// боковые сдвигаются вместе с наружной МДФ по высоте, верхняя — вместе с монтажной шириной. Виды — конфигурации деталей.</summary>
public class ArchitraveTests
{
    private static double Value(IReadOnlyList<FrameDimension> plan, string component, string dimension, string? configuration = null) =>
        Assert.Single(plan, d => d.Component == component && d.Dimension == dimension && d.Configuration == configuration).ValueMm;

    [Theory]
    [InlineData(1900, 1820)]
    [InlineData(2040, 1960)]
    [InlineData(2050, 1975)]
    [InlineData(2060, 1980)]
    [InlineData(2200, 2120)]
    public void Outer_MDF_height_of_S100_follows_the_table(int height, int outer)
    {
        Assert.Equal(outer, MdfSizes.OuterHeight(100, height));
    }

    [Theory]
    [InlineData(1900, 1850)]
    [InlineData(2050, 2000)]
    [InlineData(2200, 2150)]
    public void Outer_MDF_height_of_S63_follows_the_table(int height, int outer)
    {
        Assert.Equal(outer, MdfSizes.OuterHeight(63, height));
    }

    // размеры (сбоку / сверху): горизонтально 2000 / 1034, «Сіті» 2079 / 876 — пользователь, 28.12.2026; «Під 45» — наружная длина 1034
    [Fact]
    public void S100_at_960x2050_matches_the_confirmed_sizes()
    {
        var plan = Architrave.Plan(100, 960, 2050);

        foreach (var side in new[] { "Лиштва-суцільна", "Лиштва-під-петлі" })
        {
            Assert.Equal(79, Value(plan, side, "D2@Ескіз1"));
            Assert.Equal(10, Value(plan, side, "D1@Ескіз1"));
            Assert.Equal(2000, Value(plan, side, "D1@Основа", "Горизонтально"));
            Assert.Equal(2079, Value(plan, side, "D1@Основа", "Сіті"));
            Assert.Equal(2079, Value(plan, side, "D1@Основа", "Під 45"));
        }
        Assert.Equal(79, Value(plan, "Лиштва-верхня", "D1@Ескіз1"));
        Assert.Equal(10, Value(plan, "Лиштва-верхня", "D2@Ескіз1"));
        Assert.Equal(1034, Value(plan, "Лиштва-верхня", "D1@Основа", "Горизонтально"));
        Assert.Equal(876, Value(plan, "Лиштва-верхня", "D1@Основа", "Сіті"));
        Assert.Equal(1034, Value(plan, "Лиштва-верхня", "D1@Основа", "Під 45"));
        Assert.All(plan, d => Assert.Equal("Лиштва.SLDASM", d.Assembly));
    }

    [Fact]
    public void S100_lengths_follow_outer_MDF_height_and_width()
    {
        // 2060: наружная МДФ 1980 (у 2050 — 1975) → боковые +5; ширина 1000 → верхняя +40
        var plan = Architrave.Plan(100, 1000, 2060);

        Assert.Equal(2005, Value(plan, "Лиштва-суцільна", "D1@Основа", "Горизонтально"));
        Assert.Equal(2084, Value(plan, "Лиштва-під-петлі", "D1@Основа", "Сіті"));
        Assert.Equal(1074, Value(plan, "Лиштва-верхня", "D1@Основа", "Горизонтально"));
        Assert.Equal(916, Value(plan, "Лиштва-верхня", "D1@Основа", "Сіті"));
    }

    [Fact]
    public void S63_at_960x2050_keeps_the_model_sizes()
    {
        var plan = Architrave.Plan(63, 960, 2050);

        Assert.Equal(49, Value(plan, "Лиштва-суцільна", "D2@Ескіз1"));
        Assert.Equal(8, Value(plan, "Лиштва-суцільна", "D1@Ескіз1"));
        Assert.Equal(2027, Value(plan, "Лиштва-суцільна", "D1@Основа", "Горизонтально"));
        Assert.Equal(2076, Value(plan, "Лиштва-суцільна", "D1@Основа", "Під 45"));
        Assert.Equal(1034, Value(plan, "Лиштва-верхня", "D1@Основа", "Горизонтально"));
        Assert.Equal(936, Value(plan, "Лиштва-верхня", "D1@Основа", "Сіті"));
        Assert.Equal(1034, Value(plan, "Лиштва-верхня", "D1@Основа", "Під 45"));
    }

    [Fact]
    public void Other_series_get_no_architrave_sizes()
    {
        Assert.Empty(Architrave.Plan(90, 960, 2050));
        Assert.Empty(Architrave.Plan(null, 960, 2050));
    }
}
