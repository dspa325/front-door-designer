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

/// <summary>DisplayState — имя состояния отображения верхней сборки: показывает в SolidWorks выбранные цвета ("" — не менять).
/// Properties — свойства документов (краска: в модели её нет, хранится свойством верхней сборки).</summary>
public sealed record ConstructionWrite(IReadOnlyList<SheetThickness> Sheets, IReadOnlyList<ComponentConfiguration> Configurations,
                                       IReadOnlyList<PartAppearance> Parts, IReadOnlyList<ComponentAppearance> Components,
                                       IReadOnlyList<PartDimension> Dimensions, string DisplayState = "", IReadOnlyList<DocumentProperty>? Properties = null)
{
    public static ConstructionWrite Empty { get; } = new([], [], [], [], []);

    public IReadOnlyList<DocumentProperty> Properties { get; init; } = Properties ?? [];

    /// <summary>Состояния отображения узлов — по порядку записи (сверху вниз, ссылка верхней сборки — последней).</summary>
    public IReadOnlyList<ComponentDisplayState> States { get; init; } = [];

    /// <summary>Файл вида «без краски» (оцинковка) — для внутренней стороны деталей рамы; "" — рядом с видом детали.</summary>
    public string BareLook { get; init; } = "";
}

/// <summary>Папки внешних видов проекта: Paint — краски RAL («Покраска»), Material — оцинковка, нержавейка, золото («Материал»).
/// Нет новой папки — «Внешний вид» (пользователь, 13.11.2026: файлы перенесены в «Покраска» и «Материал»).</summary>
public sealed record AppearanceFolders(string Paint, string Material)
{
    /// <summary>Папки проекта root: «Покраска» и «Материал», если есть, иначе «Внешний вид».</summary>
    public static AppearanceFolders Of(string root)
    {
        string old = Path.Combine(root, "Внешний вид");
        string Pick(string name) => Directory.Exists(Path.Combine(root, name)) ? Path.Combine(root, name) : old;
        return new AppearanceFolders(Pick("Покраска"), Pick("Материал"));
    }
}

