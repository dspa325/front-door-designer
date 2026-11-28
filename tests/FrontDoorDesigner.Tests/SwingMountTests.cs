using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Направление открывания (только 3D-сцена). Наружу (на улицу, в подъезд) — рама у наружной плоскости стены,
/// наличник снаружи. Внутрь (в квартиру, в дом) — рама у внутренней плоскости стены, наличник и петли со стороны
/// квартиры, снаружи — откос на всю толщину стены. Сторона двери — со стороны, куда она открывается: правая дверь
/// наружу (вид с улицы) и правая дверь внутрь (вид из квартиры) выглядят одинаково. Лицо процедурной двери — на улице.</summary>
public class SwingMountTests
{
    private const double Flange = 0.008;
    private const double WallThickness = 0.34;

    // одностворчатая без вставок — створка по центру, сторона ручки сравнивается зеркально
    private static DoorConfiguration Door(SwingDirection swing) => new() { Swing = swing, Construction = ConstructionType.Single };

    // Ловит: новая дверь открывается внутрь — у входных дверей по умолчанию наружу
    [Fact]
    public void Default_door_opens_outward()
    {
        Assert.Equal(SwingDirection.Outward, new DoorConfiguration().Swing);
    }

    // Ловит: при открывании внутрь рама остаётся у наружной плоскости
    [Fact]
    public void Inward_frame_is_flush_with_inside_wall_face()
    {
        var scene = DoorSceneBuilder.Build(Door(SwingDirection.Inward), SceneBackdrop.Scene);

        Assert.Equal(-(scene.Depth / 2 - Flange), scene.WallBack, 6);
        Assert.Equal(WallThickness, scene.WallFront - scene.WallBack, 6);
        Assert.True(scene.WallFront > scene.Depth / 2, "снаружи — откос на всю толщину стены");
    }

    // Ловит: правая дверь внутрь (вид из квартиры) — не такая, как правая наружу (вид с улицы): ручка процедурной
    // двери не перешла на другую сторону для смотрящего с улицы или ушла с улицы в квартиру
    [Fact]
    public void Inward_door_keeps_face_outside_and_hand_seen_from_inside()
    {
        Rect3D Handle(SwingDirection s) => DoorSceneBuilder.Build(Door(s), SceneBackdrop.Scene).Parts.Single(p => p.Key == "handle").Bounds;
        var outward = Handle(SwingDirection.Outward);
        var inward = Handle(SwingDirection.Inward);

        Assert.Equal(-(outward.X + outward.SizeX), inward.X, 6);   // сторона — зеркально для смотрящего с улицы
        Assert.Equal(outward.Z, inward.Z, 6);                      // уличная ручка — по-прежнему на улице
        Assert.Equal(outward.SizeZ, inward.SizeZ, 6);
    }

    // Ловит: модель из SolidWorks при открывании внутрь не развёрнута (наличник снаружи или дверь стала левой
    // для смотрящего из квартиры) или стена не по её ушку
    [Fact]
    public void Inward_solidworks_model_is_turned_and_mounted_on_inside_face()
    {
        var model = FrameWithEars();
        var outward = DoorSceneBuilder.Build(Door(SwingDirection.Outward), SceneBackdrop.Scene, model, "тип");
        var inward = DoorSceneBuilder.Build(Door(SwingDirection.Inward), SceneBackdrop.Scene, model, "тип");

        Assert.Equal(-outward.WallFront, inward.WallBack, 6);
        Assert.Equal(WallThickness, inward.WallFront - inward.WallBack, 6);
        Assert.Equal(-outward.HoleX1, inward.HoleX0, 6);
        Assert.Equal(outward.HoleTop, inward.HoleTop, 6);
        var bo = outward.Parts.Single(p => p.Key == "sw-model").Bounds;
        var bi = inward.Parts.Single(p => p.Key == "sw-model").Bounds;
        Assert.Equal(-(bo.Z + bo.SizeZ), bi.Z, 6);          // наличник (+Z) — со стороны квартиры (−Z)
        Assert.Equal(-(bo.X + bo.SizeX), bi.X, 6);          // развёрнута: из квартиры выглядит как снаружи «наружу»
    }

    // Ловит: при открывании внутрь плинтус заходит под стойку и наличник рамы
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inside_skirting_stops_at_frame(bool solidWorks)
    {
        var model = FrameWithEars();
        var scene = solidWorks
            ? DoorSceneBuilder.Build(Door(SwingDirection.Inward), SceneBackdrop.Scene, model, "тип")
            : DoorSceneBuilder.Build(Door(SwingDirection.Inward), SceneBackdrop.Scene);
        double frameHalf = solidWorks ? model.WidthMm / 2000 : scene.W / 2;

        Assert.True(scene.SkirtingX0 <= -frameHalf, $"плинтус слева {scene.SkirtingX0:0.000} заходит под раму (её край {-frameHalf:0.000})");
        Assert.True(scene.SkirtingX1 >= frameHalf, $"плинтус справа {scene.SkirtingX1:0.000} заходит под раму (её край {frameHalf:0.000})");
    }

    // Ловит: при открывании наружу плинтус отодвинулся от проёма (рама снаружи ему не мешает)
    [Fact]
    public void Outward_skirting_runs_to_opening()
    {
        var scene = DoorSceneBuilder.Build(Door(SwingDirection.Outward), SceneBackdrop.Scene);

        Assert.Equal(scene.HoleX0 - 0.01, scene.SkirtingX0, 6);
        Assert.Equal(scene.HoleX1 + 0.01, scene.SkirtingX1, 6);
    }

    // рама с наличником снаружи (+Z) и ушками, несимметричная по X — чтобы разворот был заметен
    private static FittedModel FrameWithEars() => new(new[]
    {
        Solid(-0.40, 0.40, 0, 2.08, -0.0415, 0.040),
        Solid(-0.448, 0.448, 0, 2.107, 0.040, 0.0415),
        Solid(-0.448, -0.446, 0, 2.107, 0.032, 0.040),
        Solid(0.446, 0.448, 0, 2.107, 0.032, 0.040),
        Solid(0.30, 0.52, 1.0, 1.1, 0.0415, 0.06),        // ручка справа снаружи, за краем рамы — модель несимметрична по X
    }, 968, 2107, 101.5);

    private static RawMesh Solid(double x0, double x1, double y0, double y1, double z0, double z1)
    {
        var p = new[]
        {
            new Point3D(x0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0),
            new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1),
        };
        int[] f = { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 4, 5, 0, 5, 1, 1, 5, 6, 1, 6, 2, 2, 6, 7, 2, 7, 3, 3, 7, 4, 3, 4, 0 };
        return new RawMesh("часть", f.Select(i => p[i]).ToList(), Colors.Gray, 1);
    }
}
