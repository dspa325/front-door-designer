using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FrontDoorDesigner.Model;

/// <summary>Что должна показать модель при размере двери из файла «Двері.txt» — по той же таблице типов, по которой пишет
/// приложение (<see cref="DoorTypes"/>). Используется проверкой размеров (tools\SizeCheck): деталь открывается, в каждой её
/// конфигурации размер сравнивается с ожидаемым.</summary>
public static class SizeCheck
{
    /// <summary>Размер детали: Required — размер из строки типа (должен идти от файла уравнением); остальное (переключатели
    /// полотна 63) проверяется, только если в детали есть уравнение.</summary>
    public sealed record Expectation(string Dimension, double Mm, bool Required);

    private static readonly Regex SillInName = new(@"(\d+)\s*мм", RegexOptions.CultureInvariant);

    public static string PartFile(string component) => component + ".SLDPRT";

    /// <summary>Сборка рамы типа — в ней проверяются ошибки перестройки во всех конфигурациях.</summary>
    public static string FrameAssembly(DoorType type) => $"Рама-{type.Door}.SLDASM";

    /// <summary>Детали типа с размерами — каждая один раз.</summary>
    public static IReadOnlyList<string> Components(DoorType type) => type.Sizes.Select(s => s.Component).Distinct().ToList();

    /// <summary>Какие конфигурации детали проверять: развёртки листового металла — никогда; у общей детали с конфигурацией,
    /// названной как дверь типа («Закривашка» → «2-ПК-63-мм»), — только её (уравнение вписано в неё одну); иначе все.</summary>
    public static IReadOnlyList<string> ConfigurationsToCheck(DoorType type, IEnumerable<string> names)
    {
        var real = names.Where(n => n.IndexOf("FLAT", StringComparison.OrdinalIgnoreCase) < 0).ToList();
        return real.Contains(type.Door, StringComparer.Ordinal) ? new[] { type.Door } : real;
    }

    /// <summary>Ожидаемые размеры детали в конфигурации при размере двери w × h. Высота порога — из имени конфигурации
    /// («поріг [33 мм]» → 33; от неё зависит полотно 63), иначе 0 (на детали других типов не влияет).</summary>
    public static IReadOnlyList<Expectation> Expected(DoorType type, int widthMm, int heightMm, string component, string configuration)
    {
        int sill = SillInName.Match(configuration) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;
        var configs = new Dictionary<string, string>(StringComparer.Ordinal) { [component] = configuration };
        var plan = DoorTypes.Plan(type, new SizeInput(widthMm, heightMm, sill, HingeSide.Right, 3, configs));
        return plan.Where(d => d.Component == component)
                   .Select(d => new Expectation(d.Dimension, d.ValueMm, type.Sizes.Any(s => s.Component == component && s.Dimension == d.Dimension)))
                   .GroupBy(e => e.Dimension).Select(g => g.First()).ToList();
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
