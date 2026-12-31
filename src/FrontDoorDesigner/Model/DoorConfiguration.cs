namespace FrontDoorDesigner.Model;

public enum ConstructionType { Single, SideRight, SideBoth, Transom }

public enum HingeSide { Left, Right }

public enum SwingDirection { Inward, Outward }

public enum SecurityClass { RC2, RC3, RC4 }

public enum RenderMode { Realistic, Hybrid, Wireframe }

/// <summary>Зона отделки в шаге «Отделка»: накладки полотна или наличник (рама и полотно красятся в «Конструкции»).</summary>
public enum FinishZone { Overlay, Architrave }

/// <summary>Ракурс камеры. HomeOutside / HomeInside — главный экран: дверь под углом 3/4 снаружи и тот же ракурс с разворотом на 180°.</summary>
public enum ViewPreset { Front, Iso, Inside, HomeOutside, HomeInside }

/// <summary>Фон превью: интерьерная сцена, инженерная студия с сеткой или «шоурум» главного экрана (светлый фон, зеркальный пол).</summary>

public enum SceneBackdrop { Scene, Studio, Showroom }

/// <summary>Полное описание двери. Неизменяемая запись: любое изменение даёт новый экземпляр,
/// по которому 3D-окно перестраивает сцену.</summary>
public sealed record DoorConfiguration
{
    public string ModelCode { get; init; } = "ДМ-103";
    public int WidthMm { get; init; } = 1480;
    public int HeightMm { get; init; } = 2200;
    public ConstructionType Construction { get; init; } = ConstructionType.SideRight;
    public HingeSide Hinge { get; init; } = HingeSide.Right;
    public int HingeCount { get; init; } = 3;
    public SwingDirection Swing { get; init; } = SwingDirection.Outward;   // входные двери обычно наружу
    public string LeafFinishId { get; init; } = Catalog.HoneySawnId;        // накладки полотна
    public string ArchitraveFinishId { get; init; } = Catalog.HoneySawnId;  // наличник
    public bool InsideSameAsOutside { get; init; } = true;
    public string HandleId { get; init; } = "s60-1200";
    public string LockId { get; init; } = "auto5";
    public string HingeId { get; init; } = "hidden3d";
    public SecurityClass Security { get; init; } = SecurityClass.RC3;
    public FrameConstruction FrameSpec { get; init; } = new();   // тип конструкции рамы («Тип 5»)
    public bool MouldingKit { get; init; }                       // погонажный комплект включён (МДФ → «Погонажний комплект»)
    public MouldingBase MouldingBase { get; init; } = MouldingBase.Strip;   // основа комплекта: монтажная планка или стартовый брус
    public double StripMetalMm { get; init; } = Dobor.DefaultMetalMm;   // металл планки (U-профиль)
    public double DoborWidthMm { get; init; } = Dobor.DefaultWidthMm;   // ширина добора
    public int OuterMdfMm { get; init; } = LeafThickness.DefaultMdfMm;   // накладка МДФ снаружи, толщина листа
    public int InnerMdfMm { get; init; } = LeafThickness.DefaultMdfMm;   // накладка МДФ изнутри
}
