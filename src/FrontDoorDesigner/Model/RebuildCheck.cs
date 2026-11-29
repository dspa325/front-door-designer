using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Элемент документа, который SolidWorks после перестройки пометил ошибкой: файл, имя элемента в дереве,
/// код ошибки SolidWorks (swFeatureError_e).</summary>
public sealed record RebuildProblem(string Document, string Feature, int Code);

/// <summary>Проверка после перестройки: документ с ошибками не сохраняется — иначе сломанная геометрия молча
/// остаётся в файле. Предупреждения сохранению не мешают.</summary>
public static class RebuildCheck
{
    /// <summary>Ошибки из ответа SolidWorks «Что неверно» (GetWhatsWrong): элементы, их коды и признаки «это предупреждение».
    /// Запись без кода или без признака считается ошибкой: лучше не сохранить, чем сохранить сломанное.</summary>
    public static List<RebuildProblem> Errors(string document, IReadOnlyList<string> features, IReadOnlyList<int> codes,
                                              IReadOnlyList<bool> warnings)
    {
        var result = new List<RebuildProblem>();
        for (int i = 0; i < features.Count; i++)
        {
            if (i < warnings.Count && warnings[i]) continue;
            result.Add(new RebuildProblem(document, features[i], i < codes.Count ? codes[i] : 0));
        }
        return result;
    }

    /// <summary>Строка для журнала: «файл: «элемент» (код N), …; файл: …»; сверх limit — «ещё N».</summary>
    public static string Describe(IReadOnlyList<RebuildProblem> problems, int limit = 8)
    {
        var unique = problems.Distinct().ToList();
        var shown = unique.Take(limit).GroupBy(p => p.Document, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(p => $"«{p.Feature}» (код {p.Code})"))}");
        string text = string.Join("; ", shown);
        return unique.Count > limit ? $"{text}; ещё {unique.Count - limit}" : text;
    }
}
