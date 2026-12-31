using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Роль детали в двери — одна и та же у всех типов: рама (верх, порог с закривашкой, петлевая и замковая стойки),
/// полотно и накладки МДФ.</summary>
public enum PartRole { Top, Sill, SillCover, HingePost, LockPost, Leaf, OuterOverlay, InnerOverlay }

/// <summary>Что задаёт размеры двери: монтажный размер, высота порога, сторона и число петель, конфигурации деталей в модели
/// (компонент → конфигурация; читаются при загрузке типа — от них зависят формулы: полотно 100 по своей конфигурации порога).</summary>
public sealed record SizeInput(double WidthMm, double HeightMm, int SillMm, HingeSide Hinge, int HingeCount, IReadOnlyDictionary<string, string> Configs);

/// <summary>Размер одной детали типа: роль, подсборка (файл), компонент (правый оригинал — левое зеркало повторяет его),
/// имя размера SolidWorks и формула от монтажного размера.</summary>
public sealed record TypeSize(PartRole Role, string Assembly, string Component, string Dimension, Func<SizeInput, double> Mm);

/// <summary>Тип двери — строка таблицы: имя («2 ПК 63 мм» — конфигурация верхней сборки), компонент двери в верхней сборке (у него
/// конфигурации стороны «Ліва» / «Права»), пределы монтажного размера, размеры деталей и обратный расчёт Mounting (длина верхней
/// стойки, длина боковой → монтажный размер). Extras — что есть только у этого типа.
/// Конфигурации деталей — одно правило для всех типов (пользователь, 24.11.2026: при одном размере двери у каждой конфигурации
/// детали своя длина): размер пишется только в конфигурацию, которую показывает верхняя сборка (<see cref="FrameDimension.Shown"/>).</summary>
public sealed record DoorType(DoorTypeName Name, string Door, (int MinWidth, int MaxWidth, int MinHeight, int MaxHeight) Limits,
                              IReadOnlyList<TypeSize> Sizes, Func<double, double, (int Width, int Height)> Mounting,
                              Func<SizeInput, IEnumerable<FrameDimension>>? Extras = null)
{
    public string Configuration => $"{Name.Contours} ПК {Name.ProfileMm} мм";

    /// <summary>Детали с размерами: подсборка (файл) и компонент — их конфигурации читаются при загрузке типа.</summary>
    public IReadOnlyList<(string Assembly, string Component)> Parts { get; } = Sizes.Select(s => (s.Assembly, s.Component)).Distinct().ToList();
}

/// <summary>Все типы — одна таблица и один расчёт (пользователь, 24.11.2026: «Все типы должны уметь изменять ширину и высоту. По сути
/// все типы одинаковы»). Новый тип — новая строка: детали по ролям, имена размеров, формулы, правило конфигураций. Типа нет в
/// таблице (в модели ещё нет деталей) — приложение его размеры не пишет.</summary>
public static class DoorTypes
{
    // загиб верхнего и нижнего отгиба полотна укорачивает его на 2 × 0,026 мм (замерено по модели, 09.11.2026)
    private const double LeafFoldMm = 0.052;

    public static IReadOnlyList<DoorType> All { get; } = new[] { Type63(), Type100(), Type90(), Type3PK(100), Type3PK(120) };

    /// <summary>Тип по имени конфигурации верхней сборки — по всему имени: «3 ПК 100 мм» — не «2 ПК 100 мм».</summary>
    public static DoorType? Of(string? configuration) =>
        DoorTypeName.Parse(configuration ?? "") is { } name ? All.FirstOrDefault(t => t.Name == name) : null;

    /// <summary>Тип «2 ПК» серии профиля — для прежнего плана по серии (FrameDimensions.Plan).</summary>
    public static DoorType? OfProfile(int? profileMm) => All.FirstOrDefault(t => t.Name.Contours == 2 && t.Name.ProfileMm == profileMm);

    /// <summary>Что читать при загрузке типа: у 2 ПК 63 и 100 — прежний план серии (с лицевой стойкой для наличника), у остальных — план типа.</summary>
    public static IReadOnlyList<FrameDimension> LoadPlan(DoorType? type) =>
        IsSeriesPlanned(type) ? FrameDimensions.ReadPlan(type!.Name.ProfileMm) : ReadPlan(type);

    /// <summary>Тип, у которого есть планы по серии профиля (петли, конструкция, сторона, наличник…): 2 ПК 63 и 2 ПК 100.</summary>
    public static bool IsSeriesPlanned(DoorType? type) => type?.Name is { Contours: 2, ProfileMm: 63 or 100 };

