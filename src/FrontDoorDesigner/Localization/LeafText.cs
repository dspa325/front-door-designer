using System;
using System.Collections.Generic;
using System.Linq;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Localization;

/// <summary>Подсказка у толщины полотна: из чего толщина сложена, что из штатной фурнитуры к ней не подходит и какие длины брать.</summary>
public static class LeafText
{
    public static string Describe(Strings strings, LeafThickness leaf, IReadOnlyList<HardwareFit.Note> notes)
    {
        var lines = new List<string> { strings.Format("leaf.total", leaf.TotalMm, leaf.MetalMm, leaf.OuterMdfMm, leaf.InnerMdfMm, leaf.RecessMm) };
        lines.Add(notes.Any(n => n.Warns) ? strings.Format("leaf.design", HardwareFit.DesignLeafMm) : strings["leaf.fits"]);
        lines.AddRange(notes.Select(n => (n.Warns ? "⚠ " : "• ") + Line(strings, n)));
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Одна строка: «болти накладки: потрібно 114 мм, штатний М5×109 закороткий на 5 мм — брати М5×120».</summary>
    public static string Line(Strings strings, HardwareFit.Note note) => note.Item switch
    {
        HardwareFit.Item.Bolts => note.Warns ? strings.Format("leaf.bolts.short", note.NeedMm, HardwareFit.BoltMm, note.OffMm, note.BuyMm)
            : note.NeedMm > HardwareFit.BoltMm - 1 ? strings.Format("leaf.bolts.fits", HardwareFit.BoltMm) : strings.Format("leaf.bolts.ok", note.NeedMm, HardwareFit.BoltMm),
        HardwareFit.Item.Spindle => strings.Format("leaf.spindle", note.NeedMm, note.BuyMm),
        HardwareFit.Item.LatchRod => note.OffMm == 0 ? strings.Format("leaf.latch.ok", HardwareFit.LatchRodMm)
            : strings.Format(note.OffMm > 0 ? "leaf.latch.short" : "leaf.latch.long", HardwareFit.LatchRodMm, Math.Abs(note.OffMm), note.NeedMm),
        _ => strings.Format("leaf.cylinder", note.OuterMm, note.InnerMm, note.OuterMm + note.InnerMm),
    };
}
