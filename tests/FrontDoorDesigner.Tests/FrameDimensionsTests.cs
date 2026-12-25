using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Размеры деталей рамы, которые приложение само пишет в SolidWorks (без уравнений в моделях).
/// Детали ищутся как компоненты подсборок рамы по имени без номера экземпляра («-1», «-3»).</summary>
public class FrameDimensionsTests
{
    private static FrameDimension Of(IReadOnlyList<FrameDimension> plan, string component) => plan.Single(d => d.Component == component);

    // Ловит: стойки получают не монтажную высоту (S63: высота рамы = высота из заказа). Пишутся только правые
    // оригиналы — левые стойки зеркальные и повторяют правые (своих размеров у них нет)
    [Theory]
    [InlineData("Стійка-петльова-2-ПК-63-мм.SLDASM", "Стійка-петльова-права-2-ПК-63-мм")]
    [InlineData("Стійка-замкова-2-ПК-63-мм.SLDASM", "Стійка-замкова-права-2-ПК-63-мм")]
    public void S63_posts_follow_order_height(string assembly, string component)
    {
        var post = Of(FrameDimensions.Plan(63, 860, 2100), component);

        Assert.Equal(new FrameDimension(assembly, component, "D2@Основа", 2100, FrameDimension.Shown), post);
    }

    // Ловит: размеры пишутся в зеркальные левые детали (у них нет размеров — запись «не найдена» при каждой синхронизации)
    [Theory]
    [InlineData(HingeSide.Left)]
    [InlineData(HingeSide.Right)]
    public void S63_mirrored_left_parts_get_no_dimensions(HingeSide side)
    {
        var plan = FrameDimensions.Plan(63, 960, 2050, 43, side);
        Assert.DoesNotContain(plan, d => FrameSide.Mirrors.ContainsKey(d.Component + ".SLDPRT"));
    }

    // Ловит: верх и порог не следуют за шириной (в модели 780 при монтажной 860)
    [Theory]
    [InlineData(860, 780)]
    [InlineData(960, 880)]
    public void S63_top_and_threshold_follow_order_width(int width, double length)
    {
        var plan = FrameDimensions.Plan(63, width, 2050);

        Assert.Equal(new FrameDimension("Стійка-верхня-2-ПК-63-мм.SLDASM", "Стійка-верхня-2-ПК-63-мм", "D2@Основа", length, FrameDimension.Shown), Of(plan, "Стійка-верхня-2-ПК-63-мм"));
        Assert.Equal(new FrameDimension("Стійка-нижня-поріг-2-ПК-63-мм.SLDASM", "Поріг-2-ПК-63-мм", "D2@Основа", length, FrameDimension.Shown), Of(plan, "Поріг-2-ПК-63-мм"));
        Assert.Equal(11, plan.Count);
    }

    // Ловит: нижняя петля у низких/высоких дверей уходит к краю (петли от верха с шагом 1750). Правило заказчика:
    // монтажная высота ≤ 2020 или ≥ 2100 — нижняя петля от низа как на двери 2050, иначе шаг 1750
    [Theory]
    [InlineData(2050, 1750)]
    [InlineData(2030, 1750)]
    [InlineData(2090, 1750)]
    [InlineData(2020, 1720)]
    [InlineData(1900, 1600)]
    [InlineData(2100, 1800)]
    [InlineData(2300, 2000)]
    public void Hinge_spacing_rule(int height, double spacing) => Assert.Equal(spacing, FrameHinges.Spacing(height));

    // Ловит: шаг петель не пишется в блоки выбранной стороны (или пишется в погашенный блок другой стороны),
    // полотно не знает количества петель и шага — отверстия встают под «Платики»
    [Theory]
    [InlineData(HingeSide.Right, 3, 2100)]
    [InlineData(HingeSide.Right, 2, 2000)]
    public void S63_hinge_spacing_and_leaf_switch(HingeSide side, int count, int height)
    {
        var plan = FrameDimensions.Plan(63, 960, height, 43, side, count);
        double s = FrameHinges.Spacing(height);
        Assert.Contains(new FrameDimension("Блок-петлів-права-папа.SLDASM", "", "D1@Відстань5", s), plan);
        Assert.Contains(new FrameDimension("Блок-петлів-права-мама.SLDASM", "", "D1@Відстань3", s), plan);
        Assert.Contains(new FrameDimension("Полотно-2-ПК-63-мм.SLDASM", "Полотно-праве-2-ПК-63-мм", "D1@Петлі__", count, FrameDimension.Shown), plan);
        Assert.Contains(new FrameDimension("Полотно-2-ПК-63-мм.SLDASM", "Полотно-праве-2-ПК-63-мм", "D2@Петлі__", s, FrameDimension.Shown), plan);
        Assert.DoesNotContain(plan, d => d.Assembly.Contains("ліва"));
    }

