using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Полотно открывается на петлях: ось — по петлям, свободный край уходит в сторону петель (туда, куда дверь открывается).</summary>
public class LeafSwingTests
{
    // полотно 0,9 × 2,0 м, толщина 6 см, лицом в +Z
    private static readonly Rect3D Leaf = new(-0.45, 0.02, -0.03, 0.9, 2.0, 0.06);

    private static Rect3D Hinge(double x, double z, double y) => new(x - 0.01, y, z - 0.01, 0.02, 0.1, 0.02);

    private static Point3D Swing(LeafSwing swing, Point3D p, double degrees) =>
        new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), swing.OpenSign * degrees), swing.Center).Transform(p);

    // Ловит: ось в центре полотна — дверь крутится как флюгер, а не на петлях
    [Fact]
    public void Axis_goes_through_hinges()
    {
        var swing = LeafSwing.From(Leaf, new[] { Hinge(-0.45, 0.04, 0.3), Hinge(-0.45, 0.04, 1.6) }, hingeOnLeft: false, outward: false);

        Assert.Equal(-0.45, swing.Center.X, 6);
        Assert.Equal(0.04, swing.Center.Z, 6);
    }

    // Ловит: дверь открывается не в ту сторону — сквозь раму, а не туда, где петли
    [Theory]
    [InlineData(-0.45, 0.04)]   // петли слева снаружи
    [InlineData(0.45, 0.04)]    // справа снаружи
    [InlineData(-0.45, -0.04)]  // слева изнутри
    [InlineData(0.45, -0.04)]   // справа изнутри
    public void Free_edge_moves_toward_hinge_side(double hingeX, double hingeZ)
    {
        var swing = LeafSwing.From(Leaf, new[] { Hinge(hingeX, hingeZ, 0.3), Hinge(hingeX, hingeZ, 1.6) }, hingeOnLeft: false, outward: true);
        double freeX = hingeX < 0 ? 0.45 : -0.45;

        var moved = Swing(swing, new Point3D(freeX, 1, 0), 60);

        Assert.True(Math.Sign(moved.Z) == Math.Sign(hingeZ) && Math.Abs(moved.Z) > 0.5, $"край ушёл в Z {moved.Z:F2}");
    }

    // Ловит: полотно в модели SolidWorks приоткрыто — на главном экране «закрытая» дверь стоит под углом к раме
    [Theory]
    [InlineData(0)]
    [InlineData(18)]
    [InlineData(-25)]
    public void Measures_how_far_leaf_is_turned(double degrees)
    {
        // плоская плита 0,9 × 2,0 × 0,06, повёрнутая вокруг вертикали
        var rotate = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), degrees));
        var box = new FrontDoorDesigner.Rendering.MeshBuilder();
        box.AddBox(new Rect3D(0, 0, 0, 0.9, 2.0, 0.06));
        var mesh = box.ToMesh();
        var triangles = mesh.TriangleIndices.Select(i => rotate.Transform(mesh.Positions[i])).ToList();

        Assert.Equal(degrees, LeafSwing.YawOf(triangles), 1);
    }

    // Ловит: в модели нет петель — дверь не открывается вовсе или открывается не с той стороны
    [Theory]
    [InlineData(true, true, -0.45, 1)]
    [InlineData(false, true, 0.45, 1)]
    [InlineData(true, false, -0.45, -1)]
    public void Without_hinges_uses_side_and_swing(bool hingeOnLeft, bool outward, double axisX, int towardZ)
    {
        var swing = LeafSwing.From(Leaf, Array.Empty<Rect3D>(), hingeOnLeft, outward);
        double freeX = hingeOnLeft ? 0.45 : -0.45;

        var moved = Swing(swing, new Point3D(freeX, 1, 0), 60);

        Assert.Equal(axisX, swing.Center.X, 6);
        Assert.Equal(towardZ, Math.Sign(moved.Z));
    }
}
