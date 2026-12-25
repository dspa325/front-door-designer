using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;
using FrontDoorDesigner.ViewModels;

namespace FrontDoorDesigner.Tests;

/// <summary>Главный экран в стиле Tesla: дверь прямо, анфас, «Внутри» — тот же ракурс с разворотом на 180°, сверху — имя типа.</summary>
public class HomeScreenTests
{
    // Ловит: «Внутри» показывает не обратную сторону, а другой ракурс (камера уехала вверх или вбок)
    [Fact]
    public void Inside_is_outside_turned_by_180()
    {
        var (yawOut, pitchOut) = ViewAngles.For(ViewPreset.HomeOutside);
        var (yawIn, pitchIn) = ViewAngles.For(ViewPreset.HomeInside);

        Assert.Equal(180, yawIn - yawOut, 6);
        Assert.Equal(pitchOut, pitchIn, 6);
    }

    // Ловит: дверь на главном экране повёрнута — верх и низ сходятся в перспективе, дверь выглядит кривой; нужна прямо, анфас
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Home_view_is_straight(bool hingeOnRight)
    {
        var (yaw, _) = ViewAngles.For(ViewPreset.HomeOutside, hingeOnRight);

        Assert.Equal(0, yaw, 6);
    }

    // Ловит: дверь «завалена» — камера смотрит сверху вниз, низ двери скошен сильнее верха; ровно — камера без наклона
    [Fact]
    public void Home_view_is_level()
    {
        var (_, pitch) = ViewAngles.For(ViewPreset.HomeOutside);

        Assert.Equal(0, pitch, 6);
    }

    // Ловит: «Снаружи / Внутри» встаёт не у двери — рамка двери на экране посчитана со сдвигом, не по центру или вверх ногами
    [Fact]
    public void Door_rect_is_centered_and_upright()
    {
        // дверь 1×2 м, камера в 5 м, взгляд на высоту 1 м, горизонтальный угол обзора 60°, окно 1000×600
        var r = ViewAngles.DoorRect(1, 2, 5, 1, 60, 1000, 600);
        double k = 500 / (5 * Math.Tan(Math.PI / 6));   // пикселей на метр в плоскости двери

        Assert.Equal(500, (r.Left + r.Right) / 2, 6);
        Assert.Equal(k, r.Width, 6);
        Assert.Equal(300 - k, r.Top, 6);
        Assert.Equal(300 + k, r.Bottom, 6);
    }

    // Ловит: при запуске приложение переключает SolidWorks на «2 ПК 63 мм», хотя там включён другой тип — начинать с активного;
    // активного нет среди показанных типов — «2 ПК 63 мм», нет и его — первый
    [Theory]
    [InlineData("2 ПК 100 мм", "2 ПК 100 мм")]
    [InlineData("2 ПК 63 мм", "2 ПК 63 мм")]
    [InlineData("3 ПК 120 мм", "2 ПК 63 мм")]
    [InlineData(null, "2 ПК 63 мм")]
    public void Start_with_active_configuration(string? active, string expected)
    {
        Assert.Equal(expected, MainViewModel.StartTypeName(new[] { "2 ПК 63 мм", "2 ПК 100 мм" }, active));
    }

    // Ловит: без «2 ПК 63 мм» и без активного типа приложение ничего не открывает
    [Fact]
    public void Start_with_first_type_when_nothing_else()
    {
        Assert.Equal("2 ПК 100 мм", MainViewModel.StartTypeName(new[] { "2 ПК 100 мм" }, "3 ПК 120 мм"));
        Assert.Null(MainViewModel.StartTypeName(Array.Empty<string>(), null));
    }

    // Ловит: кнопка «180°» крутит открытую дверь — сначала полотно закрывается, потом разворот, потом снова открывается
    [Fact]
    public void Open_door_closes_turns_and_opens_again()
    {
        var (turnAt, reopenAt) = ViewAngles.TurnSteps(leafOpen: true, swingMs: 1600, turnMs: 1100);

        Assert.Equal(1600, turnAt);
        Assert.Equal(2700, reopenAt);
    }