    /// <summary>Размеры деталей типа по монтажному размеру — каждый в показанной конфигурации своей детали.</summary>
    public static IReadOnlyList<FrameDimension> Sizes(DoorType? type, SizeInput input) =>
        type is null ? Array.Empty<FrameDimension>()
            : type.Sizes.Select(s => new FrameDimension(s.Assembly, s.Component, s.Dimension, Math.Round(s.Mm(input), 3), FrameDimension.Shown)).ToList();

    /// <summary>Всё, что приложение пишет в двери типа при этом размере: размеры деталей и своё у типа (счётчики петель у 63).</summary>
    public static IReadOnlyList<FrameDimension> Plan(DoorType? type, SizeInput input) =>
        type is null ? Array.Empty<FrameDimension>() : Sizes(type, input).Concat(type.Extras?.Invoke(input) ?? Array.Empty<FrameDimension>()).ToList();

    /// <summary>Что читать, чтобы узнать монтажный размер: длины верхней стойки и замковой.</summary>
    public static IReadOnlyList<FrameDimension> ReadPlan(DoorType? type) =>
        type is null ? Array.Empty<FrameDimension>()
            : new[] { PartRole.Top, PartRole.LockPost }.Select(role => type.Sizes.First(s => s.Role == role))
                  .Select(s => new FrameDimension(s.Assembly, s.Component, s.Dimension, 0)).ToList();

    /// <summary>Монтажный размер по прочитанным из модели размерам (обратно к Plan); не хватает данных — null.</summary>
    public static (int Width, int Height)? OrderSize(DoorType? type, IEnumerable<FrameDimension> read)
    {
        if (type is null) return null;
        var known = read.Where(d => double.IsFinite(d.ValueMm) && d.ValueMm > 0).ToList();
        double? Of(PartRole role) => type.Sizes.FirstOrDefault(s => s.Role == role) is { } size
            ? known.FirstOrDefault(d => d.Component == size.Component && d.Dimension == size.Dimension)?.ValueMm : null;
        return Of(PartRole.Top) is { } top && (Of(PartRole.LockPost) ?? Of(PartRole.HingePost)) is { } post ? type.Mounting(top, post) : null;
    }

    /// <summary>2 ПК 63: длины от монтажного размера напрямую — боковые стойки = высота, верх и порог = ширина − 80,
    /// закривашка = ширина − 240, полотно — от ширины и высоты порога.</summary>
    private static DoorType Type63()
    {
        const string posts = "D2@Основа", rails = "D2@Основа";
        const string sill = "Стійка-нижня-поріг-2-ПК-63-мм.SLDASM", leafAssembly = "Полотно-2-ПК-63-мм.SLDASM", leaf = "Полотно-праве-2-ПК-63-мм";
        return new DoorType(new DoorTypeName(2, 63), "2-ПК-63-мм", (680, 1200, 1900, 2300), new TypeSize[]
        {
            new(PartRole.HingePost, "Стійка-петльова-2-ПК-63-мм.SLDASM", "Стійка-петльова-права-2-ПК-63-мм", posts, s => s.HeightMm),
            new(PartRole.LockPost, "Стійка-замкова-2-ПК-63-мм.SLDASM", "Стійка-замкова-права-2-ПК-63-мм", posts, s => s.HeightMm),
            new(PartRole.Top, "Стійка-верхня-2-ПК-63-мм.SLDASM", "Стійка-верхня-2-ПК-63-мм", "D2@Основа", s => s.WidthMm - 80),
            new(PartRole.Sill, sill, "Поріг-2-ПК-63-мм", rails, s => s.WidthMm - 80),
            // закривашка — деталь главной сборки («Бібліотека» → «Рама»), а не подсборки порога (сверка с моделью, 28.11.2026)
            new(PartRole.SillCover, FrameSide.TypesAssembly, "Закривашка", rails, s => s.WidthMm - 240),
            // ширина полотна: −30 по таблице заказчика давало наружную ширину на 0,5 больше (930,5 при 960) и зазор до рамы
            // по бокам 2,75 вместо 3 — пользователь: «3 мм со всех сторон»
            new(PartRole.Leaf, leafAssembly, leaf, "D38@Основа__", s => s.WidthMm - 30.5),
            // высота полотна: размер развёртки, после загиба верх и низ уходят внутрь на 0,026 — при −7 полотно 1999,948 и зазор
            // снизу 3,052; +0,052 — наружная высота ровно «высота − порог − 7» (пользователь: «полотно 2000 ровно»)
            new(PartRole.Leaf, leafAssembly, leaf, "D43@Основа__", s => s.HeightMm - s.SillMm - 7 + LeafFoldMm),
        },
        (top, post) => ((int)Math.Round(top + 80), (int)Math.Round(post)),
        // полотну — и переключатели «Петлі__»: D1 — количество петель, D2 — расстояние до нижней петли (уравнения отверстий обходят
        // «Платики» и заполняют зону средней петли при двух петлях); блокам петель — то же расстояние (размер самой сборки)
        s => new[]
            {
                new FrameDimension(leafAssembly, leaf, "D1@Петлі__", s.HingeCount, FrameDimension.Shown),
                new FrameDimension(leafAssembly, leaf, "D2@Петлі__", FrameHinges.Spacing(s.HeightMm), FrameDimension.Shown),
            }
            .Concat(FrameSide.HingeBlocks(s.Hinge).Select(b => new FrameDimension(b + ".SLDASM", "", FrameHinges.SpacingDimension(b), FrameHinges.Spacing(s.HeightMm)))));
    }

