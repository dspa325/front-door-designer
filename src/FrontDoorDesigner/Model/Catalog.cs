using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace FrontDoorDesigner.Model;

public enum FinishKind { Wood, Ral }

/// <summary>Рисунок дерева: шпон радиального распила или спил (плёнка МДФ «Спил дерева»: доски, соборные кольца, сучки, следы пилы).</summary>
public enum WoodGrain { Veneer, Sawn }

public enum HandleStyle { Lever, BarRound, BarSquare, Flush }

public sealed class Finish
{
    public Finish(string id, string name, string code, FinishKind kind, string baseHex, string? darkHex = null, string? lightHex = null,
        WoodGrain grain = WoodGrain.Veneer)
    {
        Id = id;
        Grain = grain;
        Name = name;
        Code = code;
        Kind = kind;
        Base = Hex(baseHex);
        Dark = darkHex is null ? Base : Hex(darkHex);
        Light = lightHex is null ? Base : Hex(lightHex);
    }

    public string Id { get; }
    public string Name { get; }
    public string Code { get; }
    public FinishKind Kind { get; }
    public WoodGrain Grain { get; }
    public Color Base { get; }
    public Color Dark { get; }
    public Color Light { get; }

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}

public sealed class HandleOption
{
    public HandleOption(string id, string name, string series, string spec, int lengthMm, HandleStyle style)
    {
        Id = id;
        Name = name;
        Series = series;
        Spec = spec;
        LengthMm = lengthMm;
        Style = style;
    }

    public string Id { get; }
    public string Name { get; }
    public string Series { get; }
    public string Spec { get; }
    public int LengthMm { get; }
    public HandleStyle Style { get; }
}

public sealed class DoorModel
{
    public DoorModel(string code, string name, string description, int inlayCount, bool glassStrip)
    {
        Code = code;
        Name = name;
        Description = description;
        InlayCount = inlayCount;
        GlassStrip = glassStrip;
    }

    public string Code { get; }
    public string Name { get; }
    public string Description { get; }
    public int InlayCount { get; }
    public bool GlassStrip { get; }
}

public static class Catalog
{
    public static IReadOnlyList<DoorModel> Models { get; } = new[]
    {
        new DoorModel("ДМ-101", "Линеа", "Одна сквозная накладка из нержавеющей стали.", 1, false),
        new DoorModel("ДМ-103", "Стрела", "Три горизонтальные накладки, строгий ритм.", 3, false),
        new DoorModel("ДМ-110", "Меридиан", "Гладкое полотно с вертикальным остеклением.", 0, true),
        new DoorModel("ДМ-118", "Фасет", "Пять тонких накладок, графичный фасад.", 5, false),
        new DoorModel("ДМ-124", "Квадра", "Две накладки и узкая стеклянная вставка.", 2, true),
        new DoorModel("ДМ-130", "Монолит", "Чистая плоскость без декора.", 0, false),
    };

    /// <summary>МДФ по умолчанию (пользователь, 19.11.2026: «МДФ сделай текстурой спил дерева медовый»).</summary>
    public const string HoneySawnId = "honey-sawn";

    public static IReadOnlyList<Finish> Finishes { get; } = new[]
    {
        new Finish(HoneySawnId, "Спил дерева медовый", "МДФ · плівка", FinishKind.Wood, "#C98B3C", "#8A5418", "#EDBF73", WoodGrain.Sawn),
        new Finish("walnut", "Орех тёмный", "ДД-416 · шпон", FinishKind.Wood, "#4A2E1C", "#24140A", "#76502F"),
        new Finish("oak", "Дуб золотой", "ДД-402 · шпон", FinishKind.Wood, "#9A6A3A", "#5E3B1C", "#C8955D"),
        new Finish("wenge", "Венге", "ДД-431 · шпон", FinishKind.Wood, "#33251C", "#160E0A", "#5A4232"),
        new Finish("teak", "Тик", "ДД-420 · шпон", FinishKind.Wood, "#7A4A26", "#4A2812", "#A9733F"),
        new Finish("ral7016", "Антрацит", "RAL 7016 FS MATT", FinishKind.Ral, "#383E42"),
        new Finish("ral9005", "Чёрный", "RAL 9005 FS MATT", FinishKind.Ral, "#141516"),
        new Finish("ral8022", "Чёрно-коричневый", "RAL 8022 FS MATT", FinishKind.Ral, "#2B2523"),
        new Finish("ral7039", "Кварцевый серый", "RAL 7039 FS MATT", FinishKind.Ral, "#6C6960"),
        new Finish("ral7035", "Светло-серый", "RAL 7035", FinishKind.Ral, "#C5CAC6"),
        new Finish("ral9016", "Транспортный белый", "RAL 9016", FinishKind.Ral, "#F1F0EA"),
    };

    public static IReadOnlyList<HandleOption> Handles { get; } = new[]
    {
        new HandleOption("std", "Стандартный гарнитур", "Гарнитур", "Нажимной, нерж. сталь", 0, HandleStyle.Lever),
        new HandleOption("s60-1200", "Штанга круглая", "Серия 60", "Ø32 · L 1200 мм", 1200, HandleStyle.BarRound),
        new HandleOption("s60-1600", "Штанга круглая", "Серия 60", "Ø32 · L 1600 мм", 1600, HandleStyle.BarRound),
        new HandleOption("s70-1200", "Штанга прямоугольная", "Серия 70", "40×20 · L 1200 мм", 1200, HandleStyle.BarSquare),
        new HandleOption("s70-1800", "Штанга прямоугольная", "Серия 70", "40×20 · L 1800 мм", 1800, HandleStyle.BarSquare),
        new HandleOption("s80-1000", "Утопленная с подсветкой", "Серия 80", "LED · L 1000 мм", 1000, HandleStyle.Flush),
    };

    public static DoorModel FindModel(string code) => Models.FirstOrDefault(m => m.Code == code) ?? Models[1];
    public static Finish FindFinish(string id) => Finishes.FirstOrDefault(f => f.Id == id) ?? Finishes[0];
    public static HandleOption FindHandle(string id) => Handles.FirstOrDefault(h => h.Id == id) ?? Handles[1];
}
