using System;
using System.Collections.Generic;
using System.Diagnostics;
using SolidWorks.Interop.sldworks;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Services;

/// <summary>Ошибка вызова SolidWorks через позднее связывание с именем члена COM.</summary>
public sealed class SwCallException : Exception
{
    public SwCallException(string member, Exception inner)
        : base($"{member}: {(inner is TargetInvocationException { InnerException: { } e } ? e : inner).Message}", inner) => Member = member;

    public string Member { get; }
}

/// <summary>Итог записи размера двери управляющими размерами: Written — записано значений, Same — уже были такими, Documents —
/// документов с управляющими размерами, Rebuild — время перестроения, Errors — элементы верхней сборки с ошибками.
/// Shown — сколько из этих документов — стойки рамы ПОКАЗАННОЙ двери (включённые детали «Стійка-…» её подсборки «Рама-…»): 0 — размер этой двери
/// записать некуда, и в модель ничего не пишется (24.12.2026: приложение сообщало «размер записан», меняя только документы других типов).</summary>
public sealed record SwSizeResult(int Written, int Same, int Documents, TimeSpan Rebuild, IReadOnlyList<string> Errors, int Shown);

/// <summary>Толщина полотна показанной двери по модели, мм: накладки МДФ и металл между ними (NaN — не прочитан: накладки стоят
/// не в сборке «Накладки»). Hardware — стоящая фурнитура и её место относительно полотна.</summary>
public sealed record SwLeaf(double MetalMm, double OuterMdfMm, double InnerMdfMm, LeafHardware Hardware);

/// <summary>Конфигурации активной сборки — типы дверей.</summary>
/// <summary>Конфигурации верхней сборки; Components — имена компонентов верхнего уровня (по ним видно, для каких типов
/// дверь уже есть: «2-ПК-63-мм-1» → «2 ПК 63 мм»).</summary>
/// <param name="Path">полный путь файла сборки (у копии модели он другой при том же названии)</param>
public sealed record SwTypes(string Document, IReadOnlyList<string> Configurations, string Active, IReadOnlyList<string>? Components = null, string Path = "");

/// <summary>Геометрия конфигурации в координатах сборки; Skipped — компоненты без загруженной геометрии.</summary>
public sealed record SwModelData(string Document, string Configuration, IReadOnlyList<RawMesh> Meshes, int Skipped,
                                 IReadOnlyList<string>? Unplaced = null, string Timing = "", IReadOnlyList<string>? MissingPictures = null);   // Timing — время этапов чтения, для журнала   // компоненты без положения в сборке — пропущены

/// <summary>Состояние активного документа: жив ли SolidWorks, какой документ открыт
/// и есть ли в нём глобальные переменные двери (признак «нашей» сборки).</summary>
public sealed record SwProbe(bool Alive, string? Document, bool HasDoorVariables);

/// <summary>Связь с SolidWorks через COM (позднее связывание, без interop-сборок):
/// приложение собирается и запускается и на машине без SolidWorks — тогда работает демо-режим.
/// Все вызовы COM выполняются по одному (семафор), в фоновом потоке.</summary>
public sealed partial class SolidWorksService
{
    /// <summary>Переменная-маркер: Live Sync трогает только документы, где она есть.</summary>
    public const string MarkerVariable = EquationPlanner.Marker;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private object? _app;
    private Mutex? _turn;
    private static readonly TimeSpan TurnWait = TimeSpan.FromMinutes(10);

    // Имена компонентов и файлы документов на время подключения: объекты SolidWorks между операциями те же
    // (одна и та же RCW-обёртка), а каждый вызов — межпроцессный обмен 10–40 мс. Сбрасывается при промахе поиска
    // (переименовали компонент или файл) и при отключении. Доступ — только внутри Run (под _gate).
    private readonly Dictionary<object, string> _names = new(ReferenceEqualityComparer.Instance);
    // переключения, чьих компонентов в сборке не нашлось и после перечитывания дерева: повторно ради них дерево не перечитывается
    private readonly HashSet<string> _missedSwitches = new(StringComparer.Ordinal);
    // документы-подсборки с конфигурациями стороны (дверь, рама, стойки, полотно, блоки петель) — по двери; узнаются обходом раз за сеанс
    private readonly Dictionary<string, List<(string Path, int Depth)>> _sideChains = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<object, string> _paths = new(ReferenceEqualityComparer.Instance);
    // незагруженные (погашенные) детали, в которые конструкция уже записана: файл → что записано и когда сохранён;
    // совпало и файл не менялся — деталь не открывается заново на каждой синхронизации
    private readonly Dictionary<string, (string Signature, DateTime Written)> _constructionCache = new(StringComparer.OrdinalIgnoreCase);
    // виды верхней сборки уже проверены на перекрытие для этого цвета (ключ — сборка и компоненты)
    private readonly Dictionary<string, string> _upperLooksChecked = new(StringComparer.Ordinal);
    // документы, не сохранённые из-за ошибок перестройки: следующая запись перестраивает и проверяет их заново, даже
    // если менять нечего (размеры уже в модели) — иначе ошибка пропала бы из вида, а модель осталась бы сломанной
    private readonly HashSet<string> _heldSaves = new(StringComparer.OrdinalIgnoreCase);

    private string NameOf(object component)
    {
        if (!_names.TryGetValue(component, out var name))
            _names[component] = name = component is Component2 c ? c.Name2 ?? "" : Get(component, "Name2") as string ?? "";
        return name;
    }

    private string PathOf(object docOrComponent)
    {
        // типизированно (~5 мс вместо ~25 мс позднего связывания): компонент или документ
        if (!_paths.TryGetValue(docOrComponent, out var path))
            _paths[docOrComponent] = path = docOrComponent switch
            {
                Component2 c => c.GetPathName() ?? "",
                ModelDoc2 m => m.GetPathName() ?? "",
                _ => Call(docOrComponent, "GetPathName") as string ?? "",
            };
        return path;
    }

    private void ForgetNames()
    {
        _names.Clear();
        _paths.Clear();
    }

    public bool IsConnected => _app is not null;

    public string Revision { get; private set; } = "";

    /// <summary>Запущен ли процесс SolidWorks (без обращения к COM и без запуска программы).</summary>
    public static bool IsProcessRunning()
    {
        var processes = Process.GetProcessesByName("SLDWORKS");
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }

    /// <summary>Подключается к запущенному SolidWorks (если их несколько — к тому, где открыт документ) или запускает его.</summary>
    /// <param name="mayStart">запустить SolidWorks, если он не запущен; макросу нужен именно тот, из которого он вызван</param>
    public Task<string> ConnectAsync(bool mayStart = true) => Run(() =>
    {
        var type = Type.GetTypeFromProgID("SldWorks.Application")
                   ?? throw new InvalidOperationException("SolidWorks не зарегистрирован в системе (нет ProgID SldWorks.Application).");
        var app = PickRunning()
                  ?? (mayStart ? Activator.CreateInstance(type) : throw new InvalidOperationException("Не найден SolidWorks, из которого запущена команда."))
                  ?? throw new InvalidOperationException("Не удалось получить экземпляр SolidWorks.");
        Set(app, "Visible", true);
        Revision = Call(app, "RevisionNumber") as string ?? "";
        _app = app;
        // один SolidWorks — одна программа за раз: приложение и макрос (отдельный процесс) меняли бы дерево детали вперемешку
        if (app is SldWorks running) _turn = new Mutex(false, $@"Local\FrontDoorDesigner.SolidWorks.{running.GetProcessID()}");
        return Revision;
    });

    private static object? PickRunning()
    {
        var candidates = new List<(object App, bool HasDocument)>();
        foreach (var app in SwInstances.Running())
        {
            bool hasDocument;
            try { hasDocument = MainDocument(app) is not null; }
            catch (SwCallException) { hasDocument = false; }   // зависший экземпляр
            candidates.Add((app, hasDocument));
        }
        var picked = SwInstances.Pick(candidates);
        foreach (var (app, _) in candidates)
            if (!ReferenceEquals(app, picked)) Marshal.ReleaseComObject(app);   // не держим чужие экземпляры живыми
        return picked;
    }

    public void Disconnect()
    {
        _gate.Wait();
        try { ForgetNames(); _missedSwitches.Clear(); _sideChains.Clear(); _heldSaves.Clear(); _kitsOf = null; } finally { _gate.Release(); }
        var app = Interlocked.Exchange(ref _app, null);
        if (app is not null && Marshal.IsComObject(app)) Marshal.ReleaseComObject(app);
    }

    /// <summary>Проверка связи и активного документа. Если SolidWorks закрыли — соединение сбрасывается.</summary>
    public Task<SwProbe> ProbeAsync() => Run(() =>
    {
        if (_app is null) return new SwProbe(false, null, false);
        try
        {
            Call(_app, "RevisionNumber");
            var doc = MainDocument(_app);
            if (doc is null) return new SwProbe(true, null, false);
            string title = Call(doc, "GetTitle") as string ?? "";
            var equations = Call(doc, "GetEquationMgr");
            bool hasVars = equations is not null && ReadEquations(equations).Any(t =>
                EquationPlanner.TryParseName(t, out var name) && name.Equals(MarkerVariable, StringComparison.OrdinalIgnoreCase));
            return new SwProbe(true, title, hasVars);
        }
        catch (Exception ex) when (IsDisconnect(ex))
        {
            _app = null;
            return new SwProbe(false, null, false);
        }
    });

