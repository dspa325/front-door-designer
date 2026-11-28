using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Краска 0 — стойки и порог без краски: цвета металла и в сцене, и в SolidWorks.</summary>
public class BareFrameTests
{
    private const string Post = "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-ліва-2-ПК-63-мм-1";
    private const string Sill = "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-нижня-поріг-2-ПК-63-мм-1/Поріг-2-ПК-63-мм-2";

    private static string Hex(System.Windows.Media.Color? c) => c is { } v ? $"#{v.R:x2}{v.G:x2}{v.B:x2}" : "";

    // Ловит: стойки с краской 0 — всё равно цвета RAL
    [Fact]
    public void Unpainted_posts_are_bare_metal()
    {
        var c = new FrameConstruction { FrameColor = "8017", PostPaintMm = 0 };
        Assert.Equal(PowderColors.BareHex, Hex(ConstructionLook.ColorOf(Post, c)));
        Assert.NotEqual(PowderColors.BareHex, Hex(ConstructionLook.ColorOf(Post, c with { PostPaintMm = 0.1 })));
    }

    // Ловит: порог с краской 0 — цвета RAL; нержавейка — металлом «без краски» вместо нержавейки
    // Ловит: краска 0 → стойки в сцене оцинкованы, обратно 0,10 → цвет не возвращался (сцена перекрашивалась только
    // при смене цвета, не толщины краски)
    [Fact]
    public void Scene_is_repainted_when_paint_appears_or_disappears()
    {
        var c = new FrameConstruction { FrameColor = "7016", PostPaintMm = 0.1, SillHeight = 33 }.WithSill(33, new SillSpec(1.0, 0.25));

        Assert.NotEqual(ConstructionLook.Key(c), ConstructionLook.Key(c with { PostPaintMm = 0 }));
        Assert.NotEqual(ConstructionLook.Key(c), ConstructionLook.Key(c.WithSill(33, new SillSpec(1.0, 0))));
        Assert.Equal(ConstructionLook.Key(c), ConstructionLook.Key(c with { PostPaintMm = 0.2 }));   // цвет тот же — не перекрашивать
    }

    [Fact]
    public void Unpainted_sill_is_bare_metal_stainless_stays_stainless()
    {
        var c = new FrameConstruction { FrameColor = "8017", SillHeight = 33 }.WithSill(33, new SillSpec(1.0, 0));
        Assert.Equal(PowderColors.BareHex, Hex(ConstructionLook.ColorOf(Sill, c)));
        Assert.NotEqual(PowderColors.BareHex, Hex(ConstructionLook.ColorOf(Sill, c with { SillHeight = 43 })));   // у порога 43 краска есть
        Assert.Equal(PowderColors.StainlessHex, Hex(ConstructionLook.ColorOf(Sill, c with { SillMaterial = SillMaterial.Stainless })));
    }

    // Ловит: нержавейка красит стойки (пользователь: «если выбрана нержавейка — это только для порога, и можно выбрать
    // ещё для стоек»); пластины стоек не в цвет стойки («при выборе цвета стойки пластины подхватывают этот цвет»)
    [Fact]
    public void Stainless_is_only_the_sill_plates_follow_the_post_color()
    {
        const string Plate = "Пластина-14";
        const string TopPlate = "Пластина-1";
        var c = new FrameConstruction { FrameColor = "8017", SillMaterial = SillMaterial.Stainless };
        Assert.Equal(PowderColors.Find("8017").Hex, Hex(ConstructionLook.ColorOf(Post, c)));
        Assert.Equal(PowderColors.StainlessHex, Hex(ConstructionLook.ColorOf(Sill, c)));
        Assert.Equal(PowderColors.Find("8017").Hex, Hex(ConstructionLook.ColorOf(Plate, c)));
        Assert.Equal(PowderColors.Find("8017").Hex, Hex(ConstructionLook.ColorOf(TopPlate, c)));

        var w = ConstructionPlan.For(63, c, @"D:\Вид");
        Assert.Contains(w.States, s => s.Component == "Рама-2-ПК-63-мм" && s.State == "RAL 8017");
        Assert.Contains(w.States, s => s.Component == "Стійка-нижня-поріг-2-ПК-63-мм" && s.State == ConstructionPlan.StainlessState);
    }

    // Ловит: в SolidWorks при краске 0 — вид RAL
    [Fact]
    public void Unpainted_frame_gets_galvanized_look_in_solidworks()
    {
        var c = new FrameConstruction { FrameColor = "8017", PostPaintMm = 0, SillHeight = 33 }.WithSill(33, new SillSpec(1.0, 0));
        var w = ConstructionPlan.For(63, c, @"D:\Вид");
        Assert.Contains(w.States, s => s.Component == "Рама-2-ПК-63-мм" && s.State == ConstructionPlan.BareState);
        Assert.Contains(w.States, s => s.Component == "Стійка-нижня-поріг-2-ПК-63-мм" && s.State == ConstructionPlan.BareState);
        var painted = ConstructionPlan.For(63, c with { PostPaintMm = 0.1, SillHeight = 43 }, @"D:\Вид");
        Assert.DoesNotContain(painted.States, s => s.State == ConstructionPlan.BareState);
    }
}

/// <summary>Внешние виды — по папкам проекта (пользователь, 13.11.2026: файлы перенесены): RAL — «Покраска», оцинковка,
/// нержавейка и золото — «Материал». Раньше всё бралось из «Внешний вид» — оцинковки там нет, стойки с краской 0 не красились.</summary>
public class AppearanceFoldersTests
{
    // Ловит: RAL ищется в папке материалов (или наоборот), внутренняя сторона (оцинковка) — не из «Материал»
    [Fact]
    public void Paint_and_material_come_from_their_folders()
    {
        var folders = new AppearanceFolders(@"D:\p\Покраска", @"D:\p\Материал");
        var bare = new FrameConstruction { FrameColor = "7016", PostPaintMm = 0, SillMaterial = SillMaterial.Stainless };
        var w = ConstructionPlan.For(63, bare, folders);
        Assert.Contains(w.Components, c => c.AppearanceFile == @"D:\p\Материал\Золото.p2m");
        Assert.Equal(@"D:\p\Материал\Оцинковка.p2m", w.BareLook);
        var painted = ConstructionPlan.For(63, bare with { PostPaintMm = 0.25 }, folders);
        Assert.All(painted.Components.Where(c => c.AppearanceFile.Contains("RAL")), c => Assert.StartsWith(@"D:\p\Покраска\", c.AppearanceFile));
    }
}
