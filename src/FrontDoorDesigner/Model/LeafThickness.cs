using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Толщина полотна: короб металла и две накладки МДФ — наружная и внутренняя (пользователь, 31.12.2026: «толщина будет
/// разная, например внутр. мдф 12 мм а наружная 16 мм… в суме 108 мм»). В модели толщина накладки — размер «D1@Основа» деталей
/// «Зовнішня» и «Внутрішня» (МДФ\Накладки); просвет между тылами накладок — «D1@Расстояние1» сборки «Накладки». Внутренняя накладка
/// утоплена: её край сидит в полотне под отогнутой кромкой металла (схема дверного блока пользователя, 01.01.2027), поэтому просвет
/// меньше глубины металла: 55,4 при 60 у двери 100, 75,3 при 80 у 3 ПК. Накладки и фурнитура идут за толщиной сами: комплекты
/// в модели стоят на гранях МДФ, а не по числу.</summary>
public sealed record LeafThickness(double BetweenMm, double OuterMdfMm, double InnerMdfMm)
{
    /// <summary>Карман под край внутренней накладки: лист металла (0,6 или 0,7) и щель 4 мм до лыж.</summary>
    public const double PocketMm = 4.6;

    /// <summary>Глубина металла (в модели — целые миллиметры: 60, 80).</summary>
    public double MetalMm => Math.Round(BetweenMm + PocketMm);

    /// <summary>На сколько внутренняя накладка утоплена в металл.</summary>
    public double RecessMm => Math.Round(MetalMm - BetweenMm, 1);

    public const string OuterPart = "Зовнішня.SLDPRT", InnerPart = "Внутрішня.SLDPRT", PanelDimension = "D1@Основа";
    public const string PanelsAssembly = "Накладки.SLDASM", BetweenDimension = "D1@Расстояние1";
    public const int DefaultMdfMm = 10;

    /// <summary>Листы МДФ, из которых делают накладки, мм.</summary>
    public static IReadOnlyList<int> Sheets { get; } = new[] { 6, 8, 10, 12, 16, 18, 19, 22 };

    public double TotalMm => Math.Round(BetweenMm + OuterMdfMm + InnerMdfMm, 1);

    /// <summary>Соседний лист ряда: толще (direction &gt; 0) или тоньше (&lt; 0). Толщина не из ряда (в модели поставили 14) —
    /// ближайший лист в нужную сторону; дальше крайнего листа идти некуда — толщина остаётся.</summary>
    public static int Step(double nowMm, int direction)
    {
        int now = (int)Math.Round(nowMm);
        if (direction > 0) return Sheets.Where(s => s > nowMm + 0.01).DefaultIfEmpty(now).First();
        if (direction < 0) return Sheets.Where(s => s < nowMm - 0.01).DefaultIfEmpty(now).Last();
        return now;
    }
}
