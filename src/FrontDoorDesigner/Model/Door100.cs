using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FrontDoorDesigner.Model;

/// <summary>Дверь 100 из приложения по монтажному размеру (пользователь, 23.11.2026: «накладки и наличник тоже перестраивались через
/// программу и погонажный комплект и полотно»). Эталон — модель при 860 × 2050. Рама — фактическая по задним граням стоек (обратное к
/// <see cref="MountingSize.S100FromFrame"/>): верх и порог = рама − 140, закривашка = рама − 362 (как в модели: 500 при 862 — правило
/// по модели, у пользователя не уточнялось), стойки = высота рамы. Полотно — по наружной накладке: ширина D38 = наружная − 0,5,
/// высота D43 = наружная (порог 57) или + 20 (порог 20 / 36), + 0,052 на загиб. Накладки — по таблице производства: наружная
/// W − 90 × H − 80 (2050 → 1975), внутренняя W − 125 × H − 115 (2050 → 1940; пользователь 23.11.2026: по таблице). Каждый размер
/// пишется только в конфигурации, на которую деталь ссылается в модели (прочитана при загрузке типа): у деталей рамы конфигурации —
/// разные типы конструкции и пороги, запись во все испортила бы их. Конфигурация не прочиталась — деталь не пишется.</summary>
public static class Door100
{
    public const string Top = "Стійка-верхня-2-ПК-100-мм", Sill = "Поріг-2-ПК-100-мм", Cover = "Закривашка",
        HingePost = "Стійка-петльова-права-2-ПК-100-мм", LockPost = "Стійка-замкова-права-2-ПК-100-мм", Leaf = "Полотно-праве-2-ПК-100-мм",
        Outer = "573.1-Зовнішня", Inner = "573.1-Внутрішня";

    private const string Bottom = "Стійка-нижня-поріг-2-ПК-100-мм.SLDASM", Overlays = "Накладки.SLDASM";

    /// <summary>Детали, чьи конфигурации читаются при загрузке типа: подсборка (файл) и компонент.</summary>
    public static IReadOnlyList<(string Assembly, string Component)> Parts { get; } = new[]
    {
        ("Стійка-верхня-2-ПК-100-мм.SLDASM", Top), (Bottom, Sill), (Bottom, Cover),
        ("Стійка-петльова-2-ПК-100-мм.SLDASM", HingePost), ("Стійка-замкова-2-ПК-100-мм.SLDASM", LockPost),
        ("Полотно-2-ПК-100-мм.SLDASM", Leaf), (Overlays, Outer), (Overlays, Inner),
    };

    /// <summary>Фактическая рама по монтажному размеру: ширина 740…1000 — на 2 больше, иначе та же; высота 2050 → 2053, иначе на 2 меньше.</summary>
    public static (double WidthMm, double HeightMm) Frame(int widthMm, int heightMm) =>
        (widthMm is >= 740 and <= 1000 ? widthMm + 2 : widthMm, heightMm == 2050 ? 2053 : heightMm - 2);

    public static int OuterHeight(int heightMm) => heightMm == 2050 ? 1975 : heightMm - 80;
    public static int InnerHeight(int heightMm) => heightMm == 2050 ? 1940 : heightMm - 115;

    private static readonly Regex SillOfLeaf = new(@"(\d+)\s*мм", RegexOptions.CultureInvariant);

    /// <summary>Полотно при пороге 20 / 36 — на 20 мм выше, чем при 57 (пользователь, 19.11.2026): по конфигурации полотна в модели.</summary>
    public static double LeafRise(IReadOnlyDictionary<string, string> configs) =>
        configs.TryGetValue(Leaf, out var leafCfg) && SillOfLeaf.Match(leafCfg) is { Success: true } m && m.Groups[1].Value != "57" ? 20 : 0;

    /// <summary>На сколько верхняя стойка короче фактической рамы — своё в каждой конфигурации детали (пользователь, 29.11.2026: «у
    /// конфигураций свои»; сняты с модели при двери 930 × 2050, рама 932). Конфигурация не из списка — 140, как было для всех.</summary>
    public static double TopOffset(IReadOnlyDictionary<string, string> configs) =>
        configs.TryGetValue(Top, out var c) && TopOffsets.TryGetValue(c, out var k) ? k : 140;

    /// <summary>То же для порога — по его конфигурации.</summary>
    public static double SillOffset(IReadOnlyDictionary<string, string> configs) =>
        configs.TryGetValue(Sill, out var c) && SillOffsets.TryGetValue(c, out var k) ? k : 140;

    public static readonly IReadOnlyDictionary<string, double> TopOffsets = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["катаний [тип 5]"] = 140, ["катаний [В. О. тип 5]"] = 140, ["катаний [В. О. тип 1]"] = 170,
        ["гнутий [тип 5]"] = 210, ["гнутий [В. О. тип 5]"] = 140, ["гнутий [В. О. тип 1]"] = 200,
    };

    public static readonly IReadOnlyDictionary<string, double> SillOffsets = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["гнутий [57 мм]"] = 140, ["гнутий [36 мм]"] = 190, ["гнутий [20 мм]"] = 210, ["гнутий [20 мм з нахилом 15°]"] = 210,
        ["катаний [57 мм]"] = 140, ["катаний [36 мм]"] = 140, ["катаний [20 мм]"] = 190, ["катаний [20 мм з нахилом 15°]"] = 210,
    };

    /// <summary>Размеры двери 100 — строка «2 ПК 100 мм» общей таблицы типов (<see cref="DoorTypes"/>).</summary>
    public static IReadOnlyList<FrameDimension> Plan(int? profileMm, int widthMm, int heightMm, IReadOnlyDictionary<string, string> configs) =>
        profileMm != 100 ? Array.Empty<FrameDimension>()
            : DoorTypes.Sizes(DoorTypes.OfProfile(100), new SizeInput(widthMm, heightMm, 57, HingeSide.Right, 3, configs));
}
