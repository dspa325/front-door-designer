using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Раскладка элемента: из общих габаритов выводятся размеры створки.
/// Ожидаемые значения посчитаны вручную: профиль 80, порог 20, боковая вставка 340, фрамуга 400.</summary>
public class DoorLayoutTests
{
    // Ловит: неверный вычет коробки или боковых вставок из общей ширины
    [Theory]
    [InlineData(ConstructionType.Single, 1000, 840)]       // 1000 − 2·80
    [InlineData(ConstructionType.SideRight, 1480, 900)]    // 1480 − 2·80 − (340 + 80)
    [InlineData(ConstructionType.SideBoth, 2000, 1000)]    // 2000 − 2·80 − 2·(340 + 80)
    [InlineData(ConstructionType.Transom, 1000, 840)]      // фрамуга ширину не меняет
    public void LeafWidth_subtracts_frame_and_sidelights(ConstructionType type, int width, int expectedLeaf)
    {
        Assert.Equal(expectedLeaf, new DoorLayout(width, 2200, type).LeafWidth);
    }

    // Ловит: забытый порог или фрамуга при расчёте высоты створки
    [Theory]
    [InlineData(ConstructionType.Single, 2200, 2100)]      // 2200 − 80 − 20
    [InlineData(ConstructionType.SideRight, 2200, 2100)]
    [InlineData(ConstructionType.Transom, 2700, 2120)]     // 2700 − 80 − 20 − (400 + 80)
    public void LeafHeight_subtracts_head_threshold_and_transom(ConstructionType type, int height, int expectedLeaf)
    {
        Assert.Equal(expectedLeaf, new DoorLayout(1000, height, type).LeafHeight);
    }

    // Ловит: створка, нарисованная не на своём месте при левой боковой вставке
    [Theory]
    [InlineData(ConstructionType.Single, 80)]
    [InlineData(ConstructionType.SideRight, 80)]           // вставка справа — створка у левой стойки
    [InlineData(ConstructionType.SideBoth, 500)]           // 80 + 340 + 80
    public void LeafLeft_accounts_for_left_sidelight(ConstructionType type, int expectedLeft)
    {
        Assert.Equal(expectedLeft, new DoorLayout(2000, 2200, type).LeafLeft);
    }

    // Ловит: диапазон ввода, не совпадающий с допустимой створкой 700–1200 × 1800–2400
    [Theory]
    [InlineData(ConstructionType.Single, 860, 1360, 1900, 2500)]
    [InlineData(ConstructionType.SideRight, 1280, 1780, 1900, 2500)]
    [InlineData(ConstructionType.SideBoth, 1700, 2200, 1900, 2500)]
    [InlineData(ConstructionType.Transom, 860, 1360, 2380, 2980)]
    public void Size_limits_follow_leaf_limits(ConstructionType type, int minW, int maxW, int minH, int maxH)
    {
        Assert.Equal(minW, DoorLayout.MinWidth(type));
        Assert.Equal(maxW, DoorLayout.MaxWidth(type));
        Assert.Equal(minH, DoorLayout.MinHeight(type));
        Assert.Equal(maxH, DoorLayout.MaxHeight(type));
    }

    // Ловит: высота порога не влияет на полотно (полотно выше на столько, на сколько порог ниже 43)
    [Theory]
    [InlineData(43, 0)]
    [InlineData(33, 10)]
    [InlineData(23, 20)]
    public void LeafHeight_GrowsAsSillDrops(int sill, int gain) =>
        Assert.Equal(new DoorLayout(1000, 2100, ConstructionType.Single).LeafHeight + gain,
                     new DoorLayout(1000, 2100, ConstructionType.Single, sill).LeafHeight);

    // Ловит: полотно растёт вверх (в раму) вместо вниз к порогу; процедурный порог исчезает
    [Fact]
    public void Scene_LeafTopStays_BottomDrops()
    {
        DoorConfiguration Door(int sill) => new() { Construction = ConstructionType.Single, WidthMm = 1000, HeightMm = 2100,
                                                     FrameSpec = new FrameConstruction { SillHeight = sill } };
        var high = FrontDoorDesigner.Rendering.DoorSceneBuilder.Build(Door(43));
        var low = FrontDoorDesigner.Rendering.DoorSceneBuilder.Build(Door(23));
        Assert.Equal(high.LeafY1, low.LeafY1, 6);
        Assert.Equal(high.LeafY0 - 0.020, low.LeafY0, 6);
        Assert.True(low.Parts.Single(p => p.Key == "threshold").Bounds.SizeY >= 0.003 - 1e-9);
    }
}
