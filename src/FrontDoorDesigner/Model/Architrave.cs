using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Наружная накладка МДФ по таблице производства («Висота / Ширина зовнішньої МДФ»): размер полотна.
/// Высота: S63 — монтажная − 50; S100 — монтажная − 80, но при 2050 — 1975 (выделено в таблице).</summary>
public static class MdfSizes
{
    public static int? OuterHeight(int? profileMm, int heightMm) => profileMm switch
    {
        63 => heightMm - 50,
        100 => heightMm == 2050 ? 1975 : heightMm - 80,
        _ => null,
    };
}

/// <summary>Лиштва (наличник) — сборка МДФ\Лиштва, общая для типов: ширина и толщина — по серии (63 мм — 49 × 8,
/// 100 мм — 79 × 10), длины — в каждом виде (конфигурации деталей «Горизонтально», «Сити», «Під 45») своя.
/// Эталон — модель при двери 960×2050 (пользователь, 17.11.2026); при другом размере боковые сдвигаются вместе с
/// наружной МДФ по высоте (наличник = наружная МДФ + 27 у 63 мм, + 25 у 100 мм), верхняя — вместе с монтажной шириной.
/// Детали — «Лиштва-суцільна», «Лиштва-під-петлі», «Лиштва-верхня» (с 27.12.2026 без «-права» и без зеркальных левых).
/// С 29.11.2026 эти же правила в модели — уравнения от «Двері.txt», правило выбирает «Серія» (63 или 100; пользователь: лиштва
/// не перестраивалась при смене размера в файле): приложение их не пишет, а перечитывает файл.</summary>
public static class Architrave
{
    public const string Assembly = "Лиштва.SLDASM";
    private static readonly string[] Sides = { "Лиштва-суцільна", "Лиштва-під-петлі" };
    private const string Top = "Лиштва-верхня";
    private const int RefWidth = 960, RefHeight = 2050;

    private sealed record Spec(double Width, double Thickness, (string Style, double Side, double Top)[] Lengths);

    private static readonly Dictionary<int, Spec> Specs = new()
    {
        // 63 мм: верх «Сіті» 936 и «Під 45» 1034 — как в модели (пользователь, 28.12.2026; прежние 837 и 935 были старые).
        // Та же формула, что у 100 мм: ширина двери + 74; у «Сіті» минус две ширины наличника (2 × 49).
        [63] = new(49, 8, new[] { ("Горизонтально", 2027.0, 1034.0), ("Сіті", 2076.0, 936.0), ("Під 45", 2076.0, 1034.0) }),
        // 100 мм (сбоку / сверху): горизонтально 2000 / 1034, «Сіті» 2079 / 876 — пользователь, 28.12.2026 (прежние 1035 и 877
        // были на 1 мм больше модели). «Під 45»: размер «D1@Основа» в модели — наружная длина 1034, короткая кромка та же 876.
        // Формула модели: ширина двери + 74; у «Сіті» минус две ширины наличника.
        [100] = new(79, 10, new[] { ("Горизонтально", 2000.0, 1034.0), ("Сіті", 2079.0, 876.0), ("Під 45", 2079.0, 1034.0) }),
    };

    /// <summary>frontPostMm — ширина лицевой стойки: наличник на 1 мм уже (пользователь, 20.11.2026); не известна — по таблице серии.</summary>
    public static IReadOnlyList<FrameDimension> Plan(int? profileMm, double widthMm, double heightMm, double? frontPostMm = null)
    {
        if (profileMm is not int p || !Specs.TryGetValue(p, out var spec) ||
            MdfSizes.OuterHeight(p, (int)Math.Round(heightMm)) is not int outer || MdfSizes.OuterHeight(p, RefHeight) is not int refOuter)
            return Array.Empty<FrameDimension>();
        double dSide = outer - refOuter, dTop = widthMm - RefWidth;
        if (frontPostMm is > 1) spec = spec with { Width = Math.Round(frontPostMm.Value - 1, 3) };
        var plan = new List<FrameDimension>();
        foreach (var side in Sides)
        {
            plan.Add(new FrameDimension(Assembly, side, "D2@Ескіз1", spec.Width));
            plan.Add(new FrameDimension(Assembly, side, "D1@Ескіз1", spec.Thickness));
            plan.AddRange(spec.Lengths.Select(l => new FrameDimension(Assembly, side, "D1@Основа", l.Side + dSide, l.Style)));
        }
        plan.Add(new FrameDimension(Assembly, Top, "D1@Ескіз1", spec.Width));
        plan.Add(new FrameDimension(Assembly, Top, "D2@Ескіз1", spec.Thickness));
        plan.AddRange(spec.Lengths.Select(l => new FrameDimension(Assembly, Top, "D1@Основа", l.Top + dTop, l.Style)));
        return plan;
    }
}