    /// <summary>Загруженный документ для пути, который хранит сборка: тот же путь, иначе — единственный загруженный файл с тем же
    /// именем (после переноса папок погашенный компонент хранит старый путь, а деталь загружена по новому — как основа левого
    /// зеркала). Одноимённых несколько или нет ни одного — null: чужую деталь не берём.</summary>
    public static string? LoadedPath(string storedPath, IEnumerable<string> loadedPaths)
    {
        if (string.IsNullOrEmpty(storedPath)) return null;
        var loaded = loadedPaths.ToList();
        if (loaded.FirstOrDefault(x => string.Equals(x, storedPath, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        string file = System.IO.Path.GetFileName(storedPath);
        var sameName = loaded.Where(x => string.Equals(System.IO.Path.GetFileName(x), file, StringComparison.OrdinalIgnoreCase)).ToList();
        return sameName.Count == 1 ? sameName[0] : null;
    }

    /// <summary>Ошибки документа после перестройки — то, что SolidWorks показывает в «Что неверно», без предупреждений.
    /// Один вызов на документ. Спросить не удалось — тоже ошибка: непроверенный документ не сохраняется.</summary>
    private static List<RebuildProblem> WhatsWrong(object doc, string path)
    {
        string file = System.IO.Path.GetFileName(path);
        static List<T> Items<T>(object? array, Func<object, T> convert) =>
            array is Array a ? a.Cast<object>().Select(convert).ToList() : new List<T>();
        try
        {
            ((ModelDoc2)doc).Extension.GetWhatsWrong(out object features, out object codes, out object warnings);
            return RebuildCheck.Errors(file,
                Items(features, f => f is Feature feature ? feature.Name ?? "?" : "?"),
                Items(codes, c => Convert.ToInt32(c, CultureInfo.InvariantCulture)),
                Items(warnings, w => Convert.ToBoolean(w, CultureInfo.InvariantCulture)));
        }
        catch (Exception ex) when (!IsDisconnect(ex))
        {
            return new List<RebuildProblem> { new(file, $"проверка не выполнена: {ex.Message}", -1) };
        }
    }

    /// <summary>Документ проекта (его можно сохранять автоматически): в папке верхней сборки, но не в «Фурнітура».
    /// Библиотеки (S100 и др. вне папки проекта, «Фурнітура») приложение не сохраняет никогда.</summary>
    public static bool IsProjectDocument(string path, string projectRoot) =>
        projectRoot.Length > 0 &&
        path.StartsWith(projectRoot.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) &&
        !path.Contains(@"\Фурнітура\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Включён ли компонент в подсборке (файл assemblyFile); null — сборка не загружена или компонента нет.</summary>
    /// <summary>Конструкция в открытой модели — только чтение, ничего не открывает и не меняет: высота порога (конфигурация
    /// переключателя в раме), лист стойки и порога (базовая кромка загруженной детали), краски — по файлам внешних видов
    /// (вид текущего состояния отображения, затем любого). Что не прочиталось — null, приложение оставит своё.</summary>
    public Task<ModelConstruction> ReadConstructionAsync(ConstructionPlaces places) => Run(() =>
    {
        var docs = OpenDocuments();
        T? Try<T>(Func<T?> read)
        {
            try { return read(); }
            catch (Exception ex) when (!IsDisconnect(ex)) { return default; }
        }
        // components — имена компонентов в сборке (последняя часть имени); null — вид на самой детали
        string? Look(string file, IReadOnlyCollection<string>? components = null) => Try(() =>
        {
            if (!docs.TryGetValue(file, out var model)) return null;
            foreach (int option in new[] { 1, 2 })   // 1 = это состояние отображения, 2 = все
                foreach (var rm in ((object)model.Extension.GetRenderMaterials2(option, null) as object[] ?? Array.Empty<object>()).Cast<RenderMaterial>())
                {
                    if (ConstructionReading.LookOf(rm.FileName ?? "") is not { } look) continue;
                    if (components is null) return look;
                    var on = ((object)rm.GetEntities() as object[] ?? Array.Empty<object>()).OfType<Component2>()
                        .Select(e => e.Name2 ?? "").Select(n => n[(n.LastIndexOf('/') + 1)..]).ToHashSet();
                    // «Полотно 63 мм» в плане ↔ «Полотно 63 мм-1» в модели; «Петля-1/Петля-1» ↔ «Петля-1»
                    if (components.Any(c => c[(c.LastIndexOf('/') + 1)..] is var last && on.Any(n => n == last || ComponentSwitch.IsInstanceOf(n, last)))) return look;
                }
            return null;
        });
        double? Sheet(string file) => Try<double?>(() =>
            docs.TryGetValue(file, out var doc) && BaseFlange(doc) is { } flange
                ? Math.Round(Convert.ToDouble(Get(flange.GetDefinition(), "Thickness"), CultureInfo.InvariantCulture) * 1000, 3)
                : null);
        // высота порога — конфигурация детали порога, какой её показывает верхняя сборка (документ подсборки может быть открыт
        // на другой своей конфигурации); прежняя схема — конфигурация узла порога в раме
        int? sill = places.SillHeightAssembly.Length > 0
            ? Try<int?>(() => docs.TryGetValue(FrameSide.TypesAssembly, out var topDoc) &&
                              ShownConfiguration(ShownAssemblies(topDoc), places.SillHeightAssembly, places.SillHeightComponent) is { } shown
                ? ConstructionReading.SillHeightOf(shown)
                : null)
            : Try<int?>(() =>
            docs.TryGetValue(places.SillAssembly, out var frame) &&
            Components(frame, topLevelOnly: true).FirstOrDefault(c => ComponentSwitch.IsInstanceOf(c.Name, places.SillComponent)) is { Component: { } sw }
                ? ConstructionReading.SillHeightOf(sw.ReferencedConfiguration ?? "")
                : null);
        // стойки: погашенная сторона может быть не загружена — берём первую загруженную
        double? post = places.Posts.Select(Sheet).FirstOrDefault(t => t is not null);
        // цвет рамы, полотна и порога — состояние отображения узла в его сборке (имя состояния — как у краски); узел ещё
        // в чужом состоянии (приложение его не выбирало) — прежнее чтение по видам деталей
        string State(string assemblyFile, string node) => Try(() =>
            assemblyFile.Length > 0 && node.Length > 0 && docs.TryGetValue(assemblyFile, out var parent) &&
            Components(parent, topLevelOnly: true).FirstOrDefault(c => ComponentSwitch.IsInstanceOf(c.Name, node)) is { Component: { } sw }
                ? sw.ReferencedDisplayState2 ?? ""
                : "") ?? "";
        string? Color(string? look) => look == ConstructionReading.Stainless ? null : look;
        string? frameColor = Color(ConstructionReading.LookOf(State(places.DoorAssembly, places.FrameNode)))
                             ?? places.Posts.Select(p => Look(p)).FirstOrDefault(l => l is not null and not ConstructionReading.Stainless);
        string? leafState = Color(ConstructionReading.LookOf(State(places.DoorAssembly, places.LeafNode)));
        bool? sillByState = ConstructionReading.SillStainlessOf(State(places.SillAssembly, places.SillComponent));
        string? sillLook = Look(places.Sill);
        // краска — свойства верхней сборки (лист в модели — металл); свойства нет — старая модель (лист — металл + краска)
        string? PropertyText(string name) => Try<string?>(() =>
        {
            if (!docs.TryGetValue(Model.FrameSide.TypesAssembly, out var topDoc)) return null;
            var cpm = topDoc.Extension.get_CustomPropertyManager("");
            // нет свойства — null (старая модель), а не пустая строка
            if (!((object)cpm.GetNames() as object[] ?? Array.Empty<object>()).OfType<string>().Contains(name)) return null;
            cpm.Get6(name, false, out string value, out _, out _, out _);
            return value ?? "";
        });
        double? Property(string name) =>
            double.TryParse(PropertyText(name)?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double mm) ? mm : null;
        return new ModelConstruction(sill, post, Sheet(places.Sill), sillByState ?? (sillLook is null ? null : sillLook == ConstructionReading.Stainless),
                                     frameColor, leafState ?? Color(Look(places.LeafAssembly, new[] { places.LeafComponent })),
                                     Color(Look(places.HingeAssembly, places.Hinges)),   // «папа»; «мама» — последним аргументом
                                     Property(Model.ConstructionPlan.PostPaintProperty),
                                     sill is int h ? Property(Model.ConstructionPlan.SillPaintProperty(h)) : null,
                                     Property(Model.ConstructionPlan.LeafGapProperty),
                                     places.LeafPart.Length > 0 ? Sheet(places.LeafPart) : null,
                                     Property(Model.ConstructionPlan.LeafPaintProperty),
                                     PropertyText(Model.ConstructionPlan.LeafPartsProperty),
                                     places.FemaleHinges is { } female ? Color(Look(places.HingeAssembly, female)) : null);
    });

    /// <summary>Открытые документы SolidWorks по имени файла — типизированно (путь документа ~5 мс вместо ~25 мс); один
    /// перебор на операцию.</summary>
    /// <summary>Размер двери по модели: общие переменные «Ширина» и «Висота» деталей (рама, полотно, МДФ считают от них свои
    /// размеры). Читаются из открытых документов папки модели, пока три документа не назовут одну и ту же пару; Disagree —
    /// сколько просмотренных документов назвали другую (деталь не перечитала переменные). Нет таких переменных — null.
    /// Только чтение.</summary>
    public Task<(double Width, double Height, int Agree, int Disagree)?> ReadDoorSizeAsync(string topDocument) =>
        Run<(double Width, double Height, int Agree, int Disagree)?>(() =>
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        var all = ((object)app.GetDocuments() as object[] ?? Array.Empty<object>()).Cast<ModelDoc2>().ToList();
        string root = all.Select(d => d.GetPathName() ?? "").FirstOrDefault(p => IsDocument(p, topDocument)) is { Length: > 0 } top
            ? System.IO.Path.GetDirectoryName(top) ?? "" : "";
        var seen = new Dictionary<(double, double), int>();
        foreach (var doc in all)
        {
            string path = doc.GetPathName() ?? "";
            if (root.Length > 0 && !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            double? width = null, height = null;
            // деталь с управляющими размерами (эскиз «Керування розмірами») — прямо из них: два вызова вместо перебора уравнений
            if ((object)doc.Parameter($"{DoorVariables.Width}@{DoorVariables.Sketch}") is Dimension dw &&
                (object)doc.Parameter($"{DoorVariables.Height}@{DoorVariables.Sketch}") is Dimension dh)
            {
                width = dw.SystemValue * 1000;
                height = dh.SystemValue * 1000;
            }
            if ((width is null || height is null) && (object)doc.GetEquationMgr() is EquationMgr equations)
                for (int i = 0, n = equations.GetCount(); i < n && (width is null || height is null); i++)
                {
                    if (!equations.get_GlobalVariable(i)) continue;
                    string name = DoorVariables.LeftSide(equations.get_Equation(i) ?? "") ?? "";
                    if (name == DoorVariables.Width) width = equations.get_Value(i);
                    else if (name == DoorVariables.Height) height = equations.get_Value(i);
                }
            if (width is not { } w || height is not { } h) continue;
            var key = (Math.Round(w, 3), Math.Round(h, 3));
            seen[key] = seen.GetValueOrDefault(key) + 1;
            if (seen[key] >= 3) break;
        }
        if (seen.Count == 0) return null;
        var best = seen.OrderByDescending(p => p.Value).First();
        return (best.Key.Item1, best.Key.Item2, best.Value, seen.Values.Sum() - best.Value);
    });

    /// <summary>Путь документа — это документ с таким именем? Имя приходит и с расширением («Дизайнер.SLDASM»), и без него
    /// («Дизайнер» — так его называет список типов приложения).</summary>
    public static bool IsDocument(string path, string name) =>
        path.Length > 0 && (string.Equals(System.IO.Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(System.IO.Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Размер двери — в модель через API, без файла переменных: во всех открытых документах папки модели пишутся
    /// управляющие размеры «Ширина» и «Висота» эскиза «Керування розмірами» (во все конфигурации), затем верхняя сборка
    /// перестраивается целиком. Правка самих уравнений через API роняла перестроение (RPC_E_SERVERFAULT, пробы 23.12.2026),
    /// запись размеров — нет. Модель не сохраняется. Errors — элементы верхней сборки с ошибками после перестроения.</summary>
    public Task<SwSizeResult> ApplyDoorSizeAsync(string topDocument, double widthMm, double heightMm) => Run(() =>
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        var all = ((object)app.GetDocuments() as object[] ?? Array.Empty<object>()).Cast<ModelDoc2>().ToList();
        var top = all.FirstOrDefault(d => IsDocument(d.GetPathName() ?? "", topDocument))
                  ?? throw new InvalidOperationException($"В SolidWorks не открыта сборка «{topDocument}».");
        string root = System.IO.Path.GetDirectoryName(top.GetPathName()) ?? "";
        int written = 0, same = 0;
        // документы с управляющими размерами и их размеры — сначала только найти
        var sized = new List<(ModelDoc2 Doc, List<(Dimension Dim, string Name, double Value)> Dims)>();
        foreach (var doc in all)
        {
            if (root.Length > 0 && !(doc.GetPathName() ?? "").StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            var dims = new List<(Dimension, string, double)>();
            foreach (var (name, value) in new[] { (DoorVariables.Width, widthMm), (DoorVariables.Height, heightMm) })
                if ((object)doc.Parameter($"{name}@{DoorVariables.Sketch}") is Dimension dim) dims.Add((dim, name, value));
            if (dims.Count > 0) sized.Add((doc, dims));
        }
        int documents = sized.Count;
        // сколько из них — СТОЙКИ показанной двери (включённые детали «Стійка-…» её подсборки «Рама-…»). Общие детали — наличник,
        // поперечки, закривашка — есть в любом типе и ничего не говорят о том, дойдёт ли размер до этой двери (проверка 24.12.2026:
        // дверь 63 без управляющих размеров «записывалась» успешно — менялись только общие детали, стойки и полотно оставались прежними)
        var sizedPaths = new HashSet<string>(sized.Select(x => x.Doc.GetPathName() ?? ""), StringComparer.OrdinalIgnoreCase);
        var shownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (sizedPaths.Count > 0)
            foreach (var comp in ((object)((AssemblyDoc)top).GetComponents(false) as object[] ?? Array.Empty<object>()).OfType<Component2>())
            {
                string name = comp.Name2 ?? "";
                if (comp.IsSuppressed() || !Rendering.DoorSceneBuilder.InFrameAssembly(name) ||
                    !name.Split('/')[^1].StartsWith("Стійка", StringComparison.OrdinalIgnoreCase)) continue;
                string path = comp.GetPathName() ?? "";
                if (sizedPaths.Contains(path)) shownPaths.Add(path);
            }
        if (shownPaths.Count == 0) return new SwSizeResult(0, 0, documents, TimeSpan.Zero, Array.Empty<string>(), 0);
        foreach (var (doc, dims) in sized)
            foreach (var (dim, name, value) in dims)
            {
                if (Math.Abs(dim.SystemValue * 1000 - value) < 0.0005) { same++; continue; }
                // 2 = swSetValue_InAllConfigurations; 0 — успех
                int status = dim.SetSystemValue3(value / 1000, 2, null);
                if (status != 0) throw new InvalidOperationException($"SolidWorks не принял {name} = {value} в «{doc.GetTitle()}» (код {status}).");
                written++;
            }
        var errors = new List<string>();
        var clock = Stopwatch.StartNew();
        if (written > 0)
        {
            top.ForceRebuild3(false);
            foreach (var feature in ((object)top.FeatureManager.GetFeatures(false) as object[] ?? Array.Empty<object>()).Cast<Feature>())
            {
                if (feature.IsSuppressed()) continue;
                int code = feature.GetErrorCode2(out bool warning);
                if (code != 0) errors.Add($"{feature.Name} ({(warning ? "предупреждение" : "ошибка")}, код {code})");
            }
        }
        return new SwSizeResult(written, same, documents, clock.Elapsed, errors, shownPaths.Count);
    });

    /// <summary>Толщина полотна показанной двери по модели: накладки МДФ — размер «D1@Основа» деталей «Зовнішня» и «Внутрішня» в
    /// тех конфигурациях, которыми они стоят в двери; металл — зазор между тылами накладок («D1@Расстояние1» сборки «Накладки»).
    /// Накладок в показанной двери нет — null. Только чтение.</summary>
    public Task<SwLeaf?> ReadLeafAsync(string topDocument) => Run<SwLeaf?>(() =>
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        var top = ((object)app.GetDocuments() as object[] ?? Array.Empty<object>()).Cast<ModelDoc2>()
            .FirstOrDefault(d => IsDocument(d.GetPathName() ?? "", topDocument));
        if (top is null) return null;
        var (outer, inner, panels, installed, locks) = LeafComponents(top);
        if (outer is null || inner is null) return null;
        double outerMm = InOwnConfiguration(outer, LeafThickness.PanelDimension), innerMm = InOwnConfiguration(inner, LeafThickness.PanelDimension);
        if (!double.IsFinite(outerMm) || !double.IsFinite(innerMm)) return null;
        return new SwLeaf(panels is null ? double.NaN : InOwnConfiguration(panels, LeafThickness.MetalDimension), outerMm, innerMm,
                          HardwareSeats(outer, inner, outerMm, innerMm, installed, locks));
    });

    // место фурнитуры в полотне: лица МДФ — по габаритам накладок (наружу — +Z сборки), оси замка и задвижки — их начала
    private static LeafHardware HardwareSeats(Component2 outer, Component2 inner, double outerMm, double innerMm,
                                              IReadOnlyList<Component2> installed, IReadOnlyList<Component2> locks)
    {
        var names = installed.Select(c => c.Name2 ?? "").ToList();
        if (outer.GetBox(false, false) is not double[] { Length: >= 6 } outerBox || inner.GetBox(false, false) is not double[] { Length: >= 6 } innerBox)
            return new LeafHardware(names);
        double outerFace = outerBox[5] * 1000, innerFace = innerBox[2] * 1000, outerBack = outerFace - outerMm, innerBack = innerFace + innerMm;
        double? lockAxis = locks.Select(AxisZ).FirstOrDefault(z => z is not null);
        double? latchAxis = installed.Where(c => (c.Name2 ?? "").StartsWith("Засувка", StringComparison.OrdinalIgnoreCase)).Select(AxisZ).FirstOrDefault(z => z is not null);
        var plates = new List<CylinderPlate>();
        foreach (var kit in installed.Where(c => HardwareFit.IsCylinderPlate(c.Name2 ?? "")))
            if (PartsDepth(kit) is { } depth)
                plates.Add(new CylinderPlate(kit.Name2 ?? "", Math.Round(depth.Max - outerFace, 2), Math.Round(innerFace - depth.Min, 2)));
        return new LeafHardware(names, outerBack - lockAxis, lockAxis - innerBack, latchAxis - innerBack, plates);
    }

    // от и до по толщине двери, мм — по деталям комплекта, а не по рамке самой сборки: комплект гибкий, и рамку его сборки
    // SolidWorks держит прежней формы (замер 31.12.2026: после МДФ 16 / 12 рамка сдвинулась целиком, и цилиндр выходил 70/45 вместо 70/55)
    private static (double Min, double Max)? PartsDepth(Component2 kit)
    {
        double min = double.MaxValue, max = double.MinValue;
        var queue = new Stack<Component2>(new[] { kit });
        while (queue.Count > 0)
        {
            var component = queue.Pop();
            if (component.IsSuppressed()) continue;
            if ((object)component.GetChildren() is object[] { Length: > 0 } children) { foreach (Component2 child in children) queue.Push(child); continue; }
            if (component.GetBox(false, false) is not double[] { Length: >= 6 } box) continue;
            min = Math.Min(min, box[2] * 1000); max = Math.Max(max, box[5] * 1000);
        }
        return min <= max ? (min, max) : null;
    }

    // начало компонента по толщине двери, мм (у замка и задвижки оно в середине корпуса — там же ось цилиндра и поводка)
    private static double? AxisZ(Component2 component) =>
        (object)component.Transform2 is MathTransform { ArrayData: double[] { Length: >= 12 } data } ? data[11] * 1000 : null;

    /// <summary>Толщина накладок МДФ — в модель: размер «D1@Основа» деталей «Зовнішня» и «Внутрішня» — только в ту их конфигурацию,
    /// которой они стоят в показанной двери: у других дверей толщина своя (пользователь, 31.12.2026). Затем верхняя сборка
    /// перестраивается. Общие конфигурации меняются вместе: 3 ПК 100 и 120; пороги 20 и 20 · 15° двери 100.
    /// Накладки и фурнитура идут за толщиной сами: в модели комплекты стоят на гранях МДФ. Модель не сохраняется.
    /// Documents — найдено накладок (0 — в показанной двери их нет).</summary>
    public Task<SwSizeResult> ApplyLeafMdfAsync(string topDocument, double outerMm, double innerMm) => Run(() =>
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        var top = ((object)app.GetDocuments() as object[] ?? Array.Empty<object>()).Cast<ModelDoc2>()
                      .FirstOrDefault(d => IsDocument(d.GetPathName() ?? "", topDocument))
                  ?? throw new InvalidOperationException($"В SolidWorks не открыта сборка «{topDocument}».");
        var (outer, inner, _, _, _) = LeafComponents(top);
        int written = 0, same = 0, documents = 0;
        foreach (var (component, value) in new (Component2?, double)[] { (outer, outerMm), (inner, innerMm) })
        {
            if (component is null || (object)component.GetModelDoc2() is not ModelDoc2 doc ||
                (object)doc.Parameter(LeafThickness.PanelDimension) is not Dimension dim) continue;
            documents++;
            if (Math.Abs(InOwnConfiguration(component, LeafThickness.PanelDimension) - value) < 0.0005) { same++; continue; }
            // 3 = swSetValue_InSpecificConfigurations; 0 — успех
            int status = dim.SetSystemValue3(value / 1000, 3, new[] { component.ReferencedConfiguration });
            if (status != 0) throw new InvalidOperationException($"SolidWorks не принял толщину МДФ {value} мм в «{doc.GetTitle()}», «{component.ReferencedConfiguration}» (код {status}).");
            written++;
        }
        var errors = new List<string>();
        var clock = Stopwatch.StartNew();
        if (written > 0)
        {
            top.ForceRebuild3(false);
            foreach (var feature in ((object)top.FeatureManager.GetFeatures(false) as object[] ?? Array.Empty<object>()).Cast<Feature>())
            {
                if (feature.IsSuppressed()) continue;
                int code = feature.GetErrorCode2(out bool warning);
                if (code != 0) errors.Add($"{feature.Name} ({(warning ? "предупреждение" : "ошибка")}, код {code})");
            }
        }
        return new SwSizeResult(written, same, documents, clock.Elapsed, errors, documents);
    });

    /// <summary>Детали показанной двери — на выбранные, все в активной конфигурации верхней сборки (у других типов дверей ничего не меняется).
    /// Замок и лиштва — конфигурацией своей сборки; накладка доп. замка — переменной модели, основного — включённым комплектом.
    /// Накладка, стоявшая под замок другого рода, возвращается к штатной (<see cref="LockChoice.PlateFits"/>).
    /// Вырезы не трогает — их сверяет <see cref="CutSync"/>. Модель не сохраняется.</summary>
    public Task<SwSizeResult> ApplySwapAsync(string topDocument, string configuration, IReadOnlyList<SwapOption> wanted) => Run(() =>
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        var top = ((object)app.GetDocuments() as object[] ?? Array.Empty<object>()).Cast<ModelDoc2>()
                      .FirstOrDefault(d => IsDocument(d.GetPathName() ?? "", topDocument))
                  ?? throw new InvalidOperationException($"В SolidWorks не открыта сборка «{topDocument}».");
        string active = (top.GetActiveConfiguration() as Configuration)?.Name ?? "";
        if (active != configuration) throw new InvalidOperationException($"В SolidWorks показана другая дверь: «{active}».");
        var assembly = (AssemblyDoc)top;
        var components = ((object)assembly.GetComponents(true) as object[] ?? Array.Empty<object>()).OfType<Component2>().ToList();
        // сначала найти всё, потом менять: половина выбора в модель не попадает
        var changes = new List<Func<bool>>();   // true — модель изменена
        bool kitsLeave = false;
        foreach (var option in wanted.OrderBy(o => o.Slot))
            switch (option)
            {
                case LockOption own:
                {
                    var component = OnDoor(LockChoice.ComponentOf(own.Place), own.Configuration);
                    kitsLeave |= component.ReferencedConfiguration != own.Configuration;
                    changes.Add(() =>
                    {
                        if (!Refer(component, own.Configuration)) return false;
                        if (own.Place == LockPlace.Extra) KeepPlate(top.GetEquationMgr(), own.Kind, active);
                        return true;
                    });
                    break;
                }
                case TrimOption trim:
                {
                    var component = OnDoor(TrimChoice.Component, trim.Configuration);
                    changes.Add(() => Refer(component, trim.Configuration));
                    break;
                }
                case PlateOption { Place: LockPlace.Main } plate:
                {
                    var kits = PlateChoice.Main.Select(o => (Option: o, Component: components.FirstOrDefault(c => string.Equals(c.Name2, o.Component, StringComparison.OrdinalIgnoreCase))
                                                             ?? throw new InvalidOperationException($"В двери нет комплекта «{o.Component}»."))).ToList();
                    kitsLeave = true;
                    changes.Add(() =>
                    {
                        bool any = false;
                        foreach (var (kit, component) in kits.OrderBy(k => k.Option == plate))   // сначала погасить прежний
                        {
                            bool show = kit == plate;
                            if (component.IsSuppressed() != show) continue;
                            component.SetSuppression2(show ? 2 : 0);   // swComponentFullyResolved / swComponentSuppressed
                            if (component.IsSuppressed() == show) throw new InvalidOperationException($"SolidWorks не переключил «{kit.Component}».");
                            any = true;
                        }
                        return any;
                    });
                    break;
                }
                case PlateOption plate:
                    kitsLeave = true;
                    changes.Add(() => SetPlate(top.GetEquationMgr(), plate.Number, active));
                    break;
            }
        int written = 0;
        var clock = Stopwatch.StartNew();
        _wrongBeforeSwap = FeatureErrors(top);
        _kitPlaces.Clear();
        foreach (var kit in ShownKits(top)) _kitPlaces[kit.Name2] = OriginOf(kit);
        _kitsOf = active;
        var held = kitsLeave ? HoldDocuments(app, components.Where(c => LockChoice.IsPlateKit(c.Name2 ?? "") && !c.IsSuppressed())) : new List<ModelDoc2>();
        try
        {
            foreach (var change in changes)
                if (change()) written++;
            if (written > 0)
            {
                // новые детали приходят облегчёнными, а номера в уравнениях доходят до накладки со второго перестроения. Обычного
                // перестроения хватает: положения, размеры и ошибки те же, что после полного, а оно вдвое-втрое дольше (замер 31.12.2026)
                top.EditRebuild3();
                assembly.ResolveAllLightWeightComponents(false);
                top.EditRebuild3();
                RefreshMovedKits(top);
            }
        }
        finally { HideHeld(held); }
        ForgetNames();
        return new SwSizeResult(written, changes.Count - written, changes.Count, clock.Elapsed, Array.Empty<string>(), changes.Count);

        Component2 OnDoor(string name, string option)
        {
            var component = components.FirstOrDefault(c => ComponentSwitch.IsInstanceOf(c.Name2 ?? "", name) && !c.IsSuppressed())
                            ?? throw new InvalidOperationException($"В двери нет сборки «{name}».");
            var names = component.GetModelDoc2() is { } doc ? (object)((ModelDoc2)doc).GetConfigurationNames() as string[] : null;
            return names?.Contains(option) == true ? component : throw new InvalidOperationException($"В «{name}» нет конфигурации «{option}».");
        }

        static bool Refer(Component2 component, string option)
        {
            if (component.ReferencedConfiguration == option) return false;
            component.ReferencedConfiguration = option;
            return component.ReferencedConfiguration == option ? true : throw new InvalidOperationException($"SolidWorks не принял «{option}».");
        }
    });

    // где стояли комплекты накладок показанной двери, когда их детали последний раз были на месте; дверь другая — записи не в счёт
    private readonly Dictionary<string, double[]?> _kitPlaces = new(StringComparer.OrdinalIgnoreCase);
    private string? _kitsOf;

    private static double[]? OriginOf(Component2 component) =>
        (object)component.Transform2 is MathTransform { ArrayData: double[] { Length: >= 12 } data } ? data[9..12] : null;

    private static IEnumerable<Component2> ShownKits(ModelDoc2 top) =>
        ((object)((AssemblyDoc)top).GetComponents(true) as object[] ?? Array.Empty<object>()).OfType<Component2>()
            .Where(c => LockChoice.IsPlateKit(c.Name2 ?? "") && !c.IsSuppressed());

    /// <summary>Комплекты накладок гибкие (половинки идут за толщиной МДФ), и у переехавшего комплекта детали остаются на прежнем месте:
    /// в 3 ПК после смены 257 на 10.01 комплект стоял на оси нового замка, а накладка была видна в 8 мм от неё, сколько ни перестраивай дверь.
    /// Лечит перестроение самого комплекта (1,3 с) — и только после переезда, не до него (замер 31.12.2026).</summary>
    private void RefreshMovedKits(ModelDoc2 top)
    {
        if (_kitsOf is null || (top.GetActiveConfiguration() as Configuration)?.Name != _kitsOf) return;   // накладок программа не меняла
        for (int pass = 0; pass < 3; pass++)   // перестроение двери после обновления может сдвинуть комплект ещё раз
        {
            bool any = false;
            foreach (var kit in ShownKits(top))
            {
                var now = OriginOf(kit);
                if (now is null || _kitPlaces.GetValueOrDefault(kit.Name2) is { } was && was.Zip(now, (a, b) => Math.Abs(a - b)).Max() < 1e-6) continue;
                if ((object)kit.GetModelDoc2() is not ModelDoc2 document) continue;
                document.ForceRebuild3(false);
                _kitPlaces[kit.Name2] = now;
                any = true;
            }
            if (!any) return;
            top.EditRebuild3();
        }
    }

    private List<string> _wrongBeforeSwap = new();

    /// <summary>Что стало неверно в двери после смены замка (прежние замечания модели — не в счёт). Спрашивать после вырезов: сразу после
    /// смены в новом сеансе SolidWorks отметки ложные — см. <see cref="ReviveMates"/>.</summary>
    public Task<IReadOnlyList<string>> WrongAfterSwapAsync(string topDocument) => Run<IReadOnlyList<string>>(() =>
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        var top = ((object)app.GetDocuments() as object[] ?? Array.Empty<object>()).Cast<ModelDoc2>()
                      .FirstOrDefault(d => IsDocument(d.GetPathName() ?? "", topDocument));
        if (top is null) return Array.Empty<string>();
        if (FeatureErrors(top).Except(_wrongBeforeSwap).Any() && ReviveMates(top)) top.EditRebuild3();
        if (FeatureErrors(top).Except(_wrongBeforeSwap).Any() && LoosenKits(top)) top.EditRebuild3();
        return FeatureErrors(top).Except(_wrongBeforeSwap).ToList();
    });

    /// <summary>Ложная отметка первой смены: накладка, которой в этом сеансе SolidWorks ещё не было, приходит с ошибкой своего сопряжения
    /// «половинка до МДФ», хотя грани совпали, — и SolidWorks метит за ней все сопряжения двери (25 строк в «Что неверно»), сколько ни
    /// перестраивай. Стоит прочитать сопряжение — решает его заново, отметки уходят. Настоящая ошибка останется (31.12.2026).</summary>
    private static bool ReviveMates(ModelDoc2 top)
    {
        if (!top.Extension.GetWhatsWrong(out object features, out _, out _) || features is not object[] list) return false;
        bool any = false;
        foreach (var feature in list.OfType<Feature>())
        {
            if (feature.GetSpecificFeature2() is not Mate2 mate) continue;
            feature.GetErrorCode2(out bool warning);
            if (warning) continue;
            for (int i = 0; i < mate.GetMateEntityCount(); i++)
                if (mate.MateEntity(i) is { } entity) _ = (entity.EntityParams, entity.ReferenceComponent, entity.Reference);   // сама грань — тоже
            any = true;
        }
        return any;
    }

    /// <summary>Настоящая ошибка той же «половинки до МДФ»: комплект помечен гибким, но SolidWorks решает его жёстким — половинка стоит
    /// по своему числу в файле комплекта и до МДФ не доходит (3 ПК 120, накладка 206: 10 мм). Ни перестроение двери, ни перестроение
    /// комплекта этого не меняют; помогает сделать комплект жёстким и снова гибким (замер 31.12.2026).</summary>
    private static bool LoosenKits(ModelDoc2 top)
    {
        if (!top.Extension.GetWhatsWrong(out object features, out _, out _) || features is not object[] list) return false;
        var failing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var feature in list.OfType<Feature>())
        {
            if (feature.GetSpecificFeature2() is not Mate2 mate) continue;
            feature.GetErrorCode2(out bool warning);
            if (warning) continue;
            for (int i = 0; i < mate.GetMateEntityCount(); i++)
                if (mate.MateEntity(i)?.ReferenceComponent is { Name2: { } name }) failing.Add(name.Split('/')[0]);   // деталь → её комплект
        }
        const int Rigid = 0, Flexible = 1, FullyResolved = 2, Hidden = 0;   // swComponentSolvingOption_e, swComponentSuppressionState_e, swComponentVisibilityState_e
        bool any = false;
        foreach (var kit in ShownKits(top).Where(k => failing.Contains(k.Name2) && k.Solving == Flexible).ToList())
        {
            bool Solve(int solving)
            {
                top.ClearSelection2(true);
                kit.Select4(false, null, false);
                bool done = ((AssemblyDoc)top).CompConfigProperties4(FullyResolved, solving,
                    kit.Visible != Hidden, true, kit.ReferencedConfiguration, kit.ExcludeFromBOM);
                top.ClearSelection2(true);
                return done;
            }
            try { if (Solve(Rigid)) top.EditRebuild3(); }
            finally { any |= Solve(Flexible); }
        }
        return any;
    }

    // список «Что неверно» самого SolidWorks
    private static List<string> FeatureErrors(ModelDoc2 top)
    {
        var errors = new List<string>();
        if (!top.Extension.GetWhatsWrong(out object features, out object codes, out object warnings) || features is not object[] list) return errors;
        for (int i = 0; i < list.Length; i++)
        {
            bool warning = warnings is bool[] w && i < w.Length && w[i];
            int code = codes is int[] c && i < c.Length ? c[i] : 0;
            string line = $"{(list[i] as Feature)?.Name ?? "?"} ({(warning ? "предупреждение" : "ошибка")}, код {code})";
            if (warning) errors.Add(line);
            else errors.Insert(0, line);   // причина — раньше предупреждений, которые идут за ней
        }
        return errors;
    }

    /// <summary>Не дать SolidWorks выгрузить накладку, уходящую из двери с прежним замком: её детали помечены изменёнными уже перестроением
    /// самой двери, и он выгружает их с окном «Сохранить измененные документы» — стоит, пока на него не ответят. Деталь со своим окном не
    /// выгружается; окна прячет <see cref="HideHeld"/> после смены: вопроса нет, правки человека целы, назад накладка ставится из памяти.</summary>
    private static List<ModelDoc2> HoldDocuments(SldWorks app, IEnumerable<Component2> kits)
    {
        var held = new List<ModelDoc2>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<Component2>(kits);
        string active = (app.ActiveDoc as ModelDoc2)?.GetPathName() ?? "";
        int errors = 0;
        while (queue.TryDequeue(out var component))
        {
            foreach (var child in ((object)component.GetChildren() as object[] ?? Array.Empty<object>()).OfType<Component2>()) queue.Enqueue(child);
            if (component.GetModelDoc2() is not ModelDoc2 doc || doc.Visible || doc.GetPathName() is not { Length: > 0 } path || !seen.Add(path)) continue;
            int type = doc.GetType();
            app.DocumentVisible(false, type);
            try { if (app.ActivateDoc3(path, false, 1, ref errors) is ModelDoc2) held.Add(doc); }   // 1 — без перестроения
            finally { app.DocumentVisible(true, type); }
        }
        if (held.Count > 0 && active.Length > 0) app.ActivateDoc3(active, false, 1, ref errors);
        return held;
    }

    private static void HideHeld(IEnumerable<ModelDoc2> held)
    {
        foreach (var doc in held)
            try { doc.Visible = false; }
            catch (COMException) { }   // документ закрыли, пока шла смена
    }

    // «Накладка доп. замка» выбрана под прежний замок (115 — цилиндр, 215 — сувальдный) — вернуть штатную: иначе замок останется без накладки
    private static void KeepPlate(EquationMgr equations, LockKind kind, string configuration)
    {
        if (PlateNumber(equations) is ({ } plate, _) && !LockChoice.PlateFits(plate, kind)) SetPlate(equations, LockChoice.StandardPlate, configuration);
    }

    // какая накладка выбрана переменной и в какой строке уравнений
    private static (int? Plate, int Line) PlateNumber(EquationMgr equations)
    {
        string variable = $"\"{LockChoice.PlateVariable}\"";
        for (int i = 0; i < equations.GetCount(); i++)
        {
            string text = (equations.Equation[i] ?? "").Trim();
            if (!text.StartsWith(variable, StringComparison.Ordinal)) continue;
            return (double.TryParse(text[(text.IndexOf('=') + 1)..].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double plate)
                ? (int)Math.Round(plate) : null, i);
        }
        return (null, -1);
    }

    // только в показанной двери: у других типов накладка своя
    private static bool SetPlate(EquationMgr equations, int plate, string configuration)
    {
        var (now, line) = PlateNumber(equations);
        if (line < 0) throw new InvalidOperationException($"В уравнениях нет переменной «{LockChoice.PlateVariable}».");
        if (now == plate) return false;
        equations.SetEquationAndConfigurationOption(line, $"\"{LockChoice.PlateVariable}\" = {plate}", 3, new[] { configuration });   // 3 — указанные конфигурации
        return PlateNumber(equations).Plate == plate ? true : throw new InvalidOperationException($"SolidWorks не принял накладку {plate}.");
    }

    // накладки МДФ показанной двери (по имени файла детали), их сборка, включённые компоненты верхнего уровня и корпуса замков
    private static (Component2? Outer, Component2? Inner, Component2? Panels, List<Component2> Installed, List<Component2> Locks) LeafComponents(ModelDoc2 top)
    {
        Component2? outer = null, inner = null, panels = null;
        List<Component2> installed = new(), locks = new();
        foreach (var component in ((object)((AssemblyDoc)top).GetComponents(false) as object[] ?? Array.Empty<object>()).OfType<Component2>())
        {
            if (component.IsSuppressed()) continue;
            string name = component.Name2 ?? "", file = System.IO.Path.GetFileName(component.GetPathName() ?? "");
            if (!name.Contains('/')) installed.Add(component);
            else if (name[(name.LastIndexOf('/') + 1)..].StartsWith("Замок", StringComparison.OrdinalIgnoreCase)) locks.Add(component);
            if (PartName.Same(file, LeafThickness.OuterPart)) outer ??= component;
            else if (PartName.Same(file, LeafThickness.InnerPart)) inner ??= component;
            else if (PartName.Same(file, LeafThickness.PanelsAssembly)) panels ??= component;
        }
        return (outer, inner, panels, installed, locks);
    }

    // размер документа компонента в той конфигурации, которой компонент стоит в двери, мм; не прочитался — NaN
    private static double InOwnConfiguration(Component2 component, string dimension)
    {
        if ((object)component.GetModelDoc2() is not ModelDoc2 doc || (object)doc.Parameter(dimension) is not Dimension dim) return double.NaN;
        // 3 — указанные конфигурации; конфигурация, которую в этом сеансе ещё не показывали, отвечает нулём — тогда активная
        double value = (object)dim.GetSystemValue3(3, new[] { component.ReferencedConfiguration }) is double[] { Length: > 0 } listed ? listed[0] : 0;
        if (value <= 0) value = dim.SystemValue;
        return value > 0 ? Math.Round(value * 1000, 3) : double.NaN;
    }

    /// <summary>Вырезы деталей показанной двери — под установленную фурнитуру (<see cref="CutSync"/>). Модель не сохраняется.
    /// topDocument пуст — активная сборка (так запускает макрос SolidWorks).</summary>
    public Task<CutSyncResult> SyncCutsAsync(string topDocument = "") => Run(() =>
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        // из макроса — основная сборка, даже если на экране открыта её деталь или подсборка
        var top = ((object)app.GetDocuments() as object[] ?? Array.Empty<object>()).Cast<ModelDoc2>()
                  .FirstOrDefault(d => topDocument.Length == 0 ? SwInstances.IsMainAssembly(d.GetPathName()) : IsDocument(d.GetPathName() ?? "", topDocument));
        if (top is not AssemblyDoc) throw new InvalidOperationException($"В SolidWorks не открыта сборка «{(topDocument.Length == 0 ? Model.FrameSide.TypesAssembly : topDocument)}».");
        try
        {
            var result = new CutSync(app).Run(top);
            RefreshMovedKits((ModelDoc2)top);
            return result;
        }
        finally { ForgetNames(); }   // деталям меняли дерево
    });

    /// <summary>Строка состояния внизу окна SolidWorks — ответ команде, запущенной макросом.</summary>
    public Task ShowStatusAsync(string text) => Run(() =>
    {
        ((_app as SldWorks)?.Frame() as Frame)?.SetStatusBarText(text);
        return true;
    });

    private Dictionary<string, ModelDoc2> OpenDocuments()
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        var docs = new Dictionary<string, ModelDoc2>(PartName.Comparer);   // «Поріг 63 мм.SLDPRT» = «Поріг-2-ПК-63-мм.SLDPRT»
        foreach (var d in ((object)app.GetDocuments() as object[] ?? Array.Empty<object>()).Cast<ModelDoc2>())
            if (d.GetPathName() is { Length: > 0 } p) docs[System.IO.Path.GetFileName(p)] = d;
        return docs;
    }

