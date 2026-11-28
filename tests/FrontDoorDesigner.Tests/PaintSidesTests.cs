using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Стойки и порог красятся только снаружи: какие грани профиля — внутренние (на картинке — некрашеный металл).</summary>
public class PaintSidesTests
{
    // П-профиль из листа 1 мм: дно 60 × стенки 40 (открыт вверх), вытянут на 300 мм по Y (как стойка). Сечение — в XZ (мм → м).
    private static List<Point3D> UProfile(double bottomLength = 300, double wallLength = 300)
    {
        var tris = new List<Point3D>();
        void Box(double x0, double x1, double z0, double z1, double length = 300)
        {
            Point3D P(double x, double y, double z) => new(x / 1000, y / 1000, z / 1000);
            void Quad(Point3D a, Point3D b, Point3D c, Point3D d) => tris.AddRange([a, b, c, a, c, d]);
            double L = length;
            Quad(P(x0, 0, z0), P(x1, 0, z0), P(x1, L, z0), P(x0, L, z0));   // низ
            Quad(P(x0, 0, z1), P(x0, L, z1), P(x1, L, z1), P(x1, 0, z1));   // верх
            Quad(P(x0, 0, z0), P(x0, L, z0), P(x0, L, z1), P(x0, 0, z1));   // слева
            Quad(P(x1, 0, z0), P(x1, 0, z1), P(x1, L, z1), P(x1, L, z0));   // справа
            Quad(P(x0, 0, z0), P(x0, 0, z1), P(x1, 0, z1), P(x1, 0, z0));   // торец
            Quad(P(x0, L, z0), P(x1, L, z0), P(x1, L, z1), P(x0, L, z1));
        }
        Box(0, 60, 0, 1, bottomLength);      // дно
        Box(0, 1, 1, 40, wallLength);        // левая стенка
        Box(59, 60, 1, 40, wallLength);      // правая стенка
        return tris;
    }

    private static Point3D Center(IReadOnlyList<Point3D> t, int i) =>
        new((t[i].X + t[i + 1].X + t[i + 2].X) / 3 * 1000, (t[i].Y + t[i + 1].Y + t[i + 2].Y) / 3 * 1000, (t[i].Z + t[i + 1].Z + t[i + 2].Z) / 3 * 1000);

    private static bool Has(IReadOnlyList<Point3D> tris, Func<Point3D, bool> where)
    {
        for (int i = 0; i + 2 < tris.Count; i += 3) if (where(Center(tris, i))) return true;
        return false;
    }

    // Ловит: срез профиля для картинки — короткое окно (85 мм) плюс длинные треугольники во всю стойку; сечение по долям всей
    // длины проходит там, где мелких треугольников окна нет — стороны путаются (стенка с отверстиями стала металлом)
    [Fact]
    public void Slice_window_is_where_the_section_is_taken()
    {
        var piece = UProfile(bottomLength: 85, wallLength: 2000);   // дно — только в окне, стенки — во всю длину
        var (_, inner) = PaintSides.Split(piece, axis: 1, window: (0, 0.085));
        Assert.True(Has(inner, c => Math.Abs(c.Z - 1) < 1e-6 && c.X > 2 && c.X < 58));   // верх дна — внутри
    }

    // Ловит: покраска на картинке не как в SolidWorks (пользователь: «проверь, где оцинковка, а где краска, и так нарисуй»):
    // грани с видом «Оцинковка» — металл, остальные — краска, что бы ни считало правило по сечению
    [Fact]
    public void Painting_follows_solidworks_face_looks()
    {
        var tris = UProfile();
        // в SolidWorks оцинкован только низ дна (z = 0) — правило по сечению сказало бы наоборот
        var bare = Enumerable.Range(0, tris.Count / 3).Select(i => Math.Abs(Center(tris, i * 3).Z) < 1e-6).ToList();
        var (painted, metal) = PaintSides.Painted(tris, bare);
        Assert.True(Has(metal, c => Math.Abs(c.Z) < 1e-6));
        Assert.False(Has(metal, c => Math.Abs(c.Z - 1) < 1e-6));
        Assert.True(Has(painted, c => Math.Abs(c.Z - 1) < 1e-6 && c.X > 2 && c.X < 58));
        Assert.Equal(tris.Count, painted.Count + metal.Count);
    }

    // Ловит: без видов граней из SolidWorks стойка покрашена изнутри (правило — как оцинковка в SolidWorks: полость — металл)
    [Fact]
    public void Without_face_looks_inside_is_bare()
    {
        var (outer, inner) = PaintSides.Split(UProfile());
        var (painted, metal) = PaintSides.Painted(UProfile(), null);
        Assert.Equal(outer.Count, painted.Count);
        Assert.Equal(inner.Count, metal.Count);
    }

    // Ловит: двойной загиб стойки, выступающий за стенку (16 мм), снаружи оцинкован — смотрит в открытый угол между стенкой
    // и загибом, глубоко в выпуклой оболочке, но стенка у него только с одной стороны (пользователь: «должно быть чёрным»)
    [Fact]
    public void Ledge_beside_a_wall_is_outside()
    {
        var tris = UProfile();
        Point3D P(double x, double y, double z) => new(x / 1000, y / 1000, z / 1000);
        void Quad(Point3D a, Point3D b, Point3D c, Point3D d) => tris.AddRange([a, b, c, a, c, d]);
        // дно продолжено за правую стенку на 16 мм
        Quad(P(60, 0, 0), P(76, 0, 0), P(76, 300, 0), P(60, 300, 0));
        Quad(P(60, 0, 1), P(60, 300, 1), P(76, 300, 1), P(76, 0, 1));
        Quad(P(76, 0, 0), P(76, 0, 1), P(76, 300, 1), P(76, 300, 0));
        var (outer, inner) = PaintSides.Split(tris);
        Assert.True(Has(outer, c => Math.Abs(c.Z - 1) < 1e-6 && c.X > 61 && c.X < 75));    // верх выступа — краска
        Assert.False(Has(inner, c => Math.Abs(c.Z - 1) < 1e-6 && c.X > 61 && c.X < 75));
        Assert.True(Has(inner, c => Math.Abs(c.Z - 1) < 1e-6 && c.X > 2 && c.X < 58));     // дно внутри «корыта» — по-прежнему металл
    }

    // Ловит: внутренние стороны профиля окрашены (или наружные — металлом)
    [Fact]
    public void Inside_faces_of_a_channel_are_bare()
    {
        var (outer, inner) = PaintSides.Split(UProfile());

        // дно: верх (z = 1, внутрь П) — металл, низ (z = 0) — краска
        Assert.True(Has(inner, c => Math.Abs(c.Z - 1) < 1e-6 && c.X > 2 && c.X < 58));
        Assert.True(Has(outer, c => Math.Abs(c.Z) < 1e-6));
        Assert.False(Has(inner, c => Math.Abs(c.Z) < 1e-6));
        // стенки: внутренние (x = 1 и x = 59) — металл, наружные (x = 0 и x = 60) — краска
        Assert.True(Has(inner, c => Math.Abs(c.X - 1) < 1e-6 && c.Z > 2));
        Assert.True(Has(inner, c => Math.Abs(c.X - 59) < 1e-6 && c.Z > 2));
        Assert.False(Has(inner, c => Math.Abs(c.X) < 1e-6 || Math.Abs(c.X - 60) < 1e-6));
        // торцы листа — снаружи (как краска по кромке)
        Assert.False(Has(inner, c => Math.Abs(c.Y) < 1e-6 || Math.Abs(c.Y - 300) < 1e-6));
    }
}
