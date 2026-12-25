using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Полотно в «Конструкции» (пользователь, 12.11.2026: «в приложение добавляем полотно»): металл и краска, как у стоек.
/// В модели полотно — одна деталь (левое — её зеркало): плоская заготовка, превращённая в листовой металл; толщина — в
/// «Листовом металле» (размер выдавливания заготовки толщину не меняет — проверено на копии). В SolidWorks — металл, краска —
/// свойство верхней сборки.</summary>
public class LeafSheetTests
{
    // краска полотна — свойство верхней сборки; при загрузке металл — из листа модели, краска — из свойства
    [Fact]
    public void Leaf_paint_is_kept_as_model_property_and_read_back()
    {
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
}
