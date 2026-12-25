using System;
using System.Collections.Generic;
using System.Globalization;

namespace FrontDoorDesigner.Model;

/// <summary>Правка детали полотна: поле («length», «width», «seg0»…) на DeltaMm от расчёта по чертежу.</summary>
public sealed record LeafPartEdit(string Key, string Field, double DeltaMm);

/// <summary>Правки деталей полотна — текст свойства верхней сборки («top.length=-1.5;ski.seg0=1»).</summary>
public static class LeafParts
{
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
}
