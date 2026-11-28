using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Перенос геометрии из SolidWorks в проём сцены: преобразования компонентов и посадка модели.</summary>
public class ModelFitterTests
{
    private static readonly double[] Identity = { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };

    // Ловит: смещение компонента в сборке не применяется — детали собираются в одной точке
    [Fact]
    public void Transform_applies_translation()
    {
        var m = (double[])Identity.Clone();
        m[9] = 0.1; m[10] = 0.2; m[11] = 0.3;

        var p = ModelFitter.ApplySwTransform(m, new Point3D(1, 2, 3));

        AssertPoint(new Point3D(1.1, 2.2, 3.3), p);
    }

    // Ловит: перепутан порядок матрицы поворота SolidWorks (строки a b c / d e f / g h i, вектор-строка)
    [Fact]
    public void Transform_rotates_as_row_vector()
    {
        // поворот на 90° вокруг Z: (1,0,0) → (0,1,0)
        double[] m = { 0, 1, 0, -1, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };

        AssertPoint(new Point3D(0, 1, 0), ModelFitter.ApplySwTransform(m, new Point3D(1, 0, 0)));
        AssertPoint(new Point3D(-1, 0, 0), ModelFitter.ApplySwTransform(m, new Point3D(0, 1, 0)));
    }

    // Ловит: масштаб компонента игнорируется
    [Fact]
    public void Transform_applies_scale()
    {
        var m = (double[])Identity.Clone();
        m[12] = 2;

        AssertPoint(new Point3D(2, 4, 6), ModelFitter.ApplySwTransform(m, new Point3D(1, 2, 3)));
    }

    // Ловит: модель не садится на пол и не центрируется в проёме; неверно считаются габариты
    [Fact]
    public void Door_standing_along_y_is_placed_on_floor_centred()
    {
        // габарит как у «2 ПК 63 мм»: ширина 0.86 по X, высота 2.07 вниз от нуля, глубина 0.063 по Z
        var mesh = Box(-0.2, 0.66, -2.07, 0, -1.0, -0.937);

        var fit = ModelFitter.Fit(new[] { mesh })!;

        Assert.Equal(860, fit.WidthMm, 3);
        Assert.Equal(2070, fit.HeightMm, 3);
        Assert.Equal(63, fit.DepthMm, 3);
        var b = Bounds(fit);
        Assert.Equal(-0.43, b.X, 6);
        Assert.Equal(0.86, b.SizeX, 6);
        Assert.Equal(0, b.Y, 6);
        Assert.Equal(-0.0315, b.Z, 6);
    }

    // Ловит: дверь, смоделированная шириной вдоль Z, встаёт в проём боком
    [Fact]
    public void Door_with_width_along_z_is_turned_to_face_the_viewer()
    {
        var mesh = Box(0, 0.063, 0, 2.07, 0, 0.86);

        var fit = ModelFitter.Fit(new[] { mesh })!;

        var b = Bounds(fit);
        Assert.Equal(860, fit.WidthMm, 3);
        Assert.Equal(0.86, b.SizeX, 6);
        Assert.Equal(0.063, b.SizeZ, 6);
    }

    // Ловит: пустая конфигурация (нет видимых тел) роняет сцену вместо сообщения «пусто»
    [Fact]
    public void Empty_model_is_reported_as_null()
    {
        Assert.Null(ModelFitter.Fit(new[] { new RawMesh("пусто", Array.Empty<Point3D>(), Colors.Gray, 1) }));
    }

    // Рама-образец (вид сверху, лицо наружу +Z): тело стойки x ±0.40, наличник x ±0.448 толщиной 1.5 мм на лице,
    // на краях наличника — «ушки» 8 мм в сторону стены (−Z).
    private static FittedModel FrameWithEars()
    {
        var meshes = new[]
        {
            Solid(-0.40, 0.40, 0, 2.08, -0.0415, 0.040),          // тело (стойки и верх)
            Solid(-0.448, 0.448, 0, 2.107, 0.040, 0.0415),        // наличник
            Solid(-0.448, -0.446, 0, 2.107, 0.032, 0.040),        // ушко слева
            Solid(0.446, 0.448, 0, 2.107, 0.032, 0.040),          // ушко справа
            Solid(-0.41, -0.40, 0, 2.08, -0.0415, -0.035),        // заднее ушко слева — заходит в стену
            Solid(0.40, 0.41, 0, 2.08, -0.0415, -0.035),          // заднее ушко справа
        };
        return new FittedModel(meshes, 896, 2107, 83);
    }

