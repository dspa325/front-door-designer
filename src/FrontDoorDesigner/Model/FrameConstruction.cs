using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Материал порога: порошковая краска или нержавеющая сталь (нержавейка — только порог).</summary>
public enum SillMaterial { Paint, Stainless }

/// <summary>Фактура порошковой краски: шагрень, муар (крупнее рельеф) или матовая без рельефа.</summary>
public enum PowderTexture { Shagreen, Moire, Matte }

public sealed record PowderColor(string Code, string Name, string Hex, PowderTexture Texture);

/// <summary>Порошковые краски рамы и полотна — коды и названия от заказчика (3590 и 1409 — не стандартные RAL,
/// оттенки подобраны примерно).</summary>
public static class PowderColors
{
    public const string StainlessHex = "#b8bdc2";
    /// <summary>Некрашеный (оцинкованный) металл: краска 0 и внутренние стороны рамы.</summary>
    public const string BareHex = "#a4a8ad";
    /// <summary>Подшипник петли — всегда золото.</summary>
    public const string GoldHex = "#d4af37";

    public static IReadOnlyList<PowderColor> All { get; } = new[]
    {
        new PowderColor("9005", "матовый муар", "#1b1c1e", PowderTexture.Moire),
        new PowderColor("7016", "серый шагрень", "#383e42", PowderTexture.Shagreen),
        new PowderColor("3590", "медь", "#8c5a3c", PowderTexture.Matte),
        new PowderColor("1409", "серо-бежевый", "#a39b8a", PowderTexture.Matte),
        new PowderColor("7024", "шагрень", "#474b51", PowderTexture.Shagreen),
        new PowderColor("7036", "серый матовый", "#919392", PowderTexture.Matte),
        new PowderColor("9016", "белая шагрень", "#f1f0ea", PowderTexture.Shagreen),
        new PowderColor("8017", "шоколад, шагрень", "#45322e", PowderTexture.Shagreen),   // предложены Claude 27.10.2026
        new PowderColor("8019", "серо-коричневый муар", "#3d3635", PowderTexture.Moire),
    };

    public static PowderColor Find(string code) => All.FirstOrDefault(c => c.Code == code) ?? All[1];

    /// <summary>Краска как отделка каталога (RAL) — для процедурной сцены и спецификации.</summary>
    public static Finish AsFinish(string code)
    {
        var c = Find(code);
        return new Finish("powder" + c.Code, c.Name, "RAL " + c.Code, FinishKind.Ral, c.Hex);
    }

    /// <summary>Ближайшая краска по RGB — для старых заказов с цветом рамы из каталога отделки.</summary>
    public static PowderColor Nearest(string hex)
    {
        var (r, g, b) = Rgb(hex);
        return All.MinBy(c => { var (cr, cg, cb) = Rgb(c.Hex); return (r - cr) * (r - cr) + (g - cg) * (g - cg) + (b - cb) * (b - cb); })!;
    }

    public static (int R, int G, int B) Rgb(string hex)
    {
        string h = hex.TrimStart('#');
        return (Convert.ToInt32(h[..2], 16), Convert.ToInt32(h[2..4], 16), Convert.ToInt32(h[4..6], 16));
    }
}

/// <summary>Толщины одного порога: металл и краска (лицевая сторона), мм.</summary>
/// <summary>HeightTweakMm, RiseTweakMm — правки высоты и подъёма этого порога в профиле крупно (размеры его конфигурации:
/// у каждой высоты свой подъём — 31 / 21 / 11), мм.</summary>
/// <summary>Flanges — правки полок этого порога (свои у каждой высоты), см. <see cref="ProfileFlanges"/>.</summary>
public sealed record SillSpec(double MetalMm = 1.0, double PaintMm = 0.25, double HeightTweakMm = 0, double RiseTweakMm = 0, FlangeOffsets? Flanges = null);

/// <summary>Тип конструкции «Тип 5»: профиль стойки (один), толщины, высота и материал порога, порошковые цвета.
/// В SolidWorks лист — металл (модель для гибки, 63 по металлу); краска — с двух сторон листа, только в программе: готовые
/// размеры в полях профиля, «s», подгиб (пользователь, 10.11.2026, вариант «А»).</summary>
public sealed record FrameConstruction
{
    public static readonly int[] SillHeights = [43, 33, 23];