    // левые блоки — зеркала правых с теми же именами сопряжений; полотно пишется в правый оригинал и при левой стороне
    [Fact]
    public void S63_hinge_spacing_left_side()
    {
        var plan = FrameDimensions.Plan(63, 960, 2050, 43, HingeSide.Left, 3);
        Assert.Equal(new[]
        {
            new FrameDimension("Блок-петлів-ліва-папа.SLDASM", "", "D1@Відстань5", 1750),
            new FrameDimension("Блок-петлів-ліва-мама.SLDASM", "", "D1@Відстань3", 1750),
        }, plan.Where(d => d.Assembly.StartsWith("Блок-петлів")));
        Assert.Contains(new FrameDimension("Полотно-2-ПК-63-мм.SLDASM", "Полотно-праве-2-ПК-63-мм", "D1@Петлі__", 3, FrameDimension.Shown), plan);
    }

    // Ловит: полотно не следует за монтажным размером и порогом (заказчик: 860×2050 → 830×2000 / 2010 / 2020 при пороге 43 / 33 / 23).
    // Ширина — на 0,5 меньше (09.11.2026, пользователь: зазор до рамы 3 мм со всех сторон; при 830 наружная ширина полотна
    // 830,5 — по бокам выходило 2,75)
    [Theory]
    // Высота — на 0,052 больше: после загиба отгибов полотно ровно 2000 / 2010 / 2020 (пользователь: «полотно 2000 ровно»)
    [InlineData(860, 2050, 43, 829.5, 2000.052)]
    [InlineData(860, 2050, 33, 829.5, 2010.052)]
    [InlineData(860, 2050, 23, 829.5, 2020.052)]
    [InlineData(960, 2100, 43, 929.5, 2050.052)]
    public void S63_leaf_follows_order_size_and_sill(int width, int height, int sill, double leafWidth, double leafHeight)
    {
        var plan = FrameDimensions.Plan(63, width, height, sill);
        var leaf = plan.Where(d => d.Component == "Полотно-праве-2-ПК-63-мм" && d.Dimension.EndsWith("@Основа__")).ToList();

        Assert.Equal(new[]
        {
            new FrameDimension("Полотно-2-ПК-63-мм.SLDASM", "Полотно-праве-2-ПК-63-мм", "D38@Основа__", leafWidth, FrameDimension.Shown),
            new FrameDimension("Полотно-2-ПК-63-мм.SLDASM", "Полотно-праве-2-ПК-63-мм", "D43@Основа__", leafHeight, FrameDimension.Shown),
        }, leaf);
    }

    // Ловит: закривашка порога не следует за шириной (в модели 620 при монтажной 860)
    [Theory]
    [InlineData(860, 620)]
    [InlineData(1000, 760)]
    public void S63_threshold_cover_follows_order_width(int width, double length)
    {
        // закривашка — в главной сборке: в подсборке порога её нет, и длина туда не записывалась
        Assert.Equal(new FrameDimension("Дизайнер.SLDASM", "Закривашка", "D2@Основа", length, FrameDimension.Shown),
                     Of(FrameDimensions.Plan(63, width, 2050), "Закривашка"));
    }

    // Ловит: размер двери при загрузке берётся из геометрии сцены — развёрнутое полотно или наличник сбивают замер,
    // и синхронизация записывает в модель не тот размер (было: 960 → 935). Размер читается из самих размеров деталей.
    [Theory]
    [InlineData(880, 2050, 960, 2050)]
    [InlineData(780, 2030, 860, 2030)]
    public void S63_order_size_from_model_dimensions(double rail, double post, int width, int height)
    {
        var read = FrameDimensions.Plan(63, 0, 0)
            .Select(d => d with { ValueMm = d.Component == "Стійка-верхня-2-ПК-63-мм" ? rail : d.Component.StartsWith("Стійка-петльова-права") ? post : double.NaN })
            .ToList();

        Assert.Equal((width, height), DoorTypes.OrderSize(DoorTypes.OfProfile(63), read));
    }

    // Ловит: прочиталось не всё (деталь не загружена, другая серия) — подставляется мусор вместо замера по геометрии
    [Fact]
    public void Order_size_needs_rail_and_post()
    {
        var onlyRail = FrameDimensions.Plan(63, 0, 0).Select(d => d with { ValueMm = d.Component == "Стійка-верхня-2-ПК-63-мм" ? 880 : double.NaN }).ToList();
        Assert.Null(DoorTypes.OrderSize(DoorTypes.OfProfile(63), onlyRail));
        Assert.Null(DoorTypes.OrderSize(DoorTypes.OfProfile(90), FrameDimensions.Plan(63, 960, 2050)));
    }

    // Ловит: для серии без правил приложение пишет в чужие детали
    [Fact]
    public void Unknown_series_has_no_dimensions()
    {
        Assert.Empty(FrameDimensions.Plan(90, 900, 2100));
        Assert.Empty(FrameDimensions.Plan(null, 900, 2100));
    }
}
