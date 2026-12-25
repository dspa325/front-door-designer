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
    }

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

    [Fact]
    public void PowderColors_InUserOrder() =>
        Assert.Equal(new[] { "9005", "7016", "3590", "1409", "7024", "7036", "9016", "8017", "8019" }, PowderColors.All.Select(c => c.Code));

    [Fact]
    public void Defaults_HingeColor7016() => Assert.Equal("7016", new FrameConstruction().HingeColor);

    [Fact]
    public void DoorConfiguration_DefaultConstruction() => Assert.Equal(43, new DoorConfiguration().FrameSpec.SillHeight);
}
