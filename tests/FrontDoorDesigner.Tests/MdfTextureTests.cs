using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>МДФ (накладки, лиштва, добор, телескопический наличник) — текстурой «Спил дерева медовый»: в каталоге,
/// по умолчанию в конфигурации и на деталях модели из SolidWorks (раньше — сплошной цвет).</summary>
public class MdfTextureTests
{
    // Ловит: нет отделки «Спил дерева медовый» или она рисуется как шпон, а не спил
    [Fact]
    public void Catalog_has_honey_sawn_wood()
    {
        var f = Catalog.FindFinish(Catalog.HoneySawnId);
        Assert.Equal("Спил дерева медовый", f.Name);
        Assert.Equal(FinishKind.Wood, f.Kind);
        Assert.Equal(WoodGrain.Sawn, f.Grain);
        Assert.Equal(WoodGrain.Veneer, Catalog.FindFinish("walnut").Grain);
    }

    // Ловит: МДФ по умолчанию остаётся «Орех тёмный»
    [Fact]
    public void Mdf_defaults_to_honey_sawn()
    {
        var cfg = new DoorConfiguration();
        Assert.Equal(Catalog.HoneySawnId, cfg.LeafFinishId);
        Assert.Equal(Catalog.HoneySawnId, cfg.ArchitraveFinishId);
    }

    // Ловит: текстура не медовая (холодная или серая)
    [Fact]
    public void Honey_texture_is_warm()
    {
        var bmp = WoodTexture.Get(Catalog.FindFinish(Catalog.HoneySawnId));
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        double r = 0, g = 0, b = 0;
        for (int i = 0; i < px.Length; i += 4) { b += px[i]; g += px[i + 1]; r += px[i + 2]; }
        Assert.True(r > g && g > b * 1.3, $"R {r} G {g} B {b}");
    }

