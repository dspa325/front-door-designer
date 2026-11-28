using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Полка профиля детали: смещение от конца предыдущей, мм (вверх — +Y). Подпись — Prefix + размер + Suffix
/// («15±0,5», «51,8*», «25⁺¹», «≈15»); Nominal — размер в подписи, когда он не длина самой полки (стенка обшивки 55 = 49 + 6);
/// Shown = false — без подписи; Break — длинная полка, рисуется с разрывом.</summary>
public sealed record ProfileSegment(double Dx, double Dy, string Prefix = "", string Suffix = "", bool Break = false, bool Shown = true,
                                    double? Nominal = null)
{
    public double LengthMm => Math.Round(Math.Sqrt(Dx * Dx + Dy * Dy), 3);

    /// <summary>Размер в подписи, мм.</summary>
    public double ValueMm => Nominal ?? LengthMm;

    public string Label => Shown ? Prefix + ValueMm.ToString("0.##", CultureInfo.GetCultureInfo("ru-RU")) + Suffix : "";

    /// <summary>Полка на delta длиннее (направление то же); размер в подписи — тоже.</summary>
    public ProfileSegment Longer(double delta)
    {
        double len = Math.Sqrt(Dx * Dx + Dy * Dy), k = len > 0 ? Math.Max(len + delta, 0.1) / len : 1;
        return this with { Dx = Dx * k, Dy = Dy * k, Nominal = Nominal is double n ? n + delta : null };
    }
}

/// <summary>Деталь полотна: развёртка длина × ширина (WidthText — когда ширина на чертеже не одна: «45÷54», "" — только длина),
/// профиль.</summary>
public sealed record LeafPart(string Key, string TitleKey, double LengthMm, double WidthMm, IReadOnlyList<ProfileSegment> Profile,
                              string? WidthText = null);

/// <summary>Правка детали полотна: поле («length», «width», «seg0»…) на DeltaMm от расчёта по чертежу.</summary>
public sealed record LeafPartEdit(string Key, string Field, double DeltaMm);

