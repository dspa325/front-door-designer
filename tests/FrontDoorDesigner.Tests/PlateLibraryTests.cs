using System.Linq;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Пластины — одна деталь библиотеки «Пластина.SLDPRT» с конфигурациями «58x32.5», «58x100», «58x140» (пользователь,
/// 25.11.2026: «Пластины (в имени убрать размер)», «Да, объедини»). Вид пластины — конфигурация, а не файл. Пластины — компоненты
/// главной сборки «Дизайнер» (пользователь, 25.11.2026: «убери их из внутри подсборок стоек … пластины в главной сборке»),
/// в папке «Бібліотека» → «Пластини», имена «Пластина-1 … -23».</summary>
public class PlateLibraryTests
{
    private const string Top = "Дизайнер.SLDASM";

    private static RawMesh M(string name) => new(name, [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], System.Windows.Media.Colors.Gray, 1);

    // Ловит: смена стороны двери гасит и включает пластины в подсборках стоек, где их больше нет, — компоненты не находятся
    [Theory]
    [InlineData(HingeSide.Left)]
    [InlineData(HingeSide.Right)]
    public void Side_switch_finds_the_plates_in_the_main_assembly(HingeSide side)
    {
        var plan = FrameSide.Plan(63, side);
        bool left = side == HingeSide.Left;
        Assert.DoesNotContain(plan, s => s.Component.StartsWith("Пластина-") && s.Assembly != Top);
        // 58×32,5 вверху и внизу стоек: замковая и петлевая
        Assert.All(new[] { 12, 13, 22, 23 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", left), plan));
        Assert.All(new[] { 7, 8, 17, 18 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", !left), plan));
        // 58×100: три замковой стойки и одна петлевой
        Assert.All(new[] { 9, 10, 11, 19 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", left), plan));
        Assert.All(new[] { 2, 5, 6, 14 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", !left), plan));
        // 58×140 у петель
        Assert.All(new[] { 20, 21 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", left), plan));
        Assert.All(new[] { 15, 16 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", !left), plan));
        // три пластины верхней стойки стоят при любой стороне
        Assert.DoesNotContain(plan, s => s.Component is "Пластина-1" or "Пластина-3" or "Пластина-4");
    }

    // Ловит: при переводе стороны конфигурациями пластины главной сборки остаются на прежней стороне
    [Fact]
    public void Plates_switch_with_the_top_level_hardware_when_the_side_goes_by_configurations()
    {
        var plan = FrameSide.ConfigPlan(63, HingeSide.Left)!;
        Assert.Contains(new ComponentSwitch(Top, "Пластина-19", true), plan.Rest);
        Assert.Contains(new ComponentSwitch(Top, "Пластина-14", false), plan.Rest);
    }
}
