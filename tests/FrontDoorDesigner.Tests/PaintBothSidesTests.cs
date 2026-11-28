using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Краска с двух сторон листа (пользователь, 10.11.2026, вариант «А»): в SolidWorks лист — металл (модель для гибки,
/// 63 по металлу), краска — только в программе: в полях профиля — готовые размеры с краской, «s» — металл + 2·краска,
/// подгиб — 2·металл + 0,1 + 2·краска (внутри подгиба краски нет). Краска хранится свойством верхней сборки.</summary>
public class PaintBothSidesTests
{
    private const string Hinge = "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", Sill = "Поріг-2-ПК-63-мм.SLDPRT";

    // Ловит: в SolidWorks уходил лист металл + краска (0,6) — модель не по металлу, подгиб и глубина не те
    [Fact]
    public void SolidWorks_gets_bare_metal_and_paint_as_property()
    {
        var c = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = 0.1, LeafMetalMm = 0.5, SillHeight = 43 }.WithSill(43, new SillSpec(1.0, 0.25));
        var w = ConstructionPlan.For(63, c, "x");

        Assert.All(w.Sheets.Where(s => s.Part != Sill && s.Part != "Закривашка.SLDPRT"), s => Assert.Equal(0.5, s.ThicknessMm, 3));
        Assert.Equal(1.0, w.Sheets.Single(s => s.Part == Sill).ThicknessMm, 3);
        Assert.Equal("0.1", w.Properties.Single(p => p.Name == ConstructionPlan.PostPaintProperty).Value);
        Assert.Equal("0.25", w.Properties.Single(p => p.Name == ConstructionPlan.SillPaintProperty(43)).Value);
        Assert.All(w.Properties, p => Assert.Equal(FrameSide.TypesAssembly, p.Assembly));
        Assert.Equal(0.7, c.PostFinishedMm, 3);
        Assert.Equal(1.5, c.SillFinishedMm(43), 3);
    }

    // таблица, проверенная пользователем: у стоек концевая и хвост +p, стенка и задняя +2p, ступенька, ширина, глубина и
    // подгиб — ±0; у порога концевая и носок +p, подъём, глубина и высота +2p, ступенька и полка — ±0
    [Fact]
    public void Fields_show_finished_sizes_with_paint()
    {
        var c = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = 0.1, LeafPaintMm = 0 }.WithSill(43, new SillSpec(1.0, 0.1));
        Assert.Equal(new double?[] { 8.1, 50.1, 12, 12.1, 49.9, 16, 41.2, 8.1 },   // ширина и стенка — со сдвигом под зазор 0,1
            Enumerable.Range(0, 8).Select(i => ProfileFlanges.Shown(c, ProfilePart.HingePost, i, 8)));
        Assert.Equal(new double?[] { 8.1, 31.1, 12, 12.1, 51.2, 43.2, 8.1 },
            Enumerable.Range(0, 7).Select(i => ProfileFlanges.Shown(c, ProfilePart.Sill43, i, 7)));
        // нержавеющий порог не красится
        var st = c with { SillMaterial = SillMaterial.Stainless };
        Assert.Equal(43, ProfileFlanges.Shown(st, ProfilePart.Sill43, 5, 7));
    }

    // ввод в поле — готовый размер: введено 50 при краске 0,1 — по металлу 49,8
    [Fact]
    public void Typed_finished_size_goes_to_model_as_metal()
    {
        var c = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = 0.1 };
        var e = ProfileFlanges.EditTo(c, ProfilePart.HingePost, 1, 8, staleShownMm: 50.2, wantedMm: 50);
        Assert.Equal(50, ProfileFlanges.Shown(e, ProfilePart.HingePost, 1, 8)!.Value, 3);
        Assert.Equal(49.8, ProfileFlanges.Dimensions(e).Single(d => d.Part == Hinge && d.Dimension == "Front@Стінка").ValueMm, 3);
        // высота порога: введено 44 при краске 0,1 — в модель 43,8
        var s = ProfileFlanges.Edit(c.WithSill(43, new SillSpec(1.0, 0.1)), ProfilePart.Sill43, 5, 7, shownMm: 43.2, wantedMm: 44);
        Assert.Equal(43.8, ConstructionPlan.For(63, s with { SillHeight = 43 }, "x").Dimensions.Single(d => d.Part == Sill && d.Dimension == "D1@Профіль основи").ValueMm, 3);
    }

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

    // подгиб: 0,1 + 0,5 + 0,1 (зазор) + 0,5 + 0,1 = 1,3
    [Theory]
    [InlineData(0.5, 0.1, 1.3)]
    [InlineData(0.5, 0, 1.1)]
    [InlineData(0.6, 0.2, 1.7)]
    public void Hem_is_two_metals_gap_and_outer_paint(double metal, double paint, double hem) =>
        Assert.Equal(hem, ProfileSlice.HemMm(metal, paint), 6);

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
