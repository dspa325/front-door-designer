using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Картинки деталей в «Рамі»: какие сетки модели сцены — пластина и петля «папа».</summary>
public class PartMeshesTests
{
    private static RawMesh M(string name) => new(name, [new Point3D(), new Point3D(1, 0, 0), new Point3D(0, 1, 0)], Colors.Gray, 1);

    private static readonly RawMesh[] Scene =
    [
        M("Блок-петлів-ліва-мама-1/Петля-мама-ліва-1/Петля-ліва-мама-1"),
        M("Пластина-23"),
        M("Пластина-19"),
        M("Пластина-10"),
        M("Блок-петлів-ліва-папа-1/Петля-папа-ліва-1/Петля-ліва-1"),
        M("Блок-петлів-ліва-папа-1/Петля-папа-ліва-1/Палець-лівий-1"),
        M("Блок-петлів-ліва-папа-1/Петля-папа-ліва-3/Петля-ліва-1"),
    ];

    // Ловит: на картинке все пластины типа разом (или пластина другого типа)
    [Fact]
    public void Plate_picture_is_one_plate_of_its_kind()
    {
        var p100 = PlateParts.All.Single(p => p.Title == "58×100");
        Assert.Equal(["Пластина-19"], PartMeshes.Plate(Scene, p100).Select(m => m.Name));
    }

    // плита 100×58×2 (с полкой 10 мм вдоль длинной стороны), повёрнутая на 37° вокруг вертикали — как пластина на стойке в сцене
    private static List<Point3D> TiltedPlate()
    {
        var tris = new List<Point3D>();
        void Box(double x0, double x1, double y0, double y1, double z0, double z1)
        {
            Point3D P(int i) => new((i & 1) == 0 ? x0 : x1, (i & 2) == 0 ? y0 : y1, (i & 4) == 0 ? z0 : z1);
            int[][] faces = [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]];
            foreach (var f in faces) tris.AddRange(new[] { P(f[0]), P(f[1]), P(f[2]), P(f[0]), P(f[2]), P(f[3]) });
        }
        Box(0, 0.058, 0, 0.100, 0, 0.002);          // основа: 58 по x, 100 по y (вертикально), 2 по z
        Box(0, 0.002, 0, 0.100, 0, 0.010);          // полка вдоль длинной стороны, в +z
        var turn = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 37));
        return tris.Select(turn.Transform).ToList();
    }

    // Ловит: повёрнутая в сцене пластина на картинке боком (оси — по габариту сцены, а не по самой детали)
    [Fact]
    public void Part_frame_follows_the_part_not_the_scene()
    {
        var turn = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 37));
        var (_, u, v, n) = PartMeshes.Frame(TiltedPlate());
        Assert.Equal(1, Math.Abs(Vector3D.DotProduct(u, new Vector3D(0, 1, 0))), 3);           // длинная сторона — вдоль экрана
        Assert.Equal(1, Math.Abs(Vector3D.DotProduct(n, turn.Transform(new Vector3D(0, 0, 1)))), 3);   // лицо — к зрителю
        Assert.True(Vector3D.DotProduct(n, turn.Transform(new Vector3D(0, 0, 1))) > 0);          // полка — к зрителю, не за плитой
        Assert.Equal(1, Vector3D.DotProduct(Vector3D.CrossProduct(u, v), n), 6);                 // поворот, не зеркало
    }

    // Ловит: над деталью крупно — путь компонентов или имя экземпляра SolidWorks («…-1») вместо имени детали
    [Theory]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-ліва-2-ПК-63-мм-1", "Стійка петльова ліва 2 ПК 63 мм")]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-1/Стійка-верхня-2-ПК-63-мм-2", "Стійка верхня 2 ПК 63 мм")]
    public void Part_title_is_the_part_name(string mesh, string title) => Assert.Equal(title, PartMeshes.Title(mesh));

    // Ловит: петля «папа» без пальца (части одной петли) или вместе с соседней петлёй / петлёй «мама»
    [Fact]
    public void Male_hinge_picture_is_one_whole_hinge()
    {
        Assert.Equal(["Блок-петлів-ліва-папа-1/Петля-папа-ліва-1/Петля-ліва-1", "Блок-петлів-ліва-папа-1/Петля-папа-ліва-1/Палець-лівий-1"],
            PartMeshes.MaleHinge(Scene).Select(m => m.Name));
    }
}
