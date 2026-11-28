using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Services;

/// <summary>Действие над диспетчером уравнений: Index — обновить существующую строку, null — добавить новую.</summary>
public sealed record EquationAction(int? Index, string Equation);

/// <summary>Решает, какие уравнения SolidWorks обновить и какие добавить. Чистая логика без COM — её проверяют тесты.
/// Правила безопасности Live Sync (addMissing = false): документ без маркера Door_Width не меняется,
/// новые переменные не добавляются; совпадающие значения не переписываются, чтобы не перестраивать модель зря.</summary>
public static class EquationPlanner
{
    /// <summary>Переменная-маркер: «наш» документ — тот, где она уже есть.</summary>
    public const string Marker = "Door_Width";

    public static IReadOnlyList<EquationAction> Plan(
        IReadOnlyList<string> existing,
        IReadOnlyList<(string Name, string Expression)> desired,
        bool addMissing)
    {
        var index = new Dictionary<string, (int Index, string Text)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < existing.Count; i++)
        {
            if (TryParseName(existing[i], out var name)) index.TryAdd(name, (i, existing[i]));
        }
        if (!addMissing && !index.ContainsKey(Marker)) return Array.Empty<EquationAction>();

        var updates = new List<EquationAction>();
        var adds = new List<EquationAction>();
        foreach (var (name, expression) in desired)
        {
            string equation = $"\"{name}\" = {expression}";
            if (index.TryGetValue(name, out var current))
            {
                if (Normalize(current.Text) != Normalize(equation)) updates.Add(new EquationAction(current.Index, equation));
            }
            else if (addMissing)
            {
                adds.Add(new EquationAction(null, equation));
            }
        }
        return updates.Concat(adds).ToList();
    }

    /// <summary>Имя переменной из уравнения вида "Name" = …</summary>
    public static bool TryParseName(string equation, out string name)
    {
        name = "";
        int start = equation.IndexOf('"');
        if (start < 0) return false;
        int end = equation.IndexOf('"', start + 1);
        if (end <= start + 1) return false;
        name = equation.Substring(start + 1, end - start - 1);
        return true;
    }

    private static string Normalize(string equation) => equation.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
}
