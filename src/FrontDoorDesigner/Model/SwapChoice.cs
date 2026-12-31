using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Место на двери, где деталь меняется щелчком (главный экран: «Замки», «Накладки», «Лиштва»).</summary>
public enum SwapSlot { MainLock, ExtraLock, MainPlate, ExtraPlate, Trim }

/// <summary>Деталь на выбор. Key — под каким именем лежит её контур, Picture — картинка карточки (Assets/hardware); null — рисунок.</summary>
public abstract record SwapOption(SwapSlot Slot, string Key, string? Picture);

/// <summary>Броненакладка. Kind — под какой замок (null — «без накладки»: под любой); Number — значение переменной
/// <see cref="LockChoice.PlateVariable"/> для доп. замка; Component — комплект «Дизайнера»; Look — чем отличается от соседней.</summary>
public sealed record PlateOption(LockPlace Place, string Key, string Title, string Look, LockKind? Kind, int Number, string? Component, string? Picture)
    : SwapOption(Place == LockPlace.Main ? SwapSlot.MainPlate : SwapSlot.ExtraPlate, Key, Picture);

/// <summary>Накладки двери 100. У доп. замка комплект включают уравнения модели по переменной и роду замка; у основного переменной нет —
/// включён один комплект из трёх, остальные погашены.</summary>
public static class PlateChoice
{
    private const string Round = "Комплект-SAP-101-13", Black115 = "Комплект-SAP-115-Cuadro-BLACK", Cup115 = "Комплект-SAP-115-Cuadro-BLACK-з-чашкою",
        Oval = "S.A.P. 206", Black215 = "Комплект-SAP-215-Cuadro-BLACK", Deep215 = "Комплект-SAP-215-Cuadro-BLACK-глибока";

    public static IReadOnlyList<PlateOption> Main { get; } = new PlateOption[]
    {
        new(LockPlace.Main, "101", "S.A.P. 101-13", "plate.round", LockKind.Cylinder, 0, Round + "-1", "p101"),
        new(LockPlace.Main, "115", "S.A.P. 115", "Cuadro BLACK", LockKind.Cylinder, 0, Black115 + "-1", "p115"),
        new(LockPlace.Main, "115c", "S.A.P. 115", "plate.cup", LockKind.Cylinder, 0, Cup115 + "-1", "p115c"),
    };

    public static IReadOnlyList<PlateOption> Extra { get; } = new PlateOption[]
    {
        new(LockPlace.Extra, "101", "S.A.P. 101-13", "plate.round", LockKind.Cylinder, LockChoice.StandardPlate, Round + "-2", "p101"),
        new(LockPlace.Extra, "115", "S.A.P. 115", "Cuadro BLACK", LockKind.Cylinder, 115, Black115 + "-2", "p115"),
        new(LockPlace.Extra, "115c", "S.A.P. 115", "plate.cup", LockKind.Cylinder, 1150, Cup115 + "-2", "p115c"),
        new(LockPlace.Extra, "206", "S.A.P. 206", "plate.oval", LockKind.Lever, LockChoice.StandardPlate, Oval + "-1", "p206"),
        new(LockPlace.Extra, "215", "S.A.P. 215", "Cuadro BLACK", LockKind.Lever, 215, Black215 + "-1", "p215"),
        new(LockPlace.Extra, "215g", "S.A.P. 215", "plate.deep", LockKind.Lever, 2150, Deep215 + "-1", "p215g"),
        new(LockPlace.Extra, "none", "", "", null, 1, null, null),
    };

    public static IReadOnlyList<PlateOption> For(LockPlace place) => place == LockPlace.Main ? Main : Extra;

    /// <summary>Накладка годится к замку этого рода; замка нет — накладки нет.</summary>
    public static bool Fits(PlateOption option, LockKind kind) => kind != LockKind.None && (option.Kind is null || option.Kind == kind);

    /// <summary>Накладка показанной двери по имени её комплекта; комплекта нет — «без накладки» (у основного замка такой нет — null).</summary>
    public static PlateOption? Installed(LockPlace place, string? component) => string.IsNullOrWhiteSpace(component)
        ? For(place).FirstOrDefault(o => o.Component is null)
        : For(place).FirstOrDefault(o => o.Component is { } own && HardwareNames.Bare(own) == HardwareNames.Bare(component));
}

/// <summary>Стиль лиштвы — конфигурация сборки «Лиштва», которой она стоит в двери.</summary>
public sealed record TrimOption(string Configuration) : SwapOption(SwapSlot.Trim, Configuration, null);

/// <summary>Стили лиштвы — одни и те же у всех типов дверей.</summary>
public static class TrimChoice
{
    public const string Component = "Лиштва";
    public const string OnTop = "Горизонтально", Between = "Сіті", Mitre = "Під 45";

    public static IReadOnlyList<TrimOption> All { get; } = new TrimOption[] { new(OnTop), new(Between), new(Mitre) };

    /// <summary>Стиль по самой двери: верхняя во всю ширину, боковые до самого верха — «Під 45»; только верхняя — «Горизонтально»;
    /// только боковые — «Сіті». Размеры в мм; меньше 5 мм не считается.</summary>
    public static TrimOption? Installed(double fullWidth, double topWidth, double topEdge, double sideEdge)
    {
        bool wide = topWidth > fullWidth - 5, tall = sideEdge > topEdge - 5;
        return wide || tall ? All.First(o => o.Configuration == (wide && tall ? Mitre : wide ? OnTop : Between)) : null;
    }
}
