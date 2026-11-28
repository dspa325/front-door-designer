using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Размер SolidWorks в файле детали; Configuration — в какой конфигурации детали он живёт (null — деталь с одной
/// конфигурацией: во всех).</summary>
public sealed record PartTarget(string File, string Dimension, string? Configuration = null);

/// <summary>Размер детали в окне правки: подпись (ключ строк) и размеры SolidWorks, которые он задаёт. Первый — показываемый;
/// остальные пишутся тем же значением (палец петли и отверстия под него — одной правкой, чтобы не разошлась посадка).</summary>
public sealed record PartDim(string Key, IReadOnlyList<PartTarget> Targets)
{
    public PartDim(string key, string file, string dimension, string? configuration = null) : this(key, [new PartTarget(file, dimension, configuration)]) { }

    public string File => Targets[0].File;
    public string Dimension => Targets[0].Dimension;
    public string? Configuration => Targets[0].Configuration;
}

/// <summary>Пластина рамы: файл детали (один на все пластины — библиотечная «Пластина») и её конфигурация, подпись, листовой
/// ли металл (толщина — у базовой кромки), правимые размеры и экземпляры в модели сцены — имена компонентов главной сборки
/// (пластины перенесены в неё из подсборок стоек; пользователь, 25.11.2026: «пластины в главной сборке»).</summary>
public sealed record PlatePart(string File, string Title, bool SheetMetal, IReadOnlyList<PartDim> Dims, string Configuration,
                               IReadOnlyList<string> Instances)
{
    /// <summary>Сетка сцены — экземпляр этой пластины: компонент первого уровня с её именем (одноимённый компонент внутри
    /// подсборки — чужой).</summary>
    public bool IsInstance(string meshName) => Instances.Contains(meshName);
}

/// <summary>Пластины рамы S63 и правка размеров деталей: правка — в спецификацию рамы (<see cref="FrameConstruction.PartEdits"/>,
/// <see cref="FrameConstruction.PartSheets"/>), в модель — вместе с остальной конструкцией. Пластины — конфигурации одной
/// библиотечной детали «Пластина» (пользователь, 25.11.2026): 58×100 и 58×140 — один уголок (общие эскиз и базовая кромка, значения
/// свои у каждой конфигурации), 58×32,5 — своя вытяжка. Эскизы отверстий 58×140 и контура 58×32,5 в общей детали построены
/// по координатам, размеров в них нет — эти размеры из программы не правятся.</summary>
public static class PlateParts
{
    public const string File = "Пластина.SLDPRT";
    private const string C32 = "58x32.5", C100 = "58x100", C140 = "58x140";
    // номера экземпляров в главной сборке — в порядке переноса из стоек (25.11.2026): верхняя стойка 1, 3, 4; замковая 2, 5…13;
    // петлевая 14…23
    private static string[] Names(params int[] numbers) => [.. numbers.Select(n => $"Пластина-{n}")];

    public static IReadOnlyList<PlatePart> All { get; } =
    [
        new(File, "58×32,5", false,
            [new("plate.thickness", File, "D1@Основа 58x32.5", C32)],
            C32, Names(1, 3, 4, 7, 8, 12, 13, 17, 18, 22, 23)),
        new(File, "58×100", true,
            [new("plate.width", File, "D1@Ескіз1", C100), new("plate.length", File, "D2@Базова кромка1", C100), new("plate.flange", File, "D2@Ескіз1", C100),
             new("plate.hole", File, "D3@Ескіз8", C100), new("plate.holes.step", File, "D1@Ескіз8", C100), new("plate.holes.edge", File, "D2@Ескіз8", C100)],
            C100, Names(2, 5, 6, 9, 10, 11, 14, 19)),
        new(File, "58×140", true,
            [new("plate.width", File, "D1@Ескіз1", C140), new("plate.length", File, "D2@Базова кромка1", C140), new("plate.flange", File, "D2@Ескіз1", C140)],
            C140, Names(15, 16, 20, 21)),
    ];

    /// <summary>Размер детали: новая правка того же размера (в той же конфигурации) заменяет прежнюю.</summary>
    public static FrameConstruction WithDimension(FrameConstruction c, string file, string dimension, double mm, string? configuration = null) =>
        c with
        {
            PartEdits = c.PartEdits.Where(d => !(d.Part == file && d.Dimension == dimension && d.Configuration == configuration))
                .Append(new PartDimension(file, dimension, Math.Round(mm, 3), configuration)).ToList(),
        };

    /// <summary>Размер в окне правки — во все его размеры SolidWorks.</summary>
    public static FrameConstruction WithDimension(FrameConstruction c, PartDim dim, double mm) =>
        dim.Targets.Aggregate(c, (acc, t) => WithDimension(acc, t.File, t.Dimension, mm, t.Configuration));

    /// <summary>Толщина листа детали (листовой металл).</summary>
    public static FrameConstruction WithSheet(FrameConstruction c, string file, double mm) =>
        c with { PartSheets = c.PartSheets.Where(s => s.Part != file).Append(new SheetThickness(file, Math.Round(mm, 3))).ToList() };

    // правки, сохранённые до объединения пластин в одну деталь: старый файл → конфигурация и новое имя размера (null — размера
    // в общей детали нет: эскиз построен по координатам)
    private static readonly Dictionary<string, (string Configuration, Dictionary<string, string?> Dimensions)> Old = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Пластина-58x100.SLDPRT"] = (C100, new()),
        ["Пластина-58x140.SLDPRT"] = (C140, new()
        {
            ["D2@Ескіз1"] = "D1@Ескіз1", ["D1@Ескіз1"] = "D2@Ескіз1",   // ширина и полка: в старом файле размеры эскиза шли в другом порядке
            ["D1@Ескіз6"] = null, ["D2@Ескіз6"] = null, ["D3@Ескіз6"] = null, ["D4@Ескіз6"] = null,
        }),
        ["Пластина-58x32.5.SLDPRT"] = (C32, new() { ["D1@Основа"] = "D1@Основа 58x32.5", ["D1@Ескіз1"] = null, ["D2@Ескіз1"] = null }),
    };

    /// <summary>Правка размера в нынешних именах: правка старого файла пластины — в «Пластина» и её конфигурацию; null — такого
    /// размера больше нет. Остальные правки — как есть.</summary>
    public static PartDimension? Current(PartDimension d)
    {
        // правка сохранена до перевода имён элементов деталей на украинский («D1@Эскиз1») — имя размера в нынешнем виде
        d = d with { Dimension = FeatureNames.Dimension(d.Dimension) };
        if (!Old.TryGetValue(d.Part, out var old)) return d;
        string? dimension = old.Dimensions.TryGetValue(d.Dimension, out var renamed) ? renamed : d.Dimension;
        return dimension is null ? null : new PartDimension(File, dimension, d.ValueMm, old.Configuration);
    }

    /// <summary>Толщина листа в нынешних именах: у старых файлов пластин-уголков — лист общей детали.</summary>
    public static SheetThickness Current(SheetThickness s) => Old.ContainsKey(s.Part) ? s with { Part = File } : s;
}

