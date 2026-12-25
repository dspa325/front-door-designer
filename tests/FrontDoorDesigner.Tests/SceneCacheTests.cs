using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;
using FrontDoorDesigner.Services;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Сохранённая сцена типа двери — мгновенный показ (24.12.2026).</summary>
public class SceneCacheTests
{
    private static FittedModel Model(double shift = 0) => new(new[]
    {
        new RawMesh("Накладки-1/Зовнішня-1", new[] { new Point3D(0, 0, shift), new Point3D(0.86, 0, 0), new Point3D(0.86, 2.02, 0.016) },
                    Color.FromRgb(0xA5, 0x73, 0x31), 1, Picture: @"D:\[Solidworks]\Textures\Dub_kraft_zolotyi.jpg"),
        new RawMesh("2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-замкова-1", new[] { new Point3D(0, 0, 0), new Point3D(0.06, 0, 0), new Point3D(0, 2.05, 0) },
                    Color.FromRgb(0x1B, 0x1C, 0x1E), 1, new[] { true }, Oriented: true),
    }, 936, 2055, 100);

    [Fact]
    public void Saved_scene_reads_back_the_same()
    {
        string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"fdd-scene-{System.Guid.NewGuid():N}.scene");
        var model = Model();
        SceneCache.Save(file, new SceneCache.Entry(model, 860, 2020, true, SceneCache.HashOf(model)));

        var read = SceneCache.Load(file)!;
        System.IO.File.Delete(file);

        Assert.Equal((860, 2020, true), (read.WidthMm, read.HeightMm, read.DoorOpen));
        Assert.Equal(SceneCache.HashOf(model), read.Hash);
        Assert.Equal(read.Hash, SceneCache.HashOf(read.Model));   // отпечаток не меняется от записи (точки пишутся как float)
        Assert.Equal(2, read.Model.Meshes.Count);
        Assert.Equal(model.Meshes[0].Picture, read.Model.Meshes[0].Picture);
        Assert.Null(read.Model.Meshes[0].Bare);
        Assert.Equal(new[] { true }, read.Model.Meshes[1].Bare);
        Assert.True(read.Model.Meshes[1].Oriented);
        Assert.Equal(model.Meshes[1].Color, read.Model.Meshes[1].Color);
        Assert.Equal(2.05, read.Model.Meshes[1].Triangles[2].Y, 5);
    }

    // Ловит: модель изменилась, а на экране осталась сохранённая сцена
    [Fact]
    public void Changed_model_has_another_fingerprint()
    {
        Assert.Equal(SceneCache.HashOf(Model()), SceneCache.HashOf(Model()));
        Assert.NotEqual(SceneCache.HashOf(Model()), SceneCache.HashOf(Model(shift: 0.001)));                                                 // геометрия
        Assert.NotEqual(SceneCache.HashOf(Model()), SceneCache.HashOf(ModelFitter.Recolor(Model(), n => n.Contains("Стійка") ? Colors.White : null)));   // цвет
    }

    [Fact]
    public void Missing_or_broken_file_is_no_scene()
    {
        Assert.Null(SceneCache.Load(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "нет-такого.scene")));
        string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"fdd-scene-{System.Guid.NewGuid():N}.scene");
        System.IO.File.WriteAllText(file, "не сцена");
        Assert.Null(SceneCache.Load(file));
        System.IO.File.Delete(file);
    }

    [Fact]
    public void Each_document_and_type_has_its_own_file() =>
        Assert.NotEqual(SceneCache.FileFor("Дизайнер", "2 ПК 63 мм"), SceneCache.FileFor("Дизайнер", "2 ПК 90 мм"));
}
