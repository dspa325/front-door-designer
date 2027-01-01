using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Одно требование условия: номер фурнитуры равен одному из значений («Доп = 1001; 257.2»), не равен им
/// («Накладка ≠ 206; 206.2») или включён компонент («Компонент = Накладки/Зовнішня»; несколько через «;» — любой из них; «Комплект-1@Внутр. откр.» — компонент в этой конфигурации).</summary>
public sealed record CutClause(string Key, IReadOnlyList<double> Values, string Component, bool Negated)
{
    private const double Tolerance = 0.05;   // 257 и 257.2 — разные замки

    internal bool? IsMet(Func<string, double?> number, Func<string, bool> installed)
    {
        bool? met = Component.Length > 0 ? Component.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(installed)
                  : number(Key) is { } now ? Values.Any(v => Math.Abs(v - now) < Tolerance)
                  : null;
        return met is { } m ? m != Negated : null;
    }
}

/// <summary>Условие, при котором вырез нужен: требования через «&amp;», должны выполняться все. Номера приходят в деталь
/// уравнениями «Дизайнера» (эскизы «Керування …»).</summary>
public sealed record CutCondition(IReadOnlyList<CutClause> Clauses)
{
    private const string ComponentKey = "Компонент";

    public static CutCondition? Parse(string? text)
    {
        var clauses = new List<CutClause>();
        foreach (var one in (text ?? "").Split('&'))
        {
            int at = one.IndexOfAny(new[] { '=', '≠' });
            if (at <= 0) return null;
            string key = one[..at].Trim(), value = one[(at + 1)..].Trim();
            bool negated = one[at] == '≠';
            if (key.Length == 0 || value.Length == 0) return null;
            if (key.Equals(ComponentKey, StringComparison.OrdinalIgnoreCase)) { clauses.Add(new CutClause(ComponentKey, Array.Empty<double>(), value, negated)); continue; }
            var values = new List<double>();
            foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!double.TryParse(part.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return null;
                values.Add(number);
            }
            if (values.Count == 0) return null;
            clauses.Add(new CutClause(key, values, "", negated));
        }
        return clauses.Count == 0 ? null : new CutCondition(clauses);
    }

    /// <summary>Нужен ли вырез; null — узнать нельзя (в детали нет такого номера): вырез не трогается.</summary>
    public bool? IsMet(Func<string, double?> number, Func<string, bool> installed)
    {
        bool unknown = false;
        foreach (var clause in Clauses)
            switch (clause.IsMet(number, installed)) { case false: return false; case null: unknown = true; break; }
        return unknown ? null : true;
    }