/// <summary>Детали полотна по чертежу «Основні деталі дверного блоку» (заказ №499: коробка ПБ-63 880×2050, полотно 820×1970 S55к,
/// лист 0,6). Габарит полотна — как в программе (FrameDimensions: ширина − 30, высота − порог − 7), полотно — на 30 меньше; детали —
/// от полотна (на чертеже 820×1970): так они пересчитываются для любой двери. Коробочки замковые — постоянные. Правки — смещения
/// от расчёта (как полки стоек). Обшивка — деталь полотна в SolidWorks; остальных деталей там пока нет (пользователь, 12.11.2026).</summary>
public static class LeafParts
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>Полотно (без отгиба): ширина и высота, мм.</summary>
    public static (double Width, double Height) Body(double orderWidthMm, double orderHeightMm, int sillHeightMm) =>
        (orderWidthMm - 60, orderHeightMm - sillHeightMm - 37);

    public static IReadOnlyList<LeafPart> For(double orderWidthMm, double orderHeightMm, int sillHeightMm, IReadOnlyList<LeafPartEdit>? edits = null) =>
        Drawn(orderWidthMm, orderHeightMm, sillHeightMm).Select(p => Apply(p, edits ?? [])).ToList();

    private static IReadOnlyList<LeafPart> Drawn(double orderWidthMm, double orderHeightMm, int sillHeightMm)
    {
        var (b, l) = Body(orderWidthMm, orderHeightMm, sillHeightMm);
        // L-профиль: полка вбок, потом вниз (как на чертеже)
        static ProfileSegment[] Angle(double acrossMm, double downMm, string acrossSuffix, string downSuffix, string prefix = "") =>
            [new(acrossMm, 0, prefix, acrossSuffix), new(0, -downMm, prefix, downSuffix)];
        return
        [
            // обшивка: основание (габарит) с разрывом, ступеньки 6 и 15, стенки 55, верхние полки 15 внутрь
            new("skin", "leaf.part.skin", b + 191.5, l + 68,
            [
                new(-15, 0, Shown: false), new(0, -49, Shown: false), new(-15, 0, Shown: false), new(0, -6, Shown: false),
                new(b + 30, 0, Suffix: "±0,5", Break: true),
                new(0, 6), new(-15, 0, Shown: false), new(0, 49, Suffix: "±0,5", Nominal: 55), new(-15, 0, Suffix: "±0,5"),
            ]),
            new("top", "leaf.part.top", b - 1.5, 65, Angle(15, 51.8, "±0,5", "*")),
            new("bottom", "leaf.part.bottom", b - 6.5, 60.5, Angle(15, 47.3, "±0,5", "*")),
            new("cover", "leaf.part.cover", b - 33, 45, Angle(15, 40.8, "±0,5", "*"), "45÷54"),
            new("ski", "leaf.part.ski", b - 70, 45, Angle(25, 21.8, "⁺¹", "*")),
            new("ski.long", "leaf.part.ski.long", l - 40, 45, Angle(25, 21.8, "⁺¹", "*")),
            new("tie", "leaf.part.tie", b - 35, 40, Angle(15, 25, "", "*", "≈"), ""),
            new("lockbox", "leaf.part.lockbox", 151, 100, []),
            new("lockbox.extra", "leaf.part.lockbox.extra", 243, 100, []),
        ];
    }

    private static LeafPart Apply(LeafPart p, IReadOnlyList<LeafPartEdit> edits)
    {
        foreach (var e in edits.Where(e => e.Key == p.Key))
        {
            if (e.Field == "length") p = p with { LengthMm = Math.Round(p.LengthMm + e.DeltaMm, 3) };
            else if (e.Field == "width") p = p with { WidthMm = Math.Round(p.WidthMm + e.DeltaMm, 3), WidthText = p.WidthText == "" ? "" : null };
            else if (e.Field.StartsWith("seg", StringComparison.Ordinal) && int.TryParse(e.Field[3..], out int i) && i >= 0 && i < p.Profile.Count)
                p = p with { Profile = p.Profile.Select((s, k) => k == i ? s.Longer(e.DeltaMm) : s).ToList() };
        }
        return p;
    }

    /// <summary>Введено wanted вместо показанного shown: смещение поля копится (новая правка того же поля заменяет прежнюю).</summary>
    public static FrameConstruction Edit(FrameConstruction c, string key, string field, double shownMm, double wantedMm)
    {
        double had = c.LeafEdits.Where(e => e.Key == key && e.Field == field).Sum(e => e.DeltaMm);
        double delta = Math.Round(had + wantedMm - shownMm, 3);
        var rest = c.LeafEdits.Where(e => !(e.Key == key && e.Field == field));
        return c with { LeafEdits = (Math.Abs(delta) < 1e-9 ? rest : rest.Append(new LeafPartEdit(key, field, delta))).ToList() };
    }

    /// <summary>Правки — текстом свойства («top.length=-1.5;ski.seg0=1»).</summary>
    public static string Format(IReadOnlyList<LeafPartEdit> edits) =>
        string.Join(";", edits.Select(e => $"{e.Key}.{e.Field}={e.DeltaMm.ToString("0.###", CultureInfo.InvariantCulture)}"));

    public static IReadOnlyList<LeafPartEdit> Parse(string? text)
    {
        var list = new List<LeafPartEdit>();
        foreach (var item in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = item.IndexOf('='), dot = eq < 0 ? -1 : item.LastIndexOf('.', eq);
            if (dot <= 0 || !double.TryParse(item[(eq + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double mm)) continue;
            list.Add(new LeafPartEdit(item[..dot], item[(dot + 1)..eq], mm));
        }
        return list;
    }

    /// <summary>Подпись развёртки: «898,5 × 65», «867 × 45÷54», у стяжки — только длина «L = 865».</summary>
    public static string BlankText(LeafPart p)
    {
        string Mm(double v) => v.ToString("0.##", Ru);
        return p.WidthText switch
        {
            "" => $"L = {Mm(p.LengthMm)}",
            { } w => $"{Mm(p.LengthMm)} × {w}",
            null => $"{Mm(p.LengthMm)} × {Mm(p.WidthMm)}",
        };
    }
}
