using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FrontDoorDesigner.Model;

/// <summary>Замок цилиндровый, сувальдный или его нет.</summary>
public enum LockKind { Cylinder, Lever, None }

/// <summary>Основной (нижний) и дополнительный (верхний) замок двери.</summary>
public enum LockPlace { Main, Extra }

/// <summary>Замок на выбор: конфигурация сборки «Осн. замок» / «Доп. замок», название и картинка (Assets/hardware).</summary>
public sealed record LockOption(LockPlace Place, string Configuration, string Title, LockKind Kind, string? Picture)
    : SwapOption(Place == LockPlace.Main ? SwapSlot.MainLock : SwapSlot.ExtraLock, Configuration, Picture);

/// <summary>Замки двери 100: быстрая смена на главном экране (пользователь, 31.12.2026). Замок в модели — конфигурация своей сборки;
/// накладка, засувка и номера вырезов следуют за ним уравнениями «Дизайнера», сами вырезы — библиотечные (<see cref="Services.CutSync"/>).</summary>
public static class LockChoice
{
    public const string MainComponent = "Осн. замок", ExtraComponent = "Доп. замок";

    /// <summary>Переменная «Дизайнера»: какая накладка у дополнительного замка; 206 — штатная: к сувальдному встаёт S.A.P. 206,
    /// к цилиндровому — S.A.P. 101-13.</summary>
    public const string PlateVariable = "Накладка доп. замка";
    public const int StandardPlate = 206;

    public static IReadOnlyList<LockOption> Main { get; } = new LockOption[]
    {
        new(LockPlace.Main, "KALE 252", "KALE 252", LockKind.Cylinder, "k252"),
        new(LockPlace.Main, "S.A.P 12.11", "S.A.P 12.11", LockKind.Cylinder, "s1211"),
    };

    public static IReadOnlyList<LockOption> Extra { get; } = new LockOption[]
    {
        new(LockPlace.Extra, "KALE 257", "KALE 257", LockKind.Cylinder, "k257c"),
        new(LockPlace.Extra, "Замок (сув.) KALE 257", "KALE 257", LockKind.Lever, "k257s"),
        new(LockPlace.Extra, "S.A.P 10.01", "S.A.P 10.01", LockKind.Lever, "s1001"),
        new(LockPlace.Extra, "Без замка", "", LockKind.None, null),
    };

    public static IReadOnlyList<LockOption> For(LockPlace place) => place == LockPlace.Main ? Main : Extra;

    public static string ComponentOf(LockPlace place) => place == LockPlace.Main ? MainComponent : ExtraComponent;

    /// <summary>Комплект накладки: уходит из двери и приходит вместе с замком.</summary>
    public static bool IsPlateKit(string component) =>
        component.StartsWith("S.A.P.", StringComparison.OrdinalIgnoreCase) || component.StartsWith("Комплект-SAP", StringComparison.OrdinalIgnoreCase);

    /// <summary>Замки меняются там, где вырезы полотна следуют за замком: двери 2 ПК 100, 3 ПК 100 и 3 ПК 120.</summary>
    public static bool CanSwap(string? doorType) => doorType is not null &&
        new[] { "2 ПК 100", "3 ПК 100", "3 ПК 120" }.Any(t => doorType.StartsWith(t, StringComparison.OrdinalIgnoreCase));

    /// <summary>Замок показанной двери по имени его детали («Замок (сув.) S.A.P 10.01-1»); детали нет — «Без замка» (у основного — null).</summary>
    public static LockOption? Installed(LockPlace place, string? component)
    {
        if (string.IsNullOrWhiteSpace(component)) return For(place).FirstOrDefault(o => o.Kind == LockKind.None);
        var (title, kind) = HardwareNames.Lock(component);
        return For(place).FirstOrDefault(o => o.Kind == kind && string.Equals(o.Title, title, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Подходит ли накладка, выбранная переменной, к новому доп. замку: 115 — только под цилиндр, 215 — только под сувальдный.
    /// Не подходит — вернуть штатную, иначе замок останется без накладки.</summary>
    public static bool PlateFits(int plate, LockKind kind) => kind switch
    {
        LockKind.Cylinder => plate is not (215 or 2150),
        LockKind.Lever => plate is not (115 or 1150),
        _ => true,
    };
}

/// <summary>Имена компонентов модели — как их называют люди: «Комплект-SAP-101-13-1» → «S.A.P. 101-13».</summary>
public static class HardwareNames
{
    /// <summary>Имя без номера экземпляра.</summary>
    public static string Bare(string component) => Regex.Replace(component.Trim(), @"-\d+$", "");

    /// <summary>«Замок (цил.) KALE 252-1» → KALE 252, цилиндровый.</summary>
    public static (string Title, LockKind Kind) Lock(string component)
    {
        string name = Bare(component);
        var kind = name.Contains("(цил", StringComparison.OrdinalIgnoreCase) ? LockKind.Cylinder : LockKind.Lever;
        return (Regex.Replace(name, @"^\s*Замок\s*(\([^)]*\))?\s*", "", RegexOptions.IgnoreCase).Trim(), kind);
    }

    /// <summary>Накладка или ручка: номер S.A.P. из имени комплекта; номера нет — имя как есть.</summary>
    public static string Kit(string component)
    {
        string name = Bare(component);
        return Regex.Match(name, @"S\.?A\.?P\.?[-\s]*(\d+(?:-\d+)?)", RegexOptions.IgnoreCase) is { Success: true } m ? "S.A.P. " + m.Groups[1].Value : name;
    }
}
