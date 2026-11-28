using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Сцена превью: бесшовные текстуры и ограничения камеры.</summary>
public class SceneGeometryTests
{
    // Ловит: шов на стыке повторов текстуры — периодический шум на краю плитки не совпадает с началом следующей
    [Theory]
    [InlineData(0.37, 8)]
    [InlineData(5.2, 16)]
    public void Periodic_noise_wraps_without_seam(double y, int period)
    {
        double left = SeamlessNoise.Fbm(0, y, 3, period, seed: 7);
        double right = SeamlessNoise.Fbm(period, y, 3, period, seed: 7);
        Assert.Equal(left, right, 9);
    }

    // Ловит: «шум» вырождается в константу — текстура без фактуры
    [Fact]
    public void Periodic_noise_varies_inside_period()
    {
        double a = SeamlessNoise.Fbm(0.5, 0.5, 3, 8, seed: 7);
        double b = SeamlessNoise.Fbm(3.5, 2.5, 3, 8, seed: 7);
        Assert.NotEqual(a, b, 6);
    }

    // Ловит: камеру можно опустить под пол — пол «встаёт» перед камерой
    [Fact]
    public void Camera_never_goes_below_floor_when_pitched_down()
    {
        var rig = CameraRig.Constrain(yaw: 0, pitch: -15, distance: 6, target: new Point3D(0, 1.0, 0));

        Assert.True(rig.Position.Y >= CameraRig.MinCameraHeight, $"камера на высоте {rig.Position.Y:0.00} м");
    }

    // Ловит: панорама уводит точку взгляда под пол
    [Fact]
    public void Target_is_kept_above_floor()
    {
        var rig = CameraRig.Constrain(yaw: 0, pitch: 5, distance: 6, target: new Point3D(0, -2, 0));

        Assert.True(rig.Target.Y >= CameraRig.MinTargetHeight);
    }

    // Ловит: безграничное отдаление — камера выходит за пределы сцены
    [Fact]
    public void Distance_is_limited()
    {
        var rig = CameraRig.Constrain(yaw: 0, pitch: 5, distance: 100, target: new Point3D(0, 1, 0));

        Assert.Equal(CameraRig.MaxDistance, rig.Distance, 6);
    }

    // Ловит: ограничения ломают обычный вид — допустимые значения должны сохраняться как есть
    [Fact]
    public void Valid_view_is_left_unchanged()
    {
        var rig = CameraRig.Constrain(yaw: 30, pitch: 8, distance: 6, target: new Point3D(0.2, 1.1, 0));

        Assert.Equal(8, rig.Pitch, 6);
        Assert.Equal(6, rig.Distance, 6);
        Assert.Equal(1.1, rig.Target.Y, 6);
    }
}

/// <summary>Что открывается вместе с полотном, а что остаётся на раме.</summary>
public class LeafGroupTests
{
    // Ловит: заглушки в стойке (у кромки полотна, в его границах) уезжают вместе с открывающимся полотном
    [Theory]
    [InlineData("Заглушка-анкерна-1", true)]
    [InlineData("Заглушка-бочонок-D24-3", true)]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1", true)]
    [InlineData("Блок-петлів-права-мама-1/Петля-мама-1/Петля-права-мама-1", true)]
    [InlineData("2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1/Полотно-праве-2-ПК-63-мм-1", false)]
    [InlineData("Накладки-1/573.1-Зовнішня-1", false)]
    [InlineData("Ванночка-3", true)]
    [InlineData("Ексцентрик-лівий-1/Корпус-лівий-1", true)]
    [InlineData("Монтажна-П-подібна-планка-1/Монтажна-П-подібна-планка-ліва-1", true)]
    [InlineData("Монтажна-П-подібна-планка-1/Монтажна-П-подібна-планка-горизонтальна-1", true)]
    public void Frame_parts_stay_when_the_leaf_opens(string mesh, bool staysOnFrame)
    {
        Assert.Equal(staysOnFrame, DoorSceneBuilder.StaysOnFrame(mesh));
    }
}


/// <summary>Верх полотна «рвётся» тёмными полосами за кромкой рамы (пользователь, 12.11.2026: «плохо перерисовывает, идёт
/// искажение»): ближняя плоскость камеры 0,05 при дальности 6 м — глубины не хватает, грани в миллиметрах друг от друга
/// перемешиваются. Ближняя плоскость — от дальности камеры (дверь не обрезается: она дальше).</summary>
public class CameraDepthTests
{
    // Ловит: ближняя плоскость снова крошечная (полосы) или режет дверь при приближении
    [Theory]
    [InlineData(6.0)]
    [InlineData(0.8)]
    [InlineData(40.0)]
    public void Near_plane_follows_distance(double distance)
    {
        double near = FrontDoorDesigner.Rendering.CameraRig.NearPlane(distance);
        Assert.True(near >= 0.05);
        Assert.True(near <= distance * 0.3, $"ближняя {near} режет дверь на дальности {distance}");
        if (distance >= 6) Assert.True(near >= 1, $"ближняя {near} — мало глубины на {distance}");
    }
}