    // Ловит: шов на стыке плиток — правый край не продолжается левым, низ — верхом (пользователь: «Бесшовная текстура»)
    [Fact]
    public void Honey_texture_is_seamless()
    {
        var bmp = WoodTexture.Get(Catalog.FindFinish(Catalog.HoneySawnId));
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        var px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);
        double L(int x, int y) { int i = (y * w + x) * 4; return 0.11 * px[i] + 0.59 * px[i + 1] + 0.3 * px[i + 2]; }
        double Cols(int a, int b) { double s = 0; for (int y = 0; y < h; y++) s += System.Math.Abs(L(a, y) - L(b, y)); return s / h; }
        double Rows(int a, int b) { double s = 0; for (int x = 0; x < w; x++) s += System.Math.Abs(L(x, a) - L(x, b)); return s / w; }
        double inCols = Enumerable.Range(1, w - 2).Average(x => Cols(x, x + 1)), inRows = Enumerable.Range(1, h - 2).Average(y => Rows(y, y + 1));
        Assert.True(Cols(w - 1, 0) < inCols * 2.5 + 1, $"стык по ширине {Cols(w - 1, 0):0.##}, внутри {inCols:0.##}");
        Assert.True(Rows(h - 1, 0) < inRows * 2.5 + 1, $"стык по длине {Rows(h - 1, 0):0.##}, внутри {inRows:0.##}");
    }

    // Ловит: текстура из досок — прямые тёмные швы на всю высоту (пользователь: «нужна сплошная»)
    [Fact]
    public void Honey_texture_has_no_board_seams()
    {
        var (w, h, L) = Luma();
        double worst = 0;
        for (int x = 3; x < w - 3; x++)
        {
            int dark = 0;
            for (int y = 0; y < h; y++) if (L(x, y) < L(x - 3, y) - 10 && L(x, y) < L(x + 3, y) - 10) dark++;
            worst = System.Math.Max(worst, dark / (double)h);
        }
        Assert.True(worst < 0.5, $"тёмная прямая линия на {worst:P0} высоты");
    }

    // Ловит: рисунок в разные стороны (дуги вверх и вниз, «овалы») — волокна должны идти в одном направлении, вдоль длины
    [Fact]
    public void Honey_texture_grain_runs_one_way()
    {
        var (w, h, L) = Luma();
        double across = 0, along = 0;
        for (int y = 0; y < h - 1; y++)
            for (int x = 0; x < w - 1; x++) { across += System.Math.Abs(L(x + 1, y) - L(x, y)); along += System.Math.Abs(L(x, y + 1) - L(x, y)); }
        Assert.True(across > along * 2.5, $"поперёк {across / along:0.##} × вдоль");
    }

    private static (int W, int H, System.Func<int, int, double> L) Luma()
    {
        var bmp = WoodTexture.Get(Catalog.FindFinish(Catalog.HoneySawnId));
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        var px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);
        return (w, h, (x, y) => { int i = (y * w + x) * 4; return 0.11 * px[i] + 0.59 * px[i + 1] + 0.3 * px[i + 2]; });
    }

    // Ловит: добор и телескопический наличник (МДФ) остаются в цвете модели; металл (планка) и полотно — не МДФ
    [Theory]
    [InlineData("Накладки-1/573.1-Зовнішня-1", FinishZone.Overlay)]
    [InlineData("Лиштва-1/Лиштва-верхня-1", FinishZone.Architrave)]
    [InlineData("Добір-1/Добір-вертикальний-правий-1", FinishZone.Architrave)]
    [InlineData("Лиштва-телескопічна-1/Лиштва-телескопічна-верхня-1", FinishZone.Architrave)]
    [InlineData("Фрамуга-1/Г-подібний-під-петлі-1", FinishZone.Architrave)]
    [InlineData("Монтажна-П-подібна-планка-1/Монтажна-П-подібна-планка-горизонтальна-1", null)]
    [InlineData("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/Полотно-праве-2-ПК-100-мм-1", null)]
    public void Zone_of_mdf_parts(string mesh, FinishZone? zone) => Assert.Equal(zone, MdfLook.ZoneOf(mesh));

    // Ловит: волокна поперёк детали — у стойки лиштвы они идут по высоте, у верхней — по длине (вдоль X)
    [Fact]
    public void Grain_runs_along_the_long_side()
    {
        var front = new Vector3D(0, 0, 1);
        var post = Box(0.08, 2.0);
        var uvPost = MdfLook.Uv(post, "Лиштва-1/Лиштва-суцільна-права-1");
        Point bottom = uvPost(new Point3D(0, 0, 0.01), front), topPt = uvPost(new Point3D(0, 2.0, 0.01), front), side = uvPost(new Point3D(0.08, 0, 0.01), front);
        Assert.Equal(2.0 / MdfLook.TileLength, System.Math.Abs(topPt.Y - bottom.Y), 6);
        Assert.Equal(0, topPt.X - bottom.X, 6);
        Assert.Equal(0.08 / MdfLook.TileWidth, System.Math.Abs(side.X - bottom.X), 6);

        var head = Box(1.0, 0.08);
        var uvHead = MdfLook.Uv(head, "Лиштва-1/Лиштва-верхня-1");
        Point left = uvHead(new Point3D(0, 0, 0.01), front), right = uvHead(new Point3D(1.0, 0, 0.01), front);
        Assert.Equal(1.0 / MdfLook.TileLength, System.Math.Abs(right.Y - left.Y), 6);
        Assert.Equal(0, right.X - left.X, 6);
    }

    // Ловит: у фрамуги (шире, чем выше) волокна лежат, а у наружной накладки стоят — должны быть в одном направлении (по высоте)
    [Fact]
    public void Transom_grain_runs_like_outer_overlay()
    {
        var front = new Vector3D(0, 0, 1);
        foreach (var (name, w, h) in new[] { ("Фрамуга-1/Фрамуга-1", 1.1, 0.3), ("Накладки-1/573.1-Зовнішня-1", 0.87, 1.975) })
        {
            var uv = MdfLook.Uv(Box(w, h), name);
            Point bottom = uv(new Point3D(0, 0, 0.01), front), top = uv(new Point3D(0, h, 0.01), front), right = uv(new Point3D(w, 0, 0.01), front);
            Assert.Equal(h / MdfLook.TileLength, System.Math.Abs(top.Y - bottom.Y), 6);
            Assert.Equal(0, top.X - bottom.X, 6);
            Assert.Equal(0, right.Y - bottom.Y, 6);
        }
    }

    // Ловит: у верхнего телескопического наличника волокна лежат вдоль него, а у внутренней накладки стоят — должны быть
    // в одном направлении, по высоте (пользователь: «На верхнем наличнике телескопического тоже в одном направлении с
    // внутренней накладкой»); боковые телескопические и верхняя лиштва — по-прежнему вдоль детали
    [Fact]
    public void Top_telescopic_grain_runs_like_inner_overlay()
    {
        var front = new Vector3D(0, 0, 1);
        foreach (var (name, w, h) in new[] { ("Лиштва-телескопічна-1/Лиштва-телескопічна-верхня-1", 1.17, 0.3), ("Накладки-1/573.1-Внутрішня-1", 0.835, 1.975) })
        {
            var uv = MdfLook.Uv(Box(w, h), name);
            Point bottom = uv(new Point3D(0, 0, 0.01), front), top = uv(new Point3D(0, h, 0.01), front), right = uv(new Point3D(w, 0, 0.01), front);
            Assert.Equal(h / MdfLook.TileLength, System.Math.Abs(top.Y - bottom.Y), 6);
            Assert.Equal(0, right.Y - bottom.Y, 6);
        }
        var head = MdfLook.Uv(Box(1.03, 0.08), "Лиштва-1/Лиштва-верхня-1");
        Assert.Equal(1.03 / MdfLook.TileLength, System.Math.Abs(head(new Point3D(1.03, 0, 0.01), front).Y - head(new Point3D(0, 0, 0.01), front).Y), 6);
    }

    // Ловит: текстура на всех гранях — нужна только на лицевой (пользователь: «текстура только с лицевой стороны»).
    // Лицо тонкой по глубине детали (накладка, лиштва, фрамуга) — сторона дальше от середины двери; у добора (тонкий
    // поперёк проёма) — сторона к проёму
    [Fact]
    public void Face_side_is_the_visible_one()
    {
        var slab = Box(0.9, 2.0);   // z 0…0,01
        var (face, rest) = MdfLook.FaceSplit(slab, new Point3D(0.45, 1, -0.5));
        Assert.Equal(6, face.Count);
        Assert.All(face, p => Assert.Equal(0.01, p.Z, 9));
        Assert.Equal(6, rest.Count);
        (face, _) = MdfLook.FaceSplit(slab, new Point3D(0.45, 1, 0.5));   // внутренняя накладка: лицо — к комнате
        Assert.All(face, p => Assert.Equal(0, p.Z, 9));

        // вертикальный добор справа от проёма: тонкий по X (x 0,5…0,512), лицо — к проёму (меньший X)
        Point3D a = new(0.5, 0, 0), b = new(0.5, 2, 0), c = new(0.5, 2, 0.25), d = new(0.512, 0, 0), e = new(0.512, 2, 0), f = new(0.512, 2, 0.25);
        var dobor = new[] { a, b, c, d, f, e };
        (face, rest) = MdfLook.FaceSplit(dobor, new Point3D(0, 1, 0.1));
        Assert.All(face, p => Assert.Equal(0.5, p.X, 9));
        Assert.All(rest, p => Assert.Equal(0.512, p.X, 9));
    }

    // Ловит: в сцене из SolidWorks МДФ залит сплошным цветом — должна быть картинка декора из модели с координатами
    // (23.12.2026: декор — картинка внешнего вида детали в модели, а не свой рисунок дерева приложения)
    [Fact]
    public void Scene_paints_mdf_from_solidworks_with_the_decor_picture_of_the_model()
    {
        string picture = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"fdd-decor-{System.Guid.NewGuid():N}.png");
        using (var file = System.IO.File.Create(picture))
        {
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(
                System.Windows.Media.Imaging.BitmapSource.Create(2, 5, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)120, 40).ToArray(), 8)));
            png.Save(file);
        }
        var mdf = new RawMesh("Накладки-1/573.1-Зовнішня-1", Box(0.9, 2.0), Colors.Gray, 1, Picture: picture);
        var metal = new RawMesh("2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-верхня-2-ПК-100-мм-1", Box(1.0, 0.1, -0.1), Colors.Gray, 1);
        var model = ModelFitter.Fit(new[] { mdf, metal })!;
        var scene = DoorSceneBuilder.Build(new DoorConfiguration(), SceneBackdrop.Studio, model, "test");
        var parts = scene.MeshNames.Where(kv => kv.Value == mdf.Name).Select(kv => kv.Key).ToList();
        var geo = parts.Single(g => Diffuse(g.Material) is ImageBrush);
        var uv = ((MeshGeometry3D)geo.Geometry).TextureCoordinates;
        Assert.True(uv.Max(p => p.Y) - uv.Min(p => p.Y) > 0.5, "развёртка по высоте накладки");
        // текстура — только на лице (передняя плоскость накладки), тыл — цветом
        var zs = ((MeshGeometry3D)geo.Geometry).Positions.Select(p => p.Z).ToList();
        Assert.True(zs.Max() - zs.Min() < 1e-9, "текстура только на одной (лицевой) плоскости");
        Assert.Contains(parts, g => Diffuse(g.Material) is SolidColorBrush);
        var steel = scene.MeshNames.Where(kv => kv.Value == metal.Name).Select(kv => kv.Key).First();
        Assert.IsType<SolidColorBrush>(Diffuse(steel.Material));
        System.IO.File.Delete(picture);
    }

    // МДФ без картинки в модели (наличник с видом «тон») — цветом модели, своего дерева приложение не кладёт
    [Fact]
    public void Mdf_without_a_decor_picture_keeps_the_colour_of_the_model()
    {
        var tone = Color.FromRgb(0xC9, 0x8B, 0x3C);
        var architrave = new RawMesh("Лиштва-1/Лиштва-верхня-1", Box(1.0, 0.1), tone, 1);
        var scene = DoorSceneBuilder.Build(new DoorConfiguration(), SceneBackdrop.Studio, ModelFitter.Fit(new[] { architrave })!, "test");
        var parts = scene.MeshNames.Where(kv => kv.Value == architrave.Name).Select(kv => kv.Key).ToList();
        Assert.All(parts, g => Assert.Equal(tone, Assert.IsType<SolidColorBrush>(Diffuse(g.Material)).Color));
    }

    private static Brush Diffuse(Material m) => m switch
    {
        DiffuseMaterial d => d.Brush,
        MaterialGroup g => g.Children.OfType<DiffuseMaterial>().First().Brush,
        _ => throw new System.InvalidOperationException(m.GetType().Name),
    };

    /// <summary>Плоская деталь w × h (м) толщиной 10 мм: лицо (z = 0,01) и тыл, двумя треугольниками каждое.</summary>
    private static Point3D[] Box(double w, double h, double z0 = 0)
    {
        Point3D a = new(0, 0, z0 + 0.01), b = new(w, 0, z0 + 0.01), c = new(w, h, z0 + 0.01), d = new(0, h, z0 + 0.01);
        Point3D a2 = new(0, 0, z0), b2 = new(w, 0, z0), c2 = new(w, h, z0), d2 = new(0, h, z0);
        return [a, b, c, a, c, d, a2, c2, b2, a2, d2, c2];
    }
}
