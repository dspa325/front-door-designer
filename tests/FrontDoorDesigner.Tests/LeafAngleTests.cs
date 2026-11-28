using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Угол открывания полотна по пределу «Відкривання» в SolidWorks.</summary>
public class LeafAngleTests
{
    // Ловит: открытое на 110° полотно SolidWorks отдаёт как «250°» — программа считала дверь открытой на 250°
    [Theory]
    [InlineData(0, 0)]
    [InlineData(110, 110)]
    [InlineData(250, 110)]
    [InlineData(359.5, 0.5)]
    [InlineData(-30, 30)]
    public void Limit_value_becomes_opening_angle(double limitDegrees, double opened) =>
        Assert.Equal(opened, SolidWorksService.LeafDegrees(limitDegrees * Math.PI / 180), 6);

    // Ловит: полотно идёт значением предела «Відкривання» шагами по 40° от нынешнего угла к нужному; ровно на границе предела
    // SolidWorks значение не принимает (110° — отказ) — последний шаг чуть внутри; за предел — не дальше границы
    [Fact]
    public void Steps_go_by_40_degrees_and_stop_just_inside_the_limit()
    {
        var open = SolidWorksService.LeafSteps(0, 110, 0, 110);
        Assert.Equal(3, open.Count);
        Assert.Equal(40, open[0], 6);
        Assert.All(open.Zip(open.Skip(1)), p => Assert.True(p.Second - p.First <= 40 + 1e-9 && p.Second > p.First));
        Assert.True(open[^1] < 110 && open[^1] > 110 - 1e-3);

        var close = SolidWorksService.LeafSteps(110, 0, 0, 110);
        Assert.Equal(0, close[^1], 9);
        Assert.All(close.Zip(close.Skip(1)), p => Assert.True(p.First - p.Second <= 40 + 1e-9 && p.Second < p.First));

        Assert.True(SolidWorksService.LeafSteps(30, 150, 0, 110)[^1] < 110);
        Assert.Empty(SolidWorksService.LeafSteps(30, 30.2, 0, 110));
    }
}