/// <summary>«Тип 5» → что писать в SolidWorks. Правила есть только для профиля 63.
/// Порог: в модель уходит толщина выбранного окна (у детали порога и закривашки толщина одна на все конфигурации);
/// высоту переключает конфигурация «поріг [NN мм]» самой детали порога в подсборке «Стійка-нижня-поріг-2-ПК-63-мм» (у подсборки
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
    // внешний вид — на всех деталях рамы, в т. ч. зеркальных
    private static readonly string[] LookPosts =
    [
        "Стійка-петльова-ліва-2-ПК-63-мм.SLDPRT", "Стійка-петльова-права-2-ПК-63-мм.SLDPRT",
        "Стійка-замкова-ліва-2-ПК-63-мм.SLDPRT", "Стійка-замкова-права-2-ПК-63-мм.SLDPRT", "Стійка-верхня-2-ПК-63-мм.SLDPRT",
    ];
    // пластины стоек — проектные детали рамы: вид — как у стоек (пользователь: «пластины подхватывают цвет стойки»)
    private static readonly string[] Plates = ["Пластина-58x100.SLDPRT", "Пластина-58x140.SLDPRT", "Пластина-58x32.5.SLDPRT"];
    private const string Sill = "Поріг-2-ПК-63-мм.SLDPRT", Cover = "Закривашка.SLDPRT";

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
    private static bool IsFemale(string block) => block.EndsWith("-мама", StringComparison.Ordinal);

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

    public static string AppearanceFile(string appearanceDir, string code) => Path.Combine(appearanceDir, $"RAL {code}.p2m");
    public static string StainlessFile(string appearanceDir) => Path.Combine(appearanceDir, "Нержавейка.p2m");
    public static string GoldFile(string appearanceDir) => Path.Combine(appearanceDir, "Золото.p2m");
    public static string BareFile(string appearanceDir) => Path.Combine(appearanceDir, "Оцинковка.p2m");

    /// <summary>Платики (на полотне) в блоке «мама» — красятся в цвет полотна.</summary>
    private static string[] HingePlates(string block) => block.EndsWith("-мама", StringComparison.Ordinal)
        ? InBlock(block, block.Contains("-ліва-", StringComparison.Ordinal) ? "Платик-лівий" : "Платик") : [];

    /// <summary>Подшипники в блоке «папа» — всегда золото.</summary>
    private static string[] HingeBearings(string block) => block.EndsWith("-папа", StringComparison.Ordinal)
        ? InBlock(block, block.Contains("-ліва-", StringComparison.Ordinal) ? "Підшипник-лівий" : "Підшипник") : [];

    /// <summary>hinge — сторона петель: цвет пишется на детали блоков этой стороны (блоки другой стороны погашены) —
    /// видом верхней сборки на экземплярах; библиотечные детали петель не меняются.</summary>
    public static ConstructionWrite For(int profileMm, FrameConstruction c, string appearanceDir, HingeSide hinge = HingeSide.Right) =>
        For(profileMm, c, new AppearanceFolders(appearanceDir, appearanceDir), hinge);

    public static ConstructionWrite For(int profileMm, FrameConstruction c, AppearanceFolders folders, HingeSide hinge = HingeSide.Right)
    {
        if (profileMm != 63) return ConstructionWrite.Empty;
        string appearanceDir = folders.Paint, materialDir = folders.Material;
        double sill = c.SillSheetMm(c.SillHeight);
        // краска 0 — без краски: оцинковка вместо RAL (у порога — по краске выбранного порога)
        return new ConstructionWrite(
            Posts.Select(p => new SheetThickness(p, c.PostSheetMm)).Append(new(Sill, sill)).Append(new(Cover, sill))
                 .Append(new(LeafPart, Math.Round(c.LeafMetalMm, 2))).Concat(c.PartSheets.Select(PlateParts.Current).Distinct()).ToList(),
            // порог и сборка полотна: у обеих конфигурации «поріг [NN мм]» (у сборки полотна — как у её детали; пользователь, 26.11.2026)
            [new ComponentConfiguration(SillHeightAssembly, SillHeightComponent, ProfileFlanges.SillConfiguration(c.SillHeight)) { EveryParentConfiguration = true },
             new ComponentConfiguration(DoorAssembly, LeafNode, ProfileFlanges.SillConfiguration(c.SillHeight))],
            // рама, порог и полотно видом не красятся (общие детали библиотеки — одни на все типы): их цвет — состояния отображения (States)
            [],
            Array.Empty<ComponentAppearance>()
                // петли: «папа» — цвет петель, «мама» — свой
                .Concat(FrameSide.HingeBlocks(hinge).SelectMany(b => HingeParts(b).Select(h =>
                    new ComponentAppearance(FrameSide.TypesAssembly, h, AppearanceFile(appearanceDir, IsFemale(b) ? c.FemaleHingeColor : c.HingeColor)))))
                .Concat(FrameSide.HingeBlocks(hinge).SelectMany(b => HingePlates(b).Select(p =>
                    new ComponentAppearance(FrameSide.TypesAssembly, p, AppearanceFile(appearanceDir, c.LeafColor)))))
                .Concat(FrameSide.HingeBlocks(hinge).SelectMany(b => HingeBearings(b).Select(p =>
                    new ComponentAppearance(FrameSide.TypesAssembly, p, GoldFile(materialDir)))))
                .ToList(),
            // полки, глубина и ширина — у каждой стойки и каждого порога свои (порог — в конфигурации своей высоты);
            // кромки глубины и ширины держат габарит профиля при толщине листа
            ProfileFlanges.Dimensions(c).Concat(c.PartEdits.Select(PlateParts.Current).OfType<PartDimension>()).Concat(LeafDepth(c)).ToList(),
            DisplayState(c),
            // краска с двух сторон — в модели её нет (лист — металл): хранится свойствами верхней сборки, читается при загрузке
            new[] { new DocumentProperty(FrameSide.TypesAssembly, PostPaintProperty, Mm(c.PostPaintMm)),
                    new DocumentProperty(FrameSide.TypesAssembly, LeafGapProperty, Mm(c.LeafGapMm)),
                    new DocumentProperty(FrameSide.TypesAssembly, LeafPaintProperty, Mm(c.LeafPaintMm)),
                    new DocumentProperty(FrameSide.TypesAssembly, LeafPartsProperty, LeafParts.Format(c.LeafEdits)) }
                .Concat(FrameConstruction.SillHeights.Select(h => new DocumentProperty(FrameSide.TypesAssembly, SillPaintProperty(h), Mm(c.Sill(h).PaintMm))))
                .ToList()) { BareLook = BareFile(materialDir), States = DisplayStates(c) };
    }

    /// <summary>Имена состояний отображения в модели: краска — как файл в «Покраска», без краски и нержавейка — как в «Материал».</summary>
    public static string PaintState(string code) => $"RAL {code}";
    public const string BareState = "Оцинковка", StainlessState = "Нержавійка";

    private const string DoorAssembly = "2-ПК-63-мм.SLDASM", DoorNode = "2-ПК-63-мм", FrameNode = "Рама-2-ПК-63-мм", LeafNode = "Полотно-2-ПК-63-мм";

    /// <summary>Какому узлу какое состояние выбрать (пользователь, 25.11.2026: «цель — изменять состояние отображения»). Рама и полотно —
    /// в сборке двери, в состоянии приложения; порог — в раме, в состоянии её цвета (нержавейка и «без краски» — свои состояния порога);
    /// последней — ссылка верхней сборки на состояние приложения у двери. Краска 0 — «Оцинковка».</summary>
    private static IReadOnlyList<ComponentDisplayState> DisplayStates(FrameConstruction c)
    {
        string paint = PaintState(c.FrameColor);
        string frame = c.PostPaintMm <= 0 ? BareState : paint;
        string sill = c.SillMaterial == SillMaterial.Stainless ? StainlessState : c.Sill(c.SillHeight).PaintMm <= 0 ? BareState : paint;
        return
        [
            new(DoorAssembly, FrameNode, frame, AppState),
            new(DoorAssembly, LeafNode, PaintState(c.LeafColor), AppState),
            new(SillAssembly, SillComponent, sill, frame),
            // пластины рамы — компоненты главной сборки (25.11.2026): цвет рамы — их собственным одноимённым состоянием
            .. PlateParts.All.SelectMany(p => p.Instances).Select(n => new ComponentDisplayState(FrameSide.TypesAssembly, n, frame)),
            new(FrameSide.TypesAssembly, DoorNode, AppState),
        ];
    }

    /// <summary>Глубина полотна — ровно 55 при любом листе (пользователь, 12.11.2026): задние полки длинных кромок — D36 и D20 заготовки
    /// (каждый — своя кромка). На копии детали: 63,25 → 54,755, 63,495 → 55,000 при листе 0,6; глубина растёт с листом на 3,555 мм/мм.</summary>
    public const double LeafDepthMm = 55;

    private static IEnumerable<PartDimension> LeafDepth(FrameConstruction c)
    {
        double back = Math.Round(63.495 + (LeafDepthMm - 55) - 3.555 * (c.LeafMetalMm - 0.6), 4);
        return [new(LeafPart, "D36@Основа__", back), new(LeafPart, "D20@Основа__", back)];
    }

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

    private static string Mm(double mm) => Math.Round(mm, 3).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Состояние отображения верхней сборки — какие цвета полотна и петель сейчас выбраны.</summary>
    public static string DisplayState(FrameConstruction c) => $"Полотно RAL {c.LeafColor} · Петлі RAL {c.HingeColor}" +
        (c.FemaleHingeColor != c.HingeColor ? $" · мама RAL {c.FemaleHingeColor}" : "");
}
