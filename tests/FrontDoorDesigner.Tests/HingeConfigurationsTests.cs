using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Сторона петель → какие детали стоек и блоки петель включены. Правые и левые стойки стоят в подсборках стоек,
/// блоки петель («папа» на полотне, «мама» на раме) — на верхнем уровне сборки типов; приложение гасит другую сторону.</summary>
public class HingeConfigurationsTests
{
    private const string HingePost = "Стійка-петльова-2-ПК-63-мм.SLDASM";
    private const string LockPost = "Стійка-замкова-2-ПК-63-мм.SLDASM";
    private const string Top = "Дизайнер.SLDASM";

    private const string Leaf = "Полотно-2-ПК-63-мм.SLDASM";
    private const string Trims = "Лиштва.SLDASM";   // МДФ\Лиштва, в верхней сборке (папка «МДФ»)

    // Ловит: погашенная папка «МДФ» (лиштв в дереве нет) не даёт сменить сторону — стойки, полотно и петли остаются прежними
    // (пользователь, 13.11.2026: «программа не переключает с лево на право»). Лиштвы — отдельно, не «всё или ничего»
    [Theory]
    [InlineData(HingeSide.Left, true)]
    [InlineData(HingeSide.Right, false)]
    public void Trims_switch_apart_from_the_side(HingeSide side, bool left)
    {
        Assert.DoesNotContain(FrameSide.Plan(63, side), s => s.Assembly == Trims);
        Assert.Equal(new[]
        {
            new ComponentSwitch(Trims, "Лиштва-суцільна-ліва", left),
            new ComponentSwitch(Trims, "Лиштва-суцільна-права", !left),
            new ComponentSwitch(Trims, "Лиштва-під-петлі-ліва", left),
            new ComponentSwitch(Trims, "Лиштва-під-петлі-права", !left),
        }, FrameSide.TrimPlan(63, side));
        Assert.Empty(FrameSide.TrimPlan(90, side));
    }

    // Ловит: при петлях слева каркас полотна (сопряжён с правым полотном) разъезжается — у левого полотна свой набор «…-2»
    // (пользователь, 20.11.2026: «она разъехалась»); включён набор своей стороны, другой погашен
    [Theory]
    [InlineData(HingeSide.Left, true)]
    [InlineData(HingeSide.Right, false)]
    public void Leaf_frame_of_the_chosen_side_only(HingeSide side, bool left)
    {
        // детали каркаса — компоненты главной сборки (папка «Бібліотека» → «Полотно»; пользователь, 26.11.2026: «должны быть
        // в Библиотека в верхней сборке»), в подсборке полотна их больше нет
        string[] parts = { "Лижа-петльова", "Лижа-замкова", "Лижа-верхня", "Поперечка-верхня", "Стяжка" };
        var all = FrameSide.Plan(63, side);
        var plan = all.Where(s => parts.Any(p => s.Component.StartsWith(p + "-", StringComparison.Ordinal))).ToList();

        Assert.Equal(parts.Select(p => new ComponentSwitch(Top, p + "-1", !left))
                          .Concat(parts.Select(p => new ComponentSwitch(Top, p + "-2", left))), plan);
        Assert.DoesNotContain(all, s => s.Assembly == Leaf && !s.Component.StartsWith("Полотно"));
    }

