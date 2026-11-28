using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Тип конструкции «Тип 5»: лист = металл + краска, свои толщины у каждого порога, нержавейка без краски,
/// счётчик толщины (шаг 0,1, минимумы), шесть порошковых цветов.</summary>
public class FrameConstructionTests
{
    // Ловит: краска не прибавляется к листу стойки или неверные значения по умолчанию
    [Fact]
    public void Defaults_PostSheetIsMetal_FinishedHasPaintBothSides()
    {
        // в SolidWorks — металл; готовый лист — металл + краска с двух сторон (10.11.2026, вариант «А»)
        Assert.Equal(1.0, new FrameConstruction().PostSheetMm, 3);
        Assert.Equal(1.5, new FrameConstruction().PostFinishedMm, 3);
    }

    // Ловит: нержавеющему порогу добавляется краска
    [Fact]
    public void StainlessSill_SheetIsMetalOnly() =>
        Assert.Equal(1.5, new FrameConstruction { SillMaterial = SillMaterial.Stainless }.WithSill(23, new(1.5, 0.4)).SillSheetMm(23), 3);

    // Ловит: правка одного окна порога меняет толщины других
    [Fact]
    public void WithSill_ChangesOnlyThatHeight()
    {
        var c = new FrameConstruction().WithSill(33, new(2.0, 0.3));
        Assert.Equal(new SillSpec(2.0, 0.3), c.Sill(33));
        Assert.Equal(new SillSpec(), c.Sill(43));
        Assert.Equal(new SillSpec(), c.Sill(23));
    }

    [Fact]
    public void Sill_UnknownHeight_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => new FrameConstruction().Sill(30));

    // Ловит: 1,0 + 0,1 = 1,0999…; спуск ниже минимума
    [Theory]
    [InlineData(1.0, 0.1, 0.5, 1.1)]
    [InlineData(0.5, -0.1, 0.5, 0.5)]
    [InlineData(0.05, -0.1, 0, 0)]
    [InlineData(0.25, 0.05, 0, 0.3)]
    [InlineData(0.95, 0.1, 0.5, 1.0)]    // не по сетке (0,95 из модели) — к сетке в сторону нажатия, а не 1,05
    [InlineData(0.95, -0.1, 0.5, 0.9)]
    public void Step_AddsAndClamps(double v, double d, double min, double expected) => Assert.Equal(expected, ThicknessInput.Step(v, d, min));

    // Ловит: «1,3» с запятой не принимается; мусор превращается в 0
    [Theory]
    [InlineData("1,3", 1.3)]
    [InlineData("1.3", 1.3)]
    [InlineData(" 0,25 ", 0.25)]
    [InlineData("", null)]
    [InlineData("abc", null)]
    [InlineData("NaN", null)]
    [InlineData("Infinity", null)]
    [InlineData("1e3", null)]
    public void Parse_AcceptsCommaAndDot_RejectsGarbage(string text, double? expected) => Assert.Equal(expected, ThicknessInput.Parse(text));

    // Ловит: «13» или «125» вместо «1,3»/«1,25» уходит в SolidWorks — лист не строится, компенсация уходит в минус
    [Theory]
    [InlineData(13, 0, 0.5, 3.0, 3.0)]
    [InlineData(125, 0, 0, 1.0, 1.0)]
    [InlineData(2.95, 0.1, 0.5, 3.0, 3.0)]
    public void Step_ClampsToMaximum(double v, double d, double min, double max, double expected) =>
        Assert.Equal(expected, ThicknessInput.Step(v, d, min, max));

    [Fact]
    public void Limits_MetalUpTo3_PaintUpTo1()
    {
        Assert.Equal(3.0, ThicknessInput.MaxMetalMm);
        Assert.Equal(1.0, ThicknessInput.MaxPaintMm);
    }

    [Fact]
    public void PowderColors_InUserOrder() =>
        Assert.Equal(new[] { "9005", "7016", "3590", "1409", "7024", "7036", "9016", "8017", "8019" }, PowderColors.All.Select(c => c.Code));

    [Fact]
    public void Nearest_FindsClosestByRgb() => Assert.Equal("9005", PowderColors.Nearest("#141516").Code);

    [Fact]
    public void Defaults_HingeColor7016() => Assert.Equal("7016", new FrameConstruction().HingeColor);

    [Fact]
    public void DoorConfiguration_DefaultConstruction() => Assert.Equal(43, new DoorConfiguration().FrameSpec.SillHeight);

    // Ловит: покраску нельзя выставить 0,15 или 0,25 — шаг покраски 0,05 мм (у металла 0,1)
    [Theory]
    [InlineData(0.1, 1, 0.15)]
    [InlineData(0.2, 1, 0.25)]
    [InlineData(0.25, -1, 0.2)]
    [InlineData(0.0, -1, 0.0)]
    public void Paint_steps_by_five_hundredths(double paint, int direction, double expected)
    {
        Assert.Equal(expected, ThicknessInput.Step(paint, direction * ThicknessInput.PaintStepMm, ThicknessInput.MinPaintMm, ThicknessInput.MaxPaintMm));
    }
}
