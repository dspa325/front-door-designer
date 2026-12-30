using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Проверка размеров (tools\SizeCheck, через сборку «Дизайнер») ждёт от модели размеры по таблице типов — в каждой конфигурации детали.</summary>
public class SizeCheckTests
{
    private static DoorType T(string name) => DoorTypes.Of(name)!;

    private static double Mm(string designer, int w, int h, string component, string dim, string? leafConfig = null) =>
        SizeCheck.Shown(T(designer), designer, w, h, leafConfig).Single(d => d.Component == component && d.Dimension == dim).ValueMm;

    // Ловит: полотно 63 проверяется не по своей конфигурации порога (у каждой — своя высота)
    [Theory]
    [InlineData("поріг [43 мм]", 2050 - 43 - 7 + 0.052)]
    [InlineData("поріг [33 мм]", 2050 - 33 - 7 + 0.052)]
    [InlineData("поріг [23 мм]", 2050 - 23 - 7 + 0.052)]
    public void Leaf_63_height_comes_from_the_leaf_configuration(string config, double d43) =>
        Assert.Equal(d43, Mm("2 ПК 63 мм", 960, 2050, "Полотно-праве-2-ПК-63-мм", "D43@Основа__", config), 3);

    // Ловит: полотно 100 при пороге 36 / 20 не на 20 выше, чем при 57; у двери 100 полотно сверяется габаритом, а не размерами
    [Fact]
    public void Leaf_100_is_checked_by_its_box_and_follows_the_sill()
    {
        var at57 = SizeCheck.LeafBox(T("2 ПК 100 мм"), "2 ПК 100 мм · поріг 57", 960, 2050)!.Value;
        Assert.Equal((870, 1975), at57);   // пользователь, 28.12.2026: «870, как в модели»
        Assert.Equal(at57.HeightMm + 20, SizeCheck.LeafBox(T("2 ПК 100 мм"), "2 ПК 100 мм · поріг 36", 960, 2050)!.Value.HeightMm);
        Assert.Equal(at57.HeightMm + 20, SizeCheck.LeafBox(T("2 ПК 100 мм"), "2 ПК 100 мм · поріг 20 · 15°", 960, 2050)!.Value.HeightMm);
        Assert.Null(SizeCheck.LeafBox(T("2 ПК 63 мм"), "2 ПК 63 мм", 960, 2050));
        Assert.DoesNotContain(SizeCheck.Shown(T("2 ПК 100 мм"), "2 ПК 100 мм · поріг 57", 960, 2050, null), d => d.Component == Door100.Leaf);
        Assert.Contains(SizeCheck.Shown(T("2 ПК 63 мм"), "2 ПК 63 мм", 960, 2050, "поріг [33 мм]"), d => d.Dimension == "D38@Основа__");
    }

    // Ловит: накладки МДФ двери 100 ждутся одной высоты при любом пороге (в модели наружная +20, внутренняя +35 / +20)
    [Theory]
    [InlineData("2 ПК 100 мм · поріг 57", 1975, 1940)]
    [InlineData("2 ПК 100 мм · поріг 36", 1995, 1960)]
    [InlineData("2 ПК 100 мм · поріг 20", 1995, 1975)]
    [InlineData("2 ПК 100 мм · поріг 20 · 15°", 1995, 1975)]
    public void Overlays_100_follow_the_sill(string designer, double outer, double inner)
    {
        Assert.Equal(outer, Mm(designer, 960, 2050, Door100.Outer, "D1@Sketch 1"));
        Assert.Equal(inner, Mm(designer, 960, 2050, Door100.Inner, "D2@Sketch1"));
        Assert.Equal(870, Mm(designer, 960, 2050, Door100.Outer, "D2@Sketch 1"));
    }

    // Ловит: верх 100 при каком-то пороге ждётся не по таблице
    [Theory]
    [InlineData("2 ПК 100 мм · поріг 57")]
    [InlineData("2 ПК 100 мм · поріг 20")]
    public void Top_100_is_the_same_at_every_sill(string designer) =>
        Assert.Equal(792, Mm(designer, 930, 2050, Door100.Top, "D2@Базова кромка"));

    // Ловит: деталь ищется в модели по прежнему имени («правый оригинал», «573.1-…») — в модели таких файлов нет
    [Theory]
    [InlineData("Стійка-петльова-права-2-ПК-63-мм", "Стійка-петльова-2-ПК-63-мм")]
    [InlineData("Стійка-замкова-права-3-ПК-120-мм", "Стійка-замкова-3-ПК-120-мм")]
    [InlineData("Полотно-праве-2-ПК-90-мм", "Полотно-2-ПК-90-мм")]
    [InlineData("Полотно-праве-2-ПК-100-мм", "2-ПК-100-мм-порог-20-мм")]
    [InlineData("573.1-Зовнішня", "Зовнішня")]
    [InlineData("573.1-Внутрішня", "Внутрішня")]
    [InlineData("Стійка-верхня-2-ПК-100-мм", "Стійка-верхня-2-ПК-100-мм")]
    public void Model_part_names(string table, string file) => Assert.Equal(file, SizeCheck.ModelPart(table));

