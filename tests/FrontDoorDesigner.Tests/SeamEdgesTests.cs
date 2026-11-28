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
}
