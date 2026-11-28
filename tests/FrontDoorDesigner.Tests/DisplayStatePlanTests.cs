using System.Linq;
using FrontDoorDesigner.Model;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Цвет в SolidWorks — состояниями отображения (пользователь, 25.11.2026: «цель — изменять состояние отображения»;
/// «У каждой сборки свои»): у «Рама», «Полотно» и порога есть состояния с именами красок («RAL 7016», «Оцинковка»,
/// «Нержавейка»). Приложение не перекрашивает детали (общие детали библиотеки красить нельзя — они одни на все типы),
/// а выбирает узлу состояние: в сборке двери — раме и полотну, в раме — порогу.</summary>
public class DisplayStatePlanTests
{
    private const string Door = "2-ПК-63-мм.SLDASM", Frame = "Рама-2-ПК-63-мм.SLDASM", Top = "Дизайнер.SLDASM";
    private static ConstructionWrite Plan(FrameConstruction c) => ConstructionPlan.For(63, c, @"D:\Вид");

    // Ловит: цвет рамы пишется видом на детали стоек (общие детали перекрашиваются для всех типов сразу)
    [Fact]
    public void Frame_colour_selects_the_frame_state_in_the_door_assembly()
    {
        var w = Plan(new FrameConstruction { FrameColor = "3590" });
        Assert.Contains(new ComponentDisplayState(Door, "Рама-2-ПК-63-мм", "RAL 3590", ConstructionPlan.AppState), w.States);
        Assert.Empty(w.Parts);   // ни стойки, ни пластины, ни порог с закривашкой видом детали не красятся
    }

    // Ловит: цвет полотна пишется видом верхней сборки — он перекрывает состояние самого полотна, переключение не видно
    [Fact]
    public void Leaf_colour_selects_the_leaf_state_in_the_door_assembly()
    {
        var w = Plan(new FrameConstruction { FrameColor = "7016", LeafColor = "9005" });
        Assert.Contains(new ComponentDisplayState(Door, "Полотно-2-ПК-63-мм", "RAL 9005", ConstructionPlan.AppState), w.States);
        Assert.DoesNotContain(w.Components, a => a.Component.EndsWith("Полотно-2-ПК-63-мм-1"));
    }

    // Ловит: готовые состояния двери («RAL 7016» — рама и полотно одного цвета) портятся записью приложения с разными цветами
    [Fact]
    public void Door_uses_its_own_state_so_that_presets_stay_intact()
    {
        var w = Plan(new FrameConstruction { FrameColor = "7016", LeafColor = "9005" });
        Assert.Contains(new ComponentDisplayState(Top, "2-ПК-63-мм", ConstructionPlan.AppState), w.States);
        Assert.All(w.States.Where(s => s.Assembly == Door), s => Assert.Equal(ConstructionPlan.AppState, s.ParentState));
        Assert.DoesNotContain(ConstructionPlan.AppState, new[] { "RAL 7016", "Оцинковка", "Нержавійка" });
    }

    // Ловит: порог красится цветом рамы при нержавейке или при краске 0; состояние порога пишется не в то состояние рамы
    [Theory]
    [InlineData(SillMaterial.Paint, 0.1, "RAL 8017")]
    [InlineData(SillMaterial.Paint, 0.0, "Оцинковка")]
    [InlineData(SillMaterial.Stainless, 0.1, "Нержавійка")]
    public void Sill_state_follows_its_material_inside_the_frame_state(SillMaterial material, double sillPaint, string expected)
    {
        var c = new FrameConstruction { FrameColor = "8017", SillMaterial = material, SillHeight = 33 }.WithSill(33, new SillSpec(1.0, sillPaint));
        var w = Plan(c);
        Assert.Contains(new ComponentDisplayState(Frame, "Стійка-нижня-поріг-2-ПК-63-мм", expected, "RAL 8017"), w.States);
    }

    // Ловит: при краске стоек 0 рама остаётся в состоянии RAL
    [Fact]
    public void Unpainted_frame_selects_the_galvanized_state()
    {
        var w = Plan(new FrameConstruction { FrameColor = "8017", PostPaintMm = 0 });
        Assert.Contains(w.States, s => s.Assembly == Door && s.Component == "Рама-2-ПК-63-мм" && s.State == "Оцинковка");
        Assert.Contains(w.States, s => s.Assembly == Frame && s.ParentState == "Оцинковка");
    }

    // Ловит: порядок записи — верхняя сборка ссылается на состояние двери, которого ещё нет, или порог пишется раньше,
    // чем рама получила своё состояние
    [Fact]
    public void States_are_written_from_the_door_down_and_the_top_reference_last()
    {
        var states = Plan(new FrameConstruction()).States;
        Assert.Equal(new[] { Door, Door, Frame }, states.Take(3).Select(s => s.Assembly));
        Assert.All(states.Skip(3), s => Assert.Equal(Top, s.Assembly));
        Assert.Equal("2-ПК-63-мм", states[^1].Component);
    }

    // Ловит: пластины, перенесённые из стоек в главную сборку (пользователь, 25.11.2026: «пластины в главной сборке»), остаются
    // некрашеными — раньше они красились вместе с рамой («при выборе цвета стойки пластины подхватывают этот цвет»)
    [Theory]
    [InlineData(1, "RAL 3590")]
    [InlineData(0, "Оцинковка")]
    public void Plates_in_the_main_assembly_follow_the_frame_state(double postPaintMm, string expected)
    {
        var w = Plan(new FrameConstruction { FrameColor = "3590", PostPaintMm = postPaintMm });
        var plates = w.States.Where(s => s.Component.StartsWith("Пластина-")).ToList();
        Assert.Equal(23, plates.Count);
        Assert.All(plates, s => Assert.Equal(new ComponentDisplayState(Top, s.Component, expected), s));
        Assert.Contains(plates, s => s.Component == "Пластина-23");
    }

    // Ловит: чтение цвета смотрит не туда, куда пишет запись
    [Theory]
    [InlineData(HingeSide.Left)]
    [InlineData(HingeSide.Right)]
    public void Places_point_to_the_components_whose_states_are_written(HingeSide hinge)
    {
        var p = ConstructionPlan.Places(63, hinge)!;
        var w = ConstructionPlan.For(63, new FrameConstruction(), "", hinge);
        Assert.Contains(w.States, s => s.Assembly == p.DoorAssembly && s.Component == p.FrameNode);
        Assert.Contains(w.States, s => s.Assembly == p.DoorAssembly && s.Component == p.LeafNode);
        Assert.Contains(w.States, s => s.Assembly == p.SillAssembly && s.Component == p.SillComponent);
    }

    // Ловит: имя состояния не читается как краска («RAL 7024» → 7024), нержавейка порога не узнаётся, оцинковка считается цветом
    [Theory]
    [InlineData("RAL 7024", "7024")]
    [InlineData("ral 9016", "9016")]
    [InlineData("Нержавійка", ConstructionReading.Stainless)]
    [InlineData("Оцинковка", null)]
    [InlineData("Стан відображення-5", null)]
    [InlineData("Застосунок", null)]
    public void State_name_reads_back_as_a_look(string state, string? look) =>
        Assert.Equal(look, ConstructionReading.LookOf(state));

    // Ловит: порог «без краски» (состояние «Оцинковка») читается по старому виду детали как нержавейка; чужое состояние
    // («Состояние отображения-2») принимается за ответ, и прежнее чтение по видам не срабатывает
    [Theory]
    [InlineData("Нержавійка", true)]
    [InlineData("RAL 8017", false)]
    [InlineData("Оцинковка", false)]
    [InlineData("Стан відображення-2", null)]
    [InlineData("", null)]
    public void Sill_state_tells_whether_the_sill_is_stainless(string state, bool? stainless) =>
        Assert.Equal(stainless, ConstructionReading.SillStainlessOf(state));

    // Ловит: правила есть только для 63 — у других типов ничего не пишется
    [Fact]
    public void Other_profiles_write_no_states() => Assert.Empty(ConstructionPlan.For(100, new FrameConstruction(), "x").States);
}
