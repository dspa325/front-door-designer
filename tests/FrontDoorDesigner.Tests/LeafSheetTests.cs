using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Полотно в «Конструкции» (пользователь, 12.11.2026: «в приложение добавляем полотно»): металл и краска, как у стоек.
/// В модели полотно — одна деталь (левое — её зеркало): плоская заготовка, превращённая в листовой металл; толщина — в
/// «Листовом металле» (размер выдавливания заготовки толщину не меняет — проверено на копии). В SolidWorks — металл, краска —
/// свойство верхней сборки.</summary>
public class LeafSheetTests
{
    private const string Leaf = "Полотно-праве-2-ПК-63-мм.SLDPRT";

    // Ловит: толщина полотна не пишется или пишется в левое зеркало (у него своего листа нет)
    [Theory]
    [InlineData(0.6)]
    [InlineData(0.8)]
    public void Plan_writes_leaf_metal_to_the_right_original(double metal)
    {
        var w = ConstructionPlan.For(63, new FrameConstruction { LeafMetalMm = metal }, "x");
        Assert.Equal(metal, w.Sheets.Single(s => s.Part == Leaf).ThicknessMm, 3);
        Assert.DoesNotContain(w.Sheets, s => s.Part.StartsWith("Полотно ліве", StringComparison.Ordinal));
    }

    // краска полотна — свойство верхней сборки; при загрузке металл — из листа модели, краска — из свойства
    [Fact]
    public void Leaf_paint_is_kept_as_model_property_and_read_back()
    {
        var w = ConstructionPlan.For(63, new FrameConstruction { LeafPaintMm = 0.15 }, "x");
        Assert.Equal("0.15", w.Properties.Single(p => p.Name == ConstructionPlan.LeafPaintProperty).Value);
        var read = ConstructionReading.Apply(new FrameConstruction(), new ModelConstruction(LeafSheetMm: 0.7, LeafPaintMm: 0.1));
        Assert.Equal(0.7, read.LeafMetalMm, 3);
        Assert.Equal(0.1, read.LeafPaintMm, 3);
        // старая модель без свойства: краска — программы
        Assert.Equal(new FrameConstruction().LeafPaintMm, ConstructionReading.Apply(new FrameConstruction(), new ModelConstruction(LeafSheetMm: 0.7)).LeafPaintMm, 3);
    }

    // Ловит: краска кромки полотна тоже растёт в зазор — уступы рамы отходят и на неё (зазор держится со всех сторон)
    [Fact]
    public void Leaf_paint_keeps_the_gap_too()
    {
        var c = new FrameConstruction { PostPaintMm = 0.1, LeafPaintMm = 0.1, LeafGapMm = 3 }.WithSill(43, new SillSpec(1.0, 0.2));
        Assert.Equal(0.2, c.PostGapShiftMm, 3);
        Assert.Equal(0.3, c.SillGapShiftMm(43), 3);
    }

    // лист полотна с краской: металл + краска с двух сторон
    [Fact]
    public void Finished_leaf_sheet_is_metal_plus_paint_on_both_sides() =>
        Assert.Equal(0.9, new FrameConstruction { LeafMetalMm = 0.6, LeafPaintMm = 0.15 }.LeafFinishedMm, 3);
}

/// <summary>Глубина полотна — ровно 55 (пользователь, 12.11.2026). Глубину дают задние полки длинных кромок — размеры D36 и D20
/// заготовки «Основание__» (каждый — своя кромка; ширина и высота от них не меняются). Проверено на копии детали: 63,25 → 54,755;
/// 63,495 → 55,000 при листе 0,6; глубина растёт с листом на 3,555 мм на мм — при 0,5 и 0,8 по формуле тоже 55,000.</summary>
public class LeafDepthTests
{
    private const string Leaf = "Полотно-праве-2-ПК-63-мм.SLDPRT";

    [Theory]
    [InlineData(0.6, 63.495)]
    [InlineData(0.8, 62.784)]
    [InlineData(0.5, 63.8505)]
    public void Both_back_flanges_hold_55(double metal, double dimension)
    {
        var dims = ConstructionPlan.For(63, new FrameConstruction { LeafMetalMm = metal }, "x").Dimensions.Where(d => d.Part == Leaf).ToList();
        Assert.Equal(dimension, dims.Single(d => d.Dimension == "D36@Основа__").ValueMm, 4);
        Assert.Equal(dimension, dims.Single(d => d.Dimension == "D20@Основа__").ValueMm, 4);
    }
}
