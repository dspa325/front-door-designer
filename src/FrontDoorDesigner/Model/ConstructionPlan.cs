using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Толщина листа детали (металл; краска в модели не строится), мм. Толщина у детали одна на все конфигурации.</summary>
public sealed record SheetThickness(string Part, double ThicknessMm);

/// <summary>Конфигурация, на которую ссылается компонент в сборке-родителе.</summary>
public sealed record ComponentConfiguration(string Assembly, string Component, string Configuration)
{
    /// <summary>Записать во все конфигурации сборки-родителя: ссылка компонента хранится в каждой из них отдельно, а у родителя
    /// конфигурации — про другое (у подсборки порога — виды профиля, высота порога от них не зависит).</summary>
    public bool EveryParentConfiguration { get; init; }
}

/// <summary>Внешний вид (.p2m) на уровне детали.</summary>
public sealed record PartAppearance(string Part, string AppearanceFile);

/// <summary>Внешний вид (.p2m) на уровне компонента в сборке.</summary>
public sealed record ComponentAppearance(string Assembly, string Component, string AppearanceFile);

/// <summary>Состояние отображения компонента: в сборке Assembly компонент первого уровня Component показывает состояние State
/// своего документа. ParentState — в каком состоянии самой сборки это записать ("" — в текущем).</summary>
public sealed record ComponentDisplayState(string Assembly, string Component, string State, string ParentState = "");

/// <summary>Размер детали (во всех конфигурациях), мм — компенсация роста габарита от толщины.</summary>
/// <summary>Configuration — только в этой конфигурации детали (высота порога); null — во всех.</summary>
public sealed record PartDimension(string Part, string Dimension, double ValueMm, string? Configuration = null);

/// <summary>Места конструкции в модели: детали стоек и порога, компонент-переключатель высоты порога, полотно и петли.</summary>
public sealed record ConstructionPlaces(IReadOnlyList<string> Posts, string Sill, string SillAssembly, string SillComponent,
                                        string LeafAssembly, string LeafComponent, string HingeAssembly, IReadOnlyList<string> Hinges,
                                        string LeafPart = "", IReadOnlyList<string>? FemaleHinges = null,
                                        string DoorAssembly = "", string FrameNode = "", string LeafNode = "",
                                        string SillHeightAssembly = "", string SillHeightComponent = "");

/// <summary>Свойство документа (настраиваемое свойство SolidWorks) — текст.</summary>
public sealed record DocumentProperty(string Assembly, string Name, string Value);

/// <summary>«Тип 5»: где в модели SolidWorks лежит конструкция (читается при загрузке типа). Правила есть только для профиля 63.
/// Высоту порога переключает конфигурация «поріг [NN мм]» самой детали порога в подсборке «Стійка-нижня-поріг-2-ПК-63-мм» (у подсборки
/// с 26.11.2026 конфигурации — виды профиля; сверка с моделью, 28.11.2026).</summary>
public static class ConstructionPlan
{
    /// <summary>Состояние отображения сборки двери, в котором работает приложение: готовые состояния двери («RAL 7016» — рама и
    /// полотно одного цвета) приложение не трогает.</summary>
    public const string AppState = "Застосунок";

    // толщина — правые оригиналы (и при левой стороне, когда они погашены): левые стойки зеркальные и повторяют их
    private static readonly string[] Posts =
    [
        "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", "Стійка-замкова-права-2-ПК-63-мм.SLDPRT", "Стійка-верхня-2-ПК-63-мм.SLDPRT",
    ];
    private const string Sill = "Поріг-2-ПК-63-мм.SLDPRT";

    // узел порога в раме — по нему состояние отображения (цвет) порога
    private const string SillAssembly = "Рама-2-ПК-63-мм.SLDASM", SillComponent = "Стійка-нижня-поріг-2-ПК-63-мм";
    // высота порога — конфигурация детали порога в её подсборке
    private const string SillHeightAssembly = "Стійка-нижня-поріг-2-ПК-63-мм.SLDASM", SillHeightComponent = "Поріг-2-ПК-63-мм";
    // цвет полотна — вид верхней сборки на компоненте полотна: вид, записанный в «2-ПК-63-мм», в SolidWorks не виден
    // (перекрывается видом самой детали), а в исходной модели цвет стоял именно здесь
    private const string LeafAssembly = FrameSide.TypesAssembly, LeafComponent = "2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1";

