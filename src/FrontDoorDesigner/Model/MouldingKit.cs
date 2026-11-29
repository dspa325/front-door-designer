using System;
using System.Collections.Generic;

namespace FrontDoorDesigner.Model;

/// <summary>Основа погонажного комплекта: монтажная П-образная планка или стартовый брус.</summary>
public enum MouldingBase { Strip, Brus }

/// <summary>Погонажний-комплект (МДФ → «Погонажний комплект», пользователь 23.11.2026): в верхней сборке — «Погонажний-комплект-1»
/// (МДФ\Погонажний-комплект): добор, телескопический наличник и основа. Основа — конфигурация комплекта: «Монтажна П-обр. планка»
/// (планка включена, брус погашен) или «Стартовий брус» (наоборот). Переключатель вкладки включает или гасит весь комплект
/// в активной конфигурации верхней сборки.</summary>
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

    /// <summary>Конфигурация пишется только включённому комплекту: у погашенного SolidWorks её не меняет — она уйдёт при включении.</summary>
    public static IReadOnlyList<ComponentConfiguration> Configurations(bool on, MouldingBase b) =>
        on ? new[] { Configuration(b) } : Array.Empty<ComponentConfiguration>();

    /// <summary>Картинка карточки — левая вертикальная деталь основы (как стойка): подсборка основы и имя детали в ней.</summary>
    public static (string Assembly, string Part) PicturePart(MouldingBase b) => b == MouldingBase.Brus
        ? ("Стартовий-брус.SLDASM", "Стартовий-брус-вертикальний-лівий")
        : ("Монтажна-П-подібна-планка.SLDASM", "Монтажна-П-подібна-планка-ліва");

    /// <summary>Длины комплекта по размеру двери (пользователь, 23.11.2026: «научи» — в модели всё задано числами, за дверью двигается
    /// только положение). frame — ширина и высота рамы по задним граням стоек (дверь 100 860 × 2050 → 862 × 2053). Формулы сняты с модели
    /// и проверены по посадке: планка — снизу вровень, с трёх сторон 4,5 мм внутрь; брус — вровень со всех сторон; добор — в пазах основы
    /// с зазорами 0,75 (планка) / от кромки бруса 10,75; шип наличника — по центру паза добора (зазоры 0,5). Пишется только выбранная
    /// основа включённого комплекта, в той конфигурации детали, на которую ссылается комплект; только дверь 100.
    /// С 29.11.2026 эти же длины в модели — уравнения от «Двері.txt» в конфигурациях обеих основ (пользователь: переключать планку на
    /// брус с тем же добором и наличником, у каждой основы своя подгонка): приложение их не пишет, а перечитывает файл.</summary>
    public static IReadOnlyList<FrameDimension> Plan(int? profileMm, (double WidthMm, double HeightMm)? frame, bool on, MouldingBase b)
    {
        if (profileMm != 100 || frame is not var (w, h) || !on) return Array.Empty<FrameDimension>();
        static double R(double v) => Math.Round(v, 3);
        const string Dobor = "Добір.SLDASM", Telescope = "Лиштва-телескопічна.SLDASM";
        if (b == MouldingBase.Strip)
        {
            const string Strip = "Монтажна-П-подібна-планка.SLDASM", StripCfg = "20 мм", DoborCfg = "Добір -> планка", TelCfg = "Телеск. лиштва -> планка";
            return new[]
            {
                new FrameDimension(Strip, "Монтажна-П-подібна-планка-горизонтальна", "D2@Базова кромка", R(w - 34), StripCfg),
                new FrameDimension(Strip, "Монтажна-П-подібна-планка-ліва", "D2@Базова кромка", R(h - 18), StripCfg),
                new FrameDimension(Strip, "Монтажна-П-подібна-планка-права", "D2@Базова кромка", R(h - 18), StripCfg),
                new FrameDimension(Dobor, "Добір-горизонтальний", "D1@Основа", R(w - 26.5), DoborCfg),
                new FrameDimension(Dobor, "Добір-вертикальний-лівий", "D1@Основа", R(h - 16.25), DoborCfg),
                new FrameDimension(Dobor, "Добір-вертикальний-правий", "D1@Основа", R(h - 16.25), DoborCfg),
                new FrameDimension(Telescope, "Лиштва-телескопічна-верхня", "D1@Основа", R(w + 134.5), TelCfg),
                new FrameDimension(Telescope, "Лиштва-телескопічна-ліва", "D1@Основа", R(h - 12.75), TelCfg),
                new FrameDimension(Telescope, "Лиштва-телескопічна-права", "D1@Основа", R(h - 12.75), TelCfg),
            };
        }
        {
            const string Brus = "Стартовий-брус.SLDASM", BrusCfg = "Горизонтальний", DoborCfg = "Добір -> Горизонтальний", TelCfg = "Телеск. лиштва -> Горизонтальний";
            return new[]
            {
                new FrameDimension(Brus, "Стартовий-брус-горизонтальний", "D1@Основа", R(w - 47), BrusCfg),
                new FrameDimension(Brus, "Стартовий-брус-вертикальний-лівий", "D1@Основа", R(h - 73), BrusCfg),
                new FrameDimension(Brus, "Стартовий-брус-вертикальний-правий", "D1@Основа", R(h - 73), BrusCfg),
                new FrameDimension(Dobor, "Добір-горизонтальний", "D1@Основа", R(w - 37.5), DoborCfg),
                new FrameDimension(Dobor, "Добір-вертикальний-лівий", "D1@Основа", R(h - 22.75), DoborCfg),
                new FrameDimension(Dobor, "Добір-вертикальний-правий", "D1@Основа", R(h - 22.75), DoborCfg),
                new FrameDimension(Telescope, "Лиштва-телескопічна-верхня", "D1@Основа", R(w + 123.5), TelCfg),
                new FrameDimension(Telescope, "Лиштва-телескопічна-ліва", "D1@Основа", R(h - 18.25), TelCfg),
                new FrameDimension(Telescope, "Лиштва-телескопічна-права", "D1@Основа", R(h - 18.25), TelCfg),
            };
        }
    }

    /// <summary>Комплект в приложении отличается от модели сцены (shown — как в модели; null — комплекта в сборке нет): включили,
    /// выключили или сменили основу у включённого.</summary>
    public static bool Differs((bool On, MouldingBase Base)? shown, bool on, MouldingBase b) =>
        shown is { } s && (s.On != on || on && s.Base != b);
}
