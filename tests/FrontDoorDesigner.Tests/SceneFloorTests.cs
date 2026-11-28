using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Пол интерьерной сцены.</summary>
public class SceneFloorTests
{
    // Ловит: под проёмом, между наружной и внутренней стеной, дыра в полу — сквозь неё виден фон
    [Fact]
    public void Floor_is_continuous_under_the_door_opening()
    {
        var scene = DoorSceneBuilder.Build(new DoorConfiguration(), SceneBackdrop.Scene);

        Assert.NotNull(FloorAt(scene.Model, x: 0, z: 0));
    }

    // Ловит: полоса под проёмом другим материалом — шов между порогом и комнатой
    [Fact]
    public void Floor_under_opening_uses_inside_material()
    {
        var scene = DoorSceneBuilder.Build(new DoorConfiguration(), SceneBackdrop.Scene);

        var underDoor = FloorAt(scene.Model, x: 0, z: 0);
        var room = FloorAt(scene.Model, x: 0, z: -1.5);

        Assert.NotNull(room);
        Assert.Same(room!.Material, underDoor?.Material);
    }

    /// <summary>Горизонтальная сетка на уровне пола (y ≈ 0), покрывающая точку (x, z).</summary>
    private static GeometryModel3D? FloorAt(Model3DGroup group, double x, double z)
    {
        foreach (var child in group.Children)
        {
            if (child is Model3DGroup nested)
            {
                // отражение (зеркальная копия) лежит под полом и в счёт не идёт
                continue;
            }
            if (child is not GeometryModel3D { Geometry: MeshGeometry3D mesh } model || mesh.Positions.Count == 0) continue;
            var b = mesh.Bounds;
            bool flatAtFloor = b.SizeY < 1e-6 && Math.Abs(b.Y) < 1e-4;
            if (flatAtFloor && x >= b.X && x <= b.X + b.SizeX && z >= b.Z && z <= b.Z + b.SizeZ) return model;
        }
        return null;
    }
}
