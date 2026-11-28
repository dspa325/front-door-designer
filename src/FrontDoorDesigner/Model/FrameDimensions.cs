using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Размер детали рамы: деталь — компонент Component (имя без номера экземпляра) в подсборке Assembly (файл),
/// имя размера SolidWorks («D2@Основа») и значение в мм. По компоненту, а не по имени файла детали.
/// Configuration — только в этой конфигурации детали (null — во всех).</summary>
public sealed record FrameDimension(string Assembly, string Component, string Dimension, double ValueMm, string? Configuration = null)
{
    /// <summary>Configuration = Shown — в конфигурации детали, которую сейчас показывает верхняя сборка (у погашенного правого
    /// оригинала — та, на которую он ссылается: за ней следует левое зеркало). Определяет служба в момент записи: после смены порога
    /// или конструкции это уже новая конфигурация. Не определилась — размер не пишется (пользователь, 24.11.2026: при одном
    /// размере двери у каждой конфигурации детали своя длина — во все конфигурации писать нельзя).</summary>
    public const string Shown = "\u0001";
}

/// <summary>Положение по высоте (Y, мм) компонента Component в сборке Assembly — у не сопряжённой и не закреплённой детали.</summary>
public sealed record ComponentShift(string Assembly, string Component, double YMm);

/// <summary>Действует ли сопряжение Mate в сборке Assembly (Active = false — погашено).</summary>
public sealed record MateSwitch(string Assembly, string Mate, bool Active);

/// <summary>Сторона петель конфигурациями (пользователь, 20.11.2026): Configurations — одна и та же конфигурация («Ліва» / «Права»)
/// у подсборки двери и блоков петель в верхней сборке; первая — дверь: по ней читается сторона и решается, переведена ли
/// модель на конфигурации (нет — работает старый план гашением). Rest — что конфигурация не ведёт: детали верхней сборки.</summary>
public sealed record SideConfigPlan(IReadOnlyList<ComponentConfiguration> Configurations, IReadOnlyList<ComponentSwitch> Rest)
{
    /// <summary>Детали внутри подсборок, которые конфигурация стороны не ведёт: их включает и гасит программа в той конфигурации
    /// подсборки, что показана (полотно 63 — у его сборки конфигурации «поріг [NN мм]», как у детали; пользователь, 26.11.2026).</summary>
    public IReadOnlyList<ComponentSwitch> Inside { get; init; } = Array.Empty<ComponentSwitch>();
}

/// <summary>Включён ли компонент Component (имя без номера экземпляра) в сборке Assembly (Visible = false — погашен).</summary>
public sealed record ComponentSwitch(string Assembly, string Component, bool Visible)
{
    /// <summary>Имя компонента SolidWorks («…/Стійка петльова права 63 мм-3») — экземпляр детали baseName:
    /// последний сегмент пути = baseName + «-» + номер. Номер SolidWorks может сменить сам — к нему не привязываемся.
    /// Если в baseName уже есть номер («Петля-2») — нужен именно этот экземпляр.</summary>
    public static bool IsInstanceOf(string componentName, string baseName)
    {
        // разделители и регистр не важны: «Стійка верхня 63 мм» = «Стійка-верхня-2-ПК-63-мм» (детали переименовываются)
        string last = PartName.Normalize(componentName[(componentName.LastIndexOf('/') + 1)..]);
        string name = PartName.Normalize(baseName);
        int dash = name.LastIndexOf('-');
        if (dash > 0 && dash < name.Length - 1 && name[(dash + 1)..].All(char.IsDigit)) return last == name;
        return last.Length > name.Length + 1 && last.StartsWith(name + "-", StringComparison.Ordinal) &&
               last[(name.Length + 1)..].All(char.IsDigit);
    }