    public double PostMetalMm { get; init; } = 1.0;
    public double PostPaintMm { get; init; } = 0.25;
    /// <summary>Полотно: металл (лист в SolidWorks — «Листовой металл» детали полотна) и краска с одной стороны.</summary>
    public double LeafMetalMm { get; init; } = 0.6;
    public double LeafPaintMm { get; init; } = 0.25;
    /// <summary>Зазор полотна до рамы со всех сторон (у петель, у замка, сверху и снизу) после покраски, мм.</summary>
    public double LeafGapMm { get; init; } = BaseLeafGapMm;

    /// <summary>Зазор полотна в модели по металлу (сопряжения полотна в 2-ПК).</summary>
    public const double BaseLeafGapMm = 3;

    /// <summary>На сколько уступ стоек, в который смотрит кромка полотна, отходит от полотна: краска на нём и на кромке
    /// полотна съедает зазор (пользователь: «увеличивать стойки, чтобы зазор был какой указан в настройках»; «держать зазор
    /// нужно со всех сторон»).</summary>
    public double PostGapShiftMm => Math.Round(LeafGapMm - BaseLeafGapMm + PostPaintMm + LeafPaintMm, 3);

    /// <summary>То же у ступеньки порога этой высоты (под низом полотна).</summary>
    public double SillGapShiftMm(int height) => Math.Round(LeafGapMm - BaseLeafGapMm + SillPaintMm(height) + LeafPaintMm, 3);

    /// <summary>Готовый лист полотна: металл + краска с двух сторон.</summary>
    public double LeafFinishedMm => Math.Round(LeafMetalMm + 2 * LeafPaintMm, 3);
    public int SillHeight { get; init; } = 43;
    public SillSpec Sill43 { get; init; } = new();
    public SillSpec Sill33 { get; init; } = new();
    public SillSpec Sill23 { get; init; } = new();
    public SillMaterial SillMaterial { get; init; } = SillMaterial.Paint;
    public string FrameColor { get; init; } = "7016";
    public string LeafColor { get; init; } = "7016";
    public string HingeColor { get; init; } = "7016";   // петли «папа» (выбор — в «Рамі», под количеством петель)
    /// <summary>Петли «мама» (на полотне) — свой цвет (пользователь, 12.11.2026), выбор — во вкладке «Полотно».</summary>
    public string FemaleHingeColor { get; init; } = "7016";
    /// <summary>Правки полок каждой стойки (смещения размеров SolidWorks, в т. ч. глубина и ширина профиля) — свои у петлевой,
    /// верхней и замковой (общие у стоек и порогов — только цвет, толщина металла и краска); пороги — в <see cref="SillSpec.Flanges"/>.</summary>
    public FlangeOffsets HingePost { get; init; } = FlangeOffsets.None;
    public FlangeOffsets TopPost { get; init; } = FlangeOffsets.None;
    public FlangeOffsets LockPost { get; init; } = FlangeOffsets.None;
    /// <summary>Правки размеров деталей рамы (пластины) — как введены; см. <see cref="PlateParts"/>.</summary>
    public IReadOnlyList<PartDimension> PartEdits { get => _partEdits; init => _partEdits = new ValueList<PartDimension>(value); }
    private readonly ValueList<PartDimension> _partEdits = new([]);
    /// <summary>Правки толщины листа деталей рамы (пластины из листового металла).</summary>
    public IReadOnlyList<SheetThickness> PartSheets { get => _partSheets; init => _partSheets = new ValueList<SheetThickness>(value); }
    private readonly ValueList<SheetThickness> _partSheets = new([]);
    /// <summary>Правки деталей полотна (смещения от расчёта по чертежу) — см. <see cref="LeafParts"/>.</summary>
    public IReadOnlyList<LeafPartEdit> LeafEdits { get => _leafEdits; init => _leafEdits = new ValueList<LeafPartEdit>(value); }
    private readonly ValueList<LeafPartEdit> _leafEdits = new([]);

