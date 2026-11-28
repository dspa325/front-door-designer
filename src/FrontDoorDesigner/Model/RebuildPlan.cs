using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Компонент дерева верхней сборки: файл документа и файл сборки-родителя (null — сама верхняя сборка).</summary>
public sealed record RebuildNode(string Path, string? ParentPath);

/// <summary>Что перестраивать и сохранять после изменения: изменённые документы и все сборки над ними до верхней,
/// снизу вверх, каждый один раз. Остальное дерево (в т. ч. библиотеки) не трогается — SolidWorks не помечает его
/// «изменён» и не просит сохранить.</summary>
public static class RebuildPlan
{
    /// <summary>mirrors — зеркальная деталь → её оригинал (имена файлов): изменённый оригинал тянет за собой зеркало,
    /// которое перестраивается после оригинала.</summary>
    public static List<string> Order(IReadOnlyList<RebuildNode> tree, IEnumerable<string> changed, string topPath,
                                     IReadOnlyDictionary<string, string>? mirrors = null)
    {
        var changedList = changed.ToList();
        var originalOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // путь зеркала → путь оригинала
        if (mirrors is not null)
            foreach (var node in tree)
                if (mirrors.TryGetValue(System.IO.Path.GetFileName(node.Path), out var originalFile) &&
                    changedList.FirstOrDefault(c => string.Equals(System.IO.Path.GetFileName(c), originalFile, StringComparison.OrdinalIgnoreCase)) is { } original)
                {
                    originalOf[node.Path] = original;
                    changedList.Add(node.Path);
                }

        var parents = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in tree)
        {
            if (!parents.TryGetValue(node.Path, out var set)) parents[node.Path] = set = new(StringComparer.OrdinalIgnoreCase);
            set.Add(node.ParentPath ?? topPath);
        }

        var depth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int Depth(string path)
        {
            if (string.Equals(path, topPath, StringComparison.OrdinalIgnoreCase)) return 0;
            if (depth.TryGetValue(path, out int d)) return d;
            depth[path] = 0;   // защита от циклов
            return depth[path] = parents.TryGetValue(path, out var ps) ? ps.Max(Depth) + 1 : 1;
        }

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Up(string path)
        {
            if (!result.Add(path)) return;
            if (parents.TryGetValue(path, out var ps)) foreach (var p in ps) Up(p);
        }
        foreach (var path in changedList) Up(path);
        if (result.Count > 0) result.Add(topPath);

        // зеркало — не глубже своего оригинала и после него
        int SortDepth(string p) => originalOf.TryGetValue(p, out var o) ? Math.Min(Depth(p), Depth(o)) : Depth(p);
        return result.OrderByDescending(SortDepth).ThenBy(p => originalOf.ContainsKey(p) ? 1 : 0)
                     .ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