    /// <summary>Деталь полотна — правый оригинал (левое полотно — его зеркало, своего листа у него нет).</summary>
    public const string LeafPart = "Полотно-праве-2-ПК-63-мм.SLDPRT";

    /// <summary>Крашеные детали петель в блоке: в «папе» — «Петля» узла «Петля-папа-N», в «маме» — «Петля-права-мама»
    /// узла «Петля-мама-N» (слева — зеркальные «Петля-ліва» и «Петля-ліва-мама» в узлах «…-ліва-N»);
    /// палец — как в модели. Имена — из верхней сборки («Блок-петлів-права-папа-1/Петля-папа-2/Петля-1»): виды пишутся
    /// туда, вид в блоке перекрывается старыми видами верхней сборки (верхний платик справа оставался серым).</summary>
    private static string[] HingeParts(string block)
    {
        bool left = block.Contains("-ліва-", StringComparison.Ordinal);
        string part = block.EndsWith("-мама", StringComparison.Ordinal) ? (left ? "Петля-ліва-мама" : "Петля-права-мама") : (left ? "Петля-ліва" : "Петля");
        return InBlock(block, part);
    }

    /// <summary>Деталь part в узлах 1–3 блока — имена от верхней сборки.</summary>
    private static string[] InBlock(string block, string part) =>
        [.. new[] { 1, 2, 3 }.Select(i => $"{block}-1/{FrameHinges.NodeOf(block)}-{i}/{part}-1")];

    /// <summary>Где в модели читать конструкцию при загрузке типа — те же места, куда она пишется; null — правил нет.
    /// Цвет петель «папа» читается из блока «папа» стороны, «мама» — из блока «мама».</summary>
    public static ConstructionPlaces? Places(int? profileMm, HingeSide hinge)
    {
        if (profileMm != 63) return null;
        string papa = FrameSide.HingeBlocks(hinge)[0], mama = FrameSide.HingeBlocks(hinge)[1];
        return new ConstructionPlaces(Posts, Sill, SillAssembly, SillComponent, LeafAssembly, LeafComponent, FrameSide.TypesAssembly, HingeParts(papa), LeafPart,
                                      HingeParts(mama), DoorAssembly, FrameNode, LeafNode, SillHeightAssembly, SillHeightComponent);
    }

    public static string StainlessFile(string appearanceDir) => Path.Combine(appearanceDir, "Нержавейка.p2m");

    /// <summary>Имена состояний отображения в модели: без краски и нержавейка — как в «Материал» (краска — «RAL код»).</summary>
    public const string BareState = "Оцинковка", StainlessState = "Нержавійка";

    private const string DoorAssembly = "2-ПК-63-мм.SLDASM", FrameNode = "Рама-2-ПК-63-мм", LeafNode = "Полотно-2-ПК-63-мм";

    /// <summary>Свойство верхней сборки: правки деталей полотна (в SolidWorks этих деталей пока нет).</summary>
    public const string LeafPartsProperty = "Деталі полотна, правки";

    /// <summary>Свойство верхней сборки: краска полотна (с одной стороны листа), мм.</summary>
    public const string LeafPaintProperty = "Фарба полотна, мм";

    /// <summary>Свойство верхней сборки: зазор полотна до рамы после покраски, мм.</summary>
    public const string LeafGapProperty = "Зазор полотна, мм";

    /// <summary>Свойство верхней сборки: краска стоек (с одной стороны листа), мм.</summary>
    public const string PostPaintProperty = "Фарба стійок, мм";

    /// <summary>Свойство верхней сборки: краска порога этой высоты (с одной стороны листа), мм.</summary>
    public static string SillPaintProperty(int height) => $"Фарба порогу {height} мм, мм";
}