    /// <summary>2 ПК 100 (эталон — модель при 860 × 2050, правила — в <see cref="Door100"/>): рама фактическая по задним граням стоек,
    /// верх и порог = рама − 140, закривашка = рама − 362, стойки = высота рамы; полотно — по наружной накладке; накладки — по
    /// таблице производства.</summary>
    private static DoorType Type100()
    {
        const string length = "D2@Базова кромка", bottom = "Стійка-нижня-поріг-2-ПК-100-мм.SLDASM", leafAssembly = "Полотно-2-ПК-100-мм.SLDASM", overlays = "Накладки.SLDASM";
        static (double WidthMm, double HeightMm) Frame(SizeInput s) => Door100.Frame((int)Math.Round(s.WidthMm), (int)Math.Round(s.HeightMm));
        static double OuterH(SizeInput s) => Door100.OuterHeight((int)Math.Round(s.HeightMm));
        return new DoorType(new DoorTypeName(2, 100), "2-ПК-100-мм", (740, 1115, 1900, 2200), new TypeSize[]
        {
            // верх и порог — по таблице, одно правило во всех конфигурациях; от конфигурации зависит только высота полотна (LeafRise)
            new(PartRole.Top, "Стійка-верхня-2-ПК-100-мм.SLDASM", Door100.Top, length, s => Frame(s).WidthMm - Door100.RailOffset),
            new(PartRole.Sill, bottom, Door100.Sill, "length @Ескіз1", s => Frame(s).WidthMm - Door100.RailOffset),
            new(PartRole.SillCover, bottom, Door100.Cover, "D2@Основа", s => Frame(s).WidthMm - 362),   // общая «Закривашка» из «Бібліотека», конфигурация «2-ПК-100-мм»
            new(PartRole.HingePost, "Стійка-петльова-2-ПК-100-мм.SLDASM", Door100.HingePost, length, s => Frame(s).HeightMm),
            new(PartRole.LockPost, "Стійка-замкова-2-ПК-100-мм.SLDASM", Door100.LockPost, length, s => Frame(s).HeightMm),
            new(PartRole.Leaf, leafAssembly, Door100.Leaf, "D38@Основа__", s => s.WidthMm - 90 - 0.5),
            new(PartRole.Leaf, leafAssembly, Door100.Leaf, "D43@Основа__", s => OuterH(s) + Door100.LeafRise(s.Configs) + LeafFoldMm),
            // накладки при пороге 20 / 36 выше, как и полотно (по модели, 28.12.2026): наружная +20, внутренняя +35 / +20
            new(PartRole.OuterOverlay, overlays, Door100.Outer, "D1@Sketch 1", s => OuterH(s) + Door100.LeafRise(s.Configs)),
            new(PartRole.OuterOverlay, overlays, Door100.Outer, "D2@Sketch 1", s => s.WidthMm - 90),
            new(PartRole.InnerOverlay, overlays, Door100.Inner, "D1@Sketch1", s => s.WidthMm - 125),
            new(PartRole.InnerOverlay, overlays, Door100.Inner, "D2@Sketch1", s => Door100.InnerHeight((int)Math.Round(s.HeightMm)) + Door100.InnerRise(s.Configs)),
        },
        // фактическая ширина = верхняя стойка + 2 × 107 (стойки) − 74 (уши); высота — длина стоек
        (top, post) => MountingSize.S100FromFrame(top + Door100.RailOffset, post));
    }

