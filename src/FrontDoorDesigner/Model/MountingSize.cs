using System;
﻿using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace FrontDoorDesigner.Model;

/// <summary>Монтажный размер из заказа (поля ширины и высоты) ↔ размер рамы по ушкам в модели SolidWorks.
/// Припуски — из таблицы производства по сериям профиля: S63 — ширина +2 мм (860 → 862), высота без изменений.
/// Для серий без таблицы размеры не меняются.</summary>
public static class MountingSize
{
    private static readonly Dictionary<int, (double Width, double Height)> Allowance = new()
    {
        [63] = (2, 0),
    };

    // пределы монтажных размеров по сериям (ширина и высота, мм); S63 — расширены по решению заказчика 27.10.2026
    private static readonly Dictionary<int, (int MinWidth, int MaxWidth, int MinHeight, int MaxHeight)> Table = new()
    {
        [63] = (680, 1200, 1900, 2300),
    };

    /// <summary>Пределы полей ширины и высоты: по таблице серии, для серий без таблицы — из каталога конфигуратора.</summary>
    public static (int MinWidth, int MaxWidth, int MinHeight, int MaxHeight) Limits(int? profileMm, ConstructionType construction) =>
        profileMm is int p && Table.TryGetValue(p, out var t) ? t
            : (DoorLayout.MinWidth(construction), DoorLayout.MaxWidth(construction), DoorLayout.MinHeight(construction), DoorLayout.MaxHeight(construction));

    private static readonly Regex ProfileInTitle = new(@"(\d{2,3})\s*мм", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsKnown(int? profileMm) => profileMm is int p && Allowance.ContainsKey(p);

    public static (double WidthMm, double HeightMm) ToFrame(int? profileMm, double widthMm, double heightMm)
    {
        var (w, h) = AllowanceOf(profileMm);
        return (widthMm + w, heightMm + h);
    }

    public static (double WidthMm, double HeightMm) FromFrame(int? profileMm, double widthMm, double heightMm)
    {
        var (w, h) = AllowanceOf(profileMm);
        return (widthMm - w, heightMm - h);
    }

    /// <summary>Профиль серии: из имени типа («2 ПК 63 мм»), иначе из имени документа («Рама 63 мм»).
    /// Конфигурации рамы («…[поріг 43 мм]») для этого не годятся — там размер порога.</summary>
    public static int? ProfileOf(string configuration, string document)
    {
        if (DoorTypeName.Parse(configuration) is { } type) return type.ProfileMm;
        var m = ProfileInTitle.Match(document ?? "");
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>S100: монтажный размер по фактической раме (таблица «для менеджеров»): ширина 740…1000 — фактическая на 2 больше,
    /// 1010…1115 — без припуска; высота — фактическая на 2 меньше, но 2050 → 2053 (выделено в таблице).</summary>
    public static (int Width, int Height) S100FromFrame(double actualWidthMm, double actualHeightMm)
    {
        double w = actualWidthMm - 2 is >= 740 and <= 1000.5 ? actualWidthMm - 2 : actualWidthMm;
        double h = Math.Abs(actualHeightMm - 2053) < 0.5 ? 2050 : actualHeightMm + 2;
        return ((int)Math.Round(w), (int)Math.Round(h));
    }

    private static (double Width, double Height) AllowanceOf(int? profileMm) =>
        profileMm is int p && Allowance.TryGetValue(p, out var a) ? a : (0, 0);

    /// <summary>Фактический монтажный размер по размеру из заказа — таблицы производства «Монтажна ширина / висота фактична»
    /// (фото пользователя, 29.11.2026). Колонки таблиц → типы дверей:
    /// <list type="bullet">
    /// <item>S63 (2 ПК 63): ширина +2, высота та же;</item>
    /// <item>S60 / S75 / S100 (2 ПК 100): ширина +2 (в таблице 760…1000; больше 1000 — без припуска, по прежней таблице «для
    /// менеджеров»), высота −2, но 2050 → 2053 (выделено в таблице);</item>
    /// <item>S90 «ва» (2 ПК 90): ширина та же, высота −1;</item>
    /// <item>S100 / S120 П-3К (3 ПК 100, 3 ПК 120): ширина +2, высота та же.</item>
    /// </list>
    /// Тип без колонки в таблице — null.</summary>
    public static (int WidthMm, int HeightMm)? Actual(DoorTypeName type, int widthMm, int heightMm) => (type.Contours, type.ProfileMm) switch
    {
        (2, 63) => (widthMm + 2, heightMm),
        (2, 100) => (widthMm is >= 740 and <= 1000 ? widthMm + 2 : widthMm, heightMm == 2050 ? 2053 : heightMm - 2),
        (2, 90) => (widthMm, heightMm - 1),
        (3, 100 or 120) => (widthMm + 2, heightMm),
        _ => null,
    };

    /// <summary>Обратно к <see cref="Actual"/>: размер из заказа по фактическому (чтение размера из модели). Тип без колонки — null.</summary>
    public static (int WidthMm, int HeightMm)? Order(DoorTypeName type, int actualWidthMm, int actualHeightMm) => (type.Contours, type.ProfileMm) switch
    {
        (2, 63) => (actualWidthMm - 2, actualHeightMm),
        (2, 100) => (actualWidthMm - 2 is >= 740 and <= 1000 ? actualWidthMm - 2 : actualWidthMm, actualHeightMm == 2053 ? 2050 : actualHeightMm + 2),
        (2, 90) => (actualWidthMm, actualHeightMm + 1),
        (3, 100 or 120) => (actualWidthMm - 2, actualHeightMm),
        _ => null,
    };
}
