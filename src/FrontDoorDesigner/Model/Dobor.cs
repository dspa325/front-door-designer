using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Добор на монтажной П-образной планке (вкладка «МДФ → Добори», основа — «Монтажна П-обр. планка»).
/// Планка — U-профиль из листа (металл, обычно 1 мм), добор 12 мм вставляется в него:
/// паз = металл + 0,75 + добор + 0,75 + металл (пользователь, 17.11.2026). Длины — от рамы (пользователь):
/// вертикальная планка = высота рамы − 37,5 − высота горизонтальной (паз + 2); горизонтальная = (ширина рамы − 2 × 39,5) − 2 × паз
/// + 2 × металл; добор вертикальный = вертикальная планка + металл + 0,75; горизонтальный = просвет между вертикальными планками
/// + 2 × (металл + 0,75) + 2 × 4. Сопряжена планка только с рамой 100 мм; приложение раму 100 мм пока не подгоняет —
/// её размер по ушкам берётся из модели (1036 × 2090).</summary>
public static class Dobor
{
    public const string StripAssembly = "Монтажна-П-подібна-планка.SLDASM", DoborAssembly = "Добір.SLDASM";
    private static readonly string[] StripPosts = { "Монтажна-П-подібна-планка-ліва", "Монтажна-П-подібна-планка-права" };
    private const string StripTop = "Монтажна-П-подібна-планка-горизонтальна";
    private static readonly string[] DoborPosts = { "Добір-вертикальний-лівий", "Добір-вертикальний-правий" };
    private const string DoborTop = "Добір-горизонтальний";

    public const double DoborThicknessMm = 12, GapMm = 0.75, DefaultMetalMm = 1, DefaultWidthMm = 250;
    public const double MinMetalMm = 0.5, MaxMetalMm = 3, MetalStepMm = 0.5;
    public const double MinWidthMm = 50, MaxWidthMm = 600, WidthStepMm = 10;
    private const double FrameWidth100 = 1036, FrameHeight100 = 2090;   // рама 100 мм по ушкам в модели
    private const double SideInset = 39.5, TopInset = 37.5, TopOverlap = 4;

    public static double Slot(double metalMm) => metalMm + GapMm + DoborThicknessMm + GapMm + metalMm;

    public static IReadOnlyList<FrameDimension> Plan(int? profileMm, double metalMm, double widthMm)
    {
        if (profileMm != 100) return Array.Empty<FrameDimension>();
        double slot = Slot(metalMm);
        double stripPost = FrameHeight100 - TopInset - (slot + 2);
        double span = FrameWidth100 - 2 * SideInset - 2 * slot;   // просвет между вертикальными планками
        double stripTop = span + 2 * metalMm;
        double doborPost = stripPost + metalMm + GapMm;
        double doborTop = span + 2 * (metalMm + GapMm) + 2 * TopOverlap;
        static double R(double v) => Math.Round(v, 3);
        var plan = new List<FrameDimension>();
        foreach (var p in StripPosts)
        {
            plan.Add(new FrameDimension(StripAssembly, p, "D1@Ескіз1", R(slot)));
            plan.Add(new FrameDimension(StripAssembly, p, "D7@Листовий метал2", R(metalMm)));
            plan.Add(new FrameDimension(StripAssembly, p, "D2@Базова кромка", R(stripPost)));
        }
        plan.Add(new FrameDimension(StripAssembly, StripTop, "D1@Ескіз1", R(slot)));
        plan.Add(new FrameDimension(StripAssembly, StripTop, "D2@Базова кромка", R(stripTop)));
        foreach (var p in DoborPosts.Append(DoborTop))
        {
            plan.Add(new FrameDimension(DoborAssembly, p, "D2@Ескіз1", DoborThicknessMm));
            plan.Add(new FrameDimension(DoborAssembly, p, "D4@Ескіз1", R(widthMm)));
            plan.Add(new FrameDimension(DoborAssembly, p, "D1@Основа", R(p == DoborTop ? doborTop : doborPost)));
        }
        return plan;
    }
}
