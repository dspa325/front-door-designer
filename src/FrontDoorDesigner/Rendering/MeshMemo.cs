using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace FrontDoorDesigner.Rendering;

/// <summary>Расчёт по набору сеток деталей (срез, оси и габариты детали, сетки картинки) — из памяти, пока сетки те же.
/// Перекраска и толщина краски сетку не меняют; SolidWorks перестроил деталь — сетка новая, расчёт заново. Ключ — сами
/// списки (по ссылке); память держится, пока жива первая сетка.</summary>
public static class MeshMemo
{
    private static readonly ConditionalWeakTable<object, List<(string Kind, object?[] Keys, object Value)>> Known = new();

    /// <param name="kind">что считается (вместе с параметрами расчёта)</param>
    /// <param name="keys">сетки (и что ещё задаёт расчёт по ссылке); null — «нет», совпадает только с null</param>
    public static T Of<T>(string kind, IReadOnlyList<object?> keys, Func<T> compute) where T : class
    {
        if (keys.Count == 0 || keys[0] is not { } first) return compute();
        var known = Known.GetValue(first, _ => new());
        lock (known)
        {
            foreach (var k in known)
                if (k.Kind == kind && k.Keys.Length == keys.Count && k.Keys.Zip(keys).All(p => ReferenceEquals(p.First, p.Second)))
                    return (T)k.Value;
        }
        var value = compute();   // вне блокировки: расчёт — секунды, другие сетки ждать не должны
        lock (known) known.Add((kind, keys.ToArray(), value));
        return value;
    }

    /// <summary>Ключ набора сеток: треугольники и оцинковка каждой.</summary>
    public static object?[] Keys(IReadOnlyList<RawMesh> meshes) =>
        meshes.Select(m => (object?)m.Triangles).Concat(meshes.Select(m => (object?)m.Bare)).ToArray();
}
