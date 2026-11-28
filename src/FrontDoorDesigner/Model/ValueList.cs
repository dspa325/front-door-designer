using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Список с равенством по содержимому — для полей-списков в записях конфигурации: иначе две одинаковые
/// конфигурации (до и после сохранения в файл) не равны, а Live Sync считает каждую как изменение.</summary>
public sealed class ValueList<T> : IReadOnlyList<T>
{
    private readonly T[] _items;

    public ValueList(IEnumerable<T>? items) => _items = items?.ToArray() ?? [];

    public T this[int index] => _items[index];
    public int Count => _items.Length;
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

    public override bool Equals(object? obj) => obj is IEnumerable<T> other && _items.SequenceEqual(other);

    public override int GetHashCode()
    {
        int h = 17;
        foreach (var item in _items) h = h * 31 + (item?.GetHashCode() ?? 0);
        return h;
    }
}
