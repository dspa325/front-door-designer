using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Привязка зеркальной детали в одной её конфигурации: за какой конфигурацией оригинала она следит и состояние ссылки
/// (как его отдаёт SolidWorks: 0 — разорвана, 1 — заблокирована, 4 — действует). ParentConfiguration "" — ссылки на оригинал нет.</summary>
public sealed record MirrorLink(string Configuration, string ParentConfiguration, int Status);

/// <summary>Левая деталь — зеркало правой, а размеры приложение пишет в правую, в ту конфигурацию, которую показывает дверь.
/// Зеркало повторит размер, только если его конфигурация следит за одноимённой конфигурацией оригинала (28.11.2026: у левой
/// замковой стойки обе конфигурации следили за «катаний [тип 5]», у левого полотна все — за «поріг [43 мм]»; высота и порог
/// до левых деталей не доходили).</summary>
public static class MirrorCheck
{
    public const int Broken = 0, Locked = 1;

    /// <summary>Что не так с привязкой; пусто — всё верно. Свои конфигурации зеркала, которых у оригинала нет («За
    /// замовчуванням»), не проверяются: следить им не за чем.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<MirrorLink> links, IReadOnlyCollection<string> originalConfigurations)
    {
        var problems = new List<string>();
        foreach (var group in links.GroupBy(l => l.Configuration))
        {
            if (!originalConfigurations.Contains(group.Key)) continue;
            var live = group.Where(l => l.ParentConfiguration.Length > 0).ToList();
            if (live.Count == 0) { problems.Add($"«{group.Key}»: ссылки на оригинал нет"); continue; }
            if (live.Any(l => l.Status == Broken)) { problems.Add($"«{group.Key}»: ссылка на оригинал разорвана"); continue; }
            if (live.Any(l => l.Status == Locked)) { problems.Add($"«{group.Key}»: ссылка на оригинал заблокирована"); continue; }
            var other = live.Select(l => l.ParentConfiguration).Where(p => p != group.Key).Distinct().ToList();
            if (other.Count > 0)
                problems.Add($"«{group.Key}» следит за {string.Join(", ", other.Select(p => $"«{p}»"))} оригинала, а не за одноимённой");
        }
        return problems;
    }
}
