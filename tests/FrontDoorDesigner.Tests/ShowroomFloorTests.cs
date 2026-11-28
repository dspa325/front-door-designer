using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Пол шоурума — дешёвый для каждого кадра: вращение и сдвиг двери упирались в него (23 к/с против 44 без него).</summary>
public class ShowroomFloorTests
{
    // Ловит: шесть полупрозрачных слоёв пола 12×12 м с градиентными кистями — каждый кадр движения камеры WPF заново рисовал
    // градиенты на процессоре и заливал весь низ экрана шесть раз по два прохода
    [Fact]
    public void Floor_layers_are_cheap_to_draw()
    {
        var scene = DoorSceneBuilder.Build(new DoorConfiguration(), SceneBackdrop.Showroom, Door(), "2 ПК 63 мм");
        var layers = Models(scene.Model).Where(g => g.Material is MaterialGroup mg && mg.Children.OfType<EmissiveMaterial>().Any()).ToList();

        Assert.Equal(6, layers.Count);   // тот же «туман» под полом и сам пол — вид не меняется
        Assert.DoesNotContain(layers, g => Brushes(g.Material).Any(b => b is GradientBrush));   // градиенты — заранее в картинке
        Assert.All(layers.Where(g => g.Bounds.Y < 0), g => Assert.True(g.Bounds.SizeX <= 5.3 && g.Bounds.SizeZ <= 5.3));   // туман — только у двери
        // и мягкие тени под дверью — тоже без градиентных кистей (в шоуруме градиентов не остаётся вовсе)
        Assert.DoesNotContain(Models(scene.Model), g => Brushes(g.Material).Any(b => b is GradientBrush));
    }

    // Ловит: покраска граней рамы (секунды) считалась в окне при построении сцены — окно не отвечало, Windows подменяла его
    // «призраком», оно дёргалось. Теперь — заранее, в фоне; у двери внутрь — по той же развёрнутой модели, что строит сцену
    [Theory]
    [InlineData(SwingDirection.Outward)]
    [InlineData(SwingDirection.Inward)]
    public void Frame_painting_is_prepared_ahead(SwingDirection swing)
    {
        var cfg = new DoorConfiguration { Swing = swing };
        var model = Frame();

        Assert.False(DoorSceneBuilder.IsPrepared(cfg, model));
        DoorSceneBuilder.Prepare(cfg, model);
        Assert.True(DoorSceneBuilder.IsPrepared(cfg, model));
        DoorSceneBuilder.Build(cfg, SceneBackdrop.Showroom, model, "2 ПК 63 мм");
        Assert.True(DoorSceneBuilder.IsPrepared(cfg, model));   // сцена взяла ту же развёрнутую модель — покраска не пересчитывалась
    }

    private static FittedModel Frame()
    {
        var door = Door().Meshes[0];
        var post = door with { Name = "2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-ліва-2-ПК-63-мм-1",
            Triangles = door.Triangles.Select(p => new Point3D(p.X * 0.08 - 0.5, p.Y, p.Z)).ToList() };
        return ModelFitter.Fit([door, post]);
    }

    private static FittedModel Door()
    {
        double x0 = -0.48, x1 = 0.48, y1 = 2.05, z0 = -0.03, z1 = 0.03;
        var p = new[]
        {
            new Point3D(x0, 0, z0), new Point3D(x1, 0, z0), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0),
            new Point3D(x0, 0, z1), new Point3D(x1, 0, z1), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1),
        };
        int[] f = { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 6, 2, 3, 7, 6, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
        var mesh = new RawMesh("2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1/Полотно-1", f.Select(i => p[i]).ToList(), Colors.SaddleBrown, 1);
        return ModelFitter.Fit([mesh]);
    }

    private static IEnumerable<GeometryModel3D> Models(Model3D m) => m switch
    {
        Model3DGroup g => g.Children.SelectMany(Models),
        GeometryModel3D gm => [gm],
        _ => [],
    };

    private static IEnumerable<Brush> Brushes(Material m) => m switch
    {
        MaterialGroup g => g.Children.SelectMany(Brushes),
        DiffuseMaterial d => [d.Brush],
        EmissiveMaterial e => [e.Brush],
        _ => [],
    };
}