    // Ловит: при выбранной стороне остаются включены детали другой стороны (или выключены нужные): стойки, полотно,
    // лиштвы, оба блока петель и заглушки — левые детали зеркальные, правые — оригиналы
    [Theory]
    [InlineData(HingeSide.Left, true)]
    [InlineData(HingeSide.Right, false)]
    public void S63_shows_parts_of_the_chosen_side_only(HingeSide side, bool left)
    {
        var plan = FrameSide.Plan(63, side);

        Assert.Equal(new[]
        {
            new ComponentSwitch(HingePost, "Стійка-петльова-ліва-2-ПК-63-мм", left),
            new ComponentSwitch(HingePost, "Стійка-петльова-права-2-ПК-63-мм", !left),
            new ComponentSwitch(LockPost, "Стійка-замкова-ліва-2-ПК-63-мм", left),
            new ComponentSwitch(LockPost, "Стійка-замкова-права-2-ПК-63-мм", !left),
            new ComponentSwitch(Leaf, "Полотно-ліва-2-ПК-63-мм", left),
            new ComponentSwitch(Leaf, "Полотно-праве-2-ПК-63-мм", !left),
            // каркас полотна: «-1» — у правого полотна, «-2» — у левого
            new ComponentSwitch(Top, "Блок-петлів-ліва-папа", left),
            new ComponentSwitch(Top, "Блок-петлів-ліва-мама", left),
            new ComponentSwitch(Top, "Блок-петлів-права-папа", !left),
            new ComponentSwitch(Top, "Блок-петлів-права-мама", !left),
            // заглушки (папка «Фурнітура → Заглушки»): у правых стоек — свой набор, у левых — свой, зеркальный
            new ComponentSwitch(Top, "Заглушка-анкерна-5", left),
            new ComponentSwitch(Top, "Заглушка-анкерна-6", left),
            new ComponentSwitch(Top, "Заглушка-анкерна-7", left),
            new ComponentSwitch(Top, "Заглушка-анкерна-8", left),
            new ComponentSwitch(Top, "Заглушка-бочонок-D24-3", left),
            new ComponentSwitch(Top, "Заглушка-бочонок-D24-4", left),
            new ComponentSwitch(Top, "Заглушка-анкерна-1", !left),
            new ComponentSwitch(Top, "Заглушка-анкерна-2", !left),
            new ComponentSwitch(Top, "Заглушка-анкерна-3", !left),
            new ComponentSwitch(Top, "Заглушка-анкерна-4", !left),
            new ComponentSwitch(Top, "Заглушка-бочонок-D24-1", !left),
            new ComponentSwitch(Top, "Заглушка-бочонок-D24-2", !left),
            // антисрез (верхняя сборка): сопряжён с петлевой кромкой полотна — у правого полотна «-3», «-4», у левого «-5», «-6»
            new ComponentSwitch(Top, "Антизріз-3", left),
            new ComponentSwitch(Top, "Антизріз-4", left),
            new ComponentSwitch(Top, "Антизріз-1", !left),
            new ComponentSwitch(Top, "Антизріз-2", !left),
            // коробочки замков (верхняя сборка): у левого полотна — зеркальные «…-ліва»; Q10.01 — замена 10.01 в том же
            // вырезе, своей стороной не переключается, у другой стороны гасится
            new ComponentSwitch(Top, "12.11-ліва-1", left),
            new ComponentSwitch(Top, "10.01-ліва-1", left),
            new ComponentSwitch(Top, "12.11-1", !left),
            new ComponentSwitch(Top, "10.01-1", !left),
            new ComponentSwitch(Top, left ? "Q10.01-1" : "Q10.01-ліва-1", false),
            // ванночки и эксцентрик замковой стойки (верхняя сборка): справа — «Ванночка-1, -2», «Ексцентрик-1»; слева —
            // те же ванночки «-3, -4» и зеркальный «Ексцентрик-лівий-1»
            new ComponentSwitch(Top, "Ванночка-3", left),
            new ComponentSwitch(Top, "Ванночка-4", left),
            new ComponentSwitch(Top, "Ексцентрик-лівий-1", left),
            new ComponentSwitch(Top, "Ванночка-1", !left),
            new ComponentSwitch(Top, "Ванночка-2", !left),
            new ComponentSwitch(Top, "Ексцентрик-1", !left),
            // пластины — компоненты главной сборки (25.11.2026), сопряжены каждая со своей деталью стойки; 58×32,5 (верх и низ стойки);
            // имена — по файлу (переименование компонентов SolidWorks не сохраняет): правые «-1», «-2», левые «-3», «-4»
            new ComponentSwitch(Top, "Пластина-22", left),
            new ComponentSwitch(Top, "Пластина-23", left),
            new ComponentSwitch(Top, "Пластина-17", !left),
            new ComponentSwitch(Top, "Пластина-18", !left),
            new ComponentSwitch(Top, "Пластина-12", left),
            new ComponentSwitch(Top, "Пластина-13", left),
            new ComponentSwitch(Top, "Пластина-7", !left),
            new ComponentSwitch(Top, "Пластина-8", !left),
            // пластины 58×100 напротив трёх анкерных отверстий замковой стойки: левые «-7…-9», правые «-10…-12»
            new ComponentSwitch(Top, "Пластина-9", left),
            new ComponentSwitch(Top, "Пластина-10", left),
            new ComponentSwitch(Top, "Пластина-11", left),
            new ComponentSwitch(Top, "Пластина-2", !left),
            new ComponentSwitch(Top, "Пластина-5", !left),
            new ComponentSwitch(Top, "Пластина-6", !left),
            // пластина 58×100 петлевой стойки — напротив её анкерного отверстия (по центру): левая «-2», правая «-5»
            new ComponentSwitch(Top, "Пластина-19", left),
            new ComponentSwitch(Top, "Пластина-14", !left),
            // пластины 58×140 петлевой стойки у петель: верхняя нижними отверстиями на верхнем отверстии стойки,
            // нижняя верхними — на нижнем; левые «-1», «-2», правые «-3», «-4»
            new ComponentSwitch(Top, "Пластина-20", left),
            new ComponentSwitch(Top, "Пластина-21", left),
            new ComponentSwitch(Top, "Пластина-15", !left),
            new ComponentSwitch(Top, "Пластина-16", !left),
            // каркас полотна — в главной сборке: «…-1» правый набор, «…-2» левый
            new ComponentSwitch(Top, "Лижа-петльова-1", !left),
            new ComponentSwitch(Top, "Лижа-замкова-1", !left),
            new ComponentSwitch(Top, "Лижа-верхня-1", !left),
            new ComponentSwitch(Top, "Поперечка-верхня-1", !left),
            new ComponentSwitch(Top, "Стяжка-1", !left),
            new ComponentSwitch(Top, "Лижа-петльова-2", left),
            new ComponentSwitch(Top, "Лижа-замкова-2", left),
            new ComponentSwitch(Top, "Лижа-верхня-2", left),
            new ComponentSwitch(Top, "Поперечка-верхня-2", left),
            new ComponentSwitch(Top, "Стяжка-2", left),
        }, plan);
    }

