using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Проверка размеров (tools\SizeCheck) ждёт от модели то же, что пишет приложение, — в каждой конфигурации детали.</summary>
public class SizeCheckTests
{
    private static DoorType T(string name) => DoorTypes.Of(name)!;

    private static double Mm(string type, int w, int h, string component, string config, string dim) =>
        SizeCheck.Expected(T(type), w, h, component, config).Single(e => e.Dimension == dim).Mm;

    // Ловит: полотно 63 проверяется не по своей конфигурации порога (у каждой — своя высота)
    [Theory]
    [InlineData("поріг [43 мм]", 2050 - 43 - 7 + 0.052)]
    [InlineData("поріг [33 мм]", 2050 - 33 - 7 + 0.052)]
    [InlineData("поріг [23 мм]", 2050 - 23 - 7 + 0.052)]
    public void Leaf_63_height_comes_from_the_configuration(string config, double d43) =>
        Assert.Equal(d43, Mm("2 ПК 63 мм", 960, 2050, "Полотно-праве-2-ПК-63-мм", config, "D43@Основа__"), 3);

    // Ловит: полотно 100 при пороге 36 / 20 не на 20 выше, чем при 57 (пользователь: высота полотна меняется от конфигурации)
    [Fact]
    public void Leaf_100_height_comes_from_the_configuration()
    {
        double at57 = Mm("2 ПК 100 мм", 930, 2050, Door100.Leaf, "поріг 57 мм", "D43@Основа__");
        Assert.Equal(at57 + 20, Mm("2 ПК 100 мм", 930, 2050, Door100.Leaf, "поріг 36 мм", "D43@Основа__"), 3);
        Assert.Equal(at57 + 20, Mm("2 ПК 100 мм", 930, 2050, Door100.Leaf, "поріг 20 мм", "D43@Основа__"), 3);
    }

    // Ловит: верх 100 в какой-то конфигурации ждётся не по таблице
    [Theory]
    [InlineData("катаний [тип 5]")]
    [InlineData("гнутий [В. О. тип 1]")]
    public void Top_100_is_the_same_in_every_configuration(string config) =>
        Assert.Equal(792, Mm("2 ПК 100 мм", 930, 2050, Door100.Top, config, "D2@Базова кромка"));

    // Ловит: размер из строки типа не отмечен обязательным (не заметили бы, что деталь не под уравнением);
    // переключатель количества петель (пишет приложение, не файл) — обязательным
    [Fact]
    public void Type_row_sizes_are_required_extras_are_not()
    {
        var leaf = SizeCheck.Expected(T("2 ПК 63 мм"), 960, 2050, "Полотно-праве-2-ПК-63-мм", "поріг [43 мм]");
        Assert.True(leaf.Single(e => e.Dimension == "D38@Основа__").Required);
        Assert.False(leaf.Single(e => e.Dimension == "D1@Петлі__").Required);
        Assert.Equal(FrameHinges.Spacing(2050), leaf.Single(e => e.Dimension == "D2@Петлі__").Mm);
    }

    // Ловит: у общей «Закривашки» проверялись бы конфигурации, в которые уравнение не вписано; развёртки — тоже
    [Fact]
    public void Configurations_to_check()
    {
        Assert.Equal(new[] { "2-ПК-63-мм" }, SizeCheck.ConfigurationsToCheck(T("2 ПК 63 мм"), new[] { "2-ПК-63-мм", "поріг [43 мм]", "2-ПК-100-мм" }));
        Assert.Equal(new[] { "катаний [тип 5]", "гнутий [тип 5]" },
                     SizeCheck.ConfigurationsToCheck(T("2 ПК 100 мм"), new[] { "катаний [тип 5]", "катаний [тип 5]SM-FLAT-PATTERN", "гнутий [тип 5]" }));
    }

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

    // Ловит: сборка рамы типа ищется не по имени двери
    [Fact]
    public void Frame_assembly_follows_the_door_name() =>
        Assert.Equal("Рама-3-ПК-120-мм.SLDASM", SizeCheck.FrameAssembly(T("3 ПК 120 мм")));

    // Ловит: комплект проверялся бы только для одной основы (вторая после переключения стояла бы под старую дверь) или у других типов
    [Fact]
    public void Kit_covers_both_bases_of_door_100_only()
    {
        var kit = SizeCheck.Kit(T("2 ПК 100 мм"), 960, 2050);
        Assert.Contains(kit, d => d.Component == "Монтажна-П-подібна-планка-горизонтальна" && d.ValueMm == 928);
        Assert.Contains(kit, d => d.Component == "Стартовий-брус-вертикальний-лівий" && d.ValueMm == 1980);
        Assert.Equal(2, kit.Where(d => d.Component == "Добір-горизонтальний").Select(d => d.Configuration).Distinct().Count());
        Assert.Empty(SizeCheck.Kit(T("2 ПК 63 мм"), 960, 2050));
    }

    // Ловит: лиштва проверялась бы не по правилу своей серии (общая деталь: у 63 сечение 49 × 8, у 100 — 79 × 10)
    [Fact]
    public void Architrave_follows_the_series_of_the_type()
    {
        double Side(string type) => SizeCheck.Architrave(T(type), 960, 2050).Single(d => d.Component == "Лиштва-суцільна-права" && d.Dimension == "D1@Основа" && d.Configuration == "Горизонтально").ValueMm;
        Assert.Equal(2027, Side("2 ПК 63 мм"));
        Assert.Equal(2000, Side("2 ПК 100 мм"));
        Assert.Empty(SizeCheck.Architrave(T("2 ПК 90 мм"), 960, 2050));
    }
}
