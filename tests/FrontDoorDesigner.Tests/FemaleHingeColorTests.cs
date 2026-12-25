using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Петли «мама» (на полотне) — свой цвет, отдельно от петель «папа» (пользователь, 12.11.2026: «цвета у папа и мама
/// разные» → отдельный цвет «мама»): выбор — во вкладке «Полотно», в SolidWorks — на «Петля-права-мама» / «Петля-ліва-мама».</summary>
public class FemaleHingeColorTests
{
    private static string Hex(System.Windows.Media.Color? c) => c is { } v ? $"#{v.R:X2}{v.G:X2}{v.B:X2}" : "";

    // Ловит: перезапуск сбрасывает цвет «мама» (не читается из модели)
    [Fact]
    public void Reading_takes_female_colour_from_model()
    {
        var c = ConstructionReading.Apply(new FrameConstruction(), new ModelConstruction(HingeColor: "9005", FemaleHingeColor: "8017"));
        Assert.Equal(("9005", "8017"), (c.HingeColor, c.FemaleHingeColor));
        Assert.Contains("Петля-права-мама-1", ConstructionPlan.Places(63, HingeSide.Right)!.FemaleHinges!.First());
    }
}

/// <summary>Сопряжения полотна в «2-ПК-63-мм» («Збіг1…», «Ліва · Збіг1…») погашены у обоих полотен: в главной
/// сборке полотно держит механизм открывания (петли, блокировка с «мама»), «2-ПК» в ней гибкая — включённые сопряжения
/// переопределяли сборку (пользователь, 13.11.2026, «Что неверно»: 9 предупреждений, пропали после гашения).</summary>
public class LeafMateTests
{
    private static readonly string[] Names = ["Збіг1", "Збіг2", "Збіг3", "Ширина1", "Відстань1"];
}

/// <summary>Полотно растёт вниз при пороге ниже 43 (пользователь, 13.11.2026): деталь полотна в «Полотно-2-ПК-63-мм» (не сопряжена)
/// опускается на (43 − порог) мм — её высота D43 растёт вверх от низа (отверстия считаются от низа), а верх и петли остаются.</summary>
public class LeafShiftTests
{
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

    // Ловит: из закрытого положения SolidWorks берёт зеркальное решение предела — полотно открывается внутрь, сквозь раму (23.12.2026:
    // закрытое полотно Z −11…72, петли Z ≈ 65; открылось до Z −497…76 вместо 3…611)
    [Theory]
    [InlineData(0.030, 0.065, -0.210, true)]    // ушло от петель — внутрь
    [InlineData(0.030, 0.065, 0.307, false)]    // к петлям — наружу
    [InlineData(0.030, 0.030, -0.210, false)]   // петли на середине полотна — сторону не определить
    public void Leaf_that_went_away_from_the_hinges_opened_inward(double closedMid, double hinge, double openMid, bool inward) =>
        Assert.Equal(inward, FrontDoorDesigner.Services.SolidWorksService.LeafOpenedInward(closedMid, hinge, openMid));
}