    /// <summary>Запасной поиск — по файлу компонента: имя компонента SolidWorks может разойтись с файлом (переименование в
    /// дереве держится не всегда — после перезапуска имена снова по файлам). Только для baseName без номера экземпляра:
    /// экземпляры одного файла по файлу не различить.</summary>
    public static bool IsFileOf(string path, string baseName)
    {
        int dash = baseName.LastIndexOf('-');
        if (dash > 0 && dash < baseName.Length - 1 && baseName[(dash + 1)..].All(char.IsDigit)) return false;
        return string.Equals(System.IO.Path.GetFileNameWithoutExtension(path), baseName, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Сторона петель (вид снаружи). Правые детали — оригиналы, левые — их зеркальные копии со ссылкой на оригинал
/// (стойки, полотно, лиштвы, детали петель): правится только правая, левая повторяет её после перестройки.
/// Стойки — в подсборках стоек «Рама-2-ПК-63-мм», полотно — в «Полотно-2-ПК-63-мм», лиштвы — в «Лиштва» (МДФ\Лиштва, папка «МДФ» верхней сборки), блоки петель —
/// «папа» (половина на раме) и «мама» (на полотне) — на верхнем уровне сборки типов. Приложение гасит другую сторону.</summary>
public static class FrameSide
{
    private const string HingePost = "Стійка-петльова-2-ПК-63-мм.SLDASM";
    private const string LockPost = "Стійка-замкова-2-ПК-63-мм.SLDASM";
    private const string LeafAssembly = "Полотно-2-ПК-63-мм.SLDASM";
    private const string TrimAssembly = "Лиштва.SLDASM";
    public const string TypesAssembly = "Дизайнер.SLDASM";

    /// <summary>Зеркальная левая деталь → её правый оригинал (файлы). После записи в оригинал зеркало перестраивается.</summary>
    public static IReadOnlyDictionary<string, string> Mirrors { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Стійка-петльова-ліва-2-ПК-63-мм.SLDPRT"] = "Стійка-петльова-права-2-ПК-63-мм.SLDPRT",
        ["Стійка-замкова-ліва-2-ПК-63-мм.SLDPRT"] = "Стійка-замкова-права-2-ПК-63-мм.SLDPRT",
        ["Полотно-ліве-2-ПК-63-мм.SLDPRT"] = "Полотно-праве-2-ПК-63-мм.SLDPRT",
        ["Лиштва-суцільна-ліва.SLDPRT"] = "Лиштва-суцільна-права.SLDPRT",
        ["Лиштва-під-петлі-ліва.SLDPRT"] = "Лиштва-під-петлі-права.SLDPRT",
        // петля: левые детали — зеркала правых (правые — в папке проекта, правка петли «папа» — в них)
        ["Петля-ліва.SLDPRT"] = "Петля.SLDPRT",
        ["Палець-лівий.SLDPRT"] = "Палець.SLDPRT",
        ["Підшипник-лівий.SLDPRT"] = "Підшипник.SLDPRT",
        ["Платик-лівий.SLDPRT"] = "Платик.SLDPRT",
        ["Петля-ліва-мама.SLDPRT"] = "Петля-права-мама.SLDPRT",
        // дверь 100 (пользователь, 20.11.2026: «Левые детали 100»)
        ["Стійка-петльова-ліва-2-ПК-100-мм.SLDPRT"] = "Стійка-петльова-права-2-ПК-100-мм.SLDPRT",
        ["Стійка-замкова-ліва-2-ПК-100-мм.SLDPRT"] = "Стійка-замкова-права-2-ПК-100-мм.SLDPRT",
        ["Полотно-ліве-2-ПК-100-мм.SLDPRT"] = "Полотно-праве-2-ПК-100-мм.SLDPRT",
    };

    /// <summary>Блоки петель стороны: левые — зеркала правых с теми же именами сопряжений.</summary>
    public static IReadOnlyList<string> HingeBlocks(HingeSide side) => side == HingeSide.Left
        ? new[] { "Блок-петлів-ліва-папа", "Блок-петлів-ліва-мама" }
        : new[] { "Блок-петлів-права-папа", "Блок-петлів-права-мама" };

    /// <summary>Заглушки стоек (папка «Фурнітура → Заглушки» верхней сборки, общая для всех типов): правый набор сопряжён
    /// с правыми стойками, левый — с левыми (зеркально, через середину двери). Номера экземпляров — как в сборке (перенумерованы по порядку 25.11.2026: правые 1–4, левые 5–8; бочонки 1–2 и 3–4).</summary>
    public static IReadOnlyList<string> Plugs(HingeSide side) => side == HingeSide.Left
        ? new[] { "Заглушка-анкерна-5", "Заглушка-анкерна-6", "Заглушка-анкерна-7", "Заглушка-анкерна-8", "Заглушка-бочонок-D24-3", "Заглушка-бочонок-D24-4" }
        : new[] { "Заглушка-анкерна-1", "Заглушка-анкерна-2", "Заглушка-анкерна-3", "Заглушка-анкерна-4", "Заглушка-бочонок-D24-1", "Заглушка-бочонок-D24-2" };

    /// <summary>Антизріз (верхняя сборка, «Фурнітура → Антизріз»): штыри на петлевой кромке полотна, только со стороны петель.
    /// Сопряжены с полотном своей стороны: правое — «-1», «-2», левое — «-3», «-4» (пользователь, 16.11.2026).</summary>
    public static IReadOnlyList<string> AntiCut(HingeSide side) => side == HingeSide.Left
        ? new[] { "Антизріз-3", "Антизріз-4" }
        : new[] { "Антизріз-1", "Антизріз-2" };

    /// <summary>Коробочки замков на замковой кромке полотна (верхняя сборка): основной 12.11 и дополнительный 10.01.
    /// У левого полотна — зеркальные детали «…-ліва» (папка «Коробочка замкова» проекта), сопряжённые с левым полотном (пользователь, 16.11.2026).</summary>
    public static IReadOnlyList<string> LockBoxes(HingeSide side) => side == HingeSide.Left
        ? new[] { "12.11-ліва-1", "10.01-ліва-1" }
        : new[] { "12.11-1", "10.01-1" };

    /// <summary>Дополнительный замок Q10.01 — замена 10.01 в том же вырезе: включается не стороной, а выбором замка;
    /// при смене стороны гасится только коробочка другой стороны.</summary>
    public static string SpareLockBox(HingeSide side) => side == HingeSide.Left ? "Q10.01-ліва-1" : "Q10.01-1";

    /// <summary>Ванночки и эксцентрик замковой стойки (верхняя сборка): справа — сопряжены с правой замковой стойкой,
    /// слева — те же ванночки (их зеркало совпадает с поворотом) и зеркальный эксцентрик «Ексцентрик-лівий»
    /// (папка «Ексцентрик» проекта) у левой (пользователь, 16.11.2026).</summary>
    public static IReadOnlyList<string> LockPostHardware(HingeSide side) => side == HingeSide.Left
        ? new[] { "Ванночка-3", "Ванночка-4", "Ексцентрик-лівий-1" }
        : new[] { "Ванночка-1", "Ванночка-2", "Ексцентрик-1" };

    /// <summary>Пластины 58×32,5 стойки (вверху и внизу): у каждой детали стойки — левой и правой — свой набор, сопряжённый
    /// с ней. Пластины — компоненты главной сборки (пользователь, 25.11.2026: «убери их из внутри подсборок стоек … пластины
    /// в главной сборке»), номера — в порядке переноса. Три пластины верхней стойки («Пластина-1, -3, -4») не переключаются.</summary>
    public static IReadOnlyList<string> Plates(string post, HingeSide side) => (post == LockPost, side == HingeSide.Left) switch
    {
        (true, true) => new[] { "Пластина-12", "Пластина-13" },
        (true, false) => new[] { "Пластина-7", "Пластина-8" },
        (false, true) => new[] { "Пластина-22", "Пластина-23" },
        (false, false) => new[] { "Пластина-17", "Пластина-18" },
    };

    /// <summary>Пластины 58×100 замковой стойки — напротив трёх её анкерных отверстий (сверху вниз), привязаны к осям
    /// отверстий; свой набор у левой и у правой детали.</summary>
    public static IReadOnlyList<string> LockPlates(HingeSide side) => side == HingeSide.Left
        ? new[] { "Пластина-9", "Пластина-10", "Пластина-11" }
        : new[] { "Пластина-2", "Пластина-5", "Пластина-6" };

    /// <summary>Пластина 58×100 петлевой стойки — напротив её анкерного отверстия (по центру; верхнее и нижнее отверстия —
    /// под боченки D24, без пластин), привязана к оси отверстия.</summary>
    public static string HingePlate(HingeSide side) => side == HingeSide.Left ? "Пластина-19" : "Пластина-14";

    /// <summary>Пластины 58×140 петлевой стойки — у петель: верхняя нижним рядом отверстий на верхнем отверстии стойки
    /// (под боченок D24), нижняя верхним рядом — на нижнем; торцы привязаны к осям отверстий.</summary>
    public static IReadOnlyList<string> HingeBlockPlates(HingeSide side) => side == HingeSide.Left
        ? new[] { "Пластина-20", "Пластина-21" }
        : new[] { "Пластина-15", "Пластина-16" };

    private const string DoorAssembly = "2-ПК-63-мм.SLDASM";
    private static readonly string[] LeafMates = ["Збіг1", "Збіг2", "Збіг3", "Ширина1", "Відстань1"];

    /// <summary>Сопряжения полотна в «2-ПК-63-мм» (правые «Збіг1…», левые «Ліва · Збіг1…») — погашены у обоих:
    /// в главной сборке полотно держит механизм открывания (петли, блокировка с «мама»), «2-ПК» там гибкая, и включённые
    /// сопряжения переопределяли сборку (пользователь, 13.11.2026). По высоте полотно растёт вниз от верха (эскиз «Основание__»,
    /// размер «Верх»), поэтому при пороге 33/23 не залезает под верхнюю стойку.</summary>
    public static IReadOnlyList<MateSwitch> Mates(int? profileMm, HingeSide side)
    {
        if (profileMm != 63) return Array.Empty<MateSwitch>();
        return LeafMates.Select(m => new MateSwitch(DoorAssembly, m, false))
            .Concat(LeafMates.Select(m => new MateSwitch(DoorAssembly, "Ліва · " + m, false)))
            .ToList();
    }

    /// <summary>Полотно держит верх (пользователь, 13.11.2026): высота D43 = высота − порог − 7 растёт в детали вверх от низа
    /// (отверстия считаются от низа уравнениями), а главная сборка держит «Полотно-2-ПК-63-мм» блокировкой с верхней петлёй «мама»,
    /// которая ходит с верхом рамы. Поэтому деталь в «Полотно-2-ПК-63-мм» сдвигается на −(D43 − 2000): при 2050 и пороге 43 — 0,
    /// порог 23 — вниз на 20, высота 2000 — вверх на 50. Верх полотна и петли на нём остаются на месте.</summary>
    public static IReadOnlyList<ComponentShift> LeafShift(int? profileMm, int sillHeightMm, double orderHeightMm)
    {
        if (profileMm != 63) return Array.Empty<ComponentShift>();
        double y = 2007 + sillHeightMm - orderHeightMm;
        return new[] { "Полотно-праве-2-ПК-63-мм", "Полотно-ліве-2-ПК-63-мм" }
            .Select(c => new ComponentShift("Полотно-2-ПК-63-мм.SLDASM", c, y)).ToList();
    }

    /// <summary>Лиштвы стороны — отдельно от смены стороны: папка «МДФ» в главной сборке бывает погашена (лиштв в дереве нет),
    /// и тогда «всё или ничего» не меняло сторону вовсе (пользователь, 13.11.2026). Переключаются, если нашлись.</summary>
    public static IReadOnlyList<ComponentSwitch> TrimPlan(int? profileMm, HingeSide side)
    {
        // «Лиштва» — общая для 63 и 100
        if (profileMm is not (63 or 100)) return Array.Empty<ComponentSwitch>();
        bool left = side == HingeSide.Left;
        return new[]
        {
            new ComponentSwitch(TrimAssembly, "Лиштва-суцільна-ліва", left),
            new ComponentSwitch(TrimAssembly, "Лиштва-суцільна-права", !left),
            new ComponentSwitch(TrimAssembly, "Лиштва-під-петлі-ліва", left),
            new ComponentSwitch(TrimAssembly, "Лиштва-під-петлі-права", !left),
        };
    }

    /// <summary>Детали каркаса полотна 63 — компоненты главной сборки (папка «Бібліотека» → «Полотно»): у правого полотна
    /// экземпляры «-1», у левого — «-2».</summary>
    public static readonly string[] LeafFrame = ["Лижа-петльова", "Лижа-замкова", "Лижа-верхня", "Поперечка-верхня", "Стяжка"];

    private const string HingePost100 = "Стійка-петльова-2-ПК-100-мм.SLDASM", LockPost100 = "Стійка-замкова-2-ПК-100-мм.SLDASM",
        LeafAssembly100 = "Полотно-2-ПК-100-мм.SLDASM";

    /// <summary>Дверь 100 (пользователь, 20.11.2026: «Левые детали 100»): левые стойки и полотно — зеркальные детали в тех же
    /// подсборках, что и правые; блоки петель — общие с 63. Первый пункт — левая петлевая стойка: по ней при загрузке
    /// читается сторона. Фурнитура, накладки МДФ и погонаж у 100 пока стоят только на правой стороне.</summary>
    private static IReadOnlyList<ComponentSwitch> Plan100(HingeSide side)
    {
        bool left = side == HingeSide.Left;
        return new[]
        {
            new ComponentSwitch(HingePost100, "Стійка-петльова-ліва-2-ПК-100-мм", left),
            new ComponentSwitch(HingePost100, "Стійка-петльова-права-2-ПК-100-мм", !left),
            new ComponentSwitch(LockPost100, "Стійка-замкова-ліва-2-ПК-100-мм", left),
            new ComponentSwitch(LockPost100, "Стійка-замкова-права-2-ПК-100-мм", !left),
            new ComponentSwitch(LeafAssembly100, "Полотно-ліве-2-ПК-100-мм", left),
            new ComponentSwitch(LeafAssembly100, "Полотно-праве-2-ПК-100-мм", !left),
        }
        .Concat(HingeBlocks(HingeSide.Left).Select(b => new ComponentSwitch(TypesAssembly, b, left)))
        .Concat(HingeBlocks(HingeSide.Right).Select(b => new ComponentSwitch(TypesAssembly, b, !left)))
        .ToList();
    }

    /// <summary>Фурнитура двери 63 в верхней сборке: заглушки, антисрез, коробочки замков, ванночки и эксцентрик. Конфигурация
    /// двери их не ведёт — гасятся и включаются по стороне и при переключении конфигурациями.</summary>
    private static IEnumerable<ComponentSwitch> TopHardware(HingeSide side)
    {
        bool left = side == HingeSide.Left;
        return Plugs(HingeSide.Left).Select(p => new ComponentSwitch(TypesAssembly, p, left))
            .Concat(Plugs(HingeSide.Right).Select(p => new ComponentSwitch(TypesAssembly, p, !left)))
            .Concat(AntiCut(HingeSide.Left).Select(p => new ComponentSwitch(TypesAssembly, p, left)))
            .Concat(AntiCut(HingeSide.Right).Select(p => new ComponentSwitch(TypesAssembly, p, !left)))
            .Concat(LockBoxes(HingeSide.Left).Select(p => new ComponentSwitch(TypesAssembly, p, left)))
            .Concat(LockBoxes(HingeSide.Right).Select(p => new ComponentSwitch(TypesAssembly, p, !left)))
            .Append(new ComponentSwitch(TypesAssembly, SpareLockBox(left ? HingeSide.Right : HingeSide.Left), false))
            .Concat(LockPostHardware(HingeSide.Left).Select(p => new ComponentSwitch(TypesAssembly, p, left)))
            .Concat(LockPostHardware(HingeSide.Right).Select(p => new ComponentSwitch(TypesAssembly, p, !left)))
            // пластины рамы — тоже компоненты главной сборки: набор своей стороны включён, чужой погашен
            .Concat(new[] { HingePost, LockPost }.SelectMany(post =>
                Plates(post, HingeSide.Left).Select(p => new ComponentSwitch(TypesAssembly, p, left))
                    .Concat(Plates(post, HingeSide.Right).Select(p => new ComponentSwitch(TypesAssembly, p, !left)))))
            .Concat(LockPlates(HingeSide.Left).Select(p => new ComponentSwitch(TypesAssembly, p, left)))
            .Concat(LockPlates(HingeSide.Right).Select(p => new ComponentSwitch(TypesAssembly, p, !left)))
            .Append(new ComponentSwitch(TypesAssembly, HingePlate(HingeSide.Left), left))
            .Append(new ComponentSwitch(TypesAssembly, HingePlate(HingeSide.Right), !left))
            .Concat(HingeBlockPlates(HingeSide.Left).Select(p => new ComponentSwitch(TypesAssembly, p, left)))
            .Concat(HingeBlockPlates(HingeSide.Right).Select(p => new ComponentSwitch(TypesAssembly, p, !left)))
            // каркас полотна — тоже в главной сборке (пользователь, 26.11.2026: «должны быть в Библиотека в верхней сборке»):
            // «…-1» сопряжён с правым полотном, «…-2» — с левым; включён набор своей стороны
            .Concat(LeafFrame.Select(p => new ComponentSwitch(TypesAssembly, p + "-1", !left)))
            .Concat(LeafFrame.Select(p => new ComponentSwitch(TypesAssembly, p + "-2", left)));
    }

    public const string LeftConfiguration = "Ліва", RightConfiguration = "Права";

    /// <summary>Конфигурация стороны — одно имя у двери («2-ПК-…») и у блоков петель.</summary>
    public static string ConfigurationOf(HingeSide side) => side == HingeSide.Left ? LeftConfiguration : RightConfiguration;

    /// <summary>Сторона по конфигурации двери; другая конфигурация («По умолчанию» — модель не переведена) — null.</summary>
    public static HingeSide? SideOf(string? configuration) => configuration switch
    {
        LeftConfiguration => HingeSide.Left,
        RightConfiguration => HingeSide.Right,
        _ => null,
    };

    /// <summary>Сторона конфигурациями (пользователь, 20.11.2026; замер на двери 100: 3,4 с против 9,7 с гашением): у подсборки двери —
    /// «Ліва»/«Права» (внутри — такие же у рамы, стоек и полотна), у каждого блока петель — тоже: «своя» сторона — полный блок,
    /// «чужая» — пустой (все петли погашены), поэтому всем пяти ставится одна конфигурация, блокам — одной операцией.</summary>
    public static SideConfigPlan? ConfigPlan(int? profileMm, HingeSide side)
    {
        string? door = profileMm switch { 63 => "2-ПК-63-мм", 100 => "2-ПК-100-мм", _ => null };
        if (door is null) return null;
        string configuration = ConfigurationOf(side);
        var configurations = new[] { door }.Concat(HingeBlocks(HingeSide.Right)).Concat(HingeBlocks(HingeSide.Left))
            .Select(c => new ComponentConfiguration(TypesAssembly, c, configuration)).ToList();
        bool left = side == HingeSide.Left;
        return new SideConfigPlan(configurations, profileMm == 63 ? TopHardware(side).ToList() : Array.Empty<ComponentSwitch>())
        {
            Inside = profileMm == 63
                ? [new ComponentSwitch(LeafAssembly, "Полотно-ліве-2-ПК-63-мм", left), new ComponentSwitch(LeafAssembly, "Полотно-праве-2-ПК-63-мм", !left),
                   // стойки: у их подсборок конфигурации — виды профиля, сторона только у двери (26.11.2026)
                   new ComponentSwitch(HingePost, "Стійка-петльова-ліва-2-ПК-63-мм", left), new ComponentSwitch(HingePost, "Стійка-петльова-права-2-ПК-63-мм", !left),
                   new ComponentSwitch(LockPost, "Стійка-замкова-ліва-2-ПК-63-мм", left), new ComponentSwitch(LockPost, "Стійка-замкова-права-2-ПК-63-мм", !left)]
                : [],
        };
    }

    /// <summary>Лиштвы гасятся в конфигурации «Лиштва», выбранной в верхней сборке (в остальных — как сохранено).</summary>
    public static IReadOnlyList<ComponentSwitch> Plan(int? profileMm, HingeSide side)
    {
        if (profileMm == 100) return Plan100(side);
        if (profileMm != 63) return Array.Empty<ComponentSwitch>();
        bool left = side == HingeSide.Left;
        return new[]
        {
            new ComponentSwitch(HingePost, "Стійка-петльова-ліва-2-ПК-63-мм", left),
            new ComponentSwitch(HingePost, "Стійка-петльова-права-2-ПК-63-мм", !left),
            new ComponentSwitch(LockPost, "Стійка-замкова-ліва-2-ПК-63-мм", left),
            new ComponentSwitch(LockPost, "Стійка-замкова-права-2-ПК-63-мм", !left),
            new ComponentSwitch(LeafAssembly, "Полотно-ліве-2-ПК-63-мм", left),
            new ComponentSwitch(LeafAssembly, "Полотно-праве-2-ПК-63-мм", !left),
        }
        .Concat(HingeBlocks(HingeSide.Left).Select(b => new ComponentSwitch(TypesAssembly, b, left)))
        .Concat(HingeBlocks(HingeSide.Right).Select(b => new ComponentSwitch(TypesAssembly, b, !left)))
        .Concat(TopHardware(side))
        .ToList();
    }
}

/// <summary>Количество петель: в блоке три петли; при двух гасится средняя («Петля-папа-2» в «папе», «Петля-мама-2»
/// в «маме», слева — «Петля-папа-ліва-2», «Петля-мама-ліва-2»). Только в блоках выбранной стороны: блоки другой
/// стороны погашены целиком.</summary>
public static class FrameHinges
{
    /// <summary>Узел петли в блоке: «Блок-петлів-права-папа» → «Петля-папа», «…-ліва-мама» → «Петля-мама-ліва».</summary>
    public static string NodeOf(string block) =>
        (block.EndsWith("-мама", StringComparison.Ordinal) ? "Петля-мама" : "Петля-папа") + (block.Contains("-ліва-", StringComparison.Ordinal) ? "-ліва" : "");

    /// <summary>Средняя петля в блоке: «Блок-петлів-права-папа» → «Петля-папа-2», «…-ліва-мама» → «Петля-мама-ліва-2».</summary>
    public static string MiddleOf(string block) => NodeOf(block) + "-2";

    /// <summary>Петли блоков выбранной стороны: крайние (1, 3) — всегда включены (в модели их могли погасить),
    /// средняя (2) — по количеству.</summary>
    public static IReadOnlyList<ComponentSwitch> Plan(int? profileMm, HingeSide side, int count)
    {
        if (profileMm != 63) return Array.Empty<ComponentSwitch>();
        return FrameSide.HingeBlocks(side).SelectMany(b =>
            new[] { 1, 2, 3 }.Select(i => new ComponentSwitch(b + ".SLDASM", $"{NodeOf(b)}-{i}", i != 2 || count >= 3))).ToList();
    }

    /// <summary>Расстояние от верхней петли до нижней, мм (петли идут от верха: верхняя — в 120 от верхней стойки).
    /// Правило заказчика: при монтажной высоте ≤ 2020 или ≥ 2100 нижняя петля стоит от низа как на двери 2050
    /// (1750 + H − 2050), иначе — 1750.</summary>
    public static double Spacing(double orderHeightMm) =>
        orderHeightMm <= 2020 || orderHeightMm >= 2100 ? 1750 + orderHeightMm - 2050 : 1750;

    /// <summary>Размер расстояния между верхней и нижней петлей в сборке блока («папа» — «Відстань5», «мама» — «Відстань3»).</summary>
    public static string SpacingDimension(string block) => block.EndsWith("-мама", StringComparison.Ordinal) ? "D1@Відстань3" : "D1@Відстань5";

    /// <summary>Средняя петля плана — по ней при загрузке читается количество петель.</summary>
    public static ComponentSwitch? Middle(IReadOnlyList<ComponentSwitch> plan) => plan.FirstOrDefault(s => s.Component.EndsWith("-2", StringComparison.Ordinal));

    /// <summary>Тело модели из SolidWorks — деталь средней петли («Блок-петлів-…/Петля-папа-2/…»): при двух петлях
    /// 3D-сцена убирает их из уже загруженной модели, не забирая её из SolidWorks заново.</summary>
    public static bool IsMiddleHingePart(string meshName)
    {
        var segments = meshName.Split('/');
        for (int i = 1; i < segments.Length - 1; i++)
            if (segments[i - 1].StartsWith("Блок-петлів", StringComparison.Ordinal) &&
                segments[i] is "Петля-папа-2" or "Петля-мама-2" or "Петля-папа-ліва-2" or "Петля-мама-ліва-2") return true;
        return false;
    }
}

/// <summary>Размеры деталей рамы по монтажному размеру из заказа. Приложение само пишет их в детали
/// и принудительно перестраивает сборку — уравнения в моделях не нужны.
/// S63: стойки обеих сторон = монтажная высота; верх и порог = монтажная ширина − 80 (860 → 780);
/// закривашка порога = монтажная ширина − 240 (860 → 620);
/// полотно (правило заказчика, зазоры 3 мм внутри) = монтажная ширина − 30 × монтажная высота − порог − 7
/// (860×2050, порог 43 → 830×2000). Пишутся только правые оригиналы (и при левой стороне, когда они погашены):
/// левые стойки и полотно — зеркальные, своих размеров у них нет.</summary>
public static class FrameDimensions
{
    private const string Posts = "D2@Основа";
    private const string Rails = "D2@Основа";
    private const string LeafAssembly = "Полотно-2-ПК-63-мм.SLDASM", Leaf = "Полотно-праве-2-ПК-63-мм";
    // загиб верхнего и нижнего отгиба полотна укорачивает его на 2 × 0,026 мм (замерено по модели, 09.11.2026)
    private const double LeafFoldMm = 0.052;

    /// <summary>Монтажный размер из прочитанных в модели размеров (обратно к Plan): ширина = верхняя стойка + 80,
    /// высота = боковая стойка. read — пункты плана с прочитанными значениями (NaN — не прочитано). null — не хватает данных.</summary>
    // S100: длины стоек и лицевая («Front» — размер D8 эскиза профиля замковой стойки)
    private const string Top100Assembly = "Стійка-верхня-2-ПК-100-мм.SLDASM", Top100 = "Стійка-верхня-2-ПК-100-мм",
        Lock100Assembly = "Стійка-замкова-2-ПК-100-мм.SLDASM", Lock100 = "Стійка-замкова-права-2-ПК-100-мм", Length100 = "D2@Базова кромка", Front100 = "D8@Ескіз1";
    // S63: лицевая — стенка замковой стойки
    private const string Front63 = "Front@Стінка";

    /// <summary>Что читать из модели при загрузке типа: размеры рамы (для монтажного размера) и лицевую стойку (для наличника).
    /// Только чтение: для S100 приложение раму не пишет.</summary>
    public static IReadOnlyList<FrameDimension> ReadPlan(int? profileMm) => profileMm switch
    {
        63 => [.. Plan(63, 0, 0), new FrameDimension("Стійка-замкова-2-ПК-63-мм.SLDASM", "Стійка-замкова-права-2-ПК-63-мм", Front63, 0)],
        100 => [new FrameDimension(Top100Assembly, Top100, Length100, 0), new FrameDimension(Lock100Assembly, Lock100, Length100, 0),
                new FrameDimension(Lock100Assembly, Lock100, Front100, 0)],
        _ => [],
    };

    /// <summary>Ширина лицевой стойки, прочитанная из модели (наличник = лицевая − 1); не прочиталась — null.</summary>
    public static double? FrontPost(int? profileMm, IEnumerable<FrameDimension> read)
    {
        string? dim = profileMm switch { 63 => Front63, 100 => Front100, _ => null };
        return read.FirstOrDefault(d => d.Dimension == dim && double.IsFinite(d.ValueMm) && d.ValueMm > 0)?.ValueMm;
    }

    public static (int Width, int Height)? OrderSize(int? profileMm, IEnumerable<FrameDimension> read) =>
        DoorTypes.OrderSize(DoorTypes.OfProfile(profileMm), read);

    /// <summary>Component = "" — размер самой сборки Assembly (сопряжение-расстояние в блоке петель).
    /// Полотну пишутся и переключатели «Петлі__»: D1 — количество петель, D2 — расстояние до нижней петли
    /// (уравнения отверстий обходят «Платики» и заполняют зону средней петли при двух петлях).</summary>
    public static IReadOnlyList<FrameDimension> Plan(int? profileMm, double orderWidthMm, double orderHeightMm, int sillHeightMm = 43,
                                                     HingeSide hinge = HingeSide.Right, int hingeCount = 3) =>
        profileMm != 63 ? Array.Empty<FrameDimension>()
            : DoorTypes.Plan(DoorTypes.OfProfile(63), new SizeInput(orderWidthMm, orderHeightMm, sillHeightMm, hinge, hingeCount, new Dictionary<string, string>()));
}