    /// <summary>2 ПК 90 «ва»: по ширине модель нарисована при 960 — просвет между стойками 840 = W − 120 по таблице производства,
    /// верх 896 (W − 64), порог = просвет W − 120 (торцы сопряжены с внутренними гранями стоек; в модели стояло 862 — сопряжения
    /// Збіг3/5 не решались, 29.11.2026), полотно 889,5 (наружная накладка W − 70 минус 0,5); полотно по высоте — при 2050
    /// (1980 = H − 70). Стойки по таблице = высота − 1 (фактическая). Замеры с модели 29.11.2026. Пределы — как у 2 ПК 100 (пользователь, 29.11.2026).</summary>
    private static DoorType Type90()
    {
        const string rail = "D2@Базова кромка1", leafAssembly = "Полотно-2-ПК-90-мм.SLDASM", leaf = "Полотно-праве-2-ПК-90-мм";
        return new DoorType(new DoorTypeName(2, 90), "2-ПК-90-мм", (740, 1115, 1900, 2200), new TypeSize[]
        {
            new(PartRole.Top, "Стійка-верхня-2-ПК-90-мм.SLDASM", "Стійка-верхня-2-ПК-90-мм", rail, s => s.WidthMm - 64),
            new(PartRole.Sill, "Стійка-нижня-поріг-2-ПК-90-мм.SLDASM", "Поріг-2-ПК-90-мм", rail, s => s.WidthMm - 120),
            new(PartRole.HingePost, "Стійка-петльова-2-ПК-90-мм.SLDASM", "Стійка-петльова-права-2-ПК-90-мм", "D2@Базова кромка", s => s.HeightMm - 1),
            new(PartRole.LockPost, "Стійка-замкова-2-ПК-90-мм.SLDASM", "Стійка-замкова-права-2-ПК-90-мм", rail, s => s.HeightMm - 1),
            new(PartRole.Leaf, leafAssembly, leaf, "D38@Основа__", s => s.WidthMm - 70.5),
            new(PartRole.Leaf, leafAssembly, leaf, "D43@Основа__", s => s.HeightMm - 70),
        },
        (top, post) => ((int)Math.Round(top + 64), (int)Math.Round(post + 1)));
    }

    /// <summary>Разница верхней стойки и порога 3 ПК от ширины из заказа: просвет П-3К по таблице производства — W − 108 (фактическая
    /// ширина W + 2, значит рама − 110); модель нарисована при 960 × 2050 (верх и порог 852 во всех конфигурациях, 29.11.2026).</summary>
    public const double Rail3PK = 108;

    /// <summary>3 ПК 100 / 120: в таблице только рама (правые стойки, верх, порог); полотно `Полотно-3-ПК`, накладки МДФ и фурнитура в модели
    /// есть с 31.12.2026 и берут размеры из «Керування розмірами», как остальные детали. Верх и порог =
    /// ширина − 108 во всех конфигурациях, стойки = высота (П-3К: фактическая высота = из заказа). Пределы — как у 2 ПК 100 (пользователь,
    /// 29.11.2026: «пределы такие же»).</summary>
    private static DoorType Type3PK(int profileMm)
    {
        const string length = "Length@Base-Flange";
        string mm = $"3-ПК-{profileMm}-мм";
        return new DoorType(new DoorTypeName(3, profileMm), mm, (740, 1115, 1900, 2200), new TypeSize[]
        {
            new(PartRole.Top, $"Стійка-верхня-{mm}.SLDASM", $"Стійка-верхня-{mm}", length, s => s.WidthMm - Rail3PK),
            new(PartRole.Sill, $"Стійка-нижня-поріг-{mm}.SLDASM", $"Поріг-{mm}", length, s => s.WidthMm - Rail3PK),
            new(PartRole.HingePost, $"Стійка-петльова-{mm}.SLDASM", $"Стійка-петльова-права-{mm}", length, s => s.HeightMm),
            new(PartRole.LockPost, $"Стійка-замкова-{mm}.SLDASM", $"Стійка-замкова-права-{mm}", length, s => s.HeightMm),
        },
        (top, post) => ((int)Math.Round(top + Rail3PK), (int)Math.Round(post)));
    }
}
