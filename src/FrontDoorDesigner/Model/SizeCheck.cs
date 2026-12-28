using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FrontDoorDesigner.Model;

/// <summary>Что должна показать модель при заданном размере двери — по таблице типов (<see cref="DoorTypes"/>). Используется
/// проверкой размеров (tools\SizeCheck): с 28.12.2026 она идёт через сборку «Дизайнер» — размер задаётся так же, как его задаёт
/// приложение (управляющие размеры «Ширина» и «Висота»), и у деталей показанной двери размеры сравниваются с ожидаемыми
/// (<see cref="Shown"/>). Прежний способ — каждая деталь отдельно по файлу «Двері.txt» — убран: детали с файлом не связаны.</summary>
public static class SizeCheck
{
    private static readonly Regex SillInName = new(@"(\d+)\s*мм", RegexOptions.CultureInvariant);

    private static readonly Regex SillInDesigner = new(@"поріг\s+(\d+)", RegexOptions.CultureInvariant);

    /// <summary>Файл детали в нынешней модели по имени из таблицы типов. Таблица хранит прежние имена («правый оригинал» и его
    /// левое зеркало); в модели зеркал больше нет, деталь называется как её подсборка: «Стійка-петльова-права-2-ПК-63-мм» →
    /// «Стійка-петльова-2-ПК-63-мм», «Полотно-праве-2-ПК-63-мм» → «Полотно-2-ПК-63-мм»; у двери 100 одно полотно на все пороги —
    /// «2-ПК-100-мм-порог-20-мм»; накладки МДФ — «Зовнішня» и «Внутрішня».</summary>
    public static string ModelPart(string component) => component switch
    {
        Door100.Leaf => "2-ПК-100-мм-порог-20-мм",
        Door100.Outer => "Зовнішня",
        Door100.Inner => "Внутрішня",
        _ => component.Replace("-права-", "-", StringComparison.Ordinal).Replace("Полотно-праве-", "Полотно-", StringComparison.Ordinal),
    };

    /// <summary>Имя размера в нынешней модели: у накладок МДФ двери 100 контур перерисован — наружная «Висота» и «Ширина» эскиза
    /// «Контур основи», внутренняя — «D1» и «D2» эскиза «Эскиз1». Остальные размеры называются как в таблице.</summary>
    public static string ModelDimension(string component, string dimension) => (component, dimension) switch
    {
        (Door100.Outer, "D1@Sketch 1") => "Висота@Контур основи",
        (Door100.Outer, "D2@Sketch 1") => "Ширина@Контур основи",
        (Door100.Inner, "D1@Sketch1") => "D1@Эскиз1",
        (Door100.Inner, "D2@Sketch1") => "D2@Эскиз1",
        _ => dimension,
    };

    /// <summary>Деталь, которой в показанной двери может не быть: закривашки нет при пороге 20 двери 100.</summary>
    public static bool Optional(string component) => component == Door100.Cover;

    /// <summary>Наружный габарит полотна (ширина × высота), когда отдельными размерами он не задан: у двери 100 одно полотно на
    /// все пороги, собранное из гибов, — сверяется габарит детали. Ширина — как у наружной накладки, ширина двери − 90
    /// (пользователь, 28.12.2026: «870, как в модели» при двери 960; прежнее правило «накладка − 0,5» относилось к старому
    /// полотну); высота — наружная накладка, при пороге 20 / 36 на 20 мм больше. У остальных типов — null (их полотно
    /// сверяется по размерам таблицы).</summary>
    public static (double WidthMm, double HeightMm)? LeafBox(DoorType type, string designerConfiguration, int widthMm, int heightMm) =>
        type.Name is { Contours: 2, ProfileMm: 100 }
            ? (widthMm - 90, Door100.OuterHeight(heightMm) + (SillOf(designerConfiguration) is { } sill && sill != 57 ? 20 : 0))
            : null;

    /// <summary>Высота порога из имени конфигурации «Дизайнера»: «2 ПК 100 мм · поріг 20 · 15°» → 20; в имени порога нет — null.</summary>
    public static int? SillOf(string designerConfiguration) =>
        SillInDesigner.Match(designerConfiguration ?? "") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

    /// <summary>Деталь полотна типа по таблице (нет полотна — null): от её конфигурации в модели зависит высота порога двери 63.</summary>
    public static string? LeafOf(DoorType type) => type.Sizes.FirstOrDefault(s => s.Role == PartRole.Leaf)?.Component;

