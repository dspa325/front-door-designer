using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Сторона петель конфигурациями «Ліва»/«Права» (пользователь, 20.11.2026: «да, переводи», «не забудь про 63»):
/// у подсборки двери и у блоков петель — одноимённые конфигурации; замер на двери 100 — 3,4 с против 9,7 с гашением.</summary>
public class SideConfigurationTests
{
    private const string Top = "Дизайнер.SLDASM";

    // Ловит: дверь 100 переключается не конфигурацией, не та конфигурация у стороны, блок петель пропущен
    [Theory]
    [InlineData(HingeSide.Left, "Ліва")]
    [InlineData(HingeSide.Right, "Права")]
    public void S100_side_is_one_configuration_for_door_and_hinge_blocks(HingeSide side, string configuration)
    {
        var plan = FrameSide.ConfigPlan(100, side);

        Assert.NotNull(plan);
        Assert.Equal(new[]
        {
            new ComponentConfiguration(Top, "2-ПК-100-мм", configuration),
            new ComponentConfiguration(Top, "Блок-петлів-права-папа", configuration),
            new ComponentConfiguration(Top, "Блок-петлів-права-мама", configuration),
            new ComponentConfiguration(Top, "Блок-петлів-ліва-папа", configuration),
            new ComponentConfiguration(Top, "Блок-петлів-ліва-мама", configuration),
        }, plan!.Configurations);
        Assert.Empty(plan.Rest);
    }

    // Ловит: у двери 63 первой идёт не дверь (по ней читается сторона и решается, переведена ли модель)
    [Theory]
    [InlineData(HingeSide.Left, "Ліва")]
    [InlineData(HingeSide.Right, "Права")]
    public void S63_side_starts_with_the_door_assembly(HingeSide side, string configuration)
    {
        var plan = FrameSide.ConfigPlan(63, side)!;

        Assert.Equal(new ComponentConfiguration(Top, "2-ПК-63-мм", configuration), plan.Configurations[0]);
        Assert.Equal(5, plan.Configurations.Count);
        Assert.All(plan.Configurations, c => Assert.Equal(configuration, c.Configuration));
    }

    // Ловит: при левой двери показано правое полотно — у сборки полотна 63 больше нет конфигураций «Ліва»/«Права» (они
    // называются как у детали, «поріг [NN мм]»), и полотно своей стороны включается гашением внутри показанной конфигурации
    [Theory]
    [InlineData(HingeSide.Left)]
    [InlineData(HingeSide.Right)]
    public void S63_leaf_of_the_side_is_switched_inside_the_leaf_assembly(HingeSide side)
    {
        bool left = side == HingeSide.Left;
        Assert.Equal(new[]
        {
            new ComponentSwitch("Полотно-2-ПК-63-мм.SLDASM", "Полотно-ліве-2-ПК-63-мм", left),
            new ComponentSwitch("Полотно-2-ПК-63-мм.SLDASM", "Полотно-праве-2-ПК-63-мм", !left),
            // стойки тоже: у их подсборок конфигурации — виды профиля, стороны там нет (26.11.2026: левая дверь показывала правые стойки)
            new ComponentSwitch("Стійка-петльова-2-ПК-63-мм.SLDASM", "Стійка-петльова-ліва-2-ПК-63-мм", left),
            new ComponentSwitch("Стійка-петльова-2-ПК-63-мм.SLDASM", "Стійка-петльова-права-2-ПК-63-мм", !left),
            new ComponentSwitch("Стійка-замкова-2-ПК-63-мм.SLDASM", "Стійка-замкова-ліва-2-ПК-63-мм", left),
            new ComponentSwitch("Стійка-замкова-2-ПК-63-мм.SLDASM", "Стійка-замкова-права-2-ПК-63-мм", !left),
        }, FrameSide.ConfigPlan(63, side)!.Inside);
        // у двери 100 полотно по-прежнему ведут конфигурации стороны
        Assert.Empty(FrameSide.ConfigPlan(100, side)!.Inside);
    }

    // Ловит: фурнитура 63 в верхней сборке (заглушки, антисрез, коробочки, ванночки) перестала переключаться —
    // конфигурация двери её не трогает; или в «остаток» попали детали подсборок и блоки петель (их ведёт конфигурация)
    [Theory]
    [InlineData(HingeSide.Left)]
    [InlineData(HingeSide.Right)]
    public void S63_rest_is_the_top_level_hardware_of_the_old_plan(HingeSide side)
    {
        var rest = FrameSide.ConfigPlan(63, side)!.Rest;
        var expected = FrameSide.Plan(63, side)
            .Where(s => s.Assembly == Top && !s.Component.StartsWith("Блок-петлів", StringComparison.Ordinal)).ToList();

        Assert.Equal(expected, rest);
        Assert.Equal(57, rest.Count);   // 27 — фурнитура, 20 — пластины рамы и 10 — детали каркаса полотна, перенесённые в главную сборку
        Assert.Contains(new ComponentSwitch(Top, "Лижа-верхня-2", side == HingeSide.Left), rest);
        Assert.Contains(new ComponentSwitch(Top, "Пластина-19", side == HingeSide.Left), rest);
        Assert.Contains(new ComponentSwitch(Top, "Заглушка-анкерна-5", side == HingeSide.Left), rest);
        Assert.Contains(new ComponentSwitch(Top, "Ексцентрик-1", side == HingeSide.Right), rest);
    }

    // Ловит: тип без конфигураций стороны получает план (и приложение ищет в модели то, чего нет)
    [Theory]
    [InlineData(90)]
    [InlineData(120)]
    [InlineData(null)]
    public void Other_series_have_no_configuration_plan(int? profileMm) =>
        Assert.Null(FrameSide.ConfigPlan(profileMm, HingeSide.Left));

    // Ловит: сторона при загрузке читается не из конфигурации двери, или старая модель («По умолчанию») принята за сторону
    [Theory]
    [InlineData("Ліва", HingeSide.Left)]
    [InlineData("Права", HingeSide.Right)]
    public void Side_is_read_from_the_door_configuration(string configuration, HingeSide side) =>
        Assert.Equal(side, FrameSide.SideOf(configuration));

    [Theory]
    [InlineData("За замовчуванням")]
    [InlineData("За замовчуванням")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_configurations_are_not_a_side(string? configuration) =>
        Assert.Null(FrameSide.SideOf(configuration));

    // Ловит: имя конфигурации стороны разошлось с чтением стороны
    [Theory]
    [InlineData(HingeSide.Left)]
    [InlineData(HingeSide.Right)]
    public void Configuration_name_round_trips(HingeSide side) =>
        Assert.Equal(side, FrameSide.SideOf(FrameSide.ConfigurationOf(side)));
}
