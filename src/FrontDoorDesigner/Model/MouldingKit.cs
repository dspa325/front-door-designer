using System;
using System.Collections.Generic;

namespace FrontDoorDesigner.Model;

/// <summary>Основа погонажного комплекта: монтажная П-образная планка или стартовый брус.</summary>
public enum MouldingBase { Strip, Brus }

/// <summary>Погонажний-комплект (МДФ → «Погонажний комплект», пользователь 23.11.2026): в верхней сборке — «Погонажний-комплект-1»
/// (МДФ\Погонажний-комплект): добор, телескопический наличник и основа. Основа — конфигурация комплекта: «Монтажна П-подібна планка»
/// (планка включена, брус погашен) или «Стартовий брус» (наоборот). Приложение читает при загрузке типа, включён ли комплект
/// и какая у него основа; длины комплекта считает сама модель.</summary>
public static class MouldingKit
{
    public const string Component = "Погонажний-комплект";
    public const string StripConfiguration = "Монтажна П-подібна планка", BrusConfiguration = "Стартовий брус";

    public static ComponentSwitch Switch(bool on) => new(FrameSide.TypesAssembly, Component, on);

    public static string ConfigurationOf(MouldingBase b) => b == MouldingBase.Brus ? BrusConfiguration : StripConfiguration;

    public static ComponentConfiguration Configuration(MouldingBase b) => new(FrameSide.TypesAssembly, Component, ConfigurationOf(b));

    /// <summary>Основа по конфигурации комплекта; другая конфигурация — null.</summary>
    public static MouldingBase? BaseOf(string? configuration) => configuration switch
    {
        StripConfiguration => MouldingBase.Strip,
        BrusConfiguration => MouldingBase.Brus,
        _ => null,
    };

    /// <summary>Рама сзади, мм: ширина и высота по наружным кромкам задних полок. Дверь 100 — <see cref="Door100.Frame"/>;
    /// у 63 и 3 ПК ширина на 2 больше размера двери, высота равна ему (формулы стоек в модели, 29.12.2026). На двери 90
    /// комплект не ставится (пользователь, 29.12.2026) — null.</summary>
    public static (double WidthMm, double HeightMm)? Frame(DoorTypeName type, int widthMm, int heightMm) => type switch
    {
        { Contours: 2, ProfileMm: 90 } => null,
        { Contours: 2, ProfileMm: 100 } => Door100.Frame(widthMm, heightMm),
        _ => (widthMm + 2, heightMm),
    };

    /// <summary>Задняя полка рамы, мм: на неё ложится стартовый брус (ширина бруса — полка + 3; пользователь, 29.12.2026:
    /// «По полке рамы»).</summary>
    public static double RearShelf(DoorTypeName type) => type switch
    {
        { Contours: 2, ProfileMm: 63 } => 41,
        { Contours: 3 } => 55,
        _ => 70,
    };

    /// <summary>Длины комплекта по раме (<see cref="Frame"/>) — для проверки модели: приложение их не пишет. В модели они — уравнения:
    /// «Дизайнер» передаёт деталям раму, полку, гиб и порог показанного типа, поэтому при переключении основы комплект сразу стоит
    /// под текущую дверь. Добор на планке — 4,5 мм от кромки рамы, как в чертежах 2025 года (пользователь, 30.12.2026); сама планка — 2,75
    /// (стенка 1 + зазор 0,75). Брус — вровень с кромкой, добор на нём — 10,75;
    /// у каждой основы свои конфигурации добора и наличника.</summary>
    public static IReadOnlyList<FrameDimension> Plan(DoorTypeName type, (double WidthMm, double HeightMm)? frame, bool on, MouldingBase b)
    {
        if (frame is not var (w, h) || !on) return Array.Empty<FrameDimension>();
        static double R(double v) => Math.Round(v, 3);
        const string Dobor = "Добір.SLDASM", Telescope = "Лиштва-телескопічна.SLDASM";
        bool strip = b == MouldingBase.Strip;
        string fit = strip ? " · планка" : "", doborCfg = "Добір -> Горизонтальний" + fit, telCfg = "Телеск. лиштва -> Горизонтальний" + fit;
        double edge = strip ? 4.5 : 10.75;   // от кромки рамы до добора
        var plan = new List<FrameDimension>();
        if (strip)
        {
            const string Strip = "Монтажна-П-подібна-планка.SLDASM", Cfg = "20 мм";
            plan.Add(new(Strip, "Монтажна-П-подібна-планка-горизонтальна", "D2@Базова кромка", R(w - 34.5), Cfg));
            plan.Add(new(Strip, "Монтажна-П-подібна-планка-ліва", "D2@Базова кромка", R(h - 18.25), Cfg));
            plan.Add(new(Strip, "Монтажна-П-подібна-планка-права", "D2@Базова кромка", R(h - 18.25), Cfg));
        }
        else
        {
            const string Brus = "Стартовий-брус.SLDASM", Cfg = "Горизонтальний";
            double post = h - (RearShelf(type) + 3);
            plan.Add(new(Brus, "Стартовий-брус-горизонтальний", "D1@Основа", R(w - 47), Cfg));
            plan.Add(new(Brus, "Стартовий-брус-вертикальний-лівий", "D1@Основа", R(post), Cfg));
            plan.Add(new(Brus, "Стартовий-брус-вертикальний-правий", "D1@Основа", R(post), Cfg));
        }
        plan.Add(new(Dobor, "Добір-горизонтальний", "D1@Основа", R(w - 2 * edge - 16), doborCfg));
        plan.Add(new(Dobor, "Добір-вертикальний-лівий", "D1@Основа", R(h - edge - 12), doborCfg));
        plan.Add(new(Dobor, "Добір-вертикальний-правий", "D1@Основа", R(h - edge - 12), doborCfg));
        plan.Add(new(Telescope, "Лиштва-телескопічна-верхня", "D1@Основа", R(w - 2 * edge + 145), telCfg));
        plan.Add(new(Telescope, "Лиштва-телескопічна-ліва", "D1@Основа", R(h - edge - 7.5), telCfg));
        plan.Add(new(Telescope, "Лиштва-телескопічна-права", "D1@Основа", R(h - edge - 7.5), telCfg));
        return plan;
    }
}