    /// <summary>Лист стоек в SolidWorks — металл.</summary>
    public double PostSheetMm => Math.Round(PostMetalMm, 2);

    /// <summary>Готовый лист стоек: металл + краска с двух сторон («s» на картинке).</summary>
    public double PostFinishedMm => Math.Round(PostMetalMm + 2 * PostPaintMm, 2);

    /// <summary>Краска порога этой высоты (нержавейка не красится).</summary>
    public double SillPaintMm(int height) => SillMaterial == SillMaterial.Stainless ? 0 : Sill(height).PaintMm;

    public SillSpec Sill(int height) => height switch
    {
        43 => Sill43,
        33 => Sill33,
        23 => Sill23,
        _ => throw new ArgumentOutOfRangeException(nameof(height), height, "Порог бывает 43, 33 или 23 мм."),
    };

    public FrameConstruction WithSill(int height, SillSpec sill) => height switch
    {
        43 => this with { Sill43 = sill },
        33 => this with { Sill33 = sill },
        23 => this with { Sill23 = sill },
        _ => throw new ArgumentOutOfRangeException(nameof(height), height, "Порог бывает 43, 33 или 23 мм."),
    };

    /// <summary>Правки полок детали профиля.</summary>
    public FlangeOffsets Offsets(ProfilePart part) => part switch
    {
        ProfilePart.HingePost => HingePost,
        ProfilePart.TopPost => TopPost,
        ProfilePart.LockPost => LockPost,
        _ => Sill(ProfileFlanges.SillHeightOf(part)).Flanges ?? FlangeOffsets.None,
    };

    public FrameConstruction WithOffsets(ProfilePart part, FlangeOffsets offsets) => part switch
    {
        ProfilePart.HingePost => this with { HingePost = offsets },
        ProfilePart.TopPost => this with { TopPost = offsets },
        ProfilePart.LockPost => this with { LockPost = offsets },
        _ => WithSill(ProfileFlanges.SillHeightOf(part), Sill(ProfileFlanges.SillHeightOf(part)) with { Flanges = offsets }),
    };

    /// <summary>Лист порога в SolidWorks — металл.</summary>
    public double SillSheetMm(int height) => Math.Round(Sill(height).MetalMm, 2);

    /// <summary>Готовый лист порога: металл + краска с двух сторон (нержавейка не красится).</summary>
    public double SillFinishedMm(int height) => Math.Round(Sill(height).MetalMm + 2 * SillPaintMm(height), 2);
}

/// <summary>Счётчик толщины: шаг 0,1 мм; металл 0,5…3 мм, краска 0…1 мм (больше лист не построится на отбортовке
/// 8 мм, а компенсация глубины стойки уйдёт в минус); ввод с запятой или точкой, без экспонент и NaN.</summary>
public static class ThicknessInput
{
    /// <summary>Шаг металла — 0,1 мм, покраски — 0,05 мм (0,15, 0,25…).</summary>
    public const double StepMm = 0.1, PaintStepMm = 0.05, MinMetalMm = 0.5, MinPaintMm = 0, MaxMetalMm = 3, MaxPaintMm = 1;

    /// <summary>Зазор полотна до рамы (настройки): шаг 0,1 мм, от 1 до 6 мм.</summary>
    public const double GapStepMm = 0.1, MinGapMm = 1, MaxGapMm = 6;

    public static double Step(double value, double delta, double min, double max = double.PositiveInfinity)
    {
        // не по сетке шага (0,95 из модели при шаге 0,1) — к ближайшему значению сетки в сторону нажатия: 0,95 → 1,0 / 0,9
        double grid = Math.Abs(delta), q = grid > 0 ? value / grid : 0;
        double v = grid > 0 && Math.Abs(q - Math.Round(q)) > 1e-6
            ? (delta > 0 ? Math.Ceiling(q) : Math.Floor(q)) * grid
            : value + delta;
        return double.IsFinite(v) ? Math.Round(Math.Clamp(v, min, max), 2) : min;
    }

    public static double? Parse(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
}
