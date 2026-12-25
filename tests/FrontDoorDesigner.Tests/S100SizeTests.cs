using FrontDoorDesigner.Model;
using FrontDoorDesigner.ViewModels;

namespace FrontDoorDesigner.Tests;

/// <summary>Дверь 100 мм: размер — по деталям рамы (таблица S100), наличник — по лицевой стойке (пользователь, 20.11.2026:
/// «при переключении с 63 на 100 сбились размеры и не перестроился наличник; ширина наличника = лицевой стойке − 1»).</summary>
public class S100SizeTests
{
    private static FrameDimension Read(string component, string dimension, double value) =>
        FrameDimensions.ReadPlan(100).Single(d => d.Component == component && d.Dimension == dimension) with { ValueMm = value };

    // Ловит: размер двери 100 берётся по геометрии сцены (985×2115 вместо 860×2050 — в сцене стартовый брус шире рамы)
    [Theory]
    [InlineData(722, 2053, 860, 2050)]    // фактическая 862 × 2053 (2050 — исключение таблицы: +3)
    [InlineData(822, 2053, 960, 2050)]
    [InlineData(892, 2098, 1032, 2100)]   // 1010…1115 — без припуска; высота −2
    [InlineData(622, 1898, 760, 1900)]
    public void S100_order_size_from_frame_parts(double topPost, double post, int width, int height)
    {
        var read = new[] { Read("Стійка-верхня-2-ПК-100-мм", "D2@Базова кромка", topPost), Read("Стійка-замкова-права-2-ПК-100-мм", "D2@Базова кромка", post) };

        Assert.Equal((width, height), DoorTypes.OrderSize(DoorTypes.OfProfile(100), read));
    }

    // Ловит: лицевая стойка 100 не читается — наличник остаётся шириной другой серии
    [Fact]
    public void S100_front_post_is_read_from_lock_post()
    {
        var read = new[] { Read("Стійка-замкова-права-2-ПК-100-мм", "D8@Ескіз1", 80) };

        Assert.Equal(80, FrameDimensions.FrontPost(100, read));
        Assert.Null(FrameDimensions.FrontPost(100, []));
    }

    // Ловит: ширина наличника берётся из таблицы, а не по лицевой стойке
    [Theory]
    [InlineData(100, 80.0, 79.0)]
    [InlineData(100, 90.0, 89.0)]
    [InlineData(63, 50.0, 49.0)]
    [InlineData(63, 53.0, 52.0)]
    [InlineData(100, null, 79.0)]   // лицевая не прочиталась — по таблице серии
    public void Architrave_width_is_front_post_minus_one(int profile, double? front, double width)
    {
        var plan = Architrave.Plan(profile, 860, 2050, front);

        Assert.All(plan.Where(d => d.Component.StartsWith("Лиштва-суцільна") || d.Component.StartsWith("Лиштва-під-петлі")).Where(d => d.Dimension == "D2@Ескіз1"),
                   d => Assert.Equal(width, d.ValueMm));
        Assert.Equal(width, plan.Single(d => d.Component == "Лиштва-верхня" && d.Dimension == "D1@Ескіз1").ValueMm);
    }

    // Ловит: правка размера двери 100 сжимает сцену на ширину стартового бруса (сцена растягивается от геометрии, а в ней не только рама)
    [Fact]
    public void Scene_stretches_from_its_loaded_size()
    {
        var origin = new MainViewModel.SceneOrigin(985, 2115, 862, 2053);

        Assert.Equal((985.0, 2115.0), MainViewModel.SceneTarget(origin, 862, 2053));
        Assert.Equal((1085.0, 2165.0), MainViewModel.SceneTarget(origin, 962, 2103));
        Assert.Equal((962.0, 2050.0), MainViewModel.SceneTarget(null, 962, 2050));
    }
}
