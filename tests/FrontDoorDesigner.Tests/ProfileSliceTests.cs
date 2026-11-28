using System.Windows.Media.Media3D;
using Point = System.Windows.Point;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Двойной щелчок по картинке стойки или порога в панели: какая деталь модели и её срез из сетки (короткий отрезок с сечением).</summary>
public class ProfileSliceTests
{
    // Ловит: срез стойки для картинки на четверти высоты попал в вырез под петлю — от профиля осталась одна стенка.
    // Срез — там, где профиль полный
    [Fact]
    public void Post_slice_avoids_cutouts()
    {
        var tris = new List<System.Windows.Media.Media3D.Point3D>();
        void Box(double x0, double x1, double y0, double y1, double z0, double z1)
        {
            System.Windows.Media.Media3D.Point3D P(double x, double y, double z) => new(x / 1000, y / 1000, z / 1000);
            void Quad(System.Windows.Media.Media3D.Point3D a, System.Windows.Media.Media3D.Point3D b, System.Windows.Media.Media3D.Point3D c, System.Windows.Media.Media3D.Point3D d) => tris.AddRange([a, b, c, a, c, d]);
            Quad(P(x0, y0, z0), P(x1, y0, z0), P(x1, y1, z0), P(x0, y1, z0)); Quad(P(x0, y0, z1), P(x0, y1, z1), P(x1, y1, z1), P(x1, y0, z1));
            Quad(P(x0, y0, z0), P(x0, y1, z0), P(x0, y1, z1), P(x0, y0, z1)); Quad(P(x1, y0, z0), P(x1, y0, z1), P(x1, y1, z1), P(x1, y1, z0));
            Quad(P(x0, y0, z0), P(x0, y0, z1), P(x1, y0, z1), P(x1, y0, z0)); Quad(P(x0, y1, z0), P(x1, y1, z0), P(x1, y1, z1), P(x0, y1, z1));
        }
        // стойка 2000 мм по Y: стенка (x 0…1) целиком, полки (z 0…1 и z 62…63) — с вырезом 1400…1600 (четверть высоты от верха)
        Box(0, 1, 0, 2000, 0, 63);
        foreach (var (y0, y1) in new[] { (0.0, 1400.0), (1600.0, 2000.0) })
        {
            Box(1, 60, y0, y1, 0, 1);
            Box(1, 60, y0, y1, 62, 63);
        }
        var slice = ProfileSlice.Cut(tris, ProfileKind.Post);
        Assert.True(slice.Across > 55, $"срез без полок: поперёк {slice.Across:0.#} мм");
    }


