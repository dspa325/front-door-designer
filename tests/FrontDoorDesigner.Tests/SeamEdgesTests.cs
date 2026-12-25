using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Линии стыков на главном экране: рёбра деталей (лиштва, накладки), по которым видно, где кончается одна и начинается другая.</summary>
public class SeamEdgesTests
{
    // куб 1×1×1 из 12 треугольников (по два на грань), обход — как попало (у тесселяции SolidWorks он не гарантирован)
    private static List<Point3D> Cube()
    {
        Point3D P(int x, int y, int z) => new(x, y, z);
        var quads = new[]
        {
            (P(0,0,0), P(1,0,0), P(1,1,0), P(0,1,0)), (P(0,0,1), P(1,0,1), P(1,1,1), P(0,1,1)),
            (P(0,0,0), P(1,0,0), P(1,0,1), P(0,0,1)), (P(0,1,0), P(1,1,0), P(1,1,1), P(0,1,1)),
            (P(0,0,0), P(0,1,0), P(0,1,1), P(0,0,1)), (P(1,0,0), P(1,1,0), P(1,1,1), P(1,0,1)),
        };
        var t = new List<Point3D>();
        foreach (var (a, b, c, d) in quads) t.AddRange(new[] { a, b, c, a, c, d });
        return t;
    }

    // Ловит: линии рисуются по диагоналям внутри плоских граней (сетка треугольников вместо рёбер) или рёбра теряются
    [Fact]
    public void Cube_has_twelve_edges_and_no_face_diagonals()
    {
        var edges = SeamEdges.Find(Cube(), 30);

        Assert.Equal(12, edges.Count);
        Assert.All(edges, e => Assert.Equal(1, (e.B - e.A).Length, 6));
    }

    // Ловит: у ребра нет нормалей обеих граней — тогда не понять, видно ли его с камеры (рёбра с обратной стороны просвечивают)
    [Fact]
    public void Edge_keeps_normals_of_both_faces()
    {
        var edge = SeamEdges.Find(Cube(), 30).Single(e => e.A.Y == 0 && e.B.Y == 0 && e.A.Z == 0 && e.B.Z == 0);

        var normals = new[] { edge.N1, edge.N2 }.Select(n => (Math.Round(Math.Abs(n.X)), Math.Round(Math.Abs(n.Y)), Math.Round(Math.Abs(n.Z)))).ToHashSet();
        Assert.True(normals.SetEquals(new[] { (0.0, 1.0, 0.0), (0.0, 0.0, 1.0) }));
    }

    // Ловит: ребро видно, хотя обе его грани смотрят от камеры (наружная накладка просвечивает, когда смотрим изнутри)
    [Fact]
    public void Edge_is_visible_only_if_a_face_looks_at_camera()
    {
        var edge = new SeamEdge(new Point3D(0, 0, 0), new Point3D(1, 0, 0), new Vector3D(0, 0, 1), new Vector3D(0, -1, 0));

        Assert.True(edge.FacesCamera(new Point3D(0.5, 0, 5)));
        Assert.True(edge.FacesCamera(new Point3D(0.5, -5, 0)));
        Assert.False(edge.FacesCamera(new Point3D(0.5, 5, -5)));
    }

    // Ловит: вырез в МДФ под броненакладкой рисовался линиями поверх накладки
    [Fact]
    public void Edge_under_a_part_mounted_over_it_is_covered()
    {
        var edge = new SeamEdge(new Point3D(0.40, 1.00, 0.016), new Point3D(0.44, 1.00, 0.016), new Vector3D(0, 0, 1), new Vector3D(0, 1, 0));
        var plate = new Rect3D(0.38, 0.95, 0.016, 0.08, 0.12, 0.004);      // накладка поверх выреза, снаружи
        var steel = new Rect3D(0, 0, -0.06, 0.86, 2.0, 0.06);              // стальное полотно — позади
        var far = new Rect3D(0.60, 0.95, 0.016, 0.08, 0.12, 0.004);        // накладка в стороне

        Assert.True(SeamEdges.Covered(edge, outside: true, new[] { plate }));
        Assert.False(SeamEdges.Covered(edge, outside: true, new[] { steel, far }));
        Assert.False(SeamEdges.Covered(edge, outside: false, new[] { plate }));   // изнутри накладка не «поверх»
    }

    // Ловит: линии петлевого наличника (вырезы под петли) шли сквозь полотно
    [Fact]
    public void Point_behind_the_leaf_box_is_blocked()
    {
        var leaf = new Rect3D(0, 0, 0, 0.86, 2.0, 0.08);
        var eye = new Point3D(0.4, 1.0, 3);
        Assert.True(SeamEdges.Blocked(eye, new Point3D(0.4, 1.0, -0.02), leaf));    // позади полотна
        Assert.True(SeamEdges.Blocked(eye, new Point3D(0.4, 1.0, 0.04), leaf));     // внутри полотна
        Assert.False(SeamEdges.Blocked(eye, new Point3D(0.4, 1.0, 0.10), leaf));    // перед полотном
        Assert.False(SeamEdges.Blocked(eye, new Point3D(0.95, 1.0, -0.02), leaf));  // сбоку от полотна
        Assert.False(SeamEdges.Blocked(eye, new Point3D(0.4, 1.0, -0.02), Rect3D.Empty));
    }

    // Ловит: длинная линия верхней поперечки наличника видна сквозь открытое полотно целиком (середина линии — не за полотном)
    [Fact]
    public void Long_edge_is_split_so_only_the_hidden_part_is_dropped()
    {
        var edge = new SeamEdge(new Point3D(0, 2.05, 0), new Point3D(0.96, 2.05, 0), new Vector3D(0, 0, 1), new Vector3D(0, 1, 0));
        var parts = SeamEdges.Split(edge, 0.04).ToList();

        Assert.Equal(24, parts.Count);
        Assert.Equal(edge.A, parts[0].A);
        Assert.Equal(0.96, parts[^1].B.X, 9);
        Assert.All(parts, p => Assert.True((p.B - p.A).Length <= 0.04 + 1e-9 && p.N1 == edge.N1 && p.N2 == edge.N2));
        Assert.Single(SeamEdges.Split(edge with { B = new Point3D(0.03, 2.05, 0) }, 0.04));
    }
}