    // Ловит: рама не упирается ушком в стену — висит перед ней или утоплена (по эскизу: выходит на 8 мм из-за ушка)
    [Fact]
    public void Wall_face_touches_the_flange_ears()
    {
        var mount = ModelFitter.FitMount(FrameWithEars())!;

        Assert.Equal(0.032, mount.WallFront, 6);
    }

    // Ловит: проём в стене не по телу рамы — щель вокруг рамы или стена «врезается» в стойки
    [Fact]
    public void Opening_hugs_the_frame_body()
    {
        var mount = ModelFitter.FitMount(FrameWithEars())!;

        Assert.Equal(-0.40, mount.HoleX0, 6);
        Assert.Equal(0.40, mount.HoleX1, 6);
        Assert.Equal(2.08, mount.HoleTop, 6);
    }

    // Ловит: проём расширен под заднее ушко — ушко должно оставаться внутри стены
    [Fact]
    public void Back_ear_stays_inside_the_wall()
    {
        var mount = ModelFitter.FitMount(FrameWithEars())!;

        Assert.True(mount.HoleX1 < 0.41 - 1e-6, $"проём {mount.HoleX1:0.000} не должен доходить до заднего ушка (0.41)");
        Assert.True(mount.HoleX0 > -0.41 + 1e-6);
    }

    // Ловит: размер двери берётся по общему габариту с наличником (896×2107), а не по раме в стене — по ушкам (820×2080)
    [Fact]
    public void Frame_size_is_measured_over_the_part_inside_the_wall()
    {
        var (width, height) = ModelFitter.FrameSize(FrameWithEars());

        Assert.Equal(820, width, 6);
        Assert.Equal(2080, height, 6);
    }

    // Ловит: без стены (нет сечения) размер рамы пропадает — тогда это габарит модели
    [Fact]
    public void Frame_size_without_mount_is_overall_size()
    {
        var model = new FittedModel(Array.Empty<RawMesh>(), 900, 2100, 80);

        Assert.Equal((900.0, 2100.0), ModelFitter.FrameSize(model));
    }

    // Ловит: размер в полях (по ушкам) применяется к габариту — рама выходит меньше/больше заданной на ширину наличника
    [Fact]
    public void Stretch_to_frame_size_sets_size_over_ears()
    {
        var stretched = ModelFitter.StretchToFrame(FrameWithEars(), widthMm: 1020, heightMm: 2280);

        var (width, height) = ModelFitter.FrameSize(stretched);
        Assert.Equal(1020, width, 6);
        Assert.Equal(2280, height, 6);
        Assert.Equal(896 + 200, stretched.WidthMm, 6);
        Assert.Equal(2107 + 200, stretched.HeightMm, 6);
    }

    // Ловит: при новой ширине модель не растягивается — дверь и проём не следуют за размерами
    [Fact]
    public void Stretch_widens_by_moving_halves_apart()
    {
        var model = new FittedModel(new[] { Solid(-0.448, 0.448, 0, 2.107, -0.04, 0.04) }, 896, 2107, 80);

        var stretched = ModelFitter.Stretch(model, widthMm: 1000, heightMm: 2107);

        var b = BoundsOf(stretched);
        Assert.Equal(-0.5, b.X, 6);
        Assert.Equal(1.0, b.SizeX, 6);
        Assert.Equal(1000, stretched.WidthMm, 6);
    }

    // Ловит: сечение профиля искажается — растягивается вся модель, а не только длина стоек
    [Fact]
    public void Stretch_keeps_profile_sections()
    {
        // стойка шириной 80 мм у правого края: после растяжки её ширина должна остаться 80 мм
        var post = Solid(0.368, 0.448, 0, 2.107, -0.04, 0.04);
        var model = new FittedModel(new[] { Solid(-0.448, -0.368, 0, 2.107, -0.04, 0.04), post }, 896, 2107, 80);

        var stretched = ModelFitter.Stretch(model, widthMm: 1200, heightMm: 2107);

        var right = BoundsOf(stretched.Meshes[1]);
        Assert.Equal(0.08, right.SizeX, 6);
        Assert.Equal(0.6, right.X + right.SizeX, 6);
    }