    // Ловит: стойка (или заглушка в ней) и порог не узнаются по имени сетки; полотно и прочее — принимается за профиль
    [Theory]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1", ProfileKind.Post, "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1")]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-замкова-2-ПК-63-мм-1/Стійка-замкова-ліва-2-ПК-63-мм-1/<Заглушка-анкерна>-<Скругление1>", ProfileKind.Post, "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-замкова-2-ПК-63-мм-1/Стійка-замкова-ліва-2-ПК-63-мм-1")]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1", ProfileKind.Post, "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1")]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-нижня-поріг-2-ПК-63-мм-1/Поріг-2-ПК-63-мм-2", ProfileKind.Sill, "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-нижня-поріг-2-ПК-63-мм-1/Поріг-2-ПК-63-мм-2")]
    public void Knows_post_and_sill(string mesh, ProfileKind kind, string component)
    {
        Assert.Equal((kind, component), ProfileSlice.PartOf(mesh));
    }

    [Theory]
    [InlineData("2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1/Полотно-праве-2-ПК-63-мм-2")]
    [InlineData("Лиштва-1/Лиштва-верхня-1")]
    public void Other_parts_have_no_profile(string mesh)
    {
        Assert.Null(ProfileSlice.PartOf(mesh));
    }

    // Ловит: двойной щелчок по картинке профиля в панели открывает не ту деталь (замковую, заглушку, другой порог) —
    // стойка — петлевая (сечение у обеих одно), порог — тот, что в модели; отдельные тела вроде заглушек не берутся
    [Fact]
    public void Panel_picture_opens_hinge_post_and_model_sill()
    {
        var names = new[]
        {
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-замкова-2-ПК-63-мм-1/Стійка-замкова-права-2-ПК-63-мм-1",
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1/<Заглушка-анкерна>-<Скругление1>",
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1",
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-нижня-поріг-2-ПК-63-мм-1/Поріг-2-ПК-63-мм-2",
        };
        Assert.Equal(names[2], ProfileSlice.ComponentFor(ProfileKind.Post, names));
        Assert.Equal(names[3], ProfileSlice.ComponentFor(ProfileKind.Sill, names));
        Assert.Equal(ProfileKind.Sill, ProfileSlice.KindOfPicture("sill33"));
        Assert.Equal(ProfileKind.Post, ProfileSlice.KindOfPicture("post"));
    }

    // Ловит: полка размечена дважды (внешняя и внутренняя сторона листа) или размечены торцы листа;
    // общих размеров (78 / 63) больше нет — полки во весь габарит размечаются как полки
    [Fact]
    public void Flanges_are_outer_straight_runs_including_full_size_ones()
    {
        static (System.Windows.Point, System.Windows.Point) L(double x0, double y0, double x1, double y1) => (new(x0, y0), new(x1, y1));
        var outline = new List<(System.Windows.Point A, System.Windows.Point B)>
        {
            L(0, 0, 20, 0), L(20, 0, 40, 0), L(40, 0, 40, 20), L(0, 0, 0, 12),     // наружная сторона (низ — двумя кусками)
            L(1, 1, 39, 1), L(39, 1, 39, 20), L(1, 1, 1, 12),                       // внутренняя
            L(0, 12, 1, 12), L(39, 20, 40, 20),                                      // торцы листа
        };
        var slice = new SliceResult(Array.Empty<Point3D>(), outline, Across: 40, Depth: 20);

        var flanges = ProfileSlice.Flanges(slice, sheetMm: 1);

        Assert.Equal(new[] { 12.0, 20.0, 40.0 }, flanges.Select(f => Math.Round((f.B - f.A).Length, 3)).OrderBy(x => x));
        Assert.All(flanges, f => Assert.True(Math.Min(f.A.Y, f.B.Y) < 0.5 || Math.Min(f.A.X, f.B.X) < 0.5 || Math.Max(f.A.X, f.B.X) > 39.5));   // наружные стороны
    }

    // Ловит: полки меряются по прямому куску между закруглениями гибов, а нужно от гиба до гиба — до условного угла,
    // где сходятся наружные стороны соседних полок (как размеры в SolidWorks)
    [Fact]
    public void Flanges_are_measured_bend_to_bend()
    {
        static (System.Windows.Point, System.Windows.Point) L(double x0, double y0, double x1, double y1) => (new(x0, y0), new(x1, y1));
        var outline = new List<(System.Windows.Point A, System.Windows.Point B)>
        {
            L(0, 2, 0, 12), L(2, 0, 38, 0), L(40, 2, 40, 20),        // наружная сторона, гибы (закругления) вырезаны
            L(1, 3, 1, 12), L(3, 1, 37, 1), L(39, 3, 39, 20),        // внутренняя
        };
        var slice = new SliceResult(Array.Empty<Point3D>(), outline, Across: 40, Depth: 20);

        var lengths = ProfileSlice.BendToBend(slice, sheetMm: 1).Select(f => Math.Round((f.B - f.A).Length, 3)).OrderBy(x => x).ToList();

        Assert.Equal(new[] { 12.0, 20.0, 40.0 }, lengths);
    }

    // Ловит: полка у подгиба (лист загнут на 180°) меряется до конца прямого куска — 15,9 вместо 16:
    // у параллельных соседей угла нет, полка — до наружного края загиба
    [Fact]
    public void Flange_at_hem_is_measured_to_outer_fold()
    {
        static (System.Windows.Point, System.Windows.Point) L(double x0, double y0, double x1, double y1) => (new(x0, y0), new(x1, y1));
        var outline = new List<(System.Windows.Point A, System.Windows.Point B)>
        {
            L(0, 40, 0, 1),                                                        // наружный слой
            L(0, 1, 0.3, 0.3), L(0.3, 0.3, 1, 0), L(1, 0, 1.7, 0.3), L(1.7, 0.3, 2, 1),   // загиб 180° (наружный край — y = 0)
            L(2, 1, 2, 16),                                                         // подгиб
            L(2, 16, 2.3, 16.7), L(2.3, 16.7, 3, 17),                               // гиб 90°
            L(3, 17, 20, 17),                                                       // полка
        };
        var slice = new SliceResult(Array.Empty<Point3D>(), outline, Across: 40, Depth: 20);

        var lengths = ProfileSlice.BendToBend(slice, sheetMm: 1).Select(f => Math.Round((f.B - f.A).Length, 3)).OrderBy(x => x).ToList();

        Assert.Equal(new[] { 17.0, 18.0, 40.0 }, lengths);   // подгиб — от края загиба (y = 0) до угла с полкой (y = 17)
    }

    // Ловит: при петлях справа картинка стойки — по правой стойке, зеркальной к левой, и профиль на экране перевёрнут
    [Fact]
    public void Right_post_is_shown_like_the_left_one()
    {
        // Г-образная стойка слева (полка уходит вправо, к проёму) и её зеркало справа (x → 1 − x, обход треугольников обратный)
        var left = Box(0.1, 0.178, 0, 2.0, 0, 0.063).Concat(Box(0.178, 0.2, 0, 2.0, 0, 0.02)).ToList();
        var right = new List<Point3D>();
        for (int i = 0; i + 2 < left.Count; i += 3)
            foreach (int k in new[] { 0, 2, 1 }) right.Add(new Point3D(1 - left[i + k].X, left[i + k].Y, left[i + k].Z));

        Assert.True(ProfileSlice.MirroredPost(right, other: left));
        Assert.False(ProfileSlice.MirroredPost(left, other: right));
        var a = ProfileSlice.Cut(left, ProfileKind.Post, lengthMm: 120);
        var b = ProfileSlice.Cut(right, ProfileKind.Post, lengthMm: 120, mirrorX: true);

        Assert.Equal(Faces(a), Faces(b));
    }

    // те же треугольники, лицом в ту же сторону: центр и нормаль каждого
    private static List<string> Faces(SliceResult r) => Enumerable.Range(0, r.Triangles.Count / 3).Select(i =>
        {
            var t = r.Triangles;
            var c = new Point3D((t[i * 3].X + t[i * 3 + 1].X + t[i * 3 + 2].X) / 3, (t[i * 3].Y + t[i * 3 + 1].Y + t[i * 3 + 2].Y) / 3, (t[i * 3].Z + t[i * 3 + 1].Z + t[i * 3 + 2].Z) / 3);
            var n = Vector3D.CrossProduct(t[i * 3 + 1] - t[i * 3], t[i * 3 + 2] - t[i * 3]);
            n.Normalize();
            return $"{c.X:0.0} {c.Y:0.0} {c.Z:0.0} | {n.X:0.00} {n.Y:0.00} {n.Z:0.00}";
        }).OrderBy(x => x).ToList();

    // Ловит: картинка стойки в панели зависит от стороны петель — показывать верхнюю стойку (одна при любых петлях),
    // а лежит она горизонтально: срез поворачивается, вид — как у левой стойки
    [Fact]
    public void Top_post_is_shown_like_the_left_one()
    {
        var left = Box(0.1, 0.178, 0, 2.0, 0, 0.063).Concat(Box(0.178, 0.2, 0, 2.0, 0, 0.02)).ToList();
        // верхняя: левая стойка, повёрнутая на −90° вокруг глубины (полка к проёму — вниз), длиной поперёк двери
        var top = left.Select(p => new Point3D(p.Y - 0.5, 2.3 - p.X, p.Z)).ToList();
        var names = new[] { "Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1", "Рама-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1" };

        Assert.Equal(names[1], ProfileSlice.ComponentFor(ProfileKind.Post, names));
        Assert.Equal((ProfileKind.Post, names[1]), ProfileSlice.PartOf(names[1]));
        Assert.False(ProfileSlice.MirroredPost(top, other: left));
        var a = ProfileSlice.Cut(left, ProfileKind.Post, lengthMm: 120);
        var b = ProfileSlice.Cut(top, ProfileKind.Post, lengthMm: 120);
        Assert.Equal(Faces(a), Faces(b));
    }

    // Ловит: размеры полок правились по номеру полки в цепочке; у верхней стойки (и у отражённой правой) цепочка начинается
    // с другого края, а двойной загиб 16 сливается с задней стенкой — ни одна полка не правилась. Полки — из модели S63.
    [Fact]
    public void Post_flanges_get_their_dimension_by_place()
    {
        static (System.Windows.Point, System.Windows.Point) F(double ax, double ay, double bx, double by) => (new(ax, ay), new(bx, by));
        var slice = new SliceResult(Array.Empty<Point3D>(), Array.Empty<(System.Windows.Point, System.Windows.Point)>(), Across: 78.6, Depth: 63.2);
        var hinge = new[]
        {
            F(-39.3, 23.5, -39.3, 31.6), F(-39.3, 31.6, 10.7, 31.6), F(10.7, 31.6, 10.7, 19.5), F(10.7, 19.5, 22.7, 19.5),
            F(22.7, 19.5, 22.7, -30.3), F(22.7, -30.3, 39.3, -30.3), F(39.3, -31.6, -1.7, -31.6), F(-1.7, -31.6, -1.7, -23.6),
        };
        var top = new[]
        {
            F(22.7, -29.3, 22.7, 19.5), F(22.7, 19.5, 10.7, 19.5), F(10.7, 19.5, 10.7, 31.6), F(10.7, 31.6, -39.3, 31.6),
            F(-39.3, 31.6, -39.3, 23.6), F(38.7, -31.0, -1.7, -31.0), F(-1.7, -31.0, -1.7, -23.6),
        };

        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, ProfileSlice.PostSlots(slice, hinge));
        Assert.Equal(new[] { 4, 3, 2, 1, 0, 6, 7 }, ProfileSlice.PostSlots(slice, top));   // подгиба нет — его номера нет
    }

    // Ловит: каждое изменение толщины краски заново резало срезы по полным сеткам деталей (стойка, пороги, крупно) — окно
    // стояло ~1,4 с на каждое нажатие. Сетка та же — срез тот же, из памяти; новая сетка (SolidWorks перестроил) — новый срез
    [Fact]
    public void Slice_of_the_same_mesh_is_remembered()
    {
        var mesh = new RawMesh("Стійка", Box(0.1, 0.178, 0, 2.0, 0, 0.063), System.Windows.Media.Colors.Gray, 1);
        var a = ProfileSlice.CutOf([mesh], ProfileKind.Post);
        var b = ProfileSlice.CutOf([mesh with { Color = System.Windows.Media.Colors.Black }], ProfileKind.Post);   // перекрашена — сетка та же
        var c = ProfileSlice.CutOf([mesh with { Triangles = Box(0.1, 0.178, 0, 2.0, 0, 0.063) }], ProfileKind.Post);   // перестроена

        Assert.Same(a, b);
        Assert.NotSame(a, c);
        Assert.NotSame(a, ProfileSlice.CutOf([mesh], ProfileKind.Post, mirrorX: true));
        Assert.Equal(Faces(ProfileSlice.Cut(mesh.Triangles, ProfileKind.Post)), Faces(a));
    }

    // Ловит: в панели одна стойка вместо трёх; порядок — как стоят в двери для смотрящего: дверь левая — петлевая, верхняя,
    // замковая; правая — замковая, верхняя, петлевая
    [Fact]
    public void Three_posts_in_door_order()
    {
        string[] names =
        [
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1",
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1/<Заглушка-анкерна>-<Скругление1>",
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-замкова-2-ПК-63-мм-1/Стійка-замкова-права-2-ПК-63-мм-1",
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1",
            "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-нижня-поріг-2-ПК-63-мм-1/Поріг-2-ПК-63-мм-2",
        ];
        Assert.Equal(names[0], ProfileSlice.PostComponent(PostRole.Hinge, names));
        Assert.Equal(names[2], ProfileSlice.PostComponent(PostRole.Lock, names));
        Assert.Equal(names[3], ProfileSlice.PostComponent(PostRole.Top, names));

        Assert.Equal([PostRole.Hinge, PostRole.Top, PostRole.Lock], ProfileSlice.PostOrder(FrontDoorDesigner.Model.HingeSide.Left));
        Assert.Equal([PostRole.Lock, PostRole.Top, PostRole.Hinge], ProfileSlice.PostOrder(FrontDoorDesigner.Model.HingeSide.Right));
    }

    // Ловит: замковая стойка крупно — срез прошёл через отверстие под анкер (контур через отверстие длиннее, а выбиралась
    // самая длинная высота): стенка в сечении рвалась, заливка шла огромным треугольником, полка «16» пропадала
    [Fact]
    public void Post_cut_avoids_holes()
    {
        // U из листа 0,6 мм, 78 × 63; на четверти высоты от верха (у = 1,5 м) в дне — отверстие (дно разорвано)
        Point[] u = [new(0, 0), new(0.078, 0), new(0.078, 0.063), new(0.0774, 0.063), new(0.0774, 0.0006), new(0.0006, 0.0006), new(0.0006, 0.063), new(0, 0.063)];
        Point[] left = [new(0, 0), new(0.03, 0), new(0.03, 0.0006), new(0.0006, 0.0006), new(0.0006, 0.063), new(0, 0.063)];
        Point[] right = [new(0.04, 0), new(0.078, 0), new(0.078, 0.063), new(0.0774, 0.063), new(0.0774, 0.0006), new(0.04, 0.0006)];
        var post = Prism(u, 0, 1.45).Concat(Prism(left, 1.45, 1.55)).Concat(Prism(right, 1.45, 1.55)).Concat(Prism(u, 1.55, 2.0)).ToList();

        var slice = ProfileSlice.Cut(post, ProfileKind.Post);

        Assert.Single(ProfileSlice.SectionLoops(slice.Outline));   // одна замкнутая фигура — мимо отверстия
    }

    // Ловит: у замковой стойки в карточке контур сечения не сходился на доли миллиметра — после «заливать только
    // замкнутое» её сечение осталось без заливки. Зазор меньше миллиметра — фигура замкнута
    [Fact]
    public void Nearly_closed_outline_is_filled()
    {
        var nearly = new List<(System.Windows.Point, System.Windows.Point)>
        {
            (new(0, 0), new(10, 0)), (new(10, 0), new(10, 10)), (new(10, 10), new(0, 10)), (new(0, 10), new(0, 0.3)),   // зазор 0,3 мм
        };
        Assert.Single(ProfileSlice.SectionLoops(nearly));
    }

    // Ловит: у замковой стойки в закрытом загибе листы касаются — в узле сходятся четыре отрезка; обход контура сворачивал
    // не в ту ветку, упирался в тупик, и сечение оставалось без заливки. Восьмёрка (две петли в одной точке) — одна фигура
    [Fact]
    public void Figure_eight_outline_is_one_closed_figure()
    {
        var eight = new List<(System.Windows.Point, System.Windows.Point)>
        {
            (new(0, 0), new(5, 5)), (new(5, 5), new(10, 0)), (new(10, 0), new(10, 10)), (new(10, 10), new(5, 5)),   // правая петля
            (new(5, 5), new(0, 10)), (new(0, 10), new(0, 0)),                                                    // левая
        };
        var loops = ProfileSlice.SectionLoops(eight);
        Assert.Single(loops);
        Assert.Equal(6, loops[0].Count);
    }

    // Ловит: настоящий контур замковой стойки (срез карточки, 170 мм): в закрытом загибе в узлах сходятся 4–8 крошечных
    // отрезков, концы расходятся на сотые миллиметра — обход уходил в тупик, сечение оставалось без заливки
    [Fact]
    public void Real_lock_post_outline_is_one_closed_figure()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var outline = System.IO.File.ReadAllLines(System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "lock-post-outline.txt"))
            .Select(l => l.Split(' ').Select(x => double.Parse(x, inv)).ToArray())
            .Select(v => (new System.Windows.Point(v[0], v[1]), new System.Windows.Point(v[2], v[3]))).ToList();

        var loops = ProfileSlice.SectionLoops(outline);

        Assert.Single(loops);
        Assert.True(loops[0].Count > 300);
    }

    // Ловит: открытый кусок контура заливался как фигура — через всю деталь треугольником
    [Fact]
    public void Open_outline_is_not_filled()
    {
        var open = new List<(System.Windows.Point, System.Windows.Point)> { (new(0, 0), new(10, 0)), (new(10, 0), new(10, 10)), (new(10, 10), new(5, 12)) };
        Assert.Empty(ProfileSlice.SectionLoops(open));
    }

    // Ловит: у замковой стойки внутренняя сторона дна длиннее наружной (к ней в сетке прилипли куски закругления) — из двух
    // сторон листа оставалась внутренняя, загиб «16» (в толщине листа от неё) выбрасывался как вторая сторона дна.
    // Отрезки — с настоящего среза замковой стойки
    [Fact]
    public void Closed_hem_survives_a_longer_inner_face()
    {
        static (Point, Point) S(double ax, double ay, double bx, double by) => (new Point(ax, ay), new Point(bx, by));
        var outline = new List<(Point, Point)>
        {
            S(-0.1, -33.1, 38.8, -33.1),      // дно снаружи
            S(-0.4, -32.52, 39.3, -32.52),    // дно изнутри — длиннее
            S(24.2, -32.45, 38.7, -32.45),    // загиб, нижняя сторона (на дне)
            S(24.3, -31.9, 38.7, -31.9),      // загиб, верхняя сторона
            S(24.3, -31.9, 24.2, -32.45),     // торец загиба
            S(-0.1, -33.1, -0.1, -20),        // хвост вверх
        };
        var slice = new SliceResult(Array.Empty<Point3D>(), outline, Across: 78.6, Depth: 66);

        var flanges = ProfileSlice.Flanges(slice, 0.55);

        Assert.Contains(flanges, f => Math.Abs(f.A.Y + 33.1) < 0.2 && Math.Abs(f.B.Y + 33.1) < 0.2);   // дно — по наружной стороне
        Assert.Contains(flanges, f => Math.Abs(f.A.Y + 31.9) < 0.2 && Math.Abs(f.B.Y + 31.9) < 0.2);   // и загиб на месте
    }

    // боковые грани призмы (контур в плоскости X–Z, высота по Y) — для среза хватает их, торцы срез не пересекает
    private static IEnumerable<Point3D> Prism(Point[] polygon, double y0, double y1)
    {
        for (int i = 0; i < polygon.Length; i++)
        {
            var p = polygon[i]; var q = polygon[(i + 1) % polygon.Length];
            Point3D P(Point a, double y) => new(a.X, y, a.Y);
            foreach (var v in new[] { P(p, y0), P(q, y0), P(q, y1), P(p, y0), P(q, y1), P(p, y1) }) yield return v;
        }
    }

    // вертикальный брус 78 × 63 мм, высота 2 м (сцена в метрах: X — ширина, Y — вверх, Z — глубина)
    private static List<Point3D> Box(double x0, double x1, double y0, double y1, double z0, double z1)
    {
        var p = new[]
        {
            new Point3D(x0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0),
            new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1),
        };
        int[] f = { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 4, 5, 0, 5, 1, 3, 2, 6, 3, 6, 7, 0, 3, 7, 0, 7, 4, 1, 5, 6, 1, 6, 2 };
        return f.Select(i => p[i]).ToList();
    }

    // Ловит: срез стойки берёт всю высоту (профиль — длинная палка) или сечение не того размера
    [Fact]
    public void Post_slice_is_short_with_its_section()
    {
        var slice = ProfileSlice.Cut(Box(0.1, 0.178, 0, 2.0, 0, 0.063), ProfileKind.Post, lengthMm: 120);

        Assert.Equal(78, slice.Across, 1);   // ширина профиля
        Assert.Equal(63, slice.Depth, 1);    // глубина
        Assert.All(slice.Triangles, p => Assert.InRange(p.Z, -120.001, 0.001));   // вдоль — отрезок 120 мм, сечение — в плоскости 0
        Assert.NotEmpty(slice.Outline);
        Assert.All(slice.Outline, s => { Assert.InRange(Math.Abs(s.A.X), 0, 39.001); Assert.InRange(Math.Abs(s.A.Y), 0, 31.501); });   // по центру сечения
    }

    // Ловит: срез теряет, какие треугольники на гранях с оцинковкой в SolidWorks (обрезка дробит треугольник на несколько)
    [Fact]
    public void Slice_keeps_solidworks_bare_faces()
    {
        var box = Box(0.1, 0.178, 0, 2.0, 0, 0.063);
        // оцинкованы грани с нормалью вдоль Z сцены (обе)
        var bare = Enumerable.Range(0, box.Count / 3).Select(i =>
        {
            var n = Vector3D.CrossProduct(box[i * 3 + 1] - box[i * 3], box[i * 3 + 2] - box[i * 3]);
            return Math.Abs(n.Z) > 0.9 * n.Length;
        }).ToList();
        var slice = ProfileSlice.Cut(box, ProfileKind.Post, lengthMm: 120, bare: bare);

        Assert.NotNull(slice.Bare);
        Assert.Equal(slice.Triangles.Count / 3, slice.Bare!.Count);
        for (int i = 0; i < slice.Bare.Count; i++)
        {
            var t = slice.Triangles;
            var n = Vector3D.CrossProduct(t[i * 3 + 1] - t[i * 3], t[i * 3 + 2] - t[i * 3]);
            Assert.Equal(Math.Abs(n.Y) > 0.9 * n.Length, slice.Bare[i]);   // Z сцены → Y среза стойки
        }
    }

    // Ловит: у порога (лежит вдоль X) сечение считается как у стойки — высота порога и глубина путаются
    [Fact]
    public void Sill_slice_is_across_its_length()
    {
        var slice = ProfileSlice.Cut(Box(0, 0.9, 0, 0.043, 0, 0.063), ProfileKind.Sill, lengthMm: 120);

        Assert.Equal(43, slice.Across, 1);   // высота порога
        Assert.Equal(63, slice.Depth, 1);
        Assert.All(slice.Triangles, p => Assert.InRange(p.Z, -120.001, 0.001));
    }

    private static (System.Windows.Point A, System.Windows.Point B) Seg(double x0, double y0, double x1, double y1) => (new(x0, y0), new(x1, y1));

    // Ловит: соседние полки одной стороны («12» и «49,7» сверху) уходят в разные ряды — как на макете, они цепочкой
    // на одной линии, снаружи более высокой из них
    [Fact]
    public void Adjacent_flanges_on_one_side_share_a_line()
    {
        var outline = new List<(System.Windows.Point A, System.Windows.Point B)>
            { Seg(0, 0, 0, 10), Seg(0, 10, 10, 10), Seg(10, 10, 10, 20), Seg(10, 20, 40, 20), Seg(40, 20, 40, 0) };
        var flanges = new List<(System.Windows.Point A, System.Windows.Point B)> { Seg(0, 10, 10, 10), Seg(10, 20, 40, 20) };

        var dims = ProfileSlice.LayoutDimensions(outline, flanges);

        Assert.Equal(dims[0].LineA.Y, dims[1].LineA.Y, 6);
        Assert.True(dims[0].LineA.Y > 20);
    }

    // Ловит: полка, под которой пусто (нижняя правая «8»), размечается в общем нижнем ряду далеко от себя — должна у самой полки
    [Fact]
    public void Flange_with_free_space_below_is_dimensioned_next_to_itself()
    {
        var outline = new List<(System.Windows.Point A, System.Windows.Point B)>
            { Seg(0, 0, 10, 0), Seg(0, 0, 0, 30), Seg(0, 30, 40, 30), Seg(40, 30, 40, 12), Seg(40, 12, 30, 12) };
        var flanges = new List<(System.Windows.Point A, System.Windows.Point B)> { Seg(0, 0, 10, 0), Seg(30, 12, 40, 12) };

        var dims = ProfileSlice.LayoutDimensions(outline, flanges);

        Assert.True(dims[0].LineA.Y < 0);                                   // нижняя левая — под низом профиля
        Assert.InRange(dims[1].LineA.Y, 0.001, 11.999);                     // правая — сразу под своей полкой, выше низа профиля
    }

    // Ловит: средняя полка порога 23 («12», на 0,5 мм ниже середины сечения) размечается внизу, за нижней полкой «8», а не
    // сверху, где над ней пусто
    [Fact]
    public void Middle_flange_is_dimensioned_on_its_free_side()
    {
        var outline = new List<(System.Windows.Point A, System.Windows.Point B)>
        {
            Seg(8, 0, 0, 0), Seg(0, 0, 0, 23), Seg(0, 23, 50, 23), Seg(50, 23, 50, 11),
            Seg(50, 11, 62, 11), Seg(62, 11, 62, 0), Seg(62, 0, 54, 0),
        };
        var flanges = new List<(System.Windows.Point A, System.Windows.Point B)> { Seg(50, 11, 62, 11), Seg(62, 0, 54, 0) };

        var dims = ProfileSlice.LayoutDimensions(outline, flanges);

        Assert.True(dims[0].LineA.Y > 11);   // средняя «12» — над собой
        Assert.True(dims[1].LineA.Y < 0);    // нижняя «8» — как была, снизу
    }

    // Ловит: перекрывающиеся размеры одной стороны («16,7» и «41» справа) на одной линии — короткий ближе, длинный дальше
    [Fact]
    public void Overlapping_flanges_take_separate_rows()
    {
        var outline = new List<(System.Windows.Point A, System.Windows.Point B)>
            { Seg(0, 0, 40, 0), Seg(40, 0, 40, 20), Seg(40, 20, 40, 30), Seg(40, 30, 0, 30), Seg(0, 30, 0, 0) };
        var flanges = new List<(System.Windows.Point A, System.Windows.Point B)> { Seg(40, 0, 40, 30), Seg(40, 20, 40, 30) };

        var dims = ProfileSlice.LayoutDimensions(outline, flanges);

        Assert.True(dims[1].LineA.X > 40);
        Assert.True(dims[0].LineA.X > dims[1].LineA.X);
    }

    // Ловит: срез заливается не весь (отрезки контура в случайном порядке и с разворотом не сцепляются в фигуру)
    // или две отдельные фигуры слипаются в одну
    [Fact]
    public void Section_segments_chain_into_closed_loops()
    {
        var outline = new List<(System.Windows.Point A, System.Windows.Point B)>
        {
            Seg(10, 0, 10, 10), Seg(0, 0, 10, 0), Seg(0, 10, 10, 10), Seg(0, 10, 0, 0),         // квадрат: порядок и направление — вразнобой
            Seg(20, 0, 21, 0), Seg(21, 5, 20, 5), Seg(21, 0, 21, 5), Seg(20, 5, 20.0000004, 0), // полоса листа, концы чуть не совпадают
        };

        var loops = ProfileSlice.SectionLoops(outline);

        Assert.Equal(2, loops.Count);
        Assert.Equal(new[] { 4, 4 }, loops.Select(l => l.Count).OrderBy(n => n));
    }

    // Пользователь (10.11.2026): у подгиба стойки — размер его толщины: лист + 0,1 + лист (0,5 → 1,1; 0,6 → 1,3). Ловит: размера
    // не было; поперёк подгиба — от наружной стенки одного листа до наружной стенки другого, у середины подгиба
    [Theory]
    [InlineData(0.5, 1.1)]
    [InlineData(0.6, 1.3)]
    [InlineData(1.0, 2.1)]
    public void Hem_thickness_is_two_sheets_and_gap(double sheet, double hem)
    {
        Assert.Equal(hem, ProfileSlice.HemMm(sheet, 0), 6);
        // подгиб по оси y 0…16: наружная кромка x = 0, листы x 0…s и s+0,1…2s+0,1 (рядом — чужая стенка за 5 мм — не в счёт)
        double s = sheet;
        var outline = new List<(Point A, Point B)>
        {
            (new(0, 0), new(0, 16)), (new(s, 0), new(s, 16)), (new(s + 0.1, 0), new(s + 0.1, 15)), (new(2 * s + 0.1, 0), new(2 * s + 0.1, 15)),
            (new(7, 0), new(7, 40)),
        };
        var across = ProfileSlice.HemAcross(outline, (new Point(0, 0), new Point(0, 16)), sheet);
        Assert.NotNull(across);
        var (a, b) = across!.Value;
        Assert.Equal(hem, (b - a).Length, 3);
        Assert.Equal(8, (a.Y + b.Y) / 2, 3);   // у середины подгиба
        Assert.Equal(0, Math.Min(a.X, b.X), 3);
    }

    // Пользователь (10.11.2026): «размер 1,1 пропадает» — лист поменяли 0,5 → 0,7, а сетка на картинке ещё прежняя (0,5).
    // Ловит: полки искались по толщине из поля: две стороны листа — «в пределах 1,6·0,7 + 0,1», подгиб (1,1 от стенки) принят
    // за вторую сторону стенки и выброшен — пропадали «16» и «1,1». Толщина — по самой сетке
    [Fact]
    public void Flanges_use_sheet_measured_from_the_mesh()
    {
        const double t = 0.5;
        var outline = new List<(Point A, Point B)>();
        void Rect(double x0, double y0, double x1, double y1)
        {
            outline.Add((new(x0, y0), new(x1, y0))); outline.Add((new(x1, y0), new(x1, y1)));
            outline.Add((new(x1, y1), new(x0, y1))); outline.Add((new(x0, y1), new(x0, y0)));
        }
        Rect(0, 0, 40, t);                     // стенка 40
        Rect(0, t + 0.1, 16, 2 * t + 0.1);     // подгиб 16 к ней, зазор 0,1
        Rect(40 - t, 0, 40, 30);               // стенка вверх 30
        var slice = new SliceResult(Array.Empty<Point3D>(), outline, Across: 40, Depth: 30);

        Assert.Equal(t, ProfileSlice.SheetOf(slice)!.Value, 3);
        var flanges = ProfileSlice.Flanges(slice, sheetMm: 0.7);   // в поле уже 0,7
        Assert.Contains(flanges, f => Math.Abs((f.B - f.A).Length - 16) < 0.6 && Math.Abs(f.A.Y - f.B.Y) < 1e-6 && Math.Abs(f.A.Y - (2 * t + 0.1)) < 1e-3);
    }
}
