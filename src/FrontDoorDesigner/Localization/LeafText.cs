using System;
using System.Collections.Generic;
using System.Linq;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Localization;

/// <summary>Подсказка у толщины полотна: из чего толщина сложена и что из штатной фурнитуры к ней не подходит.</summary>
public static class LeafText
{
    public static string Describe(Strings strings, LeafThickness leaf, IReadOnlyList<HardwareFit.Note> notes)
    {
        string head = strings.Format("leaf.total", leaf.TotalMm, leaf.MetalMm, leaf.OuterMdfMm, leaf.InnerMdfMm);
        if (notes.Count == 0) return head + Environment.NewLine + strings["leaf.fits"];
        return string.Join(Environment.NewLine, new[] { head, strings.Format("leaf.design", HardwareFit.DesignLeafMm) }
            .Concat(notes.Select(n => "• " + Line(strings, n))));
    }

    /// <summary>Одна строка предупреждения: «болти накладки М5×109 закороткі на 28 мм — потрібні ≈ М5×137».</summary>
    public static string Line(Strings strings, HardwareFit.Note note)
    {
        string side = note.DeltaMm > 0 ? "short" : "long";
        double by = Math.Abs(note.DeltaMm);
        return note.Item switch
        {
            HardwareFit.Item.Bolts => strings.Format("leaf.bolts." + side, HardwareFit.BoltMm, by, note.NeedMm),
            HardwareFit.Item.Spindle => strings.Format("leaf.spindle." + side, by),
            _ => strings.Format("leaf.cylinder." + side, by),
        };
    }
}
