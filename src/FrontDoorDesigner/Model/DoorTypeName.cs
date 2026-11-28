using System;
using System.Collections.Generic;
using System.Linq;
﻿using System.Globalization;
using System.Text.RegularExpressions;

namespace FrontDoorDesigner.Model;

/// <summary>Тип двери, прочитанный из имени конфигурации SolidWorks: «2 ПК 63 мм» — 2 контура уплотнения, профиль 63 мм.</summary>
public sealed record DoorTypeName(int Contours, int ProfileMm)
{
    private static readonly Regex Pattern = new(@"^\s*(\d+)\s*ПК\s*(\d+)\s*мм", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static DoorTypeName? Parse(string name)
    {
        var m = Pattern.Match(name ?? "");
        if (!m.Success) return null;
        return new DoorTypeName(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>Начало имени компонента двери этого типа в верхней сборке: «2 ПК 63 мм» → «2-ПК-63-мм» («2-ПК-63-мм-1»).</summary>
    public string ComponentPrefix => $"{Contours}-ПК-{ProfileMm}-мм";

    /// <summary>Типы, которые в SolidWorks уже есть: конфигурация, для которой в верхней сборке есть компонент её двери
    /// (пользователь: «если в solidworks типа еще нет его не показываем»). В сборке нет ни одной двери — все конфигурации.</summary>
    public static IReadOnlyList<string> BuiltTypes(IEnumerable<string> configurations, IEnumerable<string> components)
    {
        var names = configurations.ToList();
        var parts = components.ToList();
        var built = names.Where(n => Parse(n) is { } t &&
                                     parts.Any(c => c.StartsWith(t.ComponentPrefix + "-", StringComparison.OrdinalIgnoreCase) ||
                                                    c.Equals(t.ComponentPrefix, StringComparison.OrdinalIgnoreCase))).ToList();
        return built.Count > 0 ? built : names;
    }

    /// <summary>Типы в списке приложения: те, что уже есть, и всегда активная конфигурация SolidWorks — даже без двери
    /// (пользователь: «если типа нет, пускай включает конфигурацию и показывает все что есть»). Порядок — как у конфигураций.</summary>
    public static IReadOnlyList<string> ShownTypes(IEnumerable<string> configurations, IEnumerable<string> components, string? active)
    {
        var names = configurations.ToList();
        var shown = BuiltTypes(names, components);
        if (string.IsNullOrEmpty(active) || shown.Contains(active) || !names.Contains(active)) return shown;
        return names.Where(n => n == active || shown.Contains(n)).ToList();
    }
}
