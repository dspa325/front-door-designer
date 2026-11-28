using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Добор на монтажной П-образной планке (рама 100 мм): паз = металл + 0,75 + добор 12 + 0,75 + металл,
/// длины — от рамы (по модели при раме 1036 × 2090: планка 2035 / 928, добор 2036,75 / 937,5).</summary>
public class DoborTests
{
    private static double Value(IReadOnlyList<FrameDimension> plan, string component, string dimension) =>
        Assert.Single(plan, d => d.Component == component && d.Dimension == dimension).ValueMm;

    [Fact]
    public void Defaults_reproduce_the_model()
    {
        var plan = Dobor.Plan(100, metalMm: 1, widthMm: 250);

        foreach (var post in new[] { "Монтажна-П-подібна-планка-ліва", "Монтажна-П-подібна-планка-права" })
        {
            Assert.Equal(15.5, Value(plan, post, "D1@Ескіз1"));
            Assert.Equal(1, Value(plan, post, "D7@Листовий метал2"));
            Assert.Equal(2035, Value(plan, post, "D2@Базова кромка"));
        }
        Assert.Equal(15.5, Value(plan, "Монтажна-П-подібна-планка-горизонтальна", "D1@Ескіз1"));
        Assert.Equal(928, Value(plan, "Монтажна-П-подібна-планка-горизонтальна", "D2@Базова кромка"));
        foreach (var post in new[] { "Добір-вертикальний-лівий", "Добір-вертикальний-правий" })
        {
            Assert.Equal(12, Value(plan, post, "D2@Ескіз1"));
            Assert.Equal(250, Value(plan, post, "D4@Ескіз1"));
            Assert.Equal(2036.75, Value(plan, post, "D1@Основа"));
        }
        Assert.Equal(12, Value(plan, "Добір-горизонтальний", "D2@Ескіз1"));
        Assert.Equal(250, Value(plan, "Добір-горизонтальний", "D4@Ескіз1"));
        Assert.Equal(937.5, Value(plan, "Добір-горизонтальний", "D1@Основа"));
    }

    [Fact]
    public void Thicker_metal_widens_the_slot_and_shortens_the_parts()
    {
        var plan = Dobor.Plan(100, metalMm: 1.5, widthMm: 300);

        Assert.Equal(16.5, Value(plan, "Монтажна-П-подібна-планка-ліва", "D1@Ескіз1"));
        Assert.Equal(1.5, Value(plan, "Монтажна-П-подібна-планка-права", "D7@Листовий метал2"));
        Assert.Equal(2034, Value(plan, "Монтажна-П-подібна-планка-ліва", "D2@Базова кромка"));
        Assert.Equal(927, Value(plan, "Монтажна-П-подібна-планка-горизонтальна", "D2@Базова кромка"));
        Assert.Equal(2036.25, Value(plan, "Добір-вертикальний-правий", "D1@Основа"));   // 2034 + 1,5 + 0,75
        Assert.Equal(936.5, Value(plan, "Добір-горизонтальний", "D1@Основа"));
        Assert.Equal(300, Value(plan, "Добір-вертикальний-лівий", "D4@Ескіз1"));
    }

    [Fact]
    public void Writes_into_the_strip_and_dobor_assemblies()
    {
        var plan = Dobor.Plan(100, 1, 250);

        Assert.All(plan.Where(d => d.Component.StartsWith("Монтажная")), d => Assert.Equal("Монтажна-П-подібна-планка.SLDASM", d.Assembly));
        Assert.All(plan.Where(d => d.Component.StartsWith("Добір")), d => Assert.Equal("Добір.SLDASM", d.Assembly));
    }

    [Fact]
    public void Only_the_100_mm_frame_carries_the_strip()
    {
        Assert.Empty(Dobor.Plan(63, 1, 250));
        Assert.Empty(Dobor.Plan(null, 1, 250));
    }
}
