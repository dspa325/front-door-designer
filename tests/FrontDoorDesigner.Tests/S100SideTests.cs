using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Сторона петель у двери 100: левые стойки и полотно — зеркальные детали в тех же подсборках, что и правые
/// (пользователь, 20.11.2026: «как насчёт лево-право на 100»); блоки петель и наличники — общие с 63.</summary>
public class S100SideTests
{
    private const string HingePost = "Стійка-петльова-2-ПК-100-мм.SLDASM", LockPost = "Стійка-замкова-2-ПК-100-мм.SLDASM",
        Leaf = "Полотно-2-ПК-100-мм.SLDASM", Top = "Дизайнер.SLDASM", Trims = "Лиштва.SLDASM";

    // Ловит: у двери 100 сторона петель в приложении не переключается (план пуст) или гасит не те детали
    [Theory]
    [InlineData(HingeSide.Left, true)]
    [InlineData(HingeSide.Right, false)]
    public void S100_shows_parts_of_the_chosen_side_only(HingeSide side, bool left)
    {
        Assert.Equal(new[]
        {
            new ComponentSwitch(HingePost, "Стійка-петльова-ліва-2-ПК-100-мм", left),
            new ComponentSwitch(HingePost, "Стійка-петльова-права-2-ПК-100-мм", !left),
            new ComponentSwitch(LockPost, "Стійка-замкова-ліва-2-ПК-100-мм", left),
            new ComponentSwitch(LockPost, "Стійка-замкова-права-2-ПК-100-мм", !left),
            new ComponentSwitch(Leaf, "Полотно-ліве-2-ПК-100-мм", left),
            new ComponentSwitch(Leaf, "Полотно-праве-2-ПК-100-мм", !left),
            new ComponentSwitch(Top, "Блок-петлів-ліва-папа", left),
            new ComponentSwitch(Top, "Блок-петлів-ліва-мама", left),
            new ComponentSwitch(Top, "Блок-петлів-права-папа", !left),
            new ComponentSwitch(Top, "Блок-петлів-права-мама", !left),
        }, FrameSide.Plan(100, side));
    }

    // Ловит: наличники у двери 100 остаются от другой стороны
    [Theory]
    [InlineData(HingeSide.Left, true)]
    [InlineData(HingeSide.Right, false)]
    public void S100_trims_follow_the_side(HingeSide side, bool left)
    {
        Assert.Equal(new[]
        {
            new ComponentSwitch(Trims, "Лиштва-суцільна-ліва", left),
            new ComponentSwitch(Trims, "Лиштва-суцільна-права", !left),
            new ComponentSwitch(Trims, "Лиштва-під-петлі-ліва", left),
            new ComponentSwitch(Trims, "Лиштва-під-петлі-права", !left),
        }, FrameSide.TrimPlan(100, side));
    }

    // Ловит: правое полотно «2-ПК-100-мм-1» путается с левым «Полотно-ліве-2-ПК-100-мм-1» (имя левого начинается с имени правого)
    [Fact]
    public void Right_and_left_leaf_are_told_apart()
    {
        Assert.True(ComponentSwitch.IsInstanceOf("Полотно-2-ПК-100-мм-1/Полотно-праве-2-ПК-100-мм-1", "Полотно-праве-2-ПК-100-мм"));
        Assert.False(ComponentSwitch.IsInstanceOf("Полотно-2-ПК-100-мм-1/Полотно-ліве-2-ПК-100-мм-1", "Полотно-праве-2-ПК-100-мм"));
        Assert.True(ComponentSwitch.IsInstanceOf("Полотно-2-ПК-100-мм-1/Полотно-ліве-2-ПК-100-мм-1", "Полотно-ліве-2-ПК-100-мм"));
    }
}
