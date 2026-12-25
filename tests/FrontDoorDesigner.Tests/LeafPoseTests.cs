using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Модель сохранена с открытым полотном — сетки приводятся к закрытой двери (23.12.2026).</summary>
public class LeafPoseTests
{
    // коробка из 12 треугольников
    private static RawMesh Box(string name, double x, double y, double z, double sx, double sy, double sz, Transform3D? turn = null)
    {
        Point3D P(int i) => new(x + ((i & 1) != 0 ? sx : 0), y + ((i & 2) != 0 ? sy : 0), z + ((i & 4) != 0 ? sz : 0));
        int[] quads = { 0, 1, 3, 2, 4, 6, 7, 5, 0, 4, 5, 1, 2, 3, 7, 6, 0, 2, 6, 4, 1, 5, 7, 3 };
        var points = new List<Point3D>();
        for (int q = 0; q < 24; q += 4)
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) points.Add(P(quads[q + i]));
        if (turn is not null) points = points.Select(turn.Transform).ToList();
        return new RawMesh(name, points, Colors.Gray, 1);
    }

    private static Rect3D Bounds(RawMesh m)
    {
        var b = Rect3D.Empty;
        foreach (var p in m.Triangles) b.Union(p);
        return b;
    }

    // рама 960 × 2050 × 100 вдоль X; петли справа (x = 0,93); полотно, накладка и ванночка замка открыты на angle вокруг оси петель
    private static List<RawMesh> Door(double angle)
    {
        var open = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), angle), new Point3D(0.93, 1, 0.05));
        return new List<RawMesh>
        {
            Box("2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-замкова-1", 0, 0, 0, 0.06, 2.05, 0.10),
            Box("2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-петльова-1", 0.90, 0, 0, 0.06, 2.05, 0.10),
            Box("Блок-петлів-мама-1/Петля-мама-1", 0.92, 0.3, 0.04, 0.02, 0.1, 0.02),
            Box("Блок-петлів-мама-2/Петля-мама-1", 0.92, 1.7, 0.04, 0.02, 0.1, 0.02),
            Box("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1", 0.07, 0.02, 0.02, 0.84, 2.0, 0.06, open),
            Box("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/Прижимна-планка-1", 0.08, 0.9, 0.03, 0.02, 0.3, 0.02, open),
            Box("Накладки-1/Зовнішня-1", 0.06, 0.01, 0.08, 0.86, 2.02, 0.01, open),
            Box("Доп. замок-1/Ванночка-1", 0.03, 1.3, 0.03, 0.03, 0.1, 0.04, open),
        };
    }

    [Theory]
    [InlineData(44, double.NaN)]     // угол по граням полотна
    [InlineData(-44, double.NaN)]
    [InlineData(44, 44.0)]           // угол известен из модели
    [InlineData(110, 110.0)]         // за 90° по граням не различить — только по известному углу
    public void Open_leaf_is_turned_into_the_frame_with_everything_on_it(double angle, double known)
    {
        var closed = Door(0);
        var result = LeafPose.Close(Door(angle), known);

        Assert.NotEqual(0, result.TurnedDeg);
        for (int i = 0; i < closed.Count; i++)
        {
            Rect3D want = Bounds(closed[i]), got = Bounds(result.Meshes[i]);
            Assert.True(Math.Abs(want.X - got.X) < 1e-6 && Math.Abs(want.Z - got.Z) < 1e-6 && Math.Abs(want.SizeX - got.SizeX) < 1e-6,
                $"{closed[i].Name}: ждали x {want.X:0.###} z {want.Z:0.###}, получили x {got.X:0.###} z {got.Z:0.###}");
        }
        Assert.Equal(new[] { "Доп. замок-1/Ванночка-1" }, result.BackOnFrame);   // ванночку унесло полотно — возвращена в стойку
    }

    [Fact]
    public void Closed_door_is_left_as_it_is()
    {
        var door = Door(0);
        Assert.Same(door, LeafPose.Close(door).Meshes);
        Assert.Same(door, LeafPose.Close(door, 0).Meshes);
    }

    [Fact]
    public void Without_hinges_the_axis_is_unknown_and_nothing_is_turned()
    {
        var door = Door(44).Where(m => !m.Name.Contains("Петля")).ToList();
        Assert.Same(door, LeafPose.Close(door, 44).Meshes);
    }
}