    // Ловит: размер накладки МДФ читается по прежнему имени эскиза; закривашка при пороге 20 считается пропавшей деталью
    [Fact]
    public void Model_dimension_names_and_optional_parts()
    {
        Assert.Equal("Висота@Контур основи", SizeCheck.ModelDimension(Door100.Outer, "D1@Sketch 1"));
        Assert.Equal("Ширина@Контур основи", SizeCheck.ModelDimension(Door100.Outer, "D2@Sketch 1"));
        Assert.Equal("D2@Эскиз1", SizeCheck.ModelDimension(Door100.Inner, "D2@Sketch1"));
        Assert.Equal("D2@Базова кромка", SizeCheck.ModelDimension(Door100.Top, "D2@Базова кромка"));
        Assert.True(SizeCheck.Optional(Door100.Cover));
        Assert.False(SizeCheck.Optional(Door100.Top));
    }

    // Ловит: порог не читается из имени конфигурации «Дизайнера» (от него зависят полотно и накладки двери 100)
    [Theory]
    [InlineData("2 ПК 100 мм · поріг 57", 57)]
    [InlineData("2 ПК 100 мм · поріг 20 · 15°", 20)]
    [InlineData("2 ПК 63 мм", -1)]
    public void Sill_comes_from_the_designer_configuration(string designer, int sill) =>
        Assert.Equal(sill, SizeCheck.SillOf(designer) ?? -1);

    // Ловит: в набор по умолчанию не попали углы пределов или размер модели; размер вне пределов типа не пропускается
    [Fact]
    public void Default_sizes_cover_the_limits()
    {
        var sizes = SizeCheck.DefaultSizes(DoorTypes.All);
        Assert.Contains((960, 2050), sizes);
        foreach (var t in DoorTypes.All)
        {
            Assert.Contains((t.Limits.MinWidth, t.Limits.MinHeight), sizes);
            Assert.Contains((t.Limits.MaxWidth, t.Limits.MaxHeight), sizes);
        }
        Assert.False(SizeCheck.Fits(T("2 ПК 100 мм"), (1200, 2300)));
        Assert.True(SizeCheck.Fits(T("2 ПК 63 мм"), (1200, 2300)));
    }

    [Theory]
    [InlineData("960x2050,760x1900", 2)]
    [InlineData("960×2050", 1)]
    [InlineData("960-2050", -1)]
    public void Sizes_are_parsed(string text, int count) =>
        Assert.Equal(count, SizeCheck.ParseSizes(text)?.Count ?? -1);

    // Ловит: комплект проверялся бы только для одной основы (вторая после переключения стояла бы под старую дверь) или у других типов
    [Fact]
    public void Kit_covers_both_bases_of_every_door_but_90()
    {
        var kit = SizeCheck.Kit(T("2 ПК 100 мм"), 960, 2050);
        Assert.Contains(kit, d => d.Component == "Монтажна-П-подібна-планка-горизонтальна" && d.ValueMm == 927.5);
        Assert.Contains(kit, d => d.Component == "Стартовий-брус-вертикальний-лівий" && d.ValueMm == 1980);
        Assert.Equal(2, kit.Where(d => d.Component == "Добір-горизонтальний").Select(d => d.Configuration).Distinct().Count());
        Assert.Contains(SizeCheck.Kit(T("2 ПК 63 мм"), 960, 2050), d => d.Component == "Стартовий-брус-вертикальний-лівий" && d.ValueMm == 2006);
        Assert.Empty(SizeCheck.Kit(T("2 ПК 90 мм"), 960, 2050));
    }

    // Ловит: лиштва проверялась бы не по правилу своей серии (общая деталь: у 63 сечение 49 × 8, у 100 — 79 × 10)
    [Fact]
    public void Architrave_follows_the_series_of_the_type()
    {
        double Side(string type) => SizeCheck.Architrave(T(type), 960, 2050).Single(d => d.Component == "Лиштва-суцільна" && d.Dimension == "D1@Основа" && d.Configuration == "Горизонтально").ValueMm;
        Assert.Equal(2027, Side("2 ПК 63 мм"));
        Assert.Equal(2000, Side("2 ПК 100 мм"));
        Assert.Empty(SizeCheck.Architrave(T("2 ПК 90 мм"), 960, 2050));
    }
}
