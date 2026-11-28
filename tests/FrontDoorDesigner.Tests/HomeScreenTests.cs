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

    // Ловит: повторный щелчок по домику не разворачивает дверь — «Снаружи» и «Внутри» должны сменять друг друга
    [Theory]
    [InlineData(ViewPreset.HomeOutside, ViewPreset.HomeInside)]
    [InlineData(ViewPreset.HomeInside, ViewPreset.HomeOutside)]
    public void House_click_turns_to_other_side(ViewPreset from, ViewPreset to)
    {
        Assert.Equal(to, MainViewModel.OtherSide(from));
    }

    // Ловит: подпись выбранных цветов стойки — одной строкой под рядом («RAL 7016 · поріг — Нержавійка»); пользователь: «чтобы
    // писало под выбранным цветом», как на картинке — у каждого выбранного кружка своя: под RAL — «RAL 7016», под нержавейкой —
    // «поріг — Нержавійка»
    [Fact]
    public void Each_picked_frame_swatch_has_its_own_caption()
    {
        var swatches = MainViewModel.FrameSwatchesOf(Model.PowderColors.All.Select(c => new PowderSwatch(c)).ToList());
        var sill = Localization.Strings.Instance["sec.sill"].ToLower(Localization.Strings.Instance.Culture);
        Assert.Equal("RAL " + swatches[0].Code, swatches[0].PickedCaption);
        Assert.Equal($"{sill} — {Localization.Strings.Instance["stainless"]}", swatches[^1].PickedCaption);
    }

    // Ловит: в списке цветов стойки выбирается только один цвет (пользователь: «можно выбрать два цвета; если выбрана
    // нержавейка — это только для порога, и можно выбрать ещё для стоек»): нержавейка — последняя, отмечается вместе с RAL
    // стоек и снимается повторным щелчком; RAL — заменяет прежний RAL стоек, нержавейку не трогает
    [Fact]
    public void Stainless_sill_and_post_color_are_picked_together()
    {
        var swatches = MainViewModel.FrameSwatchesOf(Model.PowderColors.All.Select(c => new PowderSwatch(c)).ToList());
        Assert.True(swatches[^1].IsStainless);
        Assert.Equal(Model.PowderColors.All.Count + 1, swatches.Count);

        var c = new Model.FrameConstruction { FrameColor = "8017", SillMaterial = Model.SillMaterial.Paint };
        var ral8017 = swatches.Single(s => s.Code == "8017");
        Assert.Equal([ral8017], MainViewModel.SelectedSwatches(c, swatches));

        var stainless = MainViewModel.PickSwatch(c, swatches[^1]);
        Assert.Equal(Model.SillMaterial.Stainless, stainless.SillMaterial);
        Assert.Equal("8017", stainless.FrameColor);
        Assert.Equal([ral8017, swatches[^1]], MainViewModel.SelectedSwatches(stainless, swatches));

        var other = MainViewModel.PickSwatch(stainless, swatches[0]);                 // другой RAL стоек — нержавейка остаётся
        Assert.Equal(swatches[0].Code, other.FrameColor);
        Assert.Equal(Model.SillMaterial.Stainless, other.SillMaterial);

        var off = MainViewModel.PickSwatch(other, swatches[^1]);                       // повторный щелчок — порог снова крашеный
        Assert.Equal(Model.SillMaterial.Paint, off.SillMaterial);
        Assert.Equal(swatches[0].Code, off.FrameColor);
        Assert.Equal(off, MainViewModel.PickSwatch(off, swatches[0]));                 // щелчок по выбранному RAL — ничего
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

    // Ловит: «Обновить» перечитывает не тот тип — нужен тот, что сейчас в сцене (активный), а не просто выбранный в списке
    [Fact]
    public void Refresh_reloads_type_in_scene()
    {
        var a = new SwTypeItem("2 ПК 63 мм");
        var b = new SwTypeItem("3 ПК 63 мм") { IsActive = true };

        Assert.Same(b, MainViewModel.RefreshTarget(new[] { a, b }, selected: a));
    }

    // Ловит: до первой загрузки активного типа нет — «Обновить» ничего не делает, хотя тип выбран
    [Fact]
    public void Refresh_without_active_type_takes_selected()
    {
        var a = new SwTypeItem("2 ПК 63 мм");

        Assert.Same(a, MainViewModel.RefreshTarget(new[] { a }, selected: a));
        Assert.Null(MainViewModel.RefreshTarget(Array.Empty<SwTypeItem>(), selected: null));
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

    // Ловит: по щелчку дверь уезжает не к левому краю — левый край двери должен встать на отступ от края окна
    [Theory]
    [InlineData(500, 0, 40, 460)]
    [InlineData(40, 460, 40, 460)]
    [InlineData(300, 100, 40, 360)]
    public void Dock_shift_puts_door_at_left_margin(double doorLeft, double shift, double margin, double expected)
    {
        Assert.Equal(expected, ViewAngles.DockShift(doorLeft, shift, margin), 6);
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

    // Ловит: значок «левое / правое» под «180°» не меняет сторону петель или оставляет ту же
    [Theory]
    [InlineData(HingeSide.Left, HingeSide.Right)]
    [InlineData(HingeSide.Right, HingeSide.Left)]
    public void Hinge_icon_switches_side(HingeSide from, HingeSide to)
    {
        Assert.Equal(to, MainViewModel.OtherHinge(from));
    }

    // Ловит: значок «направление открывания» не переключает внутрь ↔ наружу
    [Theory]
    [InlineData(SwingDirection.Inward, SwingDirection.Outward)]
    [InlineData(SwingDirection.Outward, SwingDirection.Inward)]
    public void Swing_icon_switches_direction(SwingDirection from, SwingDirection to)
    {
        Assert.Equal(to, MainViewModel.OtherSwing(from));
    }

    // Ловит: у левого края дверь крупнее, но встаёт не на отступ — сдвиг считали по нынешней ширине, а не по будущей
    [Theory]
    [InlineData(400, 200, 0, 128, 1.0, 272)]     // центр 500, левый край 400 → на 128: сдвиг 272
    [InlineData(400, 200, 0, 128, 1.25, 247)]    // дверь станет 250 шириной: центр — на 128 + 125 = 253, сдвиг 500 − 253
    public void Dock_shift_accounts_for_door_growth(double left, double width, double shift, double margin, double growth, double expected)
    {
        Assert.Equal(expected, ViewAngles.DockShift(left, width, shift, margin, growth), 6);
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
