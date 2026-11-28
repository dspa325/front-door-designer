using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Model;

public enum FinishKind { Wood, Ral }

/// <summary>Рисунок дерева: шпон радиального распила или спил (плёнка МДФ «Спил дерева»: доски, соборные кольца, сучки, следы пилы).</summary>
public enum WoodGrain { Veneer, Sawn }

public enum HandleStyle { Lever, BarRound, BarSquare, Flush }

public sealed class Finish
{
    private Brush? _swatch;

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
    public string KindLabel => Kind == FinishKind.Wood ? "Декор дерева" : "Порошковая окраска";

    /// <summary>Образец для UI: текстура дерева или сплошной цвет.</summary>
    public Brush Swatch => _swatch ??= CreateSwatch();

    private Brush CreateSwatch()
    {
        Brush brush = Kind == FinishKind.Wood
            ? new ImageBrush(WoodTexture.Get(this)) { Stretch = Stretch.UniformToFill }
            : new SolidColorBrush(Base);
        brush.Freeze();
        return brush;
    }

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
        (Geometry, AccentGeometry) = BuildIllustration(style, lengthMm);
    }

    public string Id { get; }
    public string Name { get; }
    public string Series { get; }
    public string Spec { get; }
    public int LengthMm { get; }
    public HandleStyle Style { get; }

    /// <summary>Иллюстрация в поле 40×120.</summary>
    public Geometry Geometry { get; }
    public Geometry AccentGeometry { get; }

    private static (Geometry, Geometry) BuildIllustration(HandleStyle style, int length)
    {
        var body = new GeometryGroup();
        var accent = new GeometryGroup();
        double h = Math.Clamp(length / 1800.0 * 110, 40, 110);
        double y0 = 60 - h / 2;
        switch (style)
        {
            case HandleStyle.Lever:
                body.Children.Add(new RectangleGeometry(new Rect(17, 44, 8, 40), 3, 3));
                body.Children.Add(new RectangleGeometry(new Rect(4, 50, 21, 6), 3, 3));
                body.Children.Add(new EllipseGeometry(new Point(21, 74), 2.2, 2.2));
                break;
            case HandleStyle.BarRound:
                body.Children.Add(new RectangleGeometry(new Rect(18, y0, 7, h), 3.5, 3.5));
                body.Children.Add(new RectangleGeometry(new Rect(11, y0 + 8, 8, 3)));
                body.Children.Add(new RectangleGeometry(new Rect(11, y0 + h - 11, 8, 3)));
                break;
            case HandleStyle.BarSquare:
                body.Children.Add(new RectangleGeometry(new Rect(17, y0, 9, h), 1, 1));
                body.Children.Add(new RectangleGeometry(new Rect(11, y0 + 8, 7, 3)));
                body.Children.Add(new RectangleGeometry(new Rect(11, y0 + h - 11, 7, 3)));
                break;
            case HandleStyle.Flush:
                body.Children.Add(new RectangleGeometry(new Rect(15, y0, 11, h), 2, 2));
                accent.Children.Add(new RectangleGeometry(new Rect(19.5, y0 + 4, 2, h - 8), 1, 1));
                break;
        }
        body.Freeze();
        accent.Freeze();
        return (body, accent);
    }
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

        var inlays = new GeometryGroup();
        for (int k = 1; k <= inlayCount; k++)
        {
            double y = 120.0 * k / (inlayCount + 1);
            inlays.Children.Add(new RectangleGeometry(new Rect(16, y - 0.8, 44, 1.6)));
        }
        inlays.Freeze();
        InlayGeometry = inlays;

        Geometry glass = glassStrip ? new RectangleGeometry(new Rect(36, 22, 6, 76)) : Geometry.Empty;
        glass.Freeze();
        GlassGeometry = glass;
    }

    public string Code { get; }
    public string Name { get; }
    public string Description { get; }
    public int InlayCount { get; }
    public bool GlassStrip { get; }

    /// <summary>Превью в поле створки 60×120.</summary>
    public Geometry InlayGeometry { get; }
    public Geometry GlassGeometry { get; }
}