    /// <summary>Тот ли это компонент: «Накладки/Зовнішня» — любой экземпляр («Накладки-1/Зовнішня-1»), «Засувка-1» — именно этот.</summary>
    public static bool SameComponent(string wanted, string component)
    {
        var w = wanted.Split('/');
        var c = component.Split('/');
        if (w.Length != c.Length) return false;
        for (int i = 0; i < w.Length; i++)
        {
            if (string.Equals(w[i], c[i], StringComparison.OrdinalIgnoreCase)) continue;
            int dash = c[i].LastIndexOf('-');
            if (dash <= 0 || !c[i][(dash + 1)..].All(char.IsDigit) || !string.Equals(w[i], c[i][..dash], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}

/// <summary>Образец выреза из «Бібліотека отворів». Все правила лежат в свойствах файла образца, поэтому новый замок или
/// накладка — это новый файл в библиотеке, а не правка кода:
/// «Деталь» — файл детали, куда вырез ставится (несколько — через «;»); «Умова» — когда нужен (<see cref="CutCondition"/>);
/// «Місце» — после какого элемента дерева (пусто — в конец); «Площина» — на что ставится: имя плоскости или «грань +X»;
/// «Прив'язки» — плоскости детали через «;»; «Формула 01…» — уравнения положения и числа.</summary>
public sealed record CutSample(string Path, string Part, CutCondition When, string After, string Placement,
                               IReadOnlyList<string> References, IReadOnlyList<string> Formulas)
{
    public const string PartKey = "Деталь", WhenKey = "Умова", AfterKey = "Місце", PlacementKey = "Площина", ReferencesKey = "Прив'язки", FormulaKey = "Формула";

    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>Образец по свойствам файла; null — это не образец с правилами (старые файлы библиотеки не трогаются).</summary>
    public static CutSample? From(string path, IReadOnlyDictionary<string, string> properties) => AllFrom(path, properties).FirstOrDefault();

    /// <summary>Один образец на несколько деталей (стойки 3 ПК 100 и 120): для каждой детали — своя запись с теми же правилами.</summary>
    public static IReadOnlyList<CutSample> AllFrom(string path, IReadOnlyDictionary<string, string> properties)
    {
        string Get(string key) => properties.TryGetValue(key, out var v) ? v.Trim() : "";
        var parts = Get(PartKey).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || CutCondition.Parse(Get(WhenKey)) is not { } when) return Array.Empty<CutSample>();
        var formulas = properties.Where(p => p.Key.StartsWith(FormulaKey, StringComparison.Ordinal) && p.Value.Contains('='))
                                 .OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value.Trim()).ToList();
        var references = Get(ReferencesKey).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Select(part => new CutSample(path, part, when, Get(AfterKey), Get(PlacementKey), references, formulas)).ToList();
    }

    private static readonly string[][] SamePlanes = { new[] { "Спереди", "Спереду", "Front Plane" }, new[] { "Сверху", "Зверху", "Top Plane" }, new[] { "Справа", "Праворуч", "Right Plane" } };

    /// <summary>Одна ли это исходная плоскость: в деталях модели они названы то по-украински, то по-русски.</summary>
    public static bool SamePlane(string wanted, string plane) =>
        wanted == plane || SamePlanes.Any(names => names.Contains(wanted) && names.Contains(plane));

    /// <summary>Вставка этого образца в дереве детали: «Виріз під замок-252» → «Виріз під замок-252&lt;1&gt;».</summary>
    public bool Owns(string feature) =>
        feature.StartsWith(Name + "<", StringComparison.Ordinal) && feature.EndsWith('>');

    /// <summary>Левые части уравнений образца — по ним уравнения убираются вместе с вырезом.</summary>
    public IReadOnlyList<string> Targets => Formulas.Select(LeftSide).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Уравнение без пробелов: SolidWorks расставляет их по-своему.</summary>
    public static string Compact(string equation) => string.Concat(equation.Where(c => !char.IsWhiteSpace(c)));

    public static string LeftSide(string equation)
    {
        int at = equation.IndexOf('=');
        return (at < 0 ? equation : equation[..at]).Trim().Trim('"');
    }
}

/// <summary>Что сделать с вырезами одной детали: убрать лишние, вставить недостающие.</summary>
public sealed record CutPlan(IReadOnlyList<CutSample> Remove, IReadOnlyList<CutSample> Insert)
{
    public bool IsEmpty => Remove.Count == 0 && Insert.Count == 0;

    /// <summary>План детали: samples — образцы этой детали, features — имена элементов её дерева. Вырез, про который узнать
    /// нельзя (в детали нет номера), остаётся как есть. Нужный вырез, вставленный не до конца (sound = false: ошибка элемента,
    /// нет его формул) или дважды, сначала убирается; вставится следующим проходом.</summary>
    public static CutPlan For(IEnumerable<CutSample> samples, IReadOnlyCollection<string> features,
                              Func<string, double?> number, Func<string, bool> installed, Func<CutSample, bool>? sound = null)
    {
        var remove = new List<CutSample>();
        var insert = new List<CutSample>();
        foreach (var sample in samples)
        {
            if (sample.When.IsMet(number, installed) is not { } needed) continue;
            int count = features.Count(sample.Owns);
            if (count == 0) { if (needed) insert.Add(sample); }
            else if (!needed || count > 1 || sound?.Invoke(sample) == false) remove.Add(sample);
        }
        return new CutPlan(remove, insert);
    }
}
