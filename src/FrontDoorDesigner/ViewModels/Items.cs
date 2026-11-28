using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using FrontDoorDesigner.Infrastructure;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.ViewModels;

/// <summary>Карточка детали полотна: деталь, название, развёртка («898,5 × 65»).</summary>
public sealed record LeafPartCard(Model.LeafPart Part, string Title, string Blank);

/// <summary>Основа погонажного комплекта (вкладка «Погонажний комплект»): монтажная планка или стартовый брус.</summary>
public sealed record MouldingCard(MouldingBase Base, string Title);

public sealed class SillCard : ObservableObject
{
    private readonly System.Func<FrameConstruction> _get;
    private readonly System.Action<FrameConstruction> _set;

    public SillCard(int height, System.Func<FrameConstruction> get, System.Action<FrameConstruction> set)
    {
        Height = height;
        _get = get;
        _set = set;
    }

    public int Height { get; }
    public string Title => $"Порог {Height} мм";
    public string Part => $"sill{Height}";

    public double MetalMm
    {
        get => _get().Sill(Height).MetalMm;
        set => _set(_get().WithSill(Height, _get().Sill(Height) with { MetalMm = ThicknessInput.Step(value, 0, ThicknessInput.MinMetalMm, ThicknessInput.MaxMetalMm) }));
    }

    public double PaintMm
    {
        // нержавейка — в поле 0 (не красится); своя краска порога хранится — вернётся, если порог снова крашеный
        get => PaintEnabled ? _get().Sill(Height).PaintMm : 0;
        set
        {
            if (!PaintEnabled) return;   // нержавейка не красится — краска заблокирована (не только кнопки: любая правка)
            _set(_get().WithSill(Height, _get().Sill(Height) with { PaintMm = ThicknessInput.Step(value, 0, ThicknessInput.MinPaintMm, ThicknessInput.MaxPaintMm) }));
        }
    }

    /// <summary>Нержавеющий порог не красится — поле краски выключено.</summary>
    public bool PaintEnabled => _get().SillMaterial == SillMaterial.Paint;
    public string SheetText => ConstructionText.Mm(_get().SillSheetMm(Height));
    public double SheetMm => _get().SillSheetMm(Height);
    public string ColorKey => _get().SillMaterial == SillMaterial.Stainless ? "inox" : _get().FrameColor;

    public void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>Образец порошковой краски.</summary>
public sealed class PowderSwatch
{
    public PowderSwatch(PowderColor color)
    {
        Color = color;
        var (r, g, b) = PowderColors.Rgb(color.Hex);
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)r, (byte)g, (byte)b));
        brush.Freeze();
        Brush = brush;
    }

    /// <summary>Нержавейка — последний «цвет» порога: порог из нержавеющей стали, не крашеный.</summary>
    public static PowderSwatch Stainless { get; } = new(new PowderColor("inox", "нержавейка", PowderColors.StainlessHex, PowderTexture.Matte));

    public PowderColor Color { get; }
    public string Code => Color.Code;
    public bool IsStainless => ReferenceEquals(this, Stainless);
    public string Title => IsStainless ? Localization.Strings.Instance["stainless"] : "RAL " + Color.Code;

    /// <summary>Подпись под выбранным кружком в цветах стойки: «RAL 7016»; нержавейка — «поріг — Нержавійка» (она только для порога).</summary>
    public string PickedCaption => IsStainless
        ? $"{Localization.Strings.Instance["sec.sill"].ToLower(Localization.Strings.Instance.Culture)} — {Title}"
        : Title;
    public string Name => Color.Name;
    public Brush Brush { get; }
}

/// <summary>Тип двери — конфигурация сборки SolidWorks.</summary>
public sealed class SwTypeItem : ObservableObject
{
    private bool _isActive, _isBusy, _isEmpty, _inScene;
    private string _status = "";

    private ImageSource? _preview;

    public SwTypeItem(string name)
    {
        Name = name;
        Info = DoorTypeName.Parse(name);
    }

    public string Name { get; }

    /// <summary>Контуры уплотнения и глубина профиля из имени — для схемы профиля, когда превью нет.</summary>
    public DoorTypeName? Info { get; }

    public bool HasInfo => Info is not null;

    /// <summary>Превью: эскиз конфигурации из файла SolidWorks или рендер загруженной модели.</summary>
    public ImageSource? Preview
    {
        get => _preview;
        set
        {
            if (Set(ref _preview, value)) OnPropertyChanged(nameof(HasPreview));
        }
    }

    public bool HasPreview => _preview is not null;

    /// <summary>Активная конфигурация в SolidWorks.</summary>
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    public bool IsBusy { get => _isBusy; set => Set(ref _isBusy, value); }
    /// <summary>В конфигурации нет видимой геометрии.</summary>
    public bool IsEmpty { get => _isEmpty; set => Set(ref _isEmpty, value); }
    /// <summary>Модель этого типа сейчас стоит в проёме сцены.</summary>
    public bool InScene { get => _inScene; set => Set(ref _inScene, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
}

/// <summary>Состояние Live Sync с SolidWorks.</summary>
public enum SyncState { Disconnected, Connecting, Live, Syncing, NoDocument, Paused, Error }

/// <summary>Индикатор связи у названия: Off — нет связи (серый), Idle — ожидание (оранжевый), Busy — идёт передача (зелёный),
/// Hung — завис (красный: ошибка или обмен дольше 90 с).</summary>
public enum LinkIndicator { Off, Idle, Busy, Hung }

public enum FeatureKind { Assembly, Part, Sketch, Feature, Mates, Folder, Appearance }

public sealed class FeatureNode : ObservableObject
{
    private bool _isSelected;
    private bool _isExpanded = true;

    public FeatureNode(string name, FeatureKind kind, string? partKey = null, string suffix = "")
    {
        Name = name;
        Kind = kind;
        PartKey = partKey;
        Suffix = suffix;
        Icon = (Geometry)Application.Current.FindResource(kind switch
        {
            FeatureKind.Assembly => "I.Assembly",
            FeatureKind.Sketch => "I.Sketch",
            FeatureKind.Feature => "I.Feature",
            FeatureKind.Mates => "I.Mates",
            FeatureKind.Folder => "I.Folder",
            FeatureKind.Appearance => "I.Palette",
            _ => "I.Cube",
        });
    }

    public string Name { get; }
    public FeatureKind Kind { get; }
    public string? PartKey { get; }
    public string Suffix { get; }
    public Geometry Icon { get; }
    public List<FeatureNode> Children { get; } = new();

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    public FeatureNode Add(FeatureNode child)
    {
        Children.Add(child);
        return this;
    }
}

public sealed record PropertyRow(string Label, string Value);

public sealed record GlobalVariable(string Name, int Value, string Unit, string Expression)
{
    public string ValueText => Unit.Length > 0 ? $"{Value} {Unit}" : Value.ToString();

    /// <summary>Правая часть уравнения SolidWorks: число без суффикса единиц, в единицах документа (ММГС — мм).
    /// С суффиксом «mm» SolidWorks отклонял уравнение глобальной переменной.</summary>
    public string SwExpression => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public enum LogLevel { Info, Ok, Warn, Error }

public sealed record LogEntry(string Time, string Text, LogLevel Level);
