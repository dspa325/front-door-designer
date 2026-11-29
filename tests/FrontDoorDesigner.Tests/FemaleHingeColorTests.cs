using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Петли «мама» (на полотне) — свой цвет, отдельно от петель «папа» (пользователь, 12.11.2026: «цвета у папа и мама
/// разные» → отдельный цвет «мама»): выбор — во вкладке «Полотно», в SolidWorks — на «Петля-права-мама» / «Петля-ліва-мама».</summary>
public class FemaleHingeColorTests
{
    private static string Hex(System.Windows.Media.Color? c) => c is { } v ? $"#{v.R:X2}{v.G:X2}{v.B:X2}" : "";

    // Ловит: «мама» красится цветом «папа» (или наоборот)
    [Theory]
    [InlineData(HingeSide.Right)]
    [InlineData(HingeSide.Left)]
    public void Plan_paints_female_hinges_with_their_own_colour(HingeSide side)
    {
        var parts = ConstructionPlan.For(63, new FrameConstruction { HingeColor = "9005", FemaleHingeColor = "8017" }, "x", side).Components
            .Where(a => a.Component.StartsWith("Блок-петлів") && a.Component.Split('/')[^1].StartsWith("Петля")).ToList();
        Assert.Equal(6, parts.Count);
        Assert.All(parts.Where(a => a.Component.Contains("-папа-")), a => Assert.Equal(@"x\RAL 9005.p2m", a.AppearanceFile));
        Assert.All(parts.Where(a => a.Component.Contains("-мама-")), a => Assert.Equal(@"x\RAL 8017.p2m", a.AppearanceFile));
    }

    // Ловит: в сцене «мама» — цвет «папа»
    [Fact]
    public void Scene_paints_female_hinges_with_their_own_colour()
    {
        var c = new FrameConstruction { HingeColor = "9005", FemaleHingeColor = "8017" };
        Assert.Equal(PowderColors.Find("9005").Hex.ToUpperInvariant(), Hex(ConstructionLook.ColorOf("Блок-петлів-права-папа-1/Петля-папа-1/Петля-1", c)));
        Assert.Equal(PowderColors.Find("8017").Hex.ToUpperInvariant(), Hex(ConstructionLook.ColorOf("Блок-петлів-права-мама-1/Петля-мама-1/Петля-права-мама-1", c)));
        Assert.NotEqual(ConstructionLook.Key(c), ConstructionLook.Key(c with { FemaleHingeColor = "7016" }));
    }

    // Ловит: перезапуск сбрасывает цвет «мама» (не читается из модели)
    [Fact]
    public void Reading_takes_female_colour_from_model()
    {
        var c = ConstructionReading.Apply(new FrameConstruction(), new ModelConstruction(HingeColor: "9005", FemaleHingeColor: "8017"));
        Assert.Equal(("9005", "8017"), (c.HingeColor, c.FemaleHingeColor));
        Assert.Contains("Петля-права-мама-1", ConstructionPlan.Places(63, HingeSide.Right)!.FemaleHinges!.First());
    }

    // Ловит: в SolidWorks (состояние отображения) не видно цвета «мама», когда он другой
    [Fact]
    public void Display_state_names_female_colour_when_different()
    {
        Assert.Equal("Полотно RAL 9005 · Петлі RAL 7016", ConstructionPlan.DisplayState(new FrameConstruction { LeafColor = "9005" }));
        Assert.Equal("Полотно RAL 9005 · Петлі RAL 7016 · мама RAL 8017",
                     ConstructionPlan.DisplayState(new FrameConstruction { LeafColor = "9005", FemaleHingeColor = "8017" }));
    }
}

/// <summary>Сопряжения полотна в «2-ПК-63-мм» («Збіг1…», «Ліва · Збіг1…») погашены у обоих полотен: в главной
/// сборке полотно держит механизм открывания (петли, блокировка с «мама»), «2-ПК» в ней гибкая — включённые сопряжения
/// переопределяли сборку (пользователь, 13.11.2026, «Что неверно»: 9 предупреждений, пропали после гашения).</summary>
public class LeafMateTests
{
    private static readonly string[] Names = ["Збіг1", "Збіг2", "Збіг3", "Ширина1", "Відстань1"];

    // Ловит: сопряжение полотна в «2-ПК» включено (сборка переопределена) или забыто
    [Theory]
    [InlineData(HingeSide.Right)]
    [InlineData(HingeSide.Left)]
    public void Leaf_mates_in_door_assembly_are_suppressed(HingeSide side)
    {
        var plan = FrameSide.Mates(63, side);
        Assert.Equal(Names.Concat(Names.Select(n => "Ліва · " + n)).Order(), plan.Select(m => m.Mate).Order());
        Assert.All(plan, m => Assert.Equal("2-ПК-63-мм.SLDASM", m.Assembly));
        Assert.All(plan, m => Assert.False(m.Active));
        Assert.Empty(FrameSide.Mates(100, side));
    }
}

/// <summary>Полотно растёт вниз при пороге ниже 43 (пользователь, 13.11.2026): деталь полотна в «Полотно-2-ПК-63-мм» (не сопряжена)
/// опускается на (43 − порог) мм — её высота D43 растёт вверх от низа (отверстия считаются от низа), а верх и петли остаются.</summary>
public class LeafShiftTests
{
    // Ловит: полотно не опускается при пороге 33/23 (залезает под верхнюю стойку) или опускается при 43; при другой высоте
    // двери сползает (полный тест 13.11.2026: при 2000 и 2150 верх полотна на 50 ниже — держится за верхнюю петлю, растёт от низа)
    [Theory]
    [InlineData(43, 2050, 0)]
    [InlineData(33, 2050, -10)]
    [InlineData(23, 2050, -20)]
    [InlineData(43, 2000, 50)]
    [InlineData(33, 2150, -110)]
    public void Leaf_keeps_its_top_for_any_sill_and_height(int sill, int height, double y)
    {
        var plan = FrameSide.LeafShift(63, sill, height);
        Assert.Equal(2, plan.Count);
        Assert.All(plan, s => Assert.Equal("Полотно-2-ПК-63-мм.SLDASM", s.Assembly));
        Assert.Contains(plan, s => s.Component == "Полотно-праве-2-ПК-63-мм");
        Assert.Contains(plan, s => s.Component == "Полотно-ліва-2-ПК-63-мм");
        Assert.All(plan, s => Assert.Equal(y, s.YMm, 6));
        Assert.Empty(FrameSide.LeafShift(100, sill, height));
    }
}

/// <summary>Открывание в SolidWorks — значением предела «Відкривання · назовні 0…110°». В модели его диапазон хранится как
/// −110°…0° (13.11.2026): +90° SolidWorks отклонял («вне диапазона»), полотно не открывалось. Знак — по диапазону предела.</summary>
public class LeafLimitTests
{
    private static double Rad(double deg) => deg * Math.PI / 180;

    // Ловит: угол ставится со знаком, которого нет в диапазоне предела (полотно не открывается)
    [Theory]
    [InlineData(-110, 0, 90, -90)]
    [InlineData(0, 110, 90, 90)]
    [InlineData(-110, 0, 0, 0)]
    [InlineData(-110, 0, 0.5, -0.5)]
    public void Opening_angle_takes_sign_of_limit_range(double min, double max, double degrees, double expected) =>
        Assert.Equal(Rad(expected), FrontDoorDesigner.Services.SolidWorksService.LeafLimitRadians(degrees, Rad(min), Rad(max)), 9);
}