public sealed class ConstructionOption
{
    public ConstructionOption(ConstructionType type, string name)
    {
        Type = type;
        Name = name;
        var frame = new GeometryGroup();
        var leaf = new GeometryGroup();
        switch (type)
        {
            case ConstructionType.Single:
                frame.Children.Add(new RectangleGeometry(new Rect(14, 0, 32, 72)));
                leaf.Children.Add(new RectangleGeometry(new Rect(18, 4, 24, 66)));
                break;
            case ConstructionType.SideRight:
                frame.Children.Add(new RectangleGeometry(new Rect(6, 0, 48, 72)));
                frame.Children.Add(new RectangleGeometry(new Rect(39, 4, 11, 66)));
                leaf.Children.Add(new RectangleGeometry(new Rect(10, 4, 26, 66)));
                break;
            case ConstructionType.SideBoth:
                frame.Children.Add(new RectangleGeometry(new Rect(0, 0, 60, 72)));
                frame.Children.Add(new RectangleGeometry(new Rect(4, 4, 10, 66)));
                frame.Children.Add(new RectangleGeometry(new Rect(46, 4, 10, 66)));
                leaf.Children.Add(new RectangleGeometry(new Rect(17, 4, 26, 66)));
                break;
            case ConstructionType.Transom:
                frame.Children.Add(new RectangleGeometry(new Rect(14, 0, 32, 72)));
                frame.Children.Add(new RectangleGeometry(new Rect(18, 4, 24, 12)));
                leaf.Children.Add(new RectangleGeometry(new Rect(18, 19, 24, 51)));
                break;
        }
        frame.Freeze();
        leaf.Freeze();
        FrameGeometry = frame;
        LeafGeometry = leaf;
    }

    public ConstructionType Type { get; }
    public string Name { get; }
    public Geometry FrameGeometry { get; }
    public Geometry LeafGeometry { get; }
}

public sealed record CatalogOption(string Id, string Name, string Short);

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

    public static IReadOnlyList<CatalogOption> Locks { get; } = new[]
    {
        new CatalogOption("auto5", "Автоматический многозапорный · 5 ригелей", "Авто-5"),
        new CatalogOption("mech3", "Механический многозапорный · 3 ригеля", "Мех-3"),
        new CatalogOption("motor", "Моторный + сканер отпечатка пальца", "Мотор-FP"),
        new CatalogOption("bt", "Электромеханический + Bluetooth", "Эл-BT"),
    };

    public static IReadOnlyList<CatalogOption> Hinges { get; } = new[]
    {
        new CatalogOption("hidden3d", "Скрытые, 3D-регулировка · 3 шт", "Скрытые ×3"),
        new CatalogOption("heavy", "Скрытые усиленные · 4 шт", "Усиленные ×4"),
        new CatalogOption("roller", "Роликовые накладные · 3 шт", "Роликовые ×3"),
    };

    public static IReadOnlyList<ConstructionOption> Constructions { get; } = new[]
    {
        new ConstructionOption(ConstructionType.Single, "Одно-\nстворчатая"),
        new ConstructionOption(ConstructionType.SideRight, "Боковая\nсправа"),
        new ConstructionOption(ConstructionType.SideBoth, "Две\nбоковые"),
        new ConstructionOption(ConstructionType.Transom, "С\nфрамугой"),
    };

    public static DoorModel FindModel(string code) => Models.FirstOrDefault(m => m.Code == code) ?? Models[1];
    public static Finish FindFinish(string id) => Finishes.FirstOrDefault(f => f.Id == id) ?? Finishes[0];
    public static HandleOption FindHandle(string id) => Handles.FirstOrDefault(h => h.Id == id) ?? Handles[1];
    public static CatalogOption FindLock(string id) => Locks.FirstOrDefault(l => l.Id == id) ?? Locks[0];
    public static CatalogOption FindHinge(string id) => Hinges.FirstOrDefault(h => h.Id == id) ?? Hinges[0];
}