/// <summary>Петля «папа» рамы (детали проекта S63, правые; левые — их зеркала и меняются вместе с ними): корпус, палец, подшипник.
/// Размеры — по эскизам деталей (корпус 66,5 × 20 × 25,5, отверстие под палец Ø11 глубиной 50; палец Ø11 × 80; подшипник Ø20 × 7).</summary>
public static class HingeParts
{
    public const string Body = "Петля.SLDPRT", Pin = "Палець.SLDPRT", Bearing = "Підшипник.SLDPRT";

    public static IReadOnlyList<PartDim> Male { get; } =
    [
        new("hinge.length", Body, "D1@Бобишка-Витягнути1"),
        new("hinge.depth", Body, "D2@Ескіз1"),
        new("hinge.width", Body, "D3@Ескіз1"),
        new("hinge.bore", Body, "D1@Виріз-Витягнути1"),
        new("pin.length", Pin, "D1@Бобишка-Витягнути1"),
        // палец и отверстия под него в корпусе и подшипнике — одним размером
        new("pin.diameter", [new(Pin, "D1@Ескіз1"), new(Body, "D1@Ескіз2"), new(Bearing, "D1@Ескіз2")]),
        new("bearing.diameter", Bearing, "D1@Ескіз1"),
        new("bearing.thickness", Bearing, "D1@Бобишка-Витягнути1"),
    ];

    /// <summary>Файл детали петли по имени её тела в сцене: левая — зеркало, правится правая («Петля-ліва-1» → «Петля.SLDPRT»).</summary>
    public static string? FileOf(string meshName)
    {
        string last = meshName.Split('/')[^1];
        if (last.StartsWith("Палець", StringComparison.Ordinal)) return Pin;
        if (last.StartsWith("Підшипник", StringComparison.Ordinal)) return Bearing;
        if (last.StartsWith("Петля", StringComparison.Ordinal) && !last.Contains("мама", StringComparison.Ordinal)) return Body;
        return null;
    }
}
