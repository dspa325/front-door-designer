using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Расчёты по сеткам деталей (срезы, оси и габариты деталей, сетки картинок) — из памяти, пока сетки те же.</summary>
public class MeshMemoTests
{
    // Ловит: каждое изменение (цвет, толщина краски) заново считало оси и габариты петли и пластин и их 3D-сетки — окно
    // стояло больше секунды. Перекраска сетку не меняет — расчёт из памяти; SolidWorks перестроил деталь — расчёт новый
    [Fact]
    public void Part_shape_of_the_same_meshes_is_remembered()
    {
        var plate = new RawMesh("Пластина-58x100-1", Plate(), Colors.Gray, 1);
        var a = PartGeometry.AnalyzeOf([plate]);
        var b = PartGeometry.AnalyzeOf([plate with { Color = Colors.Black }]);
        var c = PartGeometry.AnalyzeOf([plate with { Triangles = Plate() }]);

        Assert.Same(a, b);
        Assert.NotSame(a, c);
        Assert.Equal(PartGeometry.Analyze(plate.Triangles).Length, a.Length, 6);
    }

    [Fact]
    public void Memo_tells_apart_kinds_and_mesh_sets()
    {
        var one = Plate(); var two = Plate();
        int computed = 0;
        object Compute() { computed++; return new object(); }

        var x = MeshMemo.Of("a", [one, two], Compute);
        Assert.Same(x, MeshMemo.Of("a", [one, two], Compute));
        Assert.NotSame(x, MeshMemo.Of("b", [one, two], Compute));   // другой расчёт по тем же сеткам
        Assert.NotSame(x, MeshMemo.Of("a", [one], Compute));        // другой набор сеток
        Assert.Equal(3, computed);
    }

    // пластина 100 × 58 × 2 мм
    private static List<Point3D> Plate()
    {
        double x1 = 0.1, y1 = 0.058, z1 = 0.002;
        var p = new[]
        {
            new Point3D(0, 0, 0), new Point3D(x1, 0, 0), new Point3D(x1, y1, 0), new Point3D(0, y1, 0),
            new Point3D(0, 0, z1), new Point3D(x1, 0, z1), new Point3D(x1, y1, z1), new Point3D(0, y1, z1),
        };
        int[] f = { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 6, 2, 3, 7, 6, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
        return f.Select(i => p[i]).ToList();
    }
}
