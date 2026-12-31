using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Подходит ли штатная фурнитура к толщине полотна. Комплекты в модели нарисованы под полотно 80 мм (дверь 100: металл
/// 60 + МДФ 10 + 10): болты накладки SAP 101/13 — М5×109, квадрат ручки и цилиндр — той же длины. Полотно толще — они нужны
/// длиннее на ту же разницу, тоньше — короче. Сами детали модель не удлиняет (они покупные) — приложение предупреждает
/// (пользователь, 31.12.2026: «в приложении сделать предупреждение типа короткие болты»).</summary>
public static class HardwareFit
{
    /// <summary>Полотно, под которое нарисованы комплекты, и допуск: в его пределах штатная фурнитура подходит.</summary>
    public const double DesignLeafMm = 80, ToleranceMm = 2;

    /// <summary>Длина болтов накладки в комплекте SAP 101/13 («Болт-М5x109»).</summary>
    public const double BoltMm = 109;

    // по именам включённых компонентов верхней сборки: накладка с болтами, комплект ручек, накладки под цилиндр
    private const string BoltKit = "Комплект-SAP-101-13", HandleKit = "Комплект-ручок";
    private static readonly string[] CylinderKits = { "Комплект-SAP-101-13", "Комплект-SAP-115" };

    public enum Item { Bolts, Spindle, Cylinder }

    /// <summary>Что не подходит: DeltaMm — на сколько деталь должна быть длиннее штатной (минус — короче), NeedMm — нужная длина,
    /// если штатная известна.</summary>
    public sealed record Note(Item Item, double DeltaMm, double? NeedMm);

    /// <summary>installed — включённые компоненты верхней сборки («Комплект-SAP-101-13-1»…): предупреждение только о том, что стоит.</summary>
    public static IReadOnlyList<Note> Check(LeafThickness leaf, IEnumerable<string> installed)
    {
        double delta = Math.Round(leaf.TotalMm - DesignLeafMm, 1);
        if (!double.IsFinite(delta) || Math.Abs(delta) <= ToleranceMm) return Array.Empty<Note>();
        var names = installed.ToList();
        bool Has(string start) => names.Any(n => n.StartsWith(start, StringComparison.OrdinalIgnoreCase));
        var notes = new List<Note>();
        if (Has(BoltKit)) notes.Add(new Note(Item.Bolts, delta, BoltMm + delta));
        if (Has(HandleKit)) notes.Add(new Note(Item.Spindle, delta, null));
        if (CylinderKits.Any(Has)) notes.Add(new Note(Item.Cylinder, delta, null));
        return notes;
    }
}
