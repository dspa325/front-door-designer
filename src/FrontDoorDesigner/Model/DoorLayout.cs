namespace FrontDoorDesigner.Model;

/// <summary>Раскладка элемента в миллиметрах: из общих габаритов и типа конструкции
/// выводятся размеры створки, боковых вставок и фрамуги.</summary>
public sealed class DoorLayout
{
    public const int Profile = 80;
    public const int Depth = 90;
    public const int Threshold = 20;
    public const int SideWidth = 340;
    public const int TransomHeight = 400;
    public const int LeafThickness = 68;

    public const int MinLeafWidth = 700;
    public const int MaxLeafWidth = 1200;
    public const int MinLeafHeight = 1800;
    public const int MaxLeafHeight = 2400;

    public DoorLayout(int width, int height, ConstructionType type, int sillHeightMm = 43)
    {
        Width = width;
        Height = height;
        Type = type;
        SillHeight = sillHeightMm;
    }

    /// <summary>Высота порога «Тип 5» (43, 33, 23): чем ниже порог, тем выше полотно.</summary>
    public int SillHeight { get; }

    /// <summary>Прибавка к высоте полотна от порога ниже 43 мм: полотно опускается к порогу.</summary>
    public static int LeafGain(int sillHeightMm) => 43 - sillHeightMm;

    public int Width { get; }
    public int Height { get; }
    public ConstructionType Type { get; }

    public bool SideLeft => Type == ConstructionType.SideBoth;
    public bool SideRight => Type is ConstructionType.SideRight or ConstructionType.SideBoth;
    public bool HasTransom => Type == ConstructionType.Transom;
    public int SideCount => SideCountOf(Type);

    public int LeafWidth => Width - WidthOverhead(Type);
    public int LeafHeight => Height - HeightOverhead(Type) + LeafGain(SillHeight);

    /// <summary>Отступ створки от левого наружного края коробки.</summary>
    public int LeafLeft => Profile + (SideLeft ? SideWidth + Profile : 0);

    public static int SideCountOf(ConstructionType t) => t switch
    {
        ConstructionType.SideRight => 1,
        ConstructionType.SideBoth => 2,
        _ => 0,
    };

    public static int WidthOverhead(ConstructionType t) => 2 * Profile + SideCountOf(t) * (SideWidth + Profile);

    public static int HeightOverhead(ConstructionType t) =>
        Profile + Threshold + (t == ConstructionType.Transom ? TransomHeight + Profile : 0);

    public static int MinWidth(ConstructionType t) => MinLeafWidth + WidthOverhead(t);
    public static int MaxWidth(ConstructionType t) => MaxLeafWidth + WidthOverhead(t);
    public static int MinHeight(ConstructionType t) => MinLeafHeight + HeightOverhead(t);
    public static int MaxHeight(ConstructionType t) => MaxLeafHeight + HeightOverhead(t);
}
