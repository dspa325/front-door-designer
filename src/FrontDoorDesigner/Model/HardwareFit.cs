using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Фурнитура, стоящая в полотне, — по модели, мм. Installed — включённые компоненты верхней сборки
/// («Комплект-SAP-101-13-1»…). Расстояния — до ТЫЛА накладок МДФ, поэтому от толщины листа не зависят: LockOuterMm и LockInnerMm —
/// от оси цилиндра (середины корпуса замка) наружу и внутрь, LatchInnerMm — от оси задвижки внутрь. Cylinders — накладки,
/// сквозь которые проходит цилиндр. Не прочитано — null.</summary>
public sealed record LeafHardware(IReadOnlyList<string> Installed, double? LockOuterMm = null, double? LockInnerMm = null,
                                  double? LatchInnerMm = null, IReadOnlyList<CylinderPlate>? Cylinders = null)
{
    public static LeafHardware None { get; } = new(Array.Empty<string>());
}

/// <summary>Накладка под цилиндр: на сколько она выступает над лицом МДФ снаружи и изнутри.</summary>
public sealed record CylinderPlate(string Name, double OutsideMm, double InsideMm);

/// <summary>Какая фурнитура нужна полотну такой толщины и подходит ли штатная (пользователь, 31.12.2026: «в приложении сделать
/// предупреждение типа короткие болты»). Комплекты в модели нарисованы под полотно двери 100 — 75,4 мм (металл 60,
/// МДФ 10 + 10, внутренняя утоплена на 4,6).
/// Сами детали модель не удлиняет (они покупные) — приложение называет нужную длину и ближайшую покупную.</summary>
public static class HardwareFit
{
    /// <summary>Полотно, под которое нарисованы комплекты, и допуск: в его пределах штатная фурнитура подходит.</summary>
    public const double DesignLeafMm = 75.4, ToleranceMm = 2;

    /// <summary>Болты накладки SAP 101/13: штатный М5×109; в модели двери 100 болт от головки до конца — 89,4 мм (заходит во
    /// внутреннюю накладку на 8 мм), лишнее отрезают. Полотно толще — нужно длиннее на ту же разницу; нехватка до 2 мм — не помеха:
    /// болт держится в накладке шестью миллиметрами резьбы.</summary>
    public const double BoltMm = 109, BoltAtDesignMm = 89.4;

    /// <summary>Квадрат ручки: на сколько он заходит в каждую ручку. В модели квадрата нет — принято 20 мм.</summary>
    public const double SpindleGripMm = 20;

    /// <summary>Квадрат поворотника задвижки (8×8×77): от лица внутреннего МДФ он уходит в полотно на 65,5 мм; поводок, который он
    /// вращает, — толщиной 6 мм по оси задвижки; наружная обшивка вместе с зазором — 1 мм.</summary>
    public const double LatchRodMm = 77, LatchReachMm = 65.5, LatchCamHalfMm = 3, OuterSkinMm = 1;

    /// <summary>Покупные длины: болты и квадраты — до 100 через 5 мм, дальше через 10; цилиндр — каждая сторона через 5 мм.</summary>
    public const int CylinderStepMm = 5;

    /// <summary>Цилиндр снаружи не должен торчать из накладки: допускается до 2 мм, утопить можно.</summary>
    public const double CylinderProudMm = 2;

    private const string BoltKit = "Комплект-SAP-101-13", HandleKit = "Комплект-ручок", LatchKit = "Засувка";

    /// <summary>Накладки, сквозь которые проходит цилиндр (по началу имени компонента).</summary>
    public static bool IsCylinderPlate(string component) =>
        component.StartsWith("Комплект-SAP-101-13", StringComparison.OrdinalIgnoreCase) ||
        component.StartsWith("Комплект-SAP-115", StringComparison.OrdinalIgnoreCase);

    public enum Item { Bolts, Spindle, LatchRod, Cylinder }

    /// <summary>Что нужно этому полотну. NeedMm — расчётная длина; BuyMm — ближайшая покупная не короче; OffMm — на сколько
    /// штатная деталь короче (плюс) или длиннее (минус) нужного, 0 — подходит. Цилиндр — стороны OuterMm / InnerMm от оси.</summary>
    public sealed record Note(Item Item, double OffMm, double NeedMm = 0, int BuyMm = 0, int OuterMm = 0, int InnerMm = 0)
    {
        // длинный квадрат поворотника просто подрезают, как и болт, — это не помеха
        public bool Warns => Item == Item.LatchRod ? OffMm > 0 : OffMm != 0;
    }

    /// <summary>Ближайшая покупная длина не короче нужной.</summary>
    public static int Buy(double needMm)
    {
        int step = needMm <= 100 ? 5 : 10;
        return (int)Math.Ceiling(Math.Round(needMm, 1) / step) * step;
    }

    public static IReadOnlyList<Note> Check(LeafThickness leaf, LeafHardware hardware)
    {
        double delta = Math.Round(leaf.TotalMm - DesignLeafMm, 1);
        if (!double.IsFinite(delta)) return Array.Empty<Note>();
        bool Has(string start) => hardware.Installed.Any(n => n.StartsWith(start, StringComparison.OrdinalIgnoreCase));
        var notes = new List<Note>();
        if (Has(BoltKit))
        {
            // болт длиннее нужного укорачивают — это не помеха; короче — не достанет до внутренней накладки
            double need = Math.Round(BoltAtDesignMm + delta, 1), off = Math.Round(need - BoltMm, 1);
            notes.Add(new Note(Item.Bolts, off > ToleranceMm ? off : 0, need, Buy(need)));
        }
        if (Has(HandleKit))
        {
            double need = leaf.TotalMm + 2 * SpindleGripMm;
            notes.Add(new Note(Item.Spindle, Math.Abs(delta) > ToleranceMm ? delta : 0, need, Buy(need)));
        }
        if (Has(LatchKit) && hardware.LatchInnerMm is double latch)
        {
            // не достаёт до дальней стороны поводка — короткий; упирается в наружную обшивку — длинный
            double least = latch + leaf.InnerMdfMm + LatchCamHalfMm, most = leaf.BetweenMm + leaf.InnerMdfMm - OuterSkinMm;
            double off = LatchReachMm < least ? least - LatchReachMm : LatchReachMm > most ? most - LatchReachMm : 0;
            off = Math.Round(off, 1);
            notes.Add(new Note(Item.LatchRod, off, LatchRodMm + off));
        }
        if (hardware is { LockOuterMm: double lockOuter, LockInnerMm: double lockInner })
            foreach (var sides in (hardware.Cylinders ?? Array.Empty<CylinderPlate>())
                         .Select(p => (Outer: Down(lockOuter + leaf.OuterMdfMm + p.OutsideMm), Inner: Up(lockInner + leaf.InnerMdfMm + p.InsideMm))).Distinct())
                notes.Add(new Note(Item.Cylinder, Math.Abs(delta) > ToleranceMm ? delta : 0, sides.Outer + sides.Inner, 0, sides.Outer, sides.Inner));
        return notes;
    }

    // снаружи — самая длинная сторона, что не торчит из накладки; изнутри — самая короткая, что до лица накладки достаёт
    private static int Down(double mm) => (int)Math.Floor(Math.Round(mm + CylinderProudMm, 1) / CylinderStepMm) * CylinderStepMm;

    private static int Up(double mm) => (int)Math.Ceiling(Math.Round(mm - CylinderProudMm, 1) / CylinderStepMm) * CylinderStepMm;
}