    /// <summary>Включённые подсборки в дереве верхней сборки: файл → её экземпляры, как их показывает верхняя сборка в активной
    /// конфигурации. Документ подсборки для этого не годится: его активная конфигурация не обязана совпадать с показанной
    /// (подсборка порога открыта на «Поріг 43 мм», а дверь показывает «Поріг 33 мм»).</summary>
    private static Dictionary<string, List<Component2>> ShownAssemblies(ModelDoc2 top)
    {
        var result = new Dictionary<string, List<Component2>>(StringComparer.OrdinalIgnoreCase);
        void Walk(Component2 node)
        {
            if (node.IsSuppressed()) return;
            string path = node.GetPathName() ?? "";
            if (!path.EndsWith(".SLDASM", StringComparison.OrdinalIgnoreCase)) return;
            string file = System.IO.Path.GetFileName(path);
            if (!result.TryGetValue(file, out var list)) result[file] = list = new List<Component2>();
            list.Add(node);
            foreach (var child in (object)node.GetChildren() as object[] ?? Array.Empty<object>()) Walk((Component2)child);
        }
        foreach (var c in (object)((AssemblyDoc)top).GetComponents(true) as object[] ?? Array.Empty<object>()) Walk((Component2)c);
        // сама верхняя сборка — её детали первого уровня (закривашка, каркас полотна): узел — корневой компонент активной конфигурации
        if ((top.GetActiveConfiguration() as Configuration)?.GetRootComponent3(true) is Component2 root && top.GetPathName() is { Length: > 0 } topPath)
            result[System.IO.Path.GetFileName(topPath)] = new List<Component2> { root };
        return result;
    }

