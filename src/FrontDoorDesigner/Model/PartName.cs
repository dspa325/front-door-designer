using System;
using System.Collections.Generic;
using System.Text;

namespace FrontDoorDesigner.Model;

/// <summary>Сравнение имён деталей, сборок и компонентов SolidWorks без оглядки на разделители и регистр: пробел, дефис и
/// подчёркивание — одно и то же («Стійка верхня 63 мм» = «Стійка-верхня-2-ПК-63-мм»). Детали в проекте переименовываются,
/// и приложение не должно от этого сбиваться (пользователь, 20.11.2026).</summary>
public static class PartName
{
    /// <summary>Подряд идущие пробелы, дефисы и подчёркивания — один «-», буквы — в нижнем регистре, края без разделителей.</summary>
    public static string Normalize(string name)
    {
        var sb = new StringBuilder(name.Length);
        bool pending = false;
        foreach (char ch in name)
        {
            if (ch is ' ' or '-' or '_' or ' ')
            {
                pending = sb.Length > 0;
                continue;
            }
            if (pending) { sb.Append('-'); pending = false; }
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public static bool Same(string a, string b) => Normalize(a) == Normalize(b);

    /// <summary>Для словарей по имени файла.</summary>
    public static readonly IEqualityComparer<string> Comparer = new NameComparer();

    private sealed class NameComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => x is null || y is null ? ReferenceEquals(x, y) : Same(x, y);
        public int GetHashCode(string obj) => StringComparer.Ordinal.GetHashCode(Normalize(obj));
    }
}