    /// <summary>Размеры деталей двери, показанной «Дизайнером» в конфигурации designerConfiguration, при размере w × h — каждый
    /// в той конфигурации детали, на которую ссылается сборка. Высота порога — из имени конфигурации «Дизайнера» («поріг 57»),
    /// иначе из конфигурации полотна («поріг [33 мм]»), иначе 0; у двери 100 от порога зависит высота полотна (57 — базовая,
    /// 20 и 36 — на 20 мм выше).</summary>
    public static IReadOnlyList<FrameDimension> Shown(DoorType type, string designerConfiguration, int widthMm, int heightMm, string? leafConfiguration)
    {
        int? named = SillOf(designerConfiguration);
        int sill = named ?? (SillInName.Match(leafConfiguration ?? "") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0);
        var configs = new Dictionary<string, string>(StringComparer.Ordinal);
        if (type.Name is { Contours: 2, ProfileMm: 100 }) configs[Door100.Leaf] = $"{named ?? 57} мм";
        var sizes = DoorTypes.Sizes(type, new SizeInput(widthMm, heightMm, sill, HingeSide.Right, 3, configs));
        // полотно двери 100 — по габариту (LeafBox): размеров «D38» и «D43» у него больше нет
        return LeafBox(type, designerConfiguration, widthMm, heightMm) is null ? sizes : sizes.Where(d => d.Component != LeafOf(type)).ToList();
    }

    /// <summary>Погонажный комплект двери 100 (обе основы — планка и брус, с их добором и телескопическим наличником): длины
    /// деталей в их конфигурациях по фактической раме (<see cref="MouldingKit.Plan"/>). Длины от файла «Двері.txt» уравнениями
    /// (29.11.2026) — при переключении основы в модели обе стоят под текущую дверь. У других типов — пусто.</summary>
    public static IReadOnlyList<FrameDimension> Kit(DoorType type, int widthMm, int heightMm) =>
        type.Name is { Contours: 2, ProfileMm: 100 }
            ? new[] { MouldingBase.Strip, MouldingBase.Brus }.SelectMany(b => MouldingKit.Plan(100, Door100.Frame(widthMm, heightMm), true, b)).ToList()
            : Array.Empty<FrameDimension>();

    /// <summary>Лиштва (общая для 63 и 100): правило выбирает «Серія» из файла — проверяется по серии типа (у 90 и 3 ПК своей
    /// лиштвы в правилах нет — пусто). Бока и верх — в каждом виде («Горизонтально», «Сіті», «Під 45»), сечение — во всех.</summary>
    public static IReadOnlyList<FrameDimension> Architrave(DoorType type, int widthMm, int heightMm) =>
        type.Name.Contours == 2 && type.Name.ProfileMm is 63 or 100
            ? Model.Architrave.Plan(type.Name.ProfileMm, widthMm, heightMm)
            : Array.Empty<FrameDimension>();

    /// <summary>Размеры дверей для проверки: размер модели, углы пределов типа, граница ширины 1000 / 1010 и высота 2050
    /// (правила 2 ПК 100), плюс середина. Размеры вне пределов типа для него пропускаются (<see cref="Fits"/>).</summary>
    public static IReadOnlyList<(int Width, int Height)> DefaultSizes(IEnumerable<DoorType> types)
    {
        var sizes = new List<(int, int)> { (960, 2050) };
        foreach (var t in types)
        {
            sizes.Add((t.Limits.MinWidth, t.Limits.MinHeight));
            sizes.Add((t.Limits.MaxWidth, t.Limits.MaxHeight));
        }
        sizes.Add((1000, 2100));
        sizes.Add((1010, 2050));
        return sizes.Distinct().ToList();
    }

    public static bool Fits(DoorType type, (int Width, int Height) size) =>
        size.Width >= type.Limits.MinWidth && size.Width <= type.Limits.MaxWidth &&
        size.Height >= type.Limits.MinHeight && size.Height <= type.Limits.MaxHeight;

    /// <summary>«960x2050,760x1900» → список размеров; ошибка формата — null.</summary>
    public static IReadOnlyList<(int Width, int Height)>? ParseSizes(string text)
    {
        var list = new List<(int, int)>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var wh = part.Split('x', 'х', 'X', 'Х', '×');
            if (wh.Length != 2 || !int.TryParse(wh[0], out int w) || !int.TryParse(wh[1], out int h)) return null;
            list.Add((w, h));
        }
        return list.Count > 0 ? list : null;
    }
}