    // Ловит: закрытая дверь ждёт без нужды — разворачивается сразу и не открывается
    [Fact]
    public void Closed_door_turns_at_once()
    {
        var (turnAt, reopenAt) = ViewAngles.TurnSteps(leafOpen: false, swingMs: 1600, turnMs: 1100);

        Assert.Equal(0, turnAt);
        Assert.Null(reopenAt);
    }

    // Ловит: «+» / «−» меняют размер двери, а на экране она не меняется (кадр подстраивается под дверь) или низ уезжает —
    // камера главного экрана не зависит от размера двери: дверь больше — на экране выше и шире, низ на месте
    [Fact]
    public void Bigger_door_looks_bigger_on_the_same_floor()
    {
        var (distance, targetY) = ViewAngles.ShowroomCamera(30, 1.6, 0.1);
        var normal = ViewAngles.DoorRect(1.0, 2.05, distance, targetY, 30, 1600, 1000);
        var bigger = ViewAngles.DoorRect(1.1, 2.25, distance, targetY, 30, 1600, 1000);

        Assert.Equal(normal.Bottom, bigger.Bottom, 6);
        Assert.True(bigger.Height > normal.Height && bigger.Width > normal.Width);
    }

    // Ловит: прежние ракурсы конфигуратора сломались при добавлении новых
    [Theory]
    [InlineData(ViewPreset.Front, 0, 3)]
    [InlineData(ViewPreset.Inside, 180, 3)]
    [InlineData(ViewPreset.Iso, 28, 10)]
    public void Configurator_views_are_unchanged(ViewPreset preset, double yaw, double pitch)
    {
        Assert.Equal((yaw, pitch), ViewAngles.For(preset));
    }

    // Ловит: при повороте 28° → 208° камера крутится в обратную сторону на 180° через «ноль» не по кратчайшему пути — или наоборот перепрыгивает
    [Theory]
    [InlineData(28, 208, 208)]
    [InlineData(208, 28, 28)]
    [InlineData(208, 388, 388)]
    public void Turn_target_keeps_direction(double from, double to, double expected)
    {
        Assert.Equal(expected, ViewAngles.TurnTarget(from, to), 6);
    }

    // Ловит: стрелки упираются в край списка или перескакивают тип; без выбранного типа «>» должна дать первый, «<» — последний
    [Theory]
    [InlineData(0, 3, 1, 1)]
    [InlineData(2, 3, 1, 0)]
    [InlineData(0, 3, -1, 2)]
    [InlineData(1, 3, -1, 0)]
    [InlineData(-1, 3, 1, 0)]
    [InlineData(-1, 3, -1, 2)]
    [InlineData(0, 1, 1, 0)]
    public void Arrows_cycle_through_types(int current, int count, int direction, int expected)
    {
        Assert.Equal(expected, MainViewModel.NextTypeIndex(current, count, direction));
    }

    // Ловит: стрелки показывают не то имя — надпись должна идти по списку типов, даже если модель одна («2 ПК 63 мм»)
    [Theory]
    [InlineData("2 ПК 63 мм", 1, "2 ПК 90 мм")]
    [InlineData("3 ПК 100 мм", 1, "2 ПК 63 мм")]
    [InlineData("2 ПК 63 мм", -1, "3 ПК 100 мм")]
    [InlineData(null, 1, "2 ПК 63 мм")]
    public void Arrows_step_type_names(string? current, int direction, string expected)
    {
        string[] names = { "2 ПК 63 мм", "2 ПК 90 мм", "2 ПК 100 мм", "3 ПК 120 мм", "3 ПК 100 мм" };

        Assert.Equal(expected, MainViewModel.NextTypeName(names, current, direction));
    }

    // Ловит: надпись сверху пустая или показывает модель вместо типа двери
    [Theory]
    [InlineData("2 ПК 63 мм", null, "2 ПК 63 мм")]
    [InlineData(null, "3 ПК 120 мм", "3 ПК 120 мм")]
    [InlineData(null, null, "Тип не выбран")]
    [InlineData("  ", null, "Тип не выбран")]
    public void Title_is_door_type(string? selected, string? active, string title)
    {
        Assert.Equal(title, MainViewModel.HomeTitleFor(selected, active));
    }
}
