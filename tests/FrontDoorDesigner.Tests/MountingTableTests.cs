using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Таблицы производства «Монтажна ширина / висота фактична» (фото пользователя, 29.11.2026): строки взяты из таблиц как есть.</summary>
public class MountingTableTests
{
    private static readonly DoorTypeName S63 = new(2, 63), S100 = new(2, 100), S90 = new(2, 90), P3K100 = new(3, 100), P3K120 = new(3, 120);

    // таблица ширины: заказ → S63, S75/S100, S90 ва, S100/S120 П-3К
    [Theory]
    [InlineData(760, 762, 762, 760, 762)]
    [InlineData(860, 862, 862, 860, 862)]
    [InlineData(900, 902, 902, 900, 902)]
    [InlineData(960, 962, 962, 960, 962)]
    [InlineData(1000, 1002, 1002, 1000, 1002)]
    public void Width_row_of_the_table(int order, int s63, int s100, int s90, int p3k)
    {
        Assert.Equal(s63, MountingSize.Actual(S63, order, 2050)!.Value.WidthMm);
        Assert.Equal(s100, MountingSize.Actual(S100, order, 2050)!.Value.WidthMm);
        Assert.Equal(s90, MountingSize.Actual(S90, order, 2050)!.Value.WidthMm);
        Assert.Equal(p3k, MountingSize.Actual(P3K100, order, 2050)!.Value.WidthMm);
        Assert.Equal(p3k, MountingSize.Actual(P3K120, order, 2050)!.Value.WidthMm);
    }

    // таблица высоты: заказ → S63, S60/S75/S100, S90 ва, S100/S120 П-3К; 2050 — выделенная строка
    [Theory]
    [InlineData(1900, 1900, 1898, 1899, 1900)]
    [InlineData(2000, 2000, 1998, 1999, 2000)]
    [InlineData(2040, 2040, 2038, 2039, 2040)]
    [InlineData(2050, 2050, 2053, 2049, 2050)]
    [InlineData(2060, 2060, 2058, 2059, 2060)]
    [InlineData(2190, 2190, 2188, 2189, 2190)]
    public void Height_row_of_the_table(int order, int s63, int s100, int s90, int p3k)
    {
        Assert.Equal(s63, MountingSize.Actual(S63, 960, order)!.Value.HeightMm);
        Assert.Equal(s100, MountingSize.Actual(S100, 960, order)!.Value.HeightMm);
        Assert.Equal(s90, MountingSize.Actual(S90, 960, order)!.Value.HeightMm);
        Assert.Equal(p3k, MountingSize.Actual(P3K100, 960, order)!.Value.HeightMm);
    }

    // Ловит: чтение размера из модели даёт не тот заказ (особенно 2053 у S100 и −1 у S90)
    [Theory]
    [InlineData(2, 63)]
    [InlineData(2, 100)]
    [InlineData(2, 90)]
    [InlineData(3, 100)]
    [InlineData(3, 120)]
    public void Actual_size_reads_back_to_the_order(int contours, int profile)
    {
        var type = new DoorTypeName(contours, profile);
        foreach (int w in new[] { 760, 860, 960, 1000 })
            foreach (int h in new[] { 1900, 2040, 2050, 2060, 2190 })
            {
                var actual = MountingSize.Actual(type, w, h)!.Value;
                Assert.Equal((w, h), MountingSize.Order(type, actual.WidthMm, actual.HeightMm)!.Value);
            }
    }

    // Ловит: новая таблица разошлась с тем, по чему уже работают S63 и S100
    [Fact]
    public void Table_matches_what_the_app_already_uses()
    {
        Assert.Equal(MountingSize.ToFrame(63, 960, 2050), ((double, double))MountingSize.Actual(S63, 960, 2050)!.Value);
        foreach (var (w, h) in new[] { (860, 2050), (960, 2100), (1050, 1950) })
            Assert.Equal(Door100.Frame(w, h), ((double, double))MountingSize.Actual(S100, w, h)!.Value);
    }

    [Fact]
    public void Type_without_a_column_has_no_actual_size() => Assert.Null(MountingSize.Actual(new DoorTypeName(2, 75), 960, 2050));
}
