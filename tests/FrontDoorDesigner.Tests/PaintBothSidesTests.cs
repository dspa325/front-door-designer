using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Краска с двух сторон листа (пользователь, 10.11.2026, вариант «А»): в SolidWorks лист — металл (модель для гибки,
/// 63 по металлу), краска — только в программе: в полях профиля — готовые размеры с краской, «s» — металл + 2·краска,
/// подгиб — 2·металл + 0,1 + 2·краска (внутри подгиба краски нет). Краска хранится свойством верхней сборки.</summary>
public class PaintBothSidesTests
{
    private const string Hinge = "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", Sill = "Поріг-2-ПК-63-мм.SLDPRT";

    // глубина 63 — по металлу: поправка от металла, краска её не меняет
    [Fact]
    public void Post_depth_is_63_by_metal_whatever_the_paint()
    {
        foreach (double paint in new[] { 0, 0.1, 0.25 })
        {
            var c = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = paint };
            Assert.Equal(49.9, ProfileFlanges.Dimensions(c).Single(d => d.Part == Hinge && d.Dimension == "D7@Кромка глибини").ValueMm, 3);
        }
    }

    // краска — из свойства верхней сборки, металл — лист модели. У старой модели (свойства нет) лист тоже считается металлом,
    // краска — из программы: первая синхронизация не меняет геометрию (порог 1,0 не становится 0,8 + 0,2)
    [Fact]
    public void Paint_is_read_back_from_the_model_property()
    {
        var app = new FrameConstruction { PostMetalMm = 1.0, PostPaintMm = 0.25, SillHeight = 43 };
        var read = ConstructionReading.Apply(app, new ModelConstruction(SillHeight: 43, PostSheetMm: 0.5, SillSheetMm: 1.0,
            PostPaintMm: 0.1, SillPaintMm: 0.15));
        Assert.Equal(0.5, read.PostMetalMm, 3);
        Assert.Equal(0.1, read.PostPaintMm, 3);
        Assert.Equal(1.0, read.Sill(43).MetalMm, 3);
        Assert.Equal(0.15, read.Sill(43).PaintMm, 3);

        var old = ConstructionReading.Apply(app with { PostPaintMm = 0.1 }, new ModelConstruction(SillHeight: 43, PostSheetMm: 0.5, SillSheetMm: 1.0));
        Assert.Equal(0.5, old.PostMetalMm, 3);
        Assert.Equal(0.1, old.PostPaintMm, 3);
        Assert.Equal(1.0, old.Sill(43).MetalMm, 3);
        Assert.Equal(0.25, old.Sill(43).PaintMm, 3);
    }
}
