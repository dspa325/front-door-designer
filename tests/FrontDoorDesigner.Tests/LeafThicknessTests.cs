using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Толщина полотна (металл + накладки МДФ снаружи и изнутри) и предупреждение о штатной фурнитуре, которая к ней не
/// подходит (пользователь, 31.12.2026: «внутр. мдф 12 мм а наружная 16 мм… в суме 108 мм», «предупреждение типа короткие болты»).</summary>
public class LeafThicknessTests
{
    private static readonly string[] Installed = { "3-ПК-100-мм-1", "Комплект-SAP-101-13-1", "Комплект-ручок-SAP-527-1", "Засувка-1", "Накладки-1" };
    private static readonly CylinderPlate[] Plates = { new("Комплект-SAP-101-13-1", 4, 15) };

    // места осей — из модели (31.12.2026): дверь 100, замок 19,04 и задвижка 19,95 при тылах МДФ 50 и −10; 3 ПК — −2,24 при 50 и −30
    private static readonly LeafHardware Door100 = new(Installed, 30.96, 29.04, 29.95, Plates), Door3Pk = new(Installed, 52.24, 27.76, 27.76, Plates);

    private static HardwareFit.Note Find(IReadOnlyList<HardwareFit.Note> notes, HardwareFit.Item item) => notes.Single(n => n.Item == item);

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
    public void Door_100_with_10_mm_panels_needs_nothing() => Assert.DoesNotContain(HardwareFit.Check(new LeafThickness(60, 10, 10), Door100), n => n.Warns);

    // Ловит: лист на ступень толще (82 мм) уже пугает предупреждением: 2 мм штатная фурнитура берёт
    [Fact]
    public void Two_millimetres_are_within_tolerance() => Assert.DoesNotContain(HardwareFit.Check(new LeafThickness(60, 12, 10), Door100), n => n.Warns);

    // Ловит: длина болта посчитана от названия (М5×109), а не от настоящей (при полотне 80 болт в модели — 94 мм): для 3 ПК вместо
    // «нужно 114, короткий на 5» выходило «нужно 129» — так и было в первой версии 31.12.2026
    [Theory]
    [InlineData(10, 10, 114, 5, 120)]
    [InlineData(16, 12, 122, 13, 130)]
    [InlineData(16, 16, 126, 17, 130)]
    public void Bolts_are_counted_from_their_real_length(double outer, double inner, double need, double shortBy, int buy)
    {
        var bolts = Find(HardwareFit.Check(new LeafThickness(80, outer, inner), Door3Pk), HardwareFit.Item.Bolts);

        Assert.Equal((need, shortBy, buy), (bolts.NeedMm, bolts.OffMm, bolts.BuyMm));
    }

    // Ловит: болт, который просто подрезают (полотно до 95 мм), объявлен коротким
    [Fact]
    public void A_bolt_that_is_only_cut_down_is_no_problem() =>
        Assert.False(Find(HardwareFit.Check(new LeafThickness(60, 16, 16), Door100), HardwareFit.Item.Bolts).Warns);

    // Ловит: цилиндр назван одной длиной или стороны перепутаны: у 3 ПК замок стоит ближе к внутренней стороне
    [Theory]
    [InlineData(false, 10, 10, 45, 55)]
    [InlineData(true, 10, 10, 65, 55)]
    [InlineData(true, 16, 12, 70, 55)]
    public void Cylinder_is_given_by_sides(bool door3Pk, double outer, double inner, int outside, int inside)
    {
        var note = Find(HardwareFit.Check(new LeafThickness(door3Pk ? 80 : 60, outer, inner), door3Pk ? Door3Pk : Door100), HardwareFit.Item.Cylinder);

        Assert.Equal((outside, inside), (note.OuterMm, note.InnerMm));
    }

    // Ловит: цилиндр торчит из наружной накладки больше чем на 2 мм (его там сбивают)
    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(22)]
    public void Cylinder_never_stands_proud_outside(double outer)
    {
        var note = Find(HardwareFit.Check(new LeafThickness(80, outer, 10), Door3Pk), HardwareFit.Item.Cylinder);

        Assert.InRange(note.OuterMm - (52.24 + outer + 4), -5, HardwareFit.CylinderProudMm);
    }

    // Ловит: квадрат поворотника задвижки (8×8×77) не проверяется: при тонком внутреннем листе он упирается в наружную обшивку,
    // при очень толстом — не достаёт до поводка; на всех обычных листах подходит
    [Theory]
    [InlineData(10, 0)]
    [InlineData(22, 0)]
    [InlineData(6, -0.5)]
    [InlineData(34, 1.45)]
    public void Latch_rod_is_checked_against_the_cam_and_the_outer_skin(double inner, double off)
    {
        var rod = Find(HardwareFit.Check(new LeafThickness(60, 10, inner), Door100), HardwareFit.Item.LatchRod);

        Assert.Equal(off, rod.OffMm, 0.051);
        Assert.Equal(HardwareFit.LatchRodMm + rod.OffMm, rod.NeedMm);
    }

    // Ловит: названа расчётная длина (148), а не та, что продаётся
    [Theory]
    [InlineData(94, 95)]
    [InlineData(100, 100)]
    [InlineData(114, 120)]
    [InlineData(148, 150)]
    public void Length_to_buy_is_the_next_one_sold(double need, int buy) => Assert.Equal(buy, HardwareFit.Buy(need));

    // Ловит: речь о болтах, ручке и задвижке на двери, где их нет
    [Fact]
    public void Only_installed_hardware_is_mentioned()
    {
        var hardware = new LeafHardware(new[] { "Комплект-SAP-115-Cuadro-BLACK-1" }, 52.24, 27.76, null, new[] { new CylinderPlate("Комплект-SAP-115-Cuadro-BLACK-1", 4, 15) });

        Assert.Equal(new[] { HardwareFit.Item.Cylinder }, HardwareFit.Check(new LeafThickness(80, 16, 12), hardware).Select(n => n.Item));
    }

    // Ловит: металл полотна не прочитан (накладки стоят не в сборке «Накладки») — длины с «NaN мм»
    [Fact]
    public void Unknown_metal_gives_no_lengths() => Assert.Empty(HardwareFit.Check(new LeafThickness(double.NaN, 16, 12), Door3Pk));

    // Ловит: в подсказке нет того, по чему заказывают: из чего толщина, какой болт и цилиндр брать
    [Fact]
    public void Hint_names_the_stack_and_what_to_buy()
    {
        var strings = new Strings(new UiSettings());
        var leaf = new LeafThickness(80, 16, 12);

        string text = LeafText.Describe(strings, leaf, HardwareFit.Check(leaf, Door3Pk));

        Assert.Contains("Полотно 108 мм: метал 80 + МДФ 16 зовні + 12 всередині", text);
        Assert.Contains("⚠ болти накладки: потрібно 122 мм, штатний М5×109 закороткий на 13 мм — брати М5×130", text);
        Assert.Contains("циліндр 70/55 (зовні/всередині), разом 125 мм", text);
        Assert.Contains("• квадрат засувки 8×8×77 підходить", text);
    }

    // Ловит: подсказка двери, к которой всё подходит, пустая — непонятно, проверялось ли
    [Fact]
    public void Hint_says_when_everything_fits()
    {
        var strings = new Strings(new UiSettings());
        var leaf = new LeafThickness(60, 10, 10);

        string text = LeafText.Describe(strings, leaf, HardwareFit.Check(leaf, Door100));

        Assert.Contains(strings["leaf.fits"], text);
        Assert.DoesNotContain("⚠", text);
    }
}
