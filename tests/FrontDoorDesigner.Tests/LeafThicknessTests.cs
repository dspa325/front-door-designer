using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Толщина полотна (металл + накладки МДФ снаружи и изнутри) и предупреждение о штатной фурнитуре, которая к ней не
/// подходит (пользователь, 31.12.2026: «внутр. мдф 12 мм а наружная 16 мм… в суме 108 мм», «предупреждение типа короткие болты»).</summary>
public class LeafThicknessTests
{
    private static readonly string[] Door = { "Полотно-3-ПК-1", "Комплект-SAP-101-13-1", "Комплект-ручок-SAP-527-1", "Накладки-1" };

    // Ловит: толщина полотна посчитана без одной из накладок (пример пользователя: 3 ПК, МДФ 16 и 12 — 108 мм)
    [Fact]
    public void Leaf_is_metal_plus_both_panels() => Assert.Equal(108, new LeafThickness(80, 16, 12).TotalMm);

    // Ловит: «+ / −» шагает по миллиметру или перескакивает лист — нужен соседний лист ряда
    [Theory]
    [InlineData(10, 1, 12)]
    [InlineData(12, 1, 16)]
    [InlineData(16, -1, 12)]
    [InlineData(10, -1, 8)]
    public void Step_goes_to_the_next_sheet(int now, int direction, int next) => Assert.Equal(next, LeafThickness.Step(now, direction));

    // Ловит: за краем ряда толщина «заворачивается» или прыгает; в модели стоит лист не из ряда — шаг уходит мимо соседнего
    [Theory]
    [InlineData(22, 1, 22)]
    [InlineData(6, -1, 6)]
    [InlineData(25, 1, 25)]
    [InlineData(14, 1, 16)]
    [InlineData(14, -1, 12)]
    public void Step_keeps_the_edges_and_leaves_odd_sheets(double now, int direction, int next) => Assert.Equal(next, LeafThickness.Step(now, direction));

    // Ловит: предупреждение на обычной двери 100 (металл 60 + МДФ 10 + 10 — под неё комплекты и нарисованы)
    [Fact]
    public void Door_100_with_10_mm_panels_needs_nothing() => Assert.Empty(HardwareFit.Check(new LeafThickness(60, 10, 10), Door));

    // Ловит: лист на ступень толще (12 и 10 — 82 мм) уже пугает предупреждением: 2 мм болты и цилиндр берут
    [Fact]
    public void Two_millimetres_are_within_tolerance() => Assert.Empty(HardwareFit.Check(new LeafThickness(60, 12, 10), Door));

    // Ловит: полотно 108 мм, а о коротких болтах, квадрате и цилиндре — ни слова; или названа не та длина болта
    [Fact]
    public void Thick_leaf_needs_longer_bolts_spindle_and_cylinder()
    {
        var notes = HardwareFit.Check(new LeafThickness(80, 16, 12), Door);

        Assert.Equal(new[] { HardwareFit.Item.Bolts, HardwareFit.Item.Spindle, HardwareFit.Item.Cylinder }, notes.Select(n => n.Item));
        Assert.All(notes, n => Assert.Equal(28, n.DeltaMm));
        Assert.Equal(137, notes[0].NeedMm);
    }

    // Ловит: предупреждение о болтах и ручке на двери, где их нет (накладка без болтов, ручка не стоит)
    [Fact]
    public void Only_installed_hardware_is_mentioned()
    {
        var notes = HardwareFit.Check(new LeafThickness(80, 16, 12), new[] { "Комплект-SAP-115-Cuadro-BLACK-1" });

        Assert.Equal(new[] { HardwareFit.Item.Cylinder }, notes.Select(n => n.Item));
    }

    // Ловит: тонкое полотно молчит, хотя болты упрутся, а цилиндр будет торчать
    [Fact]
    public void Thin_leaf_needs_shorter_hardware()
    {
        var notes = HardwareFit.Check(new LeafThickness(60, 8, 6), Door);

        Assert.All(notes, n => Assert.Equal(-6, n.DeltaMm));
        Assert.Equal(103, notes[0].NeedMm);
    }

    // Ловит: металл полотна не прочитан (накладки стоят не в сборке «Накладки») — предупреждение с «NaN мм»
    [Fact]
    public void Unknown_metal_gives_no_warning() => Assert.Empty(HardwareFit.Check(new LeafThickness(double.NaN, 16, 12), Door));

    // Ловит: в подсказке нет длины нужного болта или из чего сложена толщина — по ней заказывают фурнитуру
    [Fact]
    public void Hint_names_the_stack_and_the_bolt()
    {
        var strings = new Strings(new UiSettings());
        var leaf = new LeafThickness(80, 16, 12);

        string text = LeafText.Describe(strings, leaf, HardwareFit.Check(leaf, Door));

        Assert.Contains("Полотно 108 мм: метал 80 + МДФ 16 зовні + 12 всередині", text);
        Assert.Contains("болти накладки М5×109 закороткі на 28 мм — потрібні ≈ М5×137", text);
        Assert.Contains("циліндр — потрібен довший на 28 мм", text);
    }

    // Ловит: подсказка двери, к которой всё подходит, пустая — непонятно, проверялось ли
    [Fact]
    public void Hint_says_when_everything_fits()
    {
        var strings = new Strings(new UiSettings());
        var leaf = new LeafThickness(60, 10, 10);

        Assert.Contains(strings["leaf.fits"], LeafText.Describe(strings, leaf, HardwareFit.Check(leaf, Door)));
    }
}