    /// <summary>Конфигурация детали component подсборки assemblyFile, которую показывает верхняя сборка; у погашенной детали (правый
    /// оригинал при левой двери) — та, на которую она ссылается. Подсборка не показана или детали в ней нет — null.</summary>
    private static string? ShownConfiguration(Dictionary<string, List<Component2>> shown, string assemblyFile, string component)
    {
        foreach (var (file, nodes) in shown)
        {
            if (!PartName.Same(file, assemblyFile)) continue;
            foreach (var node in nodes)
                foreach (var child in (object)node.GetChildren() as object[] ?? Array.Empty<object>())
                {
                    var part = (Component2)child;
                    if (ComponentSwitch.IsInstanceOf(part.Name2 ?? "", component) || ComponentSwitch.IsFileOf(part.GetPathName() ?? "", component))
                        return part.ReferencedConfiguration is { Length: > 0 } configuration ? configuration : null;
                }
        }
        return null;
    }

    /// <summary>Компоненты сборки с именами — один проход (имя компонента — отдельный вызов SolidWorks).</summary>
    private static List<(Component2 Component, string Name)> Components(ModelDoc2 assembly, bool topLevelOnly) =>
        ((object)((AssemblyDoc)assembly).GetComponents(topLevelOnly) as object[] ?? Array.Empty<object>()).Cast<Component2>()
            .Select(c => (c, c.Name2 ?? "")).ToList();

    // базовая кромка: обход дерева — ~0,6 с на деталь при каждой проверке толщины; имя элемента запоминается по файлу
    // (в памяти и на диске), дальше — сразу по имени с проверкой типа; не нашлась так — обход, как раньше
    static Feature? BaseFlange(ModelDoc2 doc)
    {
        string path = doc.GetPathName() ?? "";
        lock (FlangeNames)
        {
            if (FlangeNames.Count == 0) LoadFlangeNames();
            if (path.Length > 0 && FlangeNames.TryGetValue(path, out var name) &&
                (object)((PartDoc)doc).FeatureByName(name) is Feature known && known.GetTypeName2() is "SMBaseFlange" or "SheetMetal")
                return known;
        }
        // базовой кромки нет (полотно — заготовка, превращённая в листовой металл) — толщина в «Листовом металле»
        Feature? sheet = null;
        for (var f = (Feature?)doc.FirstFeature(); f is not null; f = (Feature?)f.GetNextFeature())
        {
            string type = f.GetTypeName2();
            if (type == "SMBaseFlange")
            {
                if (path.Length > 0) lock (FlangeNames) { FlangeNames[path] = f.Name; SaveFlangeNames(); }
                return f;
            }
            if (type == "SheetMetal" && sheet is null) sheet = f;
        }
        if (sheet is not null && path.Length > 0) lock (FlangeNames) { FlangeNames[path] = sheet.Name; SaveFlangeNames(); }
        return sheet;
    }

