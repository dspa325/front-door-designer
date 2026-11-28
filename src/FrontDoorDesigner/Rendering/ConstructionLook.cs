using System;
using System.Linq;
using System.Windows.Media;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Цвет деталей модели SolidWorks в 3D-сцене по типу конструкции: стойки — цвет рамы, порог и закривашка —
/// цвет рамы или нержавейка, петли и полотно — свои цвета, лиштва — цвет наличника, накладки — цвет отделки накладок;
/// остальное — как в модели. Сцена перекрашивается сразу, не дожидаясь SolidWorks.</summary>
public static class ConstructionLook
{
    public static Color? ColorOf(string meshName, FrameConstruction c) => ColorOf(meshName, c, null, null);

    /// <param name="overlay">цвет отделки накладок (наружной и внутренней); null — как в модели</param>
    /// <param name="architrave">цвет наличника (лиштвы); null — как в модели</param>
    public static Color? ColorOf(string meshName, FrameConstruction c, Color? overlay, Color? architrave)
    {
        var segments = meshName.Split('/');
        string last = segments[^1];
        // МДФ: лиштва (наличник) и накладки — отдельные узлы сборки; без своих цветов они в одном цвете модели и сливаются
        // добор и телескопический наличник — тоже МДФ, в отделке наличника
        switch (MdfLook.ZoneOf(meshName))
        {
            case FinishZone.Architrave: return architrave;
            case FinishZone.Overlay: return overlay;
        }
        // краска 0 — без краски: цвет металла (у порога — краска выбранного порога; нержавейка не красится и так)
        if (last.StartsWith("Поріг", StringComparison.Ordinal) || last.StartsWith("Закривашка", StringComparison.Ordinal))
            return Parse(c.SillMaterial == SillMaterial.Stainless ? PowderColors.StainlessHex
                : c.Sill(c.SillHeight).PaintMm <= 0 ? PowderColors.BareHex : PowderColors.Find(c.FrameColor).Hex);
        // в петле: «Петля» (узел «Петля-папа-N») и «Петля-права-мама» (узел «Петля-мама-N») — цвет петель, платик — цвет
        // полотна, подшипник — всегда золото; палец — как в модели
        if (segments.Any(s => s.StartsWith("Блок-петлів", StringComparison.Ordinal)))
        {
            if (last.StartsWith("Платик", StringComparison.Ordinal)) return Parse(PowderColors.Find(c.LeafColor).Hex);
            if (last.StartsWith("Підшипник", StringComparison.Ordinal)) return Parse(PowderColors.GoldHex);
            bool female = segments.Any(s => s.StartsWith("Блок-петлів", StringComparison.Ordinal) && s.Contains("-мама", StringComparison.Ordinal));
            return segments.Length >= 2 && last.StartsWith("Петля", StringComparison.Ordinal) && segments[^2].StartsWith("Петля", StringComparison.Ordinal)
                ? Parse(PowderColors.Find(female ? c.FemaleHingeColor : c.HingeColor).Hex) : null;
        }
        // стойки и их пластины — цвет стойки (нержавейка — только порог)
        if (last.StartsWith("Стійка", StringComparison.Ordinal) || last.StartsWith("Пластина", StringComparison.Ordinal))
            return Parse(c.PostPaintMm <= 0 ? PowderColors.BareHex : PowderColors.Find(c.FrameColor).Hex);
        if (segments.Any(s => s.StartsWith("Полотно", StringComparison.Ordinal)))
            return Parse(PowderColors.Find(c.LeafColor).Hex);
        return null;
    }

    /// <summary>Всё, от чего зависят цвета ColorOf: сменилось — сцену перекрасить (краска 0 ↔ не 0 — металл ↔ цвет).</summary>
    public static (string Frame, string Leaf, string Hinge, string FemaleHinge, SillMaterial Sill, bool BarePosts, bool BareSill) Key(FrameConstruction c) =>
        (c.FrameColor, c.LeafColor, c.HingeColor, c.FemaleHingeColor, c.SillMaterial, c.PostPaintMm <= 0, c.Sill(c.SillHeight).PaintMm <= 0);

    private static Color Parse(string hex)
    {
        var (r, g, b) = PowderColors.Rgb(hex);
        return Color.FromRgb((byte)r, (byte)g, (byte)b);
    }
}
