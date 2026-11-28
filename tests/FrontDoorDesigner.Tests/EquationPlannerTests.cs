using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Правила записи переменных в диспетчер уравнений SolidWorks.
/// Главное: Live Sync (addMissing = false) не трогает чужие документы и не добавляет переменные.</summary>
public class EquationPlannerTests
{
    private static readonly (string, string)[] Desired =
    {
        ("Door_Width", "860"),
        ("Door_Height", "2200"),
        ("Leaf_Width", "700"),
    };

    // Ловит: Live Sync меняет документ без маркера Door_Width — например, чужую модель пользователя
    [Fact]
    public void Live_sync_leaves_document_without_marker_untouched()
    {
        var existing = new[] { "\"Length\"= 2070", "\"Width\"= 860" };

        var plan = EquationPlanner.Plan(existing, Desired, addMissing: false);

        Assert.Empty(plan);
    }

    // Ловит: Live Sync переписывает совпавшие по имени переменные в документе без маркера.
    // Реальный случай: в сборке пользователя есть "Inlay_Count" и "Hinge_Right", но нет "Door_Width"
    [Fact]
    public void Live_sync_does_not_rewrite_matching_names_without_marker()
    {
        var existing = new[] { "\"Length\"= 2070", "\"Inlay_Count\" = 3", "\"Hinge_Right\" = 1" };
        var desired = new[] { ("Door_Width", "860"), ("Inlay_Count", "5"), ("Hinge_Right", "0") };

        var plan = EquationPlanner.Plan(existing, desired, addMissing: false);

        Assert.Empty(plan);
    }

    // Ловит: изменённое значение не записывается или пишется не в ту строку диспетчера
    [Fact]
    public void Live_sync_updates_changed_variable_in_place()
    {
        var existing = new[] { "\"Length\"= 2070", "\"Door_Width\" = 860", "\"Door_Height\" = 2070" };

        var plan = EquationPlanner.Plan(existing, Desired, addMissing: false);

        var action = Assert.Single(plan);
        Assert.Equal(2, action.Index);
        Assert.Equal("\"Door_Height\" = 2200", action.Equation);
    }

    // Ловит: Live Sync добавляет недостающие переменные — это право только ручной отправки
    [Fact]
    public void Live_sync_never_adds_missing_variables()
    {
        var existing = new[] { "\"Door_Width\" = 860", "\"Door_Height\" = 2200" };

        var plan = EquationPlanner.Plan(existing, Desired, addMissing: false);

        Assert.Empty(plan);
    }

    // Ловит: лишнее перестроение модели из-за пробелов вокруг «=», которые SolidWorks расставляет по-своему
    [Fact]
    public void Same_value_with_different_spacing_is_not_rewritten()
    {
        var existing = new[] { "\"Door_Width\"= 860", "\"Door_Height\"=2200" };

        var plan = EquationPlanner.Plan(existing, Desired, addMissing: false);

        Assert.Empty(plan);
    }

    // Ловит: имя в другом регистре считается новой переменной — SolidWorks получил бы дубль
    [Fact]
    public void Variable_names_match_case_insensitively()
    {
        var existing = new[] { "\"door_width\" = 900", "\"Door_Height\" = 2200" };

        var plan = EquationPlanner.Plan(existing, Desired, addMissing: false);

        var action = Assert.Single(plan);
        Assert.Equal(0, action.Index);
        Assert.Equal("\"Door_Width\" = 860", action.Equation);
    }

    // Ловит: ручная отправка не добавляет недостающие переменные (иначе документ никогда не «подключится»)
    [Fact]
    public void Manual_send_adds_missing_variables_after_updates()
    {
        var existing = new[] { "\"Door_Width\" = 900" };

        var plan = EquationPlanner.Plan(existing, Desired, addMissing: true);

        Assert.Equal(3, plan.Count);
        Assert.Equal(new EquationAction(0, "\"Door_Width\" = 860"), plan[0]);
        Assert.Equal(new EquationAction(null, "\"Door_Height\" = 2200"), plan[1]);
        Assert.Equal(new EquationAction(null, "\"Leaf_Width\" = 700"), plan[2]);
    }

    // Ловит: ручная отправка трогает собственные уравнения пользователя (Length, Width)
    [Fact]
    public void Manual_send_keeps_user_equations_intact()
    {
        var existing = new[] { "\"Length\"= 2070", "\"Width\"= 860" };

        var plan = EquationPlanner.Plan(existing, Desired, addMissing: true);

        Assert.All(plan, a => Assert.Null(a.Index));
        Assert.Equal(3, plan.Count);
    }
}