    // Ловит: при новой высоте опускается или сжимается низ (порог должен остаться на полу)
    [Fact]
    public void Stretch_raises_upper_part_and_keeps_floor()
    {
        var model = new FittedModel(new[] { Solid(-0.448, 0.448, 0, 2.107, -0.04, 0.04) }, 896, 2107, 80);

        var stretched = ModelFitter.Stretch(model, widthMm: 896, heightMm: 2300);

        var b = BoundsOf(stretched);
        Assert.Equal(0, b.Y, 6);
        Assert.Equal(2.3, b.SizeY, 6);
        Assert.Equal(2300, stretched.HeightMm, 6);
    }

    private static Rect3D BoundsOf(FittedModel fit)
    {
        var r = Rect3D.Empty;
        foreach (var m in fit.Meshes) r.Union(BoundsOf(m));
        return r;
    }

    private static Rect3D BoundsOf(RawMesh mesh)
    {
        var r = Rect3D.Empty;
        foreach (var p in mesh.Triangles) r.Union(p);
        return r;
    }

    // ---------- помощники ----------

    // Настоящий параллелепипед (12 треугольников) — нужен там, где модель режется плоскостью
    private static RawMesh Solid(double x0, double x1, double y0, double y1, double z0, double z1)
    {
        Point3D P(double x, double y, double z) => new(x, y, z);
        var c = new[] { P(x0, y0, z0), P(x1, y0, z0), P(x1, y1, z0), P(x0, y1, z0), P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1) };
        int[] faces = { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 4, 5, 0, 5, 1, 3, 2, 6, 3, 6, 7, 0, 3, 7, 0, 7, 4, 1, 5, 6, 1, 6, 2 };
        return new RawMesh("solid", faces.Select(i => c[i]).ToList(), Colors.Gray, 1);
    }

    private static RawMesh Box(double x0, double x1, double y0, double y1, double z0, double z1)
    {
        // достаточно двух треугольников по диагонали: габарит определяется вершинами
        var pts = new[]
        {
            new Point3D(x0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y1, z1),
            new Point3D(x0, y0, z0), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1),
        };
        return new RawMesh("box", pts, Colors.Gray, 1);
    }

    private static Rect3D Bounds(FittedModel fit)
    {
        var r = Rect3D.Empty;
        foreach (var mesh in fit.Meshes)
            foreach (var p in mesh.Triangles)
                r.Union(p);
        return r;
    }

    private static void AssertPoint(Point3D expected, Point3D actual)
    {
        Assert.Equal(expected.X, actual.X, 9);
        Assert.Equal(expected.Y, actual.Y, 9);
        Assert.Equal(expected.Z, actual.Z, 9);
    }

    // Ловит: деталь из вложенной сборки ставится не туда — перенос родителя не повёрнут поворотом родителя или порядок
    // применения перепутан (сначала положение в подсборке, потом положение подсборки в верхней)
    [Fact]
    public void ComposeSwTransform_ChildThenParent()
    {
        // в подсборке: сдвиг на (10, 0, 0); подсборка в верхней: поворот на 90° вокруг Y (x → −z) и сдвиг на (0, 5, 0)
        double[] child = { 1, 0, 0, 0, 1, 0, 0, 0, 1, 10, 0, 0, 1 };
        double[] parent = { 0, 0, -1, 0, 1, 0, 1, 0, 0, 0, 5, 0, 1 };
        var p = new Point3D(1, 2, 3);
        var expected = ModelFitter.ApplySwTransform(parent, ModelFitter.ApplySwTransform(child, p));
        var actual = ModelFitter.ApplySwTransform(ModelFitter.ComposeSwTransform(child, parent), p);
        Assert.Equal(expected.X, actual.X, 9);
        Assert.Equal(expected.Y, actual.Y, 9);
        Assert.Equal(expected.Z, actual.Z, 9);
    }
}
