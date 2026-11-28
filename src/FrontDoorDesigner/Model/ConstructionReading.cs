using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FrontDoorDesigner.Model;

/// <summary>Что удалось прочитать из модели SolidWorks: null — не прочитано (нет детали, вида, конфигурации, свойства).
/// Толщины — лист, как он стоит в листовом металле (металл); краски — свойства верхней сборки (у порога — его высоты).
/// Свойства краски нет — модель старая: лист в ней — металл + краска.</summary>
public sealed record ModelConstruction(int? SillHeight = null, double? PostSheetMm = null, double? SillSheetMm = null,
                                       bool? SillStainless = null, string? FrameColor = null, string? LeafColor = null,
                                       string? HingeColor = null, double? PostPaintMm = null, double? SillPaintMm = null,
                                       double? LeafGapMm = null, double? LeafSheetMm = null, double? LeafPaintMm = null,
                                       string? LeafPartEdits = null, string? FemaleHingeColor = null);

/// <summary>Перенос конструкции из модели в приложение при загрузке типа — так, чтобы первая синхронизация ничего
/// не перезаписала. Лист в модели — металл, краска — свойства верхней сборки; у старой модели (свойств нет) — краска программы.</summary>
public static partial class ConstructionReading
{
    public const string Stainless = "stainless";

    public static FrameConstruction Apply(FrameConstruction current, ModelConstruction read)
    {
        var c = current;
        if (read.SillHeight is int h && FrameConstruction.SillHeights.Contains(h)) c = c with { SillHeight = h };
        if (read.SillStainless is bool st) c = c with { SillMaterial = st ? SillMaterial.Stainless : SillMaterial.Paint };
        if (read.PostSheetMm is double post && post > 0)
        {
            // лист модели — металл; краска — из свойства, а нет его (старая модель) — из программы: геометрия не меняется
            c = c with { PostMetalMm = Math.Round(post, 2), PostPaintMm = read.PostPaintMm is double pp ? Math.Round(pp, 3) : c.PostPaintMm };
        }
        if (read.SillSheetMm is double sill && sill > 0)
        {
            var spec = c.Sill(c.SillHeight);
            spec = spec with { MetalMm = Math.Round(sill, 2), PaintMm = read.SillPaintMm is double sp ? Math.Round(sp, 3) : spec.PaintMm };
            c = c.WithSill(c.SillHeight, spec);
        }
        if (read.LeafGapMm is double gap && gap > 0) c = c with { LeafGapMm = Math.Round(gap, 2) };
        if (read.LeafPartEdits is { } leafEdits) c = c with { LeafEdits = LeafParts.Parse(leafEdits) };
        if (read.LeafSheetMm is double leaf && leaf > 0)
            c = c with { LeafMetalMm = Math.Round(leaf, 2), LeafPaintMm = read.LeafPaintMm is double lp ? Math.Round(lp, 3) : c.LeafPaintMm };
        return c with
        {
            FrameColor = Known(read.FrameColor) ?? c.FrameColor,
            LeafColor = Known(read.LeafColor) ?? c.LeafColor,
            HingeColor = Known(read.HingeColor) ?? c.HingeColor,
            FemaleHingeColor = Known(read.FemaleHingeColor) ?? c.FemaleHingeColor,
        };
    }

    static string? Known(string? code) => code is not null && PowderColors.All.Any(c => c.Code == code) ? code : null;

    /// <summary>Файл внешнего вида → код краски («RAL 7024.p2m» → «7024»), Stainless для нержавейки, null — чужой вид.</summary>
    public static string? LookOf(string appearanceFile)
    {
        string name = Path.GetFileNameWithoutExtension(appearanceFile).Trim();
        if (string.Equals(name, Path.GetFileNameWithoutExtension(ConstructionPlan.StainlessFile("")), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, ConstructionPlan.StainlessState, StringComparison.OrdinalIgnoreCase))   // display state name (translated 25.11.2026), not the look file
            return Stainless;
        var m = RalName().Match(name);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Состояние отображения порога → нержавейка ли он: «Нержавейка» — да, краска («RAL 8017») и «Оцинковка» — нет,
    /// чужое имя (состояние не выбиралось приложением) — null: читать по-старому, по виду детали.</summary>
    public static bool? SillStainlessOf(string state) =>
        LookOf(state) is { } look ? look == Stainless
        : string.Equals(state.Trim(), ConstructionPlan.BareState, StringComparison.OrdinalIgnoreCase) ? false
        : null;

    /// <summary>Тот же внешний вид: совпадает имя файла .p2m. Папку не сравниваем — SolidWorks хранит путь по-своему
    /// (регистр, место при сохранении), а вид определяется самим файлом «RAL xxxx.p2m».</summary>
    public static bool SameAppearance(string storedFile, string wantedFile) =>
        storedFile.Length > 0 && string.Equals(Path.GetFileName(storedFile), Path.GetFileName(wantedFile), StringComparison.OrdinalIgnoreCase);

    /// <summary>Вид сборки уровнем выше перекрывает записанный: стоит на тех же компонентах (по последней части имени —
    /// SolidWorks отдаёт имена от своей сборки) и это другой файл. Такой вид надо снять, иначе цвет не сменится.</summary>
    public static bool OverridesLook(string storedFile, string wantedFile, IEnumerable<string> entityNames, IEnumerable<string> targetNames)
    {
        if (SameAppearance(storedFile, wantedFile)) return false;
        var targets = targetNames.ToList();
        return entityNames.Any(e => targets.Any(t => SameInstance(e, t)));
    }

    /// <summary>Тот же экземпляр компонента в именах от разных сборок: одно имя — хвост другого по границе «/»
    /// («Блок-петлів-ліва-папа-1/Петля-папа-ліва-2/Петля-ліва-1» и «Петля-папа-ліва-2/Петля-ліва-1»). Только последняя
    /// часть не годится: у всех петель блока деталь называется одинаково («Петля-ліва-1»).</summary>
    public static bool SameInstance(string a, string b) =>
        a == b || a.EndsWith("/" + b, StringComparison.Ordinal) || b.EndsWith("/" + a, StringComparison.Ordinal);

    /// <summary>Конфигурация порога «поріг [23 мм]» (или прежняя «Поріг 23 мм») → 23.</summary>
    public static int? SillHeightOf(string configuration)
    {
        var m = SillConfig().Match(configuration ?? "");
        return m.Success ? int.Parse(m.Groups[1].Value) : null;
    }

    [GeneratedRegex(@"^ral\s+(\d{4})$", RegexOptions.IgnoreCase)]
    private static partial Regex RalName();

    // «поріг [23 мм]» (имена пользователя, 24.11.2026) и прежнее «Поріг 23 мм»
    [GeneratedRegex(@"^поріг\s*\[?\s*(\d+)\s*мм\s*\]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SillConfig();
}
