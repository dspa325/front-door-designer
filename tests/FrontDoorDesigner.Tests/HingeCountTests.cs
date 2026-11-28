using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Количество петель: 3 — все включены, 2 — средняя петля погашена в блоках выбранной стороны
/// («Петля-папа-2» в блоке «папа», «Петля-мама-2» в блоке «мама»).</summary>
public class HingeCountTests
{
    // Ловит: при двух петлях средняя остаётся, при трёх — погашена; гасится петля в блоке другой стороны;
    // крайние петли выбранной стороны остаются погашенными, если в модели их погасили (в блоке «ліва-папа» были погашены все три)
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void S63_hinges_follow_count_right(int count, bool middle)
    {
        Assert.Equal(new[]
        {
            new ComponentSwitch("Блок-петлів-права-папа.SLDASM", "Петля-папа-1", true),
            new ComponentSwitch("Блок-петлів-права-папа.SLDASM", "Петля-папа-2", middle),
            new ComponentSwitch("Блок-петлів-права-папа.SLDASM", "Петля-папа-3", true),
            new ComponentSwitch("Блок-петлів-права-мама.SLDASM", "Петля-мама-1", true),
            new ComponentSwitch("Блок-петлів-права-мама.SLDASM", "Петля-мама-2", middle),
            new ComponentSwitch("Блок-петлів-права-мама.SLDASM", "Петля-мама-3", true),
        }, FrameHinges.Plan(63, HingeSide.Right, count));
    }

    // слева — зеркальные узлы «Петля-папа-ліва» и «Петля-мама-ліва»
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void S63_hinges_follow_count_left(int count, bool middle)
    {
        Assert.Equal(new[]
        {
            new ComponentSwitch("Блок-петлів-ліва-папа.SLDASM", "Петля-папа-ліва-1", true),
            new ComponentSwitch("Блок-петлів-ліва-папа.SLDASM", "Петля-папа-ліва-2", middle),
            new ComponentSwitch("Блок-петлів-ліва-папа.SLDASM", "Петля-папа-ліва-3", true),
            new ComponentSwitch("Блок-петлів-ліва-мама.SLDASM", "Петля-мама-ліва-1", true),
            new ComponentSwitch("Блок-петлів-ліва-мама.SLDASM", "Петля-мама-ліва-2", middle),
            new ComponentSwitch("Блок-петлів-ліва-мама.SLDASM", "Петля-мама-ліва-3", true),
        }, FrameHinges.Plan(63, HingeSide.Left, count));
    }

    // Ловит: количество петель при загрузке читается не по средней петле
    [Fact]
    public void Middle_switch_is_the_one_to_read() =>
        Assert.Equal("Петля-папа-2", FrameHinges.Middle(FrameHinges.Plan(63, HingeSide.Right, 3))!.Component);

    [Fact]
    public void Unknown_series_has_no_hinge_switches()
    {
        Assert.Empty(FrameHinges.Plan(90, HingeSide.Left, 2));
        Assert.Empty(FrameHinges.Plan(null, HingeSide.Left, 2));
    }

    // Ловит: «Петля-папа-2» (имя с номером) находит любую петлю блока — погасится не та
    [Theory]
    [InlineData("Блок-петлів-права-папа-1/Петля-папа-2", true)]
    [InlineData("Блок-петлів-права-папа-1/Петля-папа-3", false)]
    [InlineData("Петля-папа-21", false)]
    public void Exact_instance_name_matches_only_that_instance(string componentName, bool expected)
    {
        Assert.Equal(expected, ComponentSwitch.IsInstanceOf(componentName, "Петля-папа-2"));
    }

    // Ловит: в 3D-сцене при двух петлях остаётся средняя (или пропадает верхняя/нижняя, или стойка)
    [Theory]
    [InlineData("Блок-петлів-права-папа-1/Петля-папа-2/Палець-1", true)]
    [InlineData("Блок-петлів-ліва-папа-1/Петля-папа-ліва-2/Петля-ліва-1", true)]
    [InlineData("Блок-петлів-ліва-мама-1/Петля-мама-ліва-2/Платик-лівий-1", true)]
    [InlineData("Блок-петлів-ліва-папа-1/Петля-папа-ліва-1/Петля-ліва-1", false)]
    [InlineData("Блок-петлів-права-мама-1/Петля-мама-2/Платик-1", true)]
    [InlineData("Блок-петлів-права-папа-1/Петля-папа-1/Палець-1", false)]
    [InlineData("Блок-петлів-права-мама-1/Петля-мама-3/Петля-права-мама-1", false)]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1", false)]
    public void Middle_hinge_meshes_are_recognised(string meshName, bool expected)
    {
        Assert.Equal(expected, FrameHinges.IsMiddleHingePart(meshName));
    }

    // Ловит: новая конфигурация двери без петель (по умолчанию — три, как у входной двери)
    [Fact]
    public void Default_door_has_three_hinges()
    {
        Assert.Equal(3, new DoorConfiguration().HingeCount);
    }
}