    // Ловит: левая зеркальная деталь не перестраивается после записи в правый оригинал (остаётся старого размера)
    [Theory]
    [InlineData("Стійка-петльова-ліва-2-ПК-63-мм.SLDPRT", "Стійка-петльова-права-2-ПК-63-мм.SLDPRT")]
    [InlineData("Стійка-замкова-ліва-2-ПК-63-мм.SLDPRT", "Стійка-замкова-права-2-ПК-63-мм.SLDPRT")]
    [InlineData("Полотно-ліва-2-ПК-63-мм.SLDPRT", "Полотно-праве-2-ПК-63-мм.SLDPRT")]
    [InlineData("Лиштва-суцільна-ліва.SLDPRT", "Лиштва-суцільна-права.SLDPRT")]
    [InlineData("Лиштва-під-петлі-ліва.SLDPRT", "Лиштва-під-петлі-права.SLDPRT")]
    [InlineData("Стійка-петльова-ліва-2-ПК-100-мм.SLDPRT", "Стійка-петльова-права-2-ПК-100-мм.SLDPRT")]
    [InlineData("Стійка-замкова-ліва-2-ПК-100-мм.SLDPRT", "Стійка-замкова-права-2-ПК-100-мм.SLDPRT")]
    [InlineData("Полотно-ліве-2-ПК-100-мм.SLDPRT", "Полотно-праве-2-ПК-100-мм.SLDPRT")]
    public void Left_parts_mirror_right_originals(string mirror, string original) =>
        Assert.Equal(original, FrameSide.Mirrors[mirror]);

    // Ловит: компонент не находится, когда SolidWorks сменил номер экземпляра («-1» → «-3»), или находится чужой
    [Theory]
    [InlineData("Стійка-петльова-права-2-ПК-63-мм-3", true)]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-12", true)]
    [InlineData("Стійка-петльова-права-2-ПК-63-мм", false)]
    [InlineData("Стійка-петльова-права-2-ПК-63-мм копія-1", false)]
    [InlineData("Стійка-петльова-права-2-ПК-63-мм-3/Блок-петлів-права-папа-1", false)]
    public void Component_is_matched_by_name_without_instance_number(string componentName, bool expected)
    {
        Assert.Equal(expected, ComponentSwitch.IsInstanceOf(componentName, "Стійка-петльова-права-2-ПК-63-мм"));
    }

    // Ловит: компонент, которому SolidWorks вернул (или пользователь дал) другое имя, не находится по имени —
    // и смена стороны отменяется целиком; запасной поиск — по файлу компонента (только для имени без номера экземпляра)
    [Theory]
    [InlineData(@"D:\[Solidworks]\МДФ\Лиштва\Лиштва-суцільна-права.SLDPRT", "Лиштва-суцільна-права", true)]
    [InlineData(@"D:\[Solidworks]\МДФ\Лиштва\Лиштва-суцільна-права.SLDPRT", "Лиштва-суцільна", false)]
    [InlineData(@"D:\[Solidworks]\S63\Рама\Пластина-58x100.SLDPRT", "Пластина-58x100-7", false)]
    public void Component_is_matched_by_file_when_name_differs(string path, string baseName, bool expected)
    {
        Assert.Equal(expected, ComponentSwitch.IsFileOf(path, baseName));
    }

    // Ловит: приложение гасит компоненты в сериях, устройство которых не известно
    [Fact]
    public void Unknown_series_has_no_switches()
    {
        Assert.Empty(FrameSide.Plan(90, HingeSide.Right));
        Assert.Empty(FrameSide.Plan(null, HingeSide.Right));
    }
}
