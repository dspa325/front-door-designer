using System.Globalization;

namespace FrontDoorDesigner.Model;

/// <summary>Тексты «Тип 5»: итог шага «Конструкция» («В SolidWorks уйдёт») и строка отчёта.</summary>
public static class ConstructionText
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static string Mm(double v) => v.ToString("0.0#", Ru);

    public static string Summary(FrameConstruction c)
    {
        var frame = PowderColors.Find(c.FrameColor);
        var leaf = PowderColors.Find(c.LeafColor);
        var sill = c.Sill(c.SillHeight);
        string sillLine = c.SillMaterial == SillMaterial.Stainless
            ? $"Порог {c.SillHeight} мм: нержавеющая сталь, лист {Mm(sill.MetalMm)} мм (без покраски), габарит {c.SillHeight} × 63"
            : $"Порог {c.SillHeight} мм: RAL {frame.Code}, металл {Mm(sill.MetalMm)} + краска {Mm(sill.PaintMm)} с двух сторон = {Mm(c.SillFinishedMm(c.SillHeight))} мм, габарит {c.SillHeight} × 63";
        return $"Стойки: RAL {frame.Code} — {frame.Name}, металл {Mm(c.PostMetalMm)} + краска {Mm(c.PostPaintMm)} с двух сторон = {Mm(c.PostFinishedMm)} мм, габарит 78 × 63\n" +
               $"{sillLine}\n" +
               $"Полотно: RAL {leaf.Code} — {leaf.Name}, металл {Mm(c.LeafMetalMm)} + краска {Mm(c.LeafPaintMm)} с двух сторон = {Mm(c.LeafFinishedMm)} мм";
    }

    public static string ReportRow(FrameConstruction c) =>
        $"Тип 5 · стойки {Mm(c.PostFinishedMm)} мм · порог {c.SillHeight} мм " +
        $"{(c.SillMaterial == SillMaterial.Stainless ? "нерж. " : "")}{Mm(c.SillFinishedMm(c.SillHeight))} мм · " +
        $"рама RAL {c.FrameColor} · полотно RAL {c.LeafColor} {Mm(c.LeafFinishedMm)} мм";
}