    private static readonly Dictionary<string, string> FlangeNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string FlangeNamesFile = System.IO.Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "base-flanges.txt");

    private static void LoadFlangeNames()
    {
        try
        {
            if (!System.IO.File.Exists(FlangeNamesFile)) return;
            foreach (var line in System.IO.File.ReadAllLines(FlangeNamesFile))
                if (line.Split('\t') is [var p, var n]) FlangeNames[p] = n;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    private static void SaveFlangeNames()
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FlangeNamesFile)!);
            System.IO.File.WriteAllLines(FlangeNamesFile, FlangeNames.Select(x => $"{x.Key}\t{x.Value}"));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Файл детали в папке проекта по имени. Одноимённые копии бывают и в «Фурнітура» (библиотека) —
    /// берётся файл проекта.</summary>
    /// <summary>Детали, которые сборка показывает в одной-единственной конфигурации: файл → эта конфигурация. Деталь, чьи экземпляры
    /// стоят в разных конфигурациях, сюда не попадает — «показанной» у неё нет.</summary>
    public static IReadOnlyDictionary<string, string> SingleConfigurations(IEnumerable<(string Path, string Configuration)> shown) =>
        shown.Where(x => x.Configuration.Length > 0)
             .GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
             .Where(g => g.Select(x => x.Configuration).Distinct(StringComparer.Ordinal).Count() == 1)
             .ToDictionary(g => g.Key, g => g.First().Configuration, StringComparer.OrdinalIgnoreCase);

    /// <summary>Файл документа в папке проекта для пути, который хранит сборка. Путь в проекте и файл есть — он сам. Путь ведёт
    /// наружу (проект скопирован на другой диск, а ссылки остались старые) или файла там нет — файл с тем же именем в проекте;
    /// нет и его — null. Вне проекта приложение документы не открывает: правка ушла бы в чужую копию модели.</summary>
    public static string? InProject(string storedPath, string projectRoot)
    {
        if (storedPath.Length == 0 || projectRoot.Length == 0) return null;
        string root = projectRoot.TrimEnd('\\') + "\\";
        if (storedPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(storedPath)) return storedPath;
        return ProjectFile(projectRoot, System.IO.Path.GetFileName(storedPath));
    }

    public static string? ProjectFile(string projectRoot, string file) =>
        System.IO.Directory.EnumerateFiles(projectRoot, file, System.IO.SearchOption.AllDirectories)
            .OrderBy(p => IsProjectDocument(p, projectRoot) ? 0 : 1).FirstOrDefault();

    /// <summary>Размеры детали по файлу и толщина листа её базовой кромки — только чтение. Деталь не загружена (правая
    /// петля при левой двери: в сцене её зеркало) — открывается без окна на время чтения. Нет размера — NaN / null.</summary>
    /// <summary>Значение размера name в указанной конфигурации детали, м (рад); NaN — не прочитать. Берётся из таблицы параметров
    /// конфигурации: прямое чтение «в указанной конфигурации» (GetSystemValue3 / GetValue3) зависит от того, какая конфигурация
    /// детали активна (замеры на «Пластина.SLDPRT», 25.11.2026: то 0, то значение активной) — см. <see cref="ConfigurationValue"/>.</summary>
    private static double InConfiguration(object document, object dimension, string name, string configuration)
    {
        var dim = (Dimension)dimension;
        if ((object)((ModelDoc2)document).GetConfigurationByName(configuration) is not Configuration cfg) return double.NaN;
        cfg.GetParameters(out object names, out object values);
        static List<string?> Texts(object? list) => (list as object[] ?? Array.Empty<object>()).Select(x => x?.ToString()).ToList();
        double activeUser = (object)dim.GetValue3(1, null) is double[] { Length: > 0 } a ? a[0] : double.NaN;   // 1 — активная конфигурация
        return ConfigurationValue.InConfiguration(ConfigurationValue.Listed(Texts(names), Texts(values), name), dim.SystemValue, activeUser);
    }

    public Task<(IReadOnlyList<double> Values, double? SheetMm)> ReadPartAsync(string topDocument, string file, IReadOnlyList<string> dimensions,
                                                                               string? configuration = null) =>
        Run<(IReadOnlyList<double>, double?)>(() =>
        {
            var app = _app ?? throw new InvalidOperationException("Нет подключения к SolidWorks.");
            var docs = Call(app, "GetDocuments") as object[] ?? Array.Empty<object>();
            var doc = docs.FirstOrDefault(d => PartName.Same(System.IO.Path.GetFileName(PathOf(d)), file));
            bool openedHere = false;
            string? root = docs.Select(PathOf).FirstOrDefault(p => string.Equals(System.IO.Path.GetFileNameWithoutExtension(p), topDocument, StringComparison.OrdinalIgnoreCase)) is { } topPath
                ? System.IO.Path.GetDirectoryName(topPath) : null;
            if (doc is null && root is not null && ProjectFile(root, file) is { } path)
            {
                var args = new object[] { path, 1, 1 | 2, "", 0, 0 };   // деталь, без диалогов, только чтение
                var mods = new ParameterModifier(6); mods[4] = true; mods[5] = true;
                Call(app, "DocumentVisible", false, 1);   // без окна: не мешать работе в SolidWorks
                try { doc = app.GetType().InvokeMember("OpenDoc6", BindingFlags.InvokeMethod, null, app, args, new[] { mods }, CultureInfo.InvariantCulture, null); }
                finally { Call(app, "DocumentVisible", true, 1); }
                openedHere = doc is not null;
            }
            if (doc is null) return (dimensions.Select(_ => double.NaN).ToList(), null);
            double Read(string name)
            {
                try
                {
                    if (Call(doc, "Parameter", name) is not { } dim) return double.NaN;
                    // деталь с конфигурациями (библиотечная «Пластина»): значение своей конфигурации, а не активной (3 — указанные)
                    if (configuration is not null)
                        return Math.Round(InConfiguration(doc, dim, name, configuration) * 1000, 3);
                    return Math.Round(Convert.ToDouble(Get(dim, "SystemValue"), CultureInfo.InvariantCulture) * 1000, 3);
                }
                catch (Exception ex) when (!IsDisconnect(ex)) { return double.NaN; }
            }
            double? sheet = null;
            try
            {
                if (BaseFlange(doc) is { } flange)
                    sheet = Math.Round(Convert.ToDouble(Get(Call(flange, "GetDefinition")!, "Thickness"), CultureInfo.InvariantCulture) * 1000, 3);
            }
            catch (Exception ex) when (!IsDisconnect(ex)) { }
            var values = dimensions.Select(Read).ToList();
            // открыта здесь только для чтения — закрыть (своя, не пользователя)
            if (openedHere) try { Call(app, "CloseDoc", Call(doc, "GetTitle")); } catch (Exception ex) when (!IsDisconnect(ex)) { }
            return (values, sheet);
        });

    /// <summary>Текущие значения размеров плана в модели — только чтение. Погашенный, не найденный или не загруженный
    /// компонент — NaN (другая сторона петель погашена: её стойки не в счёт).</summary>
    /// <summary>На сколько открыто полотно в верхней сборке, ° — по пределу угла «Відкривання …» (его значение — нынешний
    /// угол); предела нет — NaN. Только чтение.</summary>
    public Task<double> ReadLeafOpenAngleAsync() => Run(() =>
    {
        if (!OpenDocuments().TryGetValue(Model.FrameSide.TypesAssembly, out var top)) return double.NaN;
        double found = double.NaN;
        void Walk(Feature? f, bool sub)
        {
            while (f is not null && double.IsNaN(found))
            {
                if (IsOpeningLimit(f) && f.GetSpecificFeature2() is Mate2 m &&
                    (object)m.DisplayDimension2[0] is DisplayDimension dd)
                    found = Math.Round(LeafDegrees(dd.GetDimension2(0).SystemValue), 2);
                if (f.GetTypeName2() == "MateGroup") Walk((Feature)f.GetFirstSubFeature(), true);
                f = sub ? (Feature)f.GetNextSubFeature() : (Feature)f.GetNextFeature();
            }
        }
        Walk((Feature)top.FirstFeature(), false);
        return found;
    });

    /// <summary>Открыть полотно в верхней сборке на degrees° (0 — закрыть): значением самого предела «Відкривання …» — шагами
    /// (<see cref="LeafSteps"/>), на каждом перестройка и перерисовка. Сторона — та, что у предела (наружу), без временных сопряжений:
    /// прежний подбор переворота пробным углом перекидывал полотно на зеркальную сторону — закрывалось «через внутреннюю».
    /// Возвращает угол по пределу после поворота; предела нет — NaN, ничего не меняется.</summary>
    /// <summary>Предел открывания показанного полотна: «Відкривання …» (справа) или «Ліва · Відкривання …» (слева), не погашен
    /// и все его ссылки живые — у предела погашенной стороны полотно погашено, ссылка пустая (SolidWorks считает его действующим).</summary>
    private static bool IsOpeningLimit(Feature f)
    {
        if (!f.Name.Contains("Відкривання", StringComparison.Ordinal) || f.IsSuppressed() || f.GetSpecificFeature2() is not Mate2 m) return false;
        for (int i = 0; i < m.GetMateEntityCount(); i++)
        {
            var e = m.MateEntity(i);
            if (e.Reference is null || e.ReferenceComponent is Component2 c && c.IsSuppressed()) return false;
        }
        return true;
    }

    public Task<double> SetLeafOpenAngleAsync(double degrees) => Run(() =>
    {
        if (!OpenDocuments().TryGetValue(Model.FrameSide.TypesAssembly, out var top)) return double.NaN;
        Feature? limit = null;
        void Walk(Feature? f, bool sub)
        {
            while (f is not null && limit is null)
            {
                if (IsOpeningLimit(f)) limit = f;
                if (f.GetTypeName2() == "MateGroup") Walk((Feature)f.GetFirstSubFeature(), true);
                f = sub ? (Feature)f.GetNextSubFeature() : (Feature)f.GetNextFeature();
            }
        }
        Walk((Feature)top.FirstFeature(), false);
        if (limit is null) return double.NaN;
        var mate = (Mate2)limit.GetSpecificFeature2();
        if ((object)mate.DisplayDimension2[0] is not DisplayDimension dd) return double.NaN;
        var dim = dd.GetDimension2(0);
        double Now() => LeafDegrees(dim.SystemValue);
        // пределы SolidWorks отдаёт относительно текущего значения (при 0° — −110…0, открыто на 80° — −30…80)
        double lo = dim.SystemValue + mate.MinimumVariation, hi = dim.SystemValue + mate.MaximumVariation;
        double min = LeafDegrees(lo), max = LeafDegrees(hi);
        if (max < min) (min, max) = (max, min);
        // Из закрытого положения у предела два зеркальных решения, и SolidWorks может выбрать внутреннее (23.12.2026: знак угла
        // сбрасывал «переворот» предела — полотно открывалось внутрь, сквозь раму). Поэтому сторона запоминается по закрытому
        // полотну (петли стоят с наружной стороны) и проверяется после первого шага; не та — «переворот» предела возвращается.
        var side = Now() < 1 ? LeafSideReference((AssemblyDoc)top) : null;
        foreach (double a in LeafSteps(Now(), degrees, min, max))
        {
            dim.SetSystemValue3(LeafLimitRadians(a, lo, hi), 2, null);   // 2 — во всех конфигурациях
            top.EditRebuild3();
            if (side is { } closed && a >= 20)
            {
                if (closed.Leaf.GetBox(false, false) is double[] box &&
                    LeafOpenedInward(closed.Mid, closed.Hinge, (box[closed.Axis] + box[closed.Axis + 3]) / 2))
                {
                    mate.Flipped = !mate.Flipped;
                    top.EditRebuild3();
                }
                side = null;   // сторона проверена — дальше полотно идёт тем же решением
            }
            top.GraphicsRedraw2();
        }
        return Math.Round(Now(), 2);
    });

    /// <summary>Закрытое полотно в верхней сборке: его компонент, ось поперёк двери (0 — X, 2 — Z: меньший из горизонтальных
    /// размеров полотна), середина полотна и середина петель по этой оси. Полотна или петель нет — null (сторона не проверяется).</summary>
    private static (Component2 Leaf, int Axis, double Mid, double Hinge)? LeafSideReference(AssemblyDoc top)
    {
        Component2? leaf = null;
        double hingeX = 0, hingeZ = 0;
        int hinges = 0;
        foreach (var comp in ((object)top.GetComponents(false) as object[] ?? Array.Empty<object>()).OfType<Component2>())
        {
            if (comp.IsSuppressed()) continue;
            var path = (comp.Name2 ?? "").Split('/');
            if (leaf is null && path.Length == 2 && path[1].StartsWith("Полотно-", StringComparison.OrdinalIgnoreCase)) leaf = comp;
            else if (path[^1].StartsWith("Блок-петл", StringComparison.OrdinalIgnoreCase) && comp.GetBox(false, false) is double[] h)
            {
                hingeX += (h[0] + h[3]) / 2;
                hingeZ += (h[2] + h[5]) / 2;
                hinges++;
            }
        }
        if (leaf is null || hinges == 0 || leaf.GetBox(false, false) is not double[] b) return null;
        int axis = b[3] - b[0] < b[5] - b[2] ? 0 : 2;
        return (leaf, axis, (b[axis] + b[axis + 3]) / 2, (axis == 0 ? hingeX : hingeZ) / hinges);
    }

    /// <summary>Полотно открылось внутрь: его середина ушла от закрытого положения в сторону, противоположную петлям (петли стоят
    /// с той стороны, куда дверь открывается). Петли на середине полотна — сторона не определяется, false.</summary>
    public static bool LeafOpenedInward(double closedMid, double hinge, double openMid) =>
        Math.Abs(hinge - closedMid) > 1e-6 && Math.Abs(openMid - closedMid) > 1e-6 && Math.Sign(openMid - closedMid) != Math.Sign(hinge - closedMid);

    /// <summary>Угол открывания degrees° → значение предела, рад: со знаком его диапазона (в модели «0…110°» хранится как −110…0°:
    /// +90° SolidWorks отклонял — полотно не открывалось, 13.11.2026). minRadians, maxRadians — абсолютные пределы (текущее
    /// значение + отклонения: SolidWorks отдаёт отклонения от текущего).</summary>
    public static double LeafLimitRadians(double degrees, double minRadians, double maxRadians) =>
        (minRadians + maxRadians < 0 ? -1 : 1) * degrees * Math.PI / 180;

    /// <summary>Значения предела по пути от start° к target° — шагами по 40°, последний — до target (пользователь: «меняй на 40»). target — в пределах
    /// [min; max], у верхней границы чуть внутри: ровно на ней SolidWorks значение не принимает (110° — отказ, 109,9999° — да).
    /// Разница меньше 0,5° — пусто.</summary>
    public static IReadOnlyList<double> LeafSteps(double start, double target, double min, double max)
    {
        const double StepDeg = 40, Inside = 1e-4;
        target = Math.Clamp(target, min, max - Inside);
        if (double.IsNaN(start) || Math.Abs(target - start) < 0.5) return [];
        int n = (int)Math.Ceiling(Math.Abs(target - start) / StepDeg);
        double dir = Math.Sign(target - start);
        return Enumerable.Range(1, n).Select(k => k == n ? target : start + dir * StepDeg * k).ToList();
    }

    /// <summary>Значение предела «Відкривання» → угол открывания, °: SolidWorks отдаёт его и как 360 − угол (открыто на 110° —
    /// «250°»).</summary>
    public static double LeafDegrees(double radians)
    {
        double d = Math.Abs(radians) * 180 / Math.PI % 360;
        return d > 180 ? 360 - d : d;
    }

    public Task<IReadOnlyList<FrameDimension>> ReadDimensionsAsync(IReadOnlyList<FrameDimension> plan) => Run<IReadOnlyList<FrameDimension>>(() =>
    {
        var docs = OpenDocuments();
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        // компоненты сборки — один раз на сборку, а не на каждый размер
        var components = new Dictionary<string, List<(Component2 Component, string Name)>>(StringComparer.OrdinalIgnoreCase);
        static double Mm(object? dim) => dim is null ? double.NaN : Math.Round(Convert.ToDouble(((Dimension)dim).SystemValue, CultureInfo.InvariantCulture) * 1000, 3);
        Dictionary<string, List<Component2>>? shownNodes = null;
        // Погашенная деталь не загружена (правый оригинал при левой двери; зеркало своего родителя в память не поднимает): читаем её
        // файл из папки проекта — без окна, только для чтения, и закрываем здесь же. Иначе размер двери при левой стороне не
        // читался вовсе (сверка, 28.11.2026).
        string root = docs.TryGetValue(Model.FrameSide.TypesAssembly, out var rootDoc) ? System.IO.Path.GetDirectoryName(rootDoc.GetPathName() ?? "") ?? "" : "";
        var quiet = new Dictionary<string, ModelDoc2?>(StringComparer.OrdinalIgnoreCase);
        var openedHere = new List<string>();
        ModelDoc2? FromFile(string storedPath, string fileName)
        {
            if (root.Length == 0) return null;
            string? path = InProject(storedPath, root) ?? ProjectFile(root, fileName);
            if (path is null) return null;
            if (quiet.TryGetValue(path, out var known)) return known;
            if (app.GetOpenDocumentByName(path) is ModelDoc2 already) return quiet[path] = already;
            int errors = 0, warnings = 0;
            ModelDoc2? opened;
            app.DocumentVisible(false, 1);
            try { opened = app.OpenDoc6(path, 1, 1 | 2, "", ref errors, ref warnings) as ModelDoc2; }   // деталь, без диалогов, только чтение
            finally { app.DocumentVisible(true, 1); }
            if (opened is not null) openedHere.Add(path);
            return quiet[path] = opened;
        }
        double Read(FrameDimension d)
        {
            try
            {
                if (!docs.TryGetValue(d.Assembly, out var assembly)) return double.NaN;
                if (d.Component.Length == 0) return Mm(assembly.Parameter(d.Dimension));   // размер самой сборки
                if (!components.TryGetValue(d.Assembly, out var list)) components[d.Assembly] = list = Components(assembly, topLevelOnly: true);
                var comp = list.FirstOrDefault(c => ComponentSwitch.IsInstanceOf(c.Name, d.Component)).Component;
                ModelDoc2? part = comp is not null && !comp.IsSuppressed() ? comp.GetModelDoc2() as ModelDoc2 : null;
                // погашен (правая стойка при левой двери) — из документа самой детали: она загружена как основа левого зеркала.
                // Иначе правки полок читались как нулевые, и правка размера считалась от исходного (67 → 41 записало 15)
                if (part is null) docs.TryGetValue(d.Component + ".SLDPRT", out part);
                bool fromFile = false;
                if (part is null && comp is not null) { part = FromFile(comp.GetPathName() ?? "", d.Component + ".SLDPRT"); fromFile = part is not null; }
                if (part is null) return double.NaN;
                // размер показанной конфигурации детали (а не активной в её документе); не определилась — как раньше, активной.
                // У детали, прочитанной из файла, активная конфигурация случайна (какой её сохранили) — всегда по показанной.
                if ((d.Configuration == FrameDimension.Shown || fromFile) && (object)part.Parameter(d.Dimension) is Dimension inShown)
                {
                    shownNodes ??= docs.TryGetValue(Model.FrameSide.TypesAssembly, out var topDoc) ? ShownAssemblies(topDoc) : new Dictionary<string, List<Component2>>();
                    if (ShownConfiguration(shownNodes, d.Assembly, d.Component) is { } cfg &&
                        InConfiguration(part, inShown, d.Dimension, cfg) is var shownValue && !double.IsNaN(shownValue))
                        return Math.Round(shownValue * 1000, 3);
                }
                return Mm(part.Parameter(d.Dimension));
            }
            catch (Exception ex) when (!IsDisconnect(ex)) { return double.NaN; }
        }
        try
        {
            return plan.Select(d => d with { ValueMm = Read(d) }).ToList();
        }
        finally
        {
            foreach (string path in openedHere)
                try { app.CloseDoc(path); } catch (Exception ex) when (!IsDisconnect(ex)) { }
        }
    });

    static object? BaseFlange(object doc) => doc is ModelDoc2 model ? BaseFlange(model) : null;

    /// <summary>Конфигурация, на которую ссылается компонент в сборке (файл assemblyFile): так читается сторона петель у модели,
    /// переведённой на конфигурации «Ліва»/«Права». null — сборка не загружена, компонента нет или он погашен.</summary>
    public Task<string?> GetComponentConfigurationAsync(string assemblyFile, string component) => Run<string?>(() =>
    {
        if (!OpenDocuments().TryGetValue(assemblyFile, out var assembly)) return null;
        var c = Components(assembly, topLevelOnly: true).FirstOrDefault(x => ComponentSwitch.IsInstanceOf(x.Name, component)).Component;
        return c is null || c.IsSuppressed() ? null : c.ReferencedConfiguration;
    });

    /// <summary>Включён ли компонент подсборки parentFile так, как её показывает сборка topFile, а не сам документ подсборки: у него своя
    /// активная конфигурация (блок петель в конфигурации другой стороны пуст). null — подсборки в topFile нет или она погашена.</summary>
    public Task<bool?> IsVisibleInAsync(string topFile, string parentFile, string component) => Run<bool?>(() =>
    {
        if (!OpenDocuments().TryGetValue(topFile, out var top)) return null;
        string parentName = System.IO.Path.GetFileNameWithoutExtension(parentFile);
        var parent = Components(top, topLevelOnly: true).FirstOrDefault(x => ComponentSwitch.IsInstanceOf(x.Name, parentName)).Component;
        if (parent is null || parent.IsSuppressed()) return null;
        var kid = ((object)parent.GetChildren() as object[] ?? Array.Empty<object>()).Cast<Component2>()
            .FirstOrDefault(k => ComponentSwitch.IsInstanceOf(k.Name2 ?? "", component));
        return kid is null ? null : !kid.IsSuppressed();
    });

    public Task<bool?> IsComponentVisibleAsync(string assemblyFile, string component) => Run<bool?>(() =>
    {
        if (!OpenDocuments().TryGetValue(assemblyFile, out var assembly)) return null;
        var c = Components(assembly, topLevelOnly: true).FirstOrDefault(x => ComponentSwitch.IsInstanceOf(x.Name, component)).Component;
        return c is null ? null : !c.IsSuppressed();
    });


    /// <summary>Типы дверей = конфигурации активной сборки SolidWorks.</summary>
    public Task<SwTypes> GetTypesAsync() => Run(() =>
    {
        var doc = ActiveDocument();
        string title = Call(doc, "GetTitle") as string ?? "";
        var names = (Call(doc, "GetConfigurationNames") as object[] ?? Array.Empty<object>()).Select(n => n?.ToString() ?? "").Where(n => n.Length > 0).ToList();
        string active = "";
        if (Get(doc, "ConfigurationManager") is { } manager && Get(manager, "ActiveConfiguration") is { } config)
            active = Get(config, "Name") as string ?? "";
        // компоненты верхнего уровня (и погашенные): по ним видно, для каких типов в сборке уже есть дверь
        var components = new List<string>();
        try
        {
            foreach (var c in Call(doc, "GetComponents", true) as object[] ?? Array.Empty<object>())
                if (Get(c, "Name2") is string n && n.Length > 0) components.Add(n);
        }
        catch (Exception ex) when (!IsDisconnect(ex)) { }
        return new SwTypes(title, names, active, components, Call(doc, "GetPathName") as string ?? "");
    });

    /// <summary>Геометрия конфигурации: активирует её (если нужно) и собирает тесселяцию видимых тел
    /// всех компонентов в координатах сборки (метры) с цветами компонентов. Документ не сохраняется.</summary>
    public Task<SwModelData> LoadModelAsync(string expectedDocument, string configuration) => Run(() =>
    {
        var doc = ActiveDocument();
        string title = Call(doc, "GetTitle") as string ?? "";
        if (!string.Equals(title, expectedDocument, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Активный документ SolidWorks сменился на «{title}». Вернитесь в «{expectedDocument}».");

        var watch = Stopwatch.StartNew();
        long tConfig = 0, tComponents = 0, tParts = 0, tBare = 0, tPlace = 0, tMeshes = 0;
        // разбор этапа «сетки экземпляров»: деталью целиком / по телам со своим цветом / по граням (не активная конфигурация)
        int nWhole = 0, nOwn = 0, nFaces = 0, facesOwn = 0, facesOther = 0; long tWhole = 0, tOwn = 0, tFaces = 0;
        _faceCacheHits = 0;
        // типизированные интерфейсы SolidWorks: вызов ~5 мс вместо ~25 мс позднего связывания (замер на «2 ПК 63 мм»)
        var model = (ModelDoc2)doc;
        string active = model.ConfigurationManager?.ActiveConfiguration?.Name ?? "";
        if (!string.Equals(active, configuration, StringComparison.Ordinal))
        {
            if (!model.ShowConfiguration2(configuration))
                throw new InvalidOperationException($"SolidWorks не активировал конфигурацию «{configuration}».");
        }
        tConfig = watch.ElapsedMilliseconds;

        var meshes = new List<RawMesh>();
        var pictures = new Dictionary<string, string>(StringComparer.Ordinal);   // компонент → картинка его внешнего вида (декор МДФ)
        var missingPictures = new List<string>();   // виды, чьей картинки нет на диске
        string pictureRoot = System.IO.Path.GetDirectoryName(model.GetPathName() ?? "") ?? "";   // папка модели: в ней «Textures»
        int skipped = 0;
        IReadOnlyList<string> unplacedAll = Array.Empty<string>();
        const int solidBody = 0; // swSolidBody
        if (model.GetType() == 1) // swDocPART
        {
            AddBodies(meshes, title, Bodies((object)((PartDoc)model).GetBodies2(solidBody, true)).Where(b => !Rendering.PartMeshes.IsWeldBody(b.Name ?? "")), null,
                      ColorOf((object)model.MaterialPropertyValues));   // без сварных швов
        }
        else
        {
            // тесселяция деталью целиком (PartDoc.GetTessTriangles) — один вызов на файл детали вместо вызова на каждую грань:
            // на «2 ПК 63 мм» 0,1 с вместо 5,7 с. По граням — только если компонент показывает не активную конфигурацию детали.
            // свойства файла детали (цвет, конфигурации, тесселяция) — один раз на файл, а не на каждый экземпляр
            // OwnColors — в детали несколько тел и у части из них свой цвет (заглушки в стойке): тогда по телам, каждое своим цветом
            var parts = new Dictionary<string, (ModelDoc2 Doc, (Color, double)? Color, int Configs, string Active, float[]? Tess, float[]? Norms, Body2[]? OwnColors, HashSet<TriKey>? Bare, int Bodies)>(StringComparer.OrdinalIgnoreCase);
            var unplaced = new List<string>();
            long mark = watch.ElapsedMilliseconds;
            var all = ((object)((AssemblyDoc)model).GetComponents(false) as object[] ?? Array.Empty<object>()).Cast<Component2>()
                .Select(c => (Component: c, Name: c.Name2 ?? "")).ToList();
            var byName = new Dictionary<string, Component2>(StringComparer.Ordinal);
            foreach (var (c, n) in all) byName[n] = c;
            tComponents = watch.ElapsedMilliseconds - mark;
            // скрыта или погашена сама деталь ИЛИ любая подсборка над ней (скрытый блок петель прячет и свои петли);
            // родитель — по имени «Блок/Петля» → «Блок», с кэшем
            var hiddenCache = new Dictionary<string, bool>(StringComparer.Ordinal);
            bool Hidden(string name)
            {
                if (hiddenCache.TryGetValue(name, out bool cached)) return cached;
                bool hidden = false;
                if (byName.TryGetValue(name, out var c))
                    hidden = c.IsSuppressed() || c.Visible == 0;
                int slash = name.LastIndexOf('/');
                if (!hidden && slash > 0) hidden = Hidden(name[..slash]);
                return hiddenCache[name] = hidden;
            }
            var contextComponents = new Dictionary<Component2, Dictionary<string, Component2>>(ReferenceEqualityComparer.Instance);
            // SolidWorks иногда оставляет вложенный компонент в верхней сборке неразрешённым (состояние −1: нет положения и
            // конфигурации), хотя в своей подсборке он в порядке; переоткрытие сборки это лечит. Положение берём из самой
            // верхней родительской сборки, где компонент разрешён (ParentLevels): положение в ней ∘ положение этой сборки в
            // верхней; ближайшая подсборка может показывать его в другой конфигурации (порог 33 вместо 43 — пропадал)
            (double[] Transform, string Referenced)? PlaceViaParent(string name)
            {
                var segments = name.Split('/');
                foreach (int k in ParentLevels(name))
                {
                    if (!byName.TryGetValue(string.Join('/', segments[..k]), out var ancestor)) continue;
                    if ((object?)ancestor.Transform2?.ArrayData is not double[] { Length: >= 13 } outer) continue;
                    if (ancestor.GetModelDoc2() is not AssemblyDoc ancestorDoc) continue;
                    if (!contextComponents.TryGetValue(ancestor, out var inContext))
                    {
                        inContext = new Dictionary<string, Component2>(StringComparer.Ordinal);
                        foreach (var c in ((object)ancestorDoc.GetComponents(false) as object[] ?? Array.Empty<object>()).Cast<Component2>()) inContext[c.Name2 ?? ""] = c;
                        contextComponents[ancestor] = inContext;
                    }
                    if (!inContext.TryGetValue(string.Join('/', segments[k..]), out var inner)) continue;
                    if ((object?)inner.Transform2?.ArrayData is not double[] { Length: >= 13 } innerT) continue;
                    return (ModelFitter.ComposeSwTransform(innerT, outer), inner.ReferencedConfiguration ?? "");
                }
                return null;
            }
            foreach (var (comp, compName) in all)
            {
                mark = watch.ElapsedMilliseconds;
                string path = comp.GetPathName() ?? "";
                if (!path.EndsWith(".SLDPRT", StringComparison.OrdinalIgnoreCase)) { tPlace += watch.ElapsedMilliseconds - mark; continue; }   // у сборок своей геометрии нет
                if (Hidden(compName)) { tPlace += watch.ElapsedMilliseconds - mark; continue; }
                tPlace += watch.ElapsedMilliseconds - mark;
                mark = watch.ElapsedMilliseconds;
                if (!parts.TryGetValue(path, out var info))
                {
                    if (comp.GetModelDoc2() is not ModelDoc2 partDoc) { skipped++; continue; }   // облегчённый или не загруженный компонент
                    int configs = partDoc.GetConfigurationCount();
                    string partActive = configs > 1 ? partDoc.ConfigurationManager?.ActiveConfiguration?.Name ?? "" : "";
                    var allBodies = Bodies((object)((PartDoc)partDoc).GetBodies2(solidBody, true));
                    // сварные швы (тела «Зварний шов …») в приложении не показываются: у такой детали — по телам, без швов
                    var partBodies = allBodies.Where(b => !Rendering.PartMeshes.IsWeldBody(b.Name ?? "")).ToArray();
                    bool hasWelds = partBodies.Length < allBodies.Length;
                    var ownColors = hasWelds || partBodies.Length > 1 && partBodies.Any(b => ColorOf((object)b.MaterialPropertyValues2) is not null) ? partBodies : null;
                    var tess = ownColors is null ? (object)((PartDoc)partDoc).GetTessTriangles(true) as float[] : null;
                    // нормали тесселяции (наружу из тела) — треугольники разворачиваются лицом наружу: без обратной стороны в сцене
                    var norms = tess is null ? null : (object)((PartDoc)partDoc).GetTessNorms() as float[];
                    long bareMark = watch.ElapsedMilliseconds;
                    var bare = CachedBareFaces(partDoc, path, tess);
                    tBare += watch.ElapsedMilliseconds - bareMark;
                    // цвет, заданный на единственном теле детали, важнее цвета самой детали — как в SolidWorks, где вид тела перекрывает вид детали
                    // (23.12.2026: у ночника хром стоит на теле, а у детали остался жёлтый цвет по умолчанию; так же — ванночка засувки)
                    var partColor = (partBodies.Length == 1 ? ColorOf((object)partBodies[0].MaterialPropertyValues2) : null) ?? ColorOf((object)partDoc.MaterialPropertyValues);
                    parts[path] = info = (partDoc, partColor, configs, partActive, tess, norms, ownColors, bare, partBodies.Length);
                }
                tParts += watch.ElapsedMilliseconds - mark;
                mark = watch.ElapsedMilliseconds;
                var transform = (object?)comp.Transform2?.ArrayData as double[];
                string? referencedViaParent = null;
                if (transform is null && PlaceViaParent(compName) is { } placed)
                    (transform, referencedViaParent) = placed;
                // положения нет и через родителя: без переноса деталь легла бы в начало координат, а по ней посчитался бы
                // размер рамы — пропускаем и сообщаем
                if (transform is null) { skipped++; unplaced.Add(compName); tPlace += watch.ElapsedMilliseconds - mark; continue; }
                // цвет — как в сборке: свой цвет экземпляра, иначе внешний вид того состояния отображения, которое экземпляр
                // показывает (деталь в своём окне могла остаться в другом: накладка «Бронза», а в двери — «Хром»), иначе цвет детали
                var instanceColor = ColorOf((object)comp.MaterialPropertyValues);
                var look = instanceColor is null ? LookOf(comp, info.Bodies, pictureRoot) : null;
                var color = instanceColor ?? look?.Color ?? info.Color;
                string name = compName.Length > 0 ? compName : "компонент";
                if (look?.Picture is { } picture) pictures[name] = picture;
                if (look?.MissingPicture is { } lostPicture) missingPictures.Add($"{name.Split('/')[^1]} — {lostPicture}");
                tPlace += watch.ElapsedMilliseconds - mark;
                mark = watch.ElapsedMilliseconds;
                try
                {
                    // у детали с несколькими конфигурациями экземпляр может показывать не активную — тогда по граням
                    bool sameConfig = info.Configs <= 1 || (referencedViaParent ?? comp.ReferencedConfiguration ?? "") is var referenced &&
                                      (referenced.Length == 0 || referenced == info.Active);
                    if (sameConfig && info.Tess is { Length: >= 9 } raw) { long m0 = watch.ElapsedMilliseconds; AddTriangles(meshes, name, raw, transform, color, info.Bare, info.Norms); tWhole += watch.ElapsedMilliseconds - m0; nWhole++; continue; }
                    if (sameConfig && info.OwnColors is { } bodiesWithColors)
                    {
                        long m1 = watch.ElapsedMilliseconds;
                        int bodyIndex = 0;
                        foreach (var body in bodiesWithColors)
                        {
                            var own = ColorOf((object)body.MaterialPropertyValues2);
                            facesOwn += AddBodies(meshes, BodyMeshName(name, body.Name ?? "", own is not null), [body], transform, own ?? color, info.Bare,
                                                  $"{path}|{info.Active}|тело {bodyIndex++}");
                        }
                        tOwn += watch.ElapsedMilliseconds - m1; nOwn++;
                        continue;
                    }
                    if (referencedViaParent is not null) { skipped++; unplaced.Add(compName); continue; }   // тела неразрешённого компонента без положения
                    long m2 = watch.ElapsedMilliseconds;
                    facesOther += AddBodies(meshes, name, Bodies((object)comp.GetBodies2(solidBody)).Where(b => !Rendering.PartMeshes.IsWeldBody(b.Name ?? "")), transform, color,
                                             null, $"{path}|{comp.ReferencedConfiguration ?? ""}");
                    tFaces += watch.ElapsedMilliseconds - m2; nFaces++;
                }
                finally { tMeshes += watch.ElapsedMilliseconds - mark; }
            }
            unplacedAll = unplaced;
        }
        string timing = $"конфигурация {tConfig / 1000.0:0.0} с, компоненты {tComponents / 1000.0:0.0} с, видимость и положение {tPlace / 1000.0:0.0} с, " +
                        $"детали {tParts / 1000.0:0.0} с (из них оцинковка граней {tBare / 1000.0:0.0} с), сетки экземпляров {tMeshes / 1000.0:0.0} с " +
                        $"[целиком {nWhole} шт. {tWhole / 1000.0:0.0} с; по телам {nOwn} шт., прочитано {facesOwn} граней, {tOwn / 1000.0:0.0} с; по граням {nFaces} шт., прочитано {facesOther} граней, {tFaces / 1000.0:0.0} с; тел из кэша {_faceCacheHits}]";
        // декор из модели: сетки детали (и её тел) несут картинку внешнего вида
        if (pictures.Count > 0)
            for (int i = 0; i < meshes.Count; i++)
            {
                string meshName = meshes[i].Name;
                if (pictures.TryGetValue(meshName, out var decor) ||
                    meshName.LastIndexOf('/') is > 0 and var cutAt && pictures.TryGetValue(meshName[..cutAt], out decor))
                    meshes[i] = meshes[i] with { Picture = decor };
            }
        return new SwModelData(title, configuration, meshes, skipped, unplacedAll, timing, missingPictures.Distinct().ToList());
    });

    /// <summary>Уровни родителей вложенного компонента «А/Б/В/деталь» для поиска его положения — с самой верхней сборки
    /// (1 — «А», затем «А/Б», …): верхняя показывает компонент в той конфигурации, что видна в двери.</summary>
    public static IReadOnlyList<int> ParentLevels(string name) => Enumerable.Range(1, Math.Max(0, name.Split('/').Length - 1)).ToList();

    /// <summary>Имя сетки тела детали: тело со своим цветом (заглушка в стойке) — отдельно, «компонент/тело», и не перекрашивается
    /// в цвет детали; остальные тела — под именем компонента, как деталь целиком.</summary>
    public static string BodyMeshName(string component, string body, bool ownColor) => ownColor ? $"{component}/{body}" : component;

    private static void AddTriangles(List<RawMesh> meshes, string name, float[] raw, double[]? transform, (Color Color, double Opacity)? color,
        HashSet<TriKey>? bare = null, float[]? norms = null)
    {
        var (c, opacity) = color ?? (Color.FromRgb(0xB8, 0xBC, 0xBA), 1);
        var points = new List<Point3D>(raw.Length / 3);
        bool oriented = Orientation.Applies(raw, norms);
        bool mirror = Orientation.Mirrors(transform);
        for (int i = 0; i + 8 < raw.Length; i += 9)
        {
            // вершины 2 и 3 меняются местами, если обход против нормали SolidWorks (или преобразование зеркальное)
            bool swap = oriented && (Orientation.Against(raw, norms!, i) != mirror);
            foreach (int v in swap ? new[] { 0, 6, 3 } : new[] { 0, 3, 6 })
            {
                var p = new Point3D(raw[i + v], raw[i + v + 1], raw[i + v + 2]);
                points.Add(transform is { Length: >= 13 } ? ModelFitter.ApplySwTransform(transform, p) : p);
            }
        }
        List<bool>? flags = null;
        if (bare is not null)
        {
            flags = new List<bool>(raw.Length / 9);
            for (int i = 0; i + 8 < raw.Length; i += 9) flags.Add(bare.Contains(TriKey.Of(raw, i)));
        }
        if (points.Count >= 3) meshes.Add(new RawMesh(name, points, c, opacity, flags, oriented));
    }

    private static Body2[] Bodies(object? bodies) => (bodies as object[] ?? Array.Empty<object>()).Cast<Body2>().ToArray();

    /// <summary>Тела по граням: у тела нет своей тесселяции целиком, а чтение по одной грани — два вызова SolidWorks на грань
    /// (замер 23.12.2026: 1633 грани — 10,6 с из 17 с загрузки двери). Поэтому прочитанное тело запоминается (в памяти и на диске,
    /// ключ — cacheKey: файл детали и конфигурация) и берётся из кэша, пока его массовые свойства те же. Возвращает число граней,
    /// прочитанных из SolidWorks. cacheKey null — без кэша.</summary>
    private static int AddBodies(List<RawMesh> meshes, string name, IEnumerable<Body2> bodies, double[]? transform, (Color Color, double Opacity)? color,
        HashSet<TriKey>? bare = null, string? cacheKey = null)
    {
        int faceCount = 0, index = 0;
        var (c, opacity) = color ?? (Color.FromRgb(0xB8, 0xBC, 0xBA), 1);
        bool mirror = Orientation.Mirrors(transform);
        foreach (var body in bodies)
        {
            string? key = cacheKey is null ? null : $"{cacheKey}|{body.Name}|{index++}";
            double[]? mass = key is null ? null : (object)body.GetMassProperties(1) as double[];
            BodyFaces data;
            if (key is not null && mass is not null && CachedFaces(key) is { } hit && SameMass(hit.Mass, mass))
            {
                data = hit;
                _faceCacheHits++;
            }
            else
            {
                data = ReadFaces(body, mass ?? Array.Empty<double>());
                faceCount += data.Faces;
                if (key is not null && mass is not null) StoreFaces(key, data);
            }
            var points = new List<Point3D>(data.Tris.Length / 3);
            var flags = bare is null ? null : new List<bool>(data.Kind.Length);
            bool oriented = true;
            for (int i = 0, t = 0; i + 8 < data.Tris.Length; i += 9, t++)
            {
                byte kind = data.Kind[t];
                if (kind == 0) oriented = false;
                // вершины 2 и 3 меняются местами, если обход против нормали SolidWorks (или преобразование зеркальное)
                bool swap = kind != 0 && ((kind == 2) != mirror);
                foreach (int v in swap ? Swapped : Straight)
                {
                    var p = new Point3D(data.Tris[i + v], data.Tris[i + v + 1], data.Tris[i + v + 2]);
                    points.Add(transform is { Length: >= 13 } ? ModelFitter.ApplySwTransform(transform, p) : p);
                }
                flags?.Add(bare!.Contains(TriKey.Of(data.Tris, i)));
            }
            if (points.Count >= 3) meshes.Add(new RawMesh(name, points, c, opacity, flags, oriented));
        }
        return faceCount;
    }

    private static readonly int[] Straight = [0, 3, 6], Swapped = [0, 6, 3];

    /// <summary>Тесселяция тела по граням в осях детали, как её отдал SolidWorks: Tris — по 9 чисел на треугольник; Kind — на
    /// каждый треугольник: 0 — у грани нет нормалей (обход не правится), 1 — обход по нормали, 2 — против; Mass — массовые
    /// свойства тела (центр масс, объём, площадь, моменты) — отпечаток, по которому кэш узнаёт, что тело не изменилось.</summary>
    private sealed record BodyFaces(double[] Mass, float[] Tris, byte[] Kind, int Faces);

    private static BodyFaces ReadFaces(Body2 body, double[] mass)
    {
        var tris = new List<float>();
        var kinds = new List<byte>();
        int faces = 0;
        foreach (var face in ((object)body.GetFaces() as object[] ?? Array.Empty<object>()).Cast<Face2>())
        {
            faces++;
            if ((object)face.GetTessTriangles(true) is not float[] { Length: >= 9 } raw) continue;
            var norms = (object)face.GetTessNorms() as float[];
            bool faceOriented = Orientation.Applies(raw, norms);
            for (int i = 0; i + 8 < raw.Length; i += 9)
            {
                for (int k = 0; k < 9; k++) tris.Add(raw[i + k]);
                kinds.Add(!faceOriented ? (byte)0 : Orientation.Against(raw, norms!, i) ? (byte)2 : (byte)1);
            }
        }
        return new BodyFaces(mass, tris.ToArray(), kinds.ToArray(), faces);
    }

    private static readonly Dictionary<string, BodyFaces> FaceCache = new(StringComparer.OrdinalIgnoreCase);
    private static int _faceCacheHits;

    private static readonly string FaceCacheDir = System.IO.Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "face-meshes");

    private static string FaceCacheFile(string key) => System.IO.Path.Combine(FaceCacheDir,
        Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key.ToUpperInvariant()))) + ".bin");

    /// <summary>Отпечатки совпадают: те же массовые свойства с точностью до шума вычислений.</summary>
    private static bool SameMass(double[] a, double[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return false;
        for (int i = 0; i < a.Length; i++)
            if (Math.Abs(a[i] - b[i]) > 1e-7 * Math.Max(Math.Abs(a[i]), Math.Abs(b[i])) + 1e-15) return false;
        return true;
    }

    private static BodyFaces? CachedFaces(string key)
    {
        if (FaceCache.TryGetValue(key, out var known)) return known;
        try
        {
            string file = FaceCacheFile(key);
            if (!System.IO.File.Exists(file)) return null;
            using var r = new System.IO.BinaryReader(System.IO.File.OpenRead(file));
            if (r.ReadInt32() != 1) return null;   // версия формата
            var mass = new double[r.ReadInt32()];
            for (int i = 0; i < mass.Length; i++) mass[i] = r.ReadDouble();
            int faces = r.ReadInt32();
            var tris = new float[r.ReadInt32()];
            for (int i = 0; i < tris.Length; i++) tris[i] = r.ReadSingle();
            var kinds = r.ReadBytes(tris.Length / 9);
            if (kinds.Length != tris.Length / 9) return null;
            return FaceCache[key] = new BodyFaces(mass, tris, kinds, faces);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or OverflowException or ArgumentException) { return null; }
    }

    private static void StoreFaces(string key, BodyFaces data)
    {
        FaceCache[key] = data;
        try
        {
            System.IO.Directory.CreateDirectory(FaceCacheDir);
            using var w = new System.IO.BinaryWriter(System.IO.File.Create(FaceCacheFile(key)));
            w.Write(1);
            w.Write(data.Mass.Length);
            foreach (double m in data.Mass) w.Write(m);
            w.Write(data.Faces);
            w.Write(data.Tris.Length);
            foreach (float f in data.Tris) w.Write(f);
            w.Write(data.Kind);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Треугольник тесселяции в осях детали — точные координаты вершин (float), без порядка вершин: тот же треугольник
    /// у детали целиком (PartDoc.GetTessTriangles) и у её грани (Face2.GetTessTriangles).</summary>
    public readonly record struct TriKey(float X0, float Y0, float Z0, float X1, float Y1, float Z1, float X2, float Y2, float Z2)
    {
        public static TriKey Of(float[] r, int i)
        {
            var v = new[] { (r[i], r[i + 1], r[i + 2]), (r[i + 3], r[i + 4], r[i + 5]), (r[i + 6], r[i + 7], r[i + 8]) };
            Array.Sort(v);
            return new(v[0].Item1, v[0].Item2, v[0].Item3, v[1].Item1, v[1].Item2, v[1].Item3, v[2].Item1, v[2].Item2, v[2].Item3);
        }
    }

    /// <summary>Треугольники граней детали рамы с видом «Оцинковка» (вид граней, не детали целиком) — на картинках некрашеный
    /// металл; не деталь рамы или таких граней нет — null (покраска по правилу). Только чтение.</summary>
    /// <summary>Оцинкованные треугольники детали — из кэша на диске (ключ: путь, время записи и размер файла), если деталь
    /// в SolidWorks не изменена после сохранения: чтение граней по одной — секунды на загрузку. Кэш не совпал с тесселяцией
    /// (ни один треугольник) — читается заново.</summary>
    private static HashSet<TriKey>? CachedBareFaces(ModelDoc2 partDoc, string path, float[]? tess)
    {
        if (!Rendering.PaintSides.IsFramePart(System.IO.Path.GetFileNameWithoutExtension(path))) return null;
        string? file = null;
        try
        {
            var info = new System.IO.FileInfo(path);
            if (info.Exists && !partDoc.GetSaveFlag())
            {
                string key = $"{path.ToUpperInvariant()}|{info.LastWriteTimeUtc.Ticks}|{info.Length}";
                file = System.IO.Path.Combine(BareCacheDir, Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key))) + ".bin");
                if (ReadBareCache(file) is { } cached && (tess is null || cached.Count == 0 || Matches(cached, tess))) return cached.Count > 0 ? cached : null;
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { file = null; }
        var fresh = BareFaces(partDoc, path);
        if (file is not null) WriteBareCache(file, fresh ?? new HashSet<TriKey>());
        return fresh;

        static bool Matches(HashSet<TriKey> keys, float[] t)
        {
            for (int i = 0; i + 8 < t.Length; i += 9) if (keys.Contains(TriKey.Of(t, i))) return true;
            return false;
        }
    }

    private static readonly string BareCacheDir = System.IO.Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "bare-faces");

    private static HashSet<TriKey>? ReadBareCache(string file)
    {
        if (!System.IO.File.Exists(file)) return null;
        using var r = new System.IO.BinaryReader(System.IO.File.OpenRead(file));
        int n = r.ReadInt32();
        var keys = new HashSet<TriKey>(n);
        for (int i = 0; i < n; i++)
            keys.Add(new TriKey(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
        return keys;
    }

    private static void WriteBareCache(string file, HashSet<TriKey> keys)
    {
        try
        {
            System.IO.Directory.CreateDirectory(BareCacheDir);
            using var w = new System.IO.BinaryWriter(System.IO.File.Create(file));
            w.Write(keys.Count);
            foreach (var k in keys) { w.Write(k.X0); w.Write(k.Y0); w.Write(k.Z0); w.Write(k.X1); w.Write(k.Y1); w.Write(k.Z1); w.Write(k.X2); w.Write(k.Y2); w.Write(k.Z2); }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    private static HashSet<TriKey>? BareFaces(ModelDoc2 partDoc, string path)
    {
        try
        {
            if (!Rendering.PaintSides.IsFramePart(System.IO.Path.GetFileNameWithoutExtension(path))) return null;
            var keys = new HashSet<TriKey>();
            foreach (var rm in ((object)partDoc.Extension.GetRenderMaterials2(2, null) as object[] ?? Array.Empty<object>()).Cast<RenderMaterial>())
            {
                if (!string.Equals(System.IO.Path.GetFileName(rm.FileName ?? ""), "Оцинковка.p2m", StringComparison.OrdinalIgnoreCase)) continue;
                // вид детали целиком (сущность — документ) — не грань
                foreach (var face in ((object)rm.GetEntities() as object[] ?? Array.Empty<object>()).OfType<Face2>())
                    if ((object)face.GetTessTriangles(true) is float[] f)
                        for (int i = 0; i + 8 < f.Length; i += 9) keys.Add(TriKey.Of(f, i));
            }
            return keys.Count > 0 ? keys : null;
        }
        catch (Exception ex) when (!IsDisconnect(ex)) { return null; }
    }

    /// <summary>Внешний вид экземпляра в состоянии отображения, которое он показывает в сборке: вид на единственном теле, иначе вид
    /// детали целиком. Нет состояния или вида — null (тогда цвет детали).</summary>
    private static ((Color, double) Color, string? Picture, string? MissingPicture)? LookOf(Component2 comp, int bodies, string projectRoot)
    {
        try
        {
            // 1 = swThisDisplayState: вид экземпляра в том состоянии, которое сейчас показывает сборка. Запрос по ИМЕНИ состояния
            // (2 = swSpecifyDisplayState) возвращал вид другого состояния: у стоек «RAL 9005» — «ral 9016», при чёрной раме в SolidWorks
            if ((object)comp.GetRenderMaterials2(1, null) is not object[] looks) return null;
            RenderMaterial? onBody = null, onDocument = null;
            foreach (var look in looks.OfType<RenderMaterial>())
            {
                var entities = (object)look.GetEntities() as object[] ?? Array.Empty<object>();
                if (entities.Any(e => e is Body2)) onBody ??= look;
                else if (entities.Any(e => e is not Face2 && e is not Feature && e is ModelDoc2)) onDocument ??= look;
            }
            if (Rendering.ModelLooks.Pick(onBody, onDocument, bodies) is not { } pick) return null;
            // вид с картинкой и белым основным цветом (плёнка МДФ): цвет — средний по картинке, сама картинка — в сцену
            string texture = pick.TextureFilename ?? "";
            if (Rendering.ModelLooks.IsPictureLook(pick.FileName, pick.PrimaryColor) && texture.Length > 0)
                // путь в виде — с того компьютера, где его назначали: картинка ищется и в «Textures» открытой модели
                return Rendering.ModelLooks.PictureFile(texture, projectRoot) is { } file
                    ? ((Rendering.ModelDecor.AverageColor(file), 1), file, null)
                    // картинки нет на диске: SolidWorks рисует такую деталь своим цветом по умолчанию — и сцена тоже (не белой)
                    : ((Rendering.ModelLooks.NoPictureColor, 1), null, texture);
            return ((Rendering.ModelLooks.ColorOf(pick.FileName, pick.PrimaryColor), 1), null, null);
        }
        catch (Exception ex) when (!IsDisconnect(ex)) { return null; }
    }

    /// <summary>MaterialPropertyValues: [R, G, B, ambient, diffuse, specular, shininess, transparency, emission], значения 0..1; −1 — не задано.</summary>
    private static (Color, double)? ColorOf(object? values)
    {
        if (values is not double[] { Length: >= 8 } v || v[0] < 0) return null;
        static byte B(double x) => (byte)Math.Round(Math.Clamp(x, 0, 1) * 255);
        return (Color.FromRgb(B(v[0]), B(v[1]), B(v[2])), Math.Clamp(1 - v[7], 0.15, 1));
    }

    /// <summary>«33.1.1» → «2025 SP1».</summary>
    public static string FormatRevision(string revision)
    {
        var parts = revision.Split('.');
        if (parts.Length == 0 || !int.TryParse(parts[0], out int major)) return revision;
        string sp = parts.Length > 1 && parts[1] != "0" ? $" SP{parts[1]}" : "";
        return $"{1992 + major}{sp}";
    }

    /// <summary>Разрыв связи: SolidWorks закрыт или RPC-сервер недоступен.</summary>
    public static bool IsDisconnect(Exception ex)
    {
        // причина может быть завёрнута: SwCallException → TargetInvocationException → COMException
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is InvalidComObjectException ||
                e is COMException { HResult: unchecked((int)0x800706BA) or unchecked((int)0x800706BE) or unchecked((int)0x80010108) })
                return true;
        }
        return false;
    }

    /// <summary>Идёт обмен с SolidWorks (работа в очереди или выполняется) — кнопка закрытия программы неактивна.</summary>
    public BusyCounter Transfer { get; } = new();

    private async Task<T> Run<T>(Func<T> action)
    {
        using var busy = Transfer.Enter();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var turn = _turn;
                if (turn is not null && !Take(turn, TurnWait)) throw new TimeoutException("SolidWorks занят другой командой Front Door Designer.");
                try
                {
                    using var fast = FastCalls();
                    return action();
                }
                finally { turn?.ReleaseMutex(); }
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool Take(Mutex turn, TimeSpan wait)
    {
        try { return turn.WaitOne(wait); }
        catch (AbandonedMutexException) { return true; }   // прежний владелец завершился, не отпустив, — очередь наша
    }

    /// <summary>Свободен ли SolidWorks от другой программы Front Door Designer (короткие опросы связи не в счёт).</summary>
    public Task<bool> IsTurnFreeAsync() => Task.Run(() =>
    {
        if (_turn is not { } turn) return true;
        if (!Take(turn, TimeSpan.FromSeconds(4))) return false;
        turn.ReleaseMutex();
        return true;
    });

    /// <summary>Ускорение внешних вызовов на время одной операции (SldWorks.CommandInProgress): SolidWorks не обслуживает своё окно
    /// между вызовами API. Замер 23.12.2026 на «Дизайнер» (96 деталей): чтение 58 граней накладки — 0,19 с вместо 23 с; без этого
    /// дверь из SolidWorks не загружалась и за 7 минут. Флаг возвращается после операции; уже включён кем-то другим — не трогаем.</summary>
    private IDisposable? FastCalls()
    {
        if (_app is not SldWorks app) return null;
        try
        {
            if (app.CommandInProgress) return null;
            app.CommandInProgress = true;
            return new FastCallsScope(app);
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or InvalidCastException) { return null; }
    }

    private sealed class FastCallsScope(SldWorks app) : IDisposable
    {
        public void Dispose()
        {
            try { app.CommandInProgress = false; }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }   // SolidWorks закрыт посреди операции
        }
    }

    private static List<string> ReadEquations(object equations)
    {
        int count = Convert.ToInt32(Call(equations, "GetCount"), CultureInfo.InvariantCulture);
        var texts = new List<string>(count);
        for (int i = 0; i < count; i++) texts.Add(Get(equations, "Equation", i) as string ?? "");
        return texts;
    }

    // модель — только основная сборка, а не активный документ SolidWorks (пользователь мог открыть деталь посмотреть)
    private object ActiveDocument()
    {
        var app = _app ?? throw new InvalidOperationException("Нет подключения к SolidWorks.");
        return MainDocument(app) ?? throw new InvalidOperationException($"В SolidWorks не открыта сборка «{Model.FrameSide.TypesAssembly}».");
    }

    /// <summary>Открытая основная сборка (SwInstances.IsMainAssembly): сначала активный документ, потом все открытые; нет — null.</summary>
    private static object? MainDocument(object app)
    {
        static bool IsMain(object? doc) => doc is not null && SwInstances.IsMainAssembly(Call(doc, "GetPathName") as string);
        var active = Get(app, "ActiveDoc");
        if (IsMain(active)) return active;
        return (Call(app, "GetDocuments") as object[] ?? Array.Empty<object>()).FirstOrDefault(IsMain);
    }

    private static object? Get(object target, string name, params object[] args) => Invoke(target, name, BindingFlags.GetProperty, args);

    private static void Set(object target, string name, params object[] args) => Invoke(target, name, BindingFlags.SetProperty, args);

    private static object? Call(object target, string name, params object[] args) => Invoke(target, name, BindingFlags.InvokeMethod, args);

    // каждая ошибка называет вызов SolidWorks, на котором упала. Вызов через IDispatch ~10–20 мс (межпроцессный обмен),
    // поэтому важнее всего — делать их меньше (кэш документов и компонентов на время операции, тесселяция деталью).
    // DLR/dynamic не используется: он берёт номера методов из описания типов, а у SolidWorks они местами не совпадают.
    private static object? Invoke(object target, string name, BindingFlags kind, object[] args)
    {
        try
        {
            return target.GetType().InvokeMember(name, kind, null, target, args, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is not SwCallException)
        {
            throw new SwCallException(name, ex);
        }
    }
}
