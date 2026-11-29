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
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Services;

public sealed record SwApplyResult(string Document, int Updated, int Added, TimeSpan Rebuild);

/// <summary>Ошибка вызова SolidWorks через позднее связывание с именем члена COM.</summary>
public sealed class SwCallException : Exception
{
    public SwCallException(string member, Exception inner)
        : base($"{member}: {(inner is TargetInvocationException { InnerException: { } e } ? e : inner).Message}", inner) => Member = member;

    public string Member { get; }
}

/// <summary>Итог записи рамы: изменено (гашений и размеров), уже было верно, не найдено (компонент или размер),
/// перестроено и автоматически сохранено документов, ошибки сохранения. RebuildErrors — элементы с ошибками после
/// перестройки: если они есть, документы не сохранены (изменения остались только в памяти SolidWorks).</summary>
public sealed record SwDimensionResult(int Changed, int Unchanged, IReadOnlyList<string> Missing, int Rebuilt, TimeSpan Rebuild,
                                       int Saved = 0, IReadOnlyList<string>? SaveErrors = null, string Stages = "",
                                       IReadOnlyList<string>? Items = null,   // что именно изменено — для журнала
                                       IReadOnlyList<RebuildProblem>? RebuildErrors = null);

/// <summary>Конфигурации активной сборки — типы дверей. Path — файл сборки ("" если не сохранена).</summary>
/// <summary>Конфигурации верхней сборки; Components — имена компонентов верхнего уровня (по ним видно, для каких типов
/// дверь уже есть: «2-ПК-63-мм-1» → «2 ПК 63 мм»).</summary>
public sealed record SwTypes(string Document, IReadOnlyList<string> Configurations, string Active, string Path = "", IReadOnlyList<string>? Components = null);

/// <summary>Геометрия конфигурации в координатах сборки; Skipped — компоненты без загруженной геометрии.</summary>
public sealed record SwModelData(string Document, string Configuration, IReadOnlyList<RawMesh> Meshes, int Skipped,
                                 IReadOnlyList<string>? Unplaced = null, string Timing = "");   // Timing — время этапов чтения, для журнала   // компоненты без положения в сборке — пропущены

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

    // Имена компонентов и файлы документов на время подключения: объекты SolidWorks между операциями те же
    // (одна и та же RCW-обёртка), а каждый вызов — межпроцессный обмен 10–40 мс. Сбрасывается при промахе поиска
    // (переименовали компонент или файл) и при отключении. Доступ — только внутри Run (под _gate).
    private readonly Dictionary<object, string> _names = new(ReferenceEqualityComparer.Instance);
    // документы подсборок сверены с верхней сборкой (активная конфигурация стороны) — один раз за сеанс и при каждой смене стороны
    private bool _sideDocumentsSynced;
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
    // размеры, которыми управляют уравнения документа (файл → время файла и имена): список уравнений читается раз, пока файл тот же
    private readonly Dictionary<string, (DateTime Stamp, HashSet<string> Driven)> _drivenCache = new(StringComparer.OrdinalIgnoreCase);
    // уравнение модели дало не то, что ждёт приложение: при том же запросе документ заново не перечитывается, только предупреждение
    private readonly HashSet<string> _drivenMismatch = new(StringComparer.Ordinal);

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
    public Task<string> ConnectAsync() => Run(() =>
    {
        var type = Type.GetTypeFromProgID("SldWorks.Application")
                   ?? throw new InvalidOperationException("SolidWorks не зарегистрирован в системе (нет ProgID SldWorks.Application).");
        var app = PickRunning()
                  ?? Activator.CreateInstance(type)
                  ?? throw new InvalidOperationException("Не удалось получить экземпляр SolidWorks.");
        Set(app, "Visible", true);
        Revision = Call(app, "RevisionNumber") as string ?? "";
        _app = app;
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
        try { ForgetNames(); _missedSwitches.Clear(); _sideChains.Clear(); _heldSaves.Clear(); _drivenCache.Clear(); _drivenMismatch.Clear(); _sideDocumentsSynced = false; } finally { _gate.Release(); }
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

    /// <summary>Записывает глобальные переменные в диспетчер уравнений активного документа и перестраивает модель.
    /// addMissing = false (Live Sync): только обновление существующих переменных; документ без маркера не меняется.</summary>
    public Task<SwApplyResult> ApplyVariablesAsync(IReadOnlyList<(string Name, string Expression)> variables, bool addMissing) => Run(() =>
    {
        var doc = ActiveDocument();
        var equations = Call(doc, "GetEquationMgr") ?? throw new InvalidOperationException("Диспетчер уравнений недоступен.");
        string title = Call(doc, "GetTitle") as string ?? "";

        // что менять, решает EquationPlanner (правила безопасности покрыты тестами); здесь — только исполнение
        var plan = EquationPlanner.Plan(ReadEquations(equations), variables, addMissing);
        int updated = 0, added = 0;
        foreach (var action in plan)
        {
            if (action.Index is int i)
            {
                Set(equations, "Equation", i, action.Equation);
                updated++;
            }
            else
            {
                // Add2 возвращает индекс нового уравнения или -1, если SolidWorks его отклонил
                int result = Convert.ToInt32(Call(equations, "Add2", -1, action.Equation, true) ?? -1, CultureInfo.InvariantCulture);
                if (result < 0) throw new InvalidOperationException($"SolidWorks отклонил уравнение {action.Equation}.");
                added++;
            }
        }

        var timer = Stopwatch.StartNew();
        if (updated + added > 0) Call(doc, "EditRebuild3");
        timer.Stop();
        return new SwApplyResult(title, updated, added, timer.Elapsed);
    });

    /// <summary>Выставляет раме исполнение и размеры, затем принудительно перестраивает конструкцию.
    /// 1) Сторона петель — гашение/включение стоек (из верхней сборки). Только если найдены все компоненты: иначе
    ///    сторона не трогается (чтобы не погасить стойку, у которой нет пары на другой стороне).
    /// 2) Размеры — прямо в детали (компоненты подсборок), во всех конфигурациях; погашенная деталь (другая сторона)
    ///    пропускается — её размер выставится, когда сторона её включит. Ненайденный компонент — в Missing.
    /// 3) Перестройка снизу вверх: изменённые детали → все подсборки от самых глубоких → верхняя сборка.
    /// SolidWorks сам перестраивает не всегда, поэтому каждый уровень — явным ForceRebuild3. Документы не сохраняются.</summary>
    /// afterSide — переключения внутри уже включённой стороны (средняя петля): ищутся после смены стороны,
    /// ненайденные — в Missing, остальные выполняются.
    /// construction — тип конструкции («Тип 5»): конфигурация порога, толщины листа (через базовую кромку) с компенсацией
    /// габарита стоек, внешние виды; пишется в той же операции, перестраивается и сохраняется вместе с размерами рамы.
    public Task<SwDimensionResult> ApplyFrameAsync(string topDocument, IReadOnlyList<ComponentSwitch> switches,
                                                   IReadOnlyList<FrameDimension> dimensions,
                                                   IReadOnlyList<ComponentSwitch>? afterSide = null,
                                                   ConstructionWrite? construction = null, IReadOnlyList<MateSwitch>? mates = null,
                                                   IReadOnlyList<ComponentShift>? shifts = null, SideConfigPlan? sideConfigs = null,
                                                   DoorVariables? variables = null) => Run(() =>
    {
        var app = _app ?? throw new InvalidOperationException("Нет подключения к SolidWorks.");
        var clock = Stopwatch.StartNew();   // этапы — для журнала
        long tSwitch = 0, tDims = 0, tRebuild = 0;
        // шаги смены стороны — в журнал (замеры «до/после» перевода стороны на конфигурации)
        var sideMarks = new List<string>();
        long markAt = 0;
        void Mark(string what) { long now = clock.ElapsedMilliseconds; if (now - markAt >= 50) sideMarks.Add($"{what} {now - markAt} мс"); markAt = now; }
        // каждый вызов SolidWorks — межпроцессный обмен (10–40 мс), поэтому документы и компоненты читаются один раз
        // за операцию (и заново — только после переключений), а дальше всё ищется в памяти
        var byPath = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        void IndexDocuments()
        {
            byPath.Clear();
            foreach (var d in (object)((SldWorks)app).GetDocuments() as object[] ?? Array.Empty<object>())
                if (PathOf(d) is { Length: > 0 } p) byPath[p] = d;
        }
        IndexDocuments();
        object? ByFile(string file) => byPath.FirstOrDefault(x => PartName.Same(System.IO.Path.GetFileName(x.Key), file)).Value;
        var top = byPath.FirstOrDefault(x => string.Equals(System.IO.Path.GetFileNameWithoutExtension(x.Key), topDocument, StringComparison.OrdinalIgnoreCase)).Value
                  ?? byPath.Values.FirstOrDefault(x => (Call(x, "GetTitle") as string ?? "") == topDocument);
        // папка проекта — папка верхней сборки: документы открываются только в ней
        string projectDir = top is null ? "" : System.IO.Path.GetDirectoryName(byPath.FirstOrDefault(x => ReferenceEquals(x.Value, top)).Key ?? "") ?? "";
        var assemblyComponents = new Dictionary<string, List<(string Name, object Component)>>(StringComparer.OrdinalIgnoreCase);
        (object Assembly, object Component)? ComponentIn(string assemblyFile, string baseName)
        {
            if (ByFile(assemblyFile) is not { } assembly) return null;
            if (!assemblyComponents.TryGetValue(assemblyFile, out var list))
                assemblyComponents[assemblyFile] = list = ((object)((AssemblyDoc)assembly).GetComponents(true) as object[] ?? Array.Empty<object>())
                    .Select(c => (NameOf(c), c)).ToList();
            var hit = list.FirstOrDefault(x => ComponentSwitch.IsInstanceOf(x.Name, baseName));
            // вложенный компонент («Петля-1/Петля-1» — деталь внутри узла петли): поиск по полному имени среди всех уровней
            (string, object) Nested() => ((object)((AssemblyDoc)assembly).GetComponents(false) as object[] ?? Array.Empty<object>())
                .Select(c => (NameOf(c), c)).FirstOrDefault(x => x.Item1 == baseName);
            if (hit.Component is null && baseName.Contains('/'))
            {
                hit = Nested();
                // узел включён из верхней сборки (средняя петля) — в документе блока его детали не подгружены, пока узел
                // не переключить в самом блоке (перестройка не помогает; проверено на модели)
                string nodeName = baseName[..baseName.IndexOf('/')];
                if (hit.Component is null && list.FirstOrDefault(x => x.Name == nodeName || ComponentSwitch.IsInstanceOf(x.Name, nodeName)).Component is { } node &&
                    !Convert.ToBoolean(Call(node, "IsSuppressed"), CultureInfo.InvariantCulture) &&
                    (Call(node, "GetChildren") as object[] ?? Array.Empty<object>()).Length == 0)
                {
                    Call(node, "SetSuppression2", 0);
                    Call(node, "SetSuppression2", 2);
                    assemblyComponents.Remove(assemblyFile);
                    hit = Nested();
                }
            }
            return hit.Component is null ? null : (assembly, hit.Component);
        }

        // документ детали по пути: открытый, иначе — открыть без окна (остаётся открытым до перестройки и сохранения)
        object? LoadedOrOpened(string path)
        {
            if (path.Length == 0) return null;
            if (byPath.TryGetValue(path, out var loaded)) return loaded;
            // сборка хранит у погашенного компонента старый путь (папки переименованы, проект перенесён), а документ загружен по новому
            if (LoadedPath(path, byPath.Keys) is { } moved) return byPath[moved];
            // открывается только файл в папке проекта: сохранённый путь может вести в другую копию модели (28.11.2026: проект на X:\,
            // пути в сборках — на D:\; высота стоек писалась в детали с D:\ и не доходила до модели)
            if (InProject(path, projectDir) is not { } inProject) return null;
            if (byPath.TryGetValue(inProject, out var same)) return same;
            path = inProject;
            var args = new object[] { path, 1, 1, "", 0, 0 };   // 1 = деталь, 1 = без диалогов
            var mods = new ParameterModifier(6); mods[4] = true; mods[5] = true;
            object? doc;
            Call(app, "DocumentVisible", false, 1);
            try { doc = app.GetType().InvokeMember("OpenDoc6", BindingFlags.InvokeMethod, null, app, args, new[] { mods }, CultureInfo.InvariantCulture, null); }
            finally { Call(app, "DocumentVisible", true, 1); }
            if (doc is not null) byPath[path] = doc;
            return doc;
        }

        int changed = 0, unchanged = 0;
        var missing = new List<string>();
        var items = new List<string>();   // что изменено
        var changedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // изменённые документы
        // гасим/включаем из контекста верхней сборки: включённая так вложенная подсборка (блок петель) подгружает
        // свои детали и в верхней сборке; включённая внутри своей подсборки — нет (проверено на модели)
        var inTop = new List<(string Name, object Component)>();
        // имя компонента → файл: копится со всех чтений дерева за операцию — сразу после гашения SolidWorks может
        // вернуть неполный список, а родители (сборки) от этого не меняются
        var pathByName = new Dictionary<string, string>(StringComparer.Ordinal);
        void IndexTop() => inTop = (top is null ? Array.Empty<object>() : (object)((AssemblyDoc)top).GetComponents(false) as object[] ?? Array.Empty<object>())
            .Select(c => (NameOf(c), c)).ToList();
        var firstTop = inTop;
        void IndexPaths(List<(string Name, object Component)> list)
        {
            foreach (var (name, comp) in list)
                if (!pathByName.ContainsKey(name)) pathByName[name] = PathOf(comp);
        }
        // родитель — по имени («…/Стійка петльова 63 мм-1/Блок петлів ліва-1» → экземпляр файла «Стійка петльова 63 мм»),
        // без обращения к SolidWorks; GetParent — только если по имени не нашлось (переименованный экземпляр сборки)
        object? InTop(ComponentSwitch s)
        {
            var candidates = inTop.Where(x => ComponentSwitch.IsInstanceOf(x.Name, s.Component)).ToList();
            // по имени не нашлось (имя разошлось с файлом) — по файлу компонента
            if (candidates.Count == 0)
                candidates = inTop.Where(x => ComponentSwitch.IsFileOf(PathOf(x.Component), s.Component)).ToList();
            string parentFile = System.IO.Path.GetFileNameWithoutExtension(s.Assembly);
            // компонент верхнего уровня самой верхней сборки (блоки петель): родителя в имени нет
            bool inTopItself = PartName.Same(System.IO.Path.GetFileName(PathOf(top!)), s.Assembly);
            foreach (var (name, comp) in candidates)
            {
                int slash = name.LastIndexOf('/');
                if (slash < 0 && inTopItself) return comp;
                if (slash > 0 && ComponentSwitch.IsInstanceOf(name[..slash], parentFile)) return comp;
            }
            return candidates.Select(x => x.Component).FirstOrDefault(c => Call(c, "GetParent") is { } parent &&
                PartName.Same(System.IO.Path.GetFileName(Call(parent, "GetPathName") as string ?? ""), s.Assembly));
        }
        bool topIndexed = false, sideChanged = false, configSwitched = false;
        var sideLevel = new List<(string Name, object Component)>();           // компоненты верхнего уровня (смена стороны конфигурациями)
        var sideSaves = new List<(string Path, object Doc)>();                 // документы подсборок, чью активную конфигурацию сменили
        void Switch(IReadOnlyList<ComponentSwitch> list, bool allOrNothing)
        {
            if (top is null || list.Count == 0) return;
            if (!topIndexed) { IndexTop(); topIndexed = true; if (firstTop.Count == 0) firstTop = inTop; }
            var found = list.Select(s => (Switch: s, Component: InTop(s))).ToList();
            if (found.Any(f => f.Component is null))
            {
                // промах: имена из кэша могли устареть (переименование в SolidWorks) — читаем дерево заново, один раз; о тех же пропавших
                // за сеанс не повторяем (лиштвы при погашенной папке «МДФ» — перечитывание стоило ~5 с на каждой записи)
                static string KeyOf(ComponentSwitch s) => $"{s.Assembly}·{s.Component}";
                if (found.Any(f => f.Component is null && !_missedSwitches.Contains(KeyOf(f.Switch))))
                {
                    ForgetNames(); IndexDocuments(); IndexTop(); firstTop = inTop; pathByName.Clear();
                    found = list.Select(s => (Switch: s, Component: InTop(s))).ToList();
                    foreach (var f in found.Where(f => f.Component is null)) _missedSwitches.Add(KeyOf(f.Switch));
                }
            }
            foreach (var f in found.Where(f => f.Component is null)) missing.Add($"{f.Switch.Assembly} · {f.Switch.Component}");
            var hits = found.Where(f => f.Component is not null).Select(f => (f.Switch, Component: f.Component!)).ToList();
            if (allOrNothing && hits.Count != list.Count) return;
            var toChange = new List<(ComponentSwitch Switch, object Component)>();
            foreach (var (s, component) in hits)
                if (((Component2)component).IsSuppressed() == s.Visible) toChange.Add((s, component));
                else unchanged++;
            // сначала гасим лишнее, потом включаем нужное (пользователь, 13.11.2026: при перестройке SolidWorks писал красным
            // «Переопределенный»): иначе на миг включены обе стороны — оба полотна в одной жёсткой «Полотно-2-ПК-63-мм» и оба
            // механизма открывания тянут её каждый к своей петле. Каждая группа — одной операцией по выделению (14 отдельных
            // SetSuppression2 при смене стороны — ~8 с, так — ~4,5 с); что не переключилось так — отдельным вызовом
            foreach (bool visible in new[] { false, true })
            {
                var group = toChange.Where(x => x.Switch.Visible == visible).ToList();
                if (group.Count == 0) continue;
                Call(top, "ClearSelection2", true);
                foreach (var (_, component) in group) Call(component, "Select4", true, new DispatchWrapper(null), false);
                Call(top, visible ? "EditUnsuppress2" : "EditSuppress2");
                Call(top, "ClearSelection2", true);
                foreach (var (s, component) in group)
                    if (Convert.ToBoolean(Call(component, "IsSuppressed"), CultureInfo.InvariantCulture) == s.Visible)
                        Call(component, "SetSuppression2", s.Visible ? 2 : 0);   // 0 = погашен, 2 = полностью разрешён
            }
            foreach (var (s, component) in toChange)
            {
                // итог проверяем по состоянию, а не по коду возврата
                if (Convert.ToBoolean(Call(component, "IsSuppressed"), CultureInfo.InvariantCulture) == s.Visible)
                    throw new InvalidOperationException($"SolidWorks не {(s.Visible ? "включил" : "погасил")} «{s.Component}».");
                changed++;
                items.Add($"{s.Component} {(s.Visible ? "вкл" : "погашен")}");
                if (allOrNothing) { topIndexed = false; sideChanged = true; }   // включённая сторона добавила в дерево свои компоненты
                // гашение пишется в конфигурацию сборки-родителя компонента
                string parentPath = byPath.Keys.FirstOrDefault(p => PartName.Same(System.IO.Path.GetFileName(p), s.Assembly)) ?? "";
                changedPaths.Add(parentPath.Length > 0 ? parentPath
                    : Call(component, "GetParent") is { } parent ? Call(parent, "GetPathName") as string ?? "" : Call(top, "GetPathName") as string ?? "");
            }
            // включённая сторона подгружает свои детали — до записи размеров; одна перестройка на все переключения
            // (перестройка после каждого из 14 переключений стороны занимала десятки секунд)
            if (allOrNothing && sideChanged) Call(top, "EditRebuild3");
        }
        // Сторона конфигурациями «Ліва»/«Права» (пользователь, 20.11.2026; замер на двери 100: 3,4 с против 9,7 с гашением): дверь и блоки
        // петель в верхней сборке получают одну конфигурацию. true — модель переведена (у двери есть такая конфигурация); false — старая
        // модель, сторона переключается планом гашения.
        bool SwitchSideConfigurations()
        {
            if (top is null || sideConfigs is not { Configurations.Count: > 0 } plan) return false;
            Mark("начало");
            // дверь, блоки петель и фурнитура — компоненты верхнего уровня: читаем только их (полный список сборки — ~2 с)
            string topFile = PathOf(top);
            sideLevel = ((object)((AssemblyDoc)top).GetComponents(true) as object[] ?? Array.Empty<object>()).Select(c => (NameOf(c), c)).ToList();
            Mark("компоненты верхнего уровня");
            static string ActiveOf(ModelDoc2 doc) => (doc.GetActiveConfiguration() as Configuration)?.Name ?? "";
            static bool Has(Component2 component, string configuration) =>
                component.GetModelDoc2() is ModelDoc2 doc && ((object)doc.GetConfigurationNames() as string[] ?? Array.Empty<string>()).Contains(configuration);
            Component2? Find(ComponentConfiguration cc) => PartName.Same(System.IO.Path.GetFileName(topFile), cc.Assembly)
                ? sideLevel.FirstOrDefault(x => ComponentSwitch.IsInstanceOf(x.Name, cc.Component)).Component as Component2 : null;
            var key = plan.Configurations[0];
            if (Find(key) is not { } door || door.IsSuppressed() || !Has(door, key.Configuration)) return false;
            var toChange = new List<(ComponentConfiguration Want, Component2 Component)>();
            foreach (var cc in plan.Configurations)
            {
                if (Find(cc) is not { } comp) { missing.Add($"{cc.Assembly} · {cc.Component}"); continue; }
                // блок «чужой» стороны в переведённой модели включён, но пуст (его конфигурация гасит петли); погашенный — включаем
                bool suppressed = comp.IsSuppressed();
                if (suppressed) comp.SetSuppression2(2);
                if (!Has(comp, cc.Configuration)) { missing.Add($"{cc.Component}: нет конфигурации «{cc.Configuration}»"); continue; }
                if (!suppressed && comp.ReferencedConfiguration == cc.Configuration) { unchanged++; continue; }
                toChange.Add((cc, comp));
            }
            Mark("проверка стороны");
            // одинаковые по свойствам компоненты — одной операцией по выделению (замер: четыре блока по одному — 6 с, группой — 1 с);
            // остальные свойства компонента (гибкая, в спецификации, скрыт) команда ставит всем одни — поэтому группа по ним
            foreach (var group in toChange.GroupBy(x => (x.Want.Configuration, x.Component.Solving, x.Component.ExcludeFromBOM,
                                                         Hidden: x.Component.IsHidden(false), Envelope: x.Component.IsEnvelope())))
            {
                var list = group.ToList();
                if (list.Count > 1)
                {
                    Call(top, "ClearSelection2", true);
                    foreach (var (_, c) in list) Call(c, "Select4", true, new DispatchWrapper(null), false);
                    ((AssemblyDoc)top).CompConfigProperties5(2, group.Key.Solving, !group.Key.Hidden, true, group.Key.Configuration,
                                                             group.Key.ExcludeFromBOM, group.Key.Envelope);   // 2 = полностью разрешён
                    Call(top, "ClearSelection2", true);
                }
                foreach (var (want, c) in list)
                    if (c.ReferencedConfiguration != want.Configuration) c.ReferencedConfiguration = want.Configuration;
            }
            foreach (var (want, c) in toChange)
            {
                // итог проверяем по состоянию, а не по коду возврата
                if (c.ReferencedConfiguration != want.Configuration)
                    throw new InvalidOperationException($"SolidWorks не переключил «{want.Component}» на конфигурацию «{want.Configuration}».");
                changed++;
                items.Add($"{want.Component}: конфигурация «{want.Configuration}»");
            }
            if (toChange.Count > 0)
            {
                sideChanged = true;
                changedPaths.Add(topFile);   // конфигурации своих компонентов хранит верхняя сборка
            }
            Mark("конфигурации двери и блоков");
            // Документы подсборок: активная конфигурация = та, что показывает верхняя сборка. Приложение читает и пишет через сам документ
            // подсборки (гашение деталей, конфигурация порога, сдвиг полотна), а он за верхней сборкой сам не следует. При смене стороны и
            // один раз за сеанс (сторону могли сменить в SolidWorks вручную). Идём вглубь только по подсборкам с конфигурацией стороны.
            // Документы проекта перестраиваются здесь и сохраняются вместе с остальными: после перезапуска они открываются в той же
            // конфигурации, что показывает верхняя сборка. Блоки петель («Фурнітура») — только в памяти.
            if (toChange.Count > 0 || !_sideDocumentsSynced)
            {
                // какие документы — узнаём обходом один раз за сеанс (обход — ~100 обращений к SolidWorks, ~2 с): подсборки двери и блоки,
                // которые ссылаются на конфигурацию стороны; у всех она называется так же, как у двери
                string chainKey = topFile + "|" + key.Component;
                if (!_sideChains.TryGetValue(chainKey, out var chain))
                {
                    chain = new List<(string Path, int Depth)>();
                    void Discover(Component2 sub, int depth)
                    {
                        string path = PathOf(sub);
                        if (!path.EndsWith(".SLDASM", StringComparison.OrdinalIgnoreCase)) return;   // детали — сразу мимо
                        if (FrameSide.SideOf(sub.ReferencedConfiguration ?? "") is null) return;      // не подсборка стороны (у погашенного — пусто)
                        if (!chain.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) chain.Add((path, depth));
                        foreach (var kid in (object)sub.GetChildren() as object[] ?? Array.Empty<object>()) Discover((Component2)kid, depth + 1);
                    }
                    foreach (var cc in plan.Configurations)
                        if (Find(cc) is { } root) Discover(root, 0);
                    _sideChains[chainKey] = chain;
                }
                string projectRoot = System.IO.Path.GetDirectoryName(topFile) ?? "";
                foreach (var (path, _) in chain.OrderByDescending(x => x.Depth))
                {
                    var doc = (byPath.TryGetValue(path, out var known) ? known : ((SldWorks)app).GetOpenDocumentByName(path)) as ModelDoc2;
                    if (doc is null || ActiveOf(doc) == key.Configuration) continue;
                    doc.ShowConfiguration2(key.Configuration);
                    if (ActiveOf(doc) != key.Configuration)
                    {
                        missing.Add($"{System.IO.Path.GetFileName(path)}: конфигурация «{key.Configuration}» не включилась");
                        continue;
                    }
                    // свой уровень — только если в показанной конфигурации есть пометки ошибок: у конфигурации, не перестроенной после
                    // правок, сопряжения помечены устаревшими, и пометка поднимается до верхней сборки (проверено на раме 100)
                    doc.Extension.GetWhatsWrong(out object wrong, out _, out _);
                    if (wrong is object[] { Length: > 0 }) doc.ForceRebuild3(true);
                    byPath[path] = doc;
                    if (!IsProjectDocument(path, projectRoot)) continue;
                    changed++;
                    items.Add($"{System.IO.Path.GetFileNameWithoutExtension(path)}: активная «{key.Configuration}»");
                    sideSaves.Add((path, doc));
                    changedPaths.Add(topFile);
                }
                _sideDocumentsSynced = true;
                Mark("документы подсборок");
            }
            if (toChange.Count > 0) { Call(top, "EditRebuild3"); Mark("перестроение"); }
            return true;
        }
        if (SwitchSideConfigurations())
        {
            // фурнитура — компоненты верхнего уровня: ищется среди уже прочитанных; остальным шагам нужен полный список — прочитают сами
            inTop = sideLevel; topIndexed = true;
            Switch(sideConfigs!.Rest, allOrNothing: false);
            topIndexed = false;
            Mark("фурнитура верхней сборки");
            // детали внутри подсборок, которые конфигурация стороны не ведёт (полотно 63): по полному дереву
            if (sideConfigs.Inside.Count > 0) { Switch(sideConfigs.Inside, allOrNothing: false); Mark("детали стороны в подсборках"); }
        }
        else { Switch(switches, allOrNothing: true); Mark("гашение"); }
        // сопряжения полотна — после смены стороны (у погашенного полотна SolidWorks сопряжения не включит): показанного —
        // действуют, другого — погашены, в этой конфигурации сборки
        foreach (var ms in mates ?? Array.Empty<MateSwitch>())
        {
            if (ByFile(ms.Assembly) is not ModelDoc2 mateDoc || mateDoc is not AssemblyDoc mateAsm || mateAsm.FeatureByName(ms.Mate) is not Feature mate)
            {
                missing.Add($"{ms.Assembly} · {ms.Mate}");
                continue;
            }
            if (mate.IsSuppressed() != ms.Active) { unchanged++; continue; }
            mate.SetSuppression2(ms.Active ? 1 : 0, 1, null);   // 1 — включить / 0 — погасить; 1 — в этой конфигурации
            if (mate.IsSuppressed() == ms.Active)
            {
                missing.Add($"{ms.Assembly} · {ms.Mate}: не {(ms.Active ? "включилось" : "погасилось")}");
                continue;
            }
            changed++;
            items.Add($"сопряжение «{ms.Mate}» {(ms.Active ? "вкл" : "погашено")}");
            changedPaths.Add(mateDoc.GetPathName());
        }
        // положение детали по высоте в своей сборке (полотно опускается при низком пороге): только у не сопряжённой и не
        // закреплённой — её положение хранится в сборке
        foreach (var sh in shifts ?? Array.Empty<ComponentShift>())
        {
            if (ComponentIn(sh.Assembly, sh.Component) is not { } hit) { missing.Add($"{sh.Assembly} · {sh.Component}"); continue; }
            var comp = (Component2)hit.Component;
            if (comp.IsSuppressed()) { unchanged++; continue; }   // погашенная сторона — при её включении запишется
            if (comp.IsFixed()) { missing.Add($"{sh.Assembly} · {sh.Component}: закреплён — не сдвигается"); continue; }
            var t = (double[])((MathTransform)comp.Transform2).ArrayData;
            double want = sh.YMm / 1000;
            if (Math.Abs(t[10] - want) < 1e-7) { unchanged++; continue; }
            t[10] = want;
            comp.Transform2 = (MathTransform)((MathUtility)((SldWorks)app).GetMathUtility()).CreateTransform(t);
            changed++;
            items.Add($"{sh.Component}: по высоте {sh.YMm:0.##} мм");
            changedPaths.Add(Call(hit.Assembly, "GetPathName") as string ?? "");
        }
        int beforeHinges = changed;
        Mark("сопряжения и сдвиги");
        Switch(afterSide ?? Array.Empty<ComponentSwitch>(), allOrNothing: false);
        Mark("петли, лиштвы, планка");
        // включённая средняя петля: без перестройки её детали в дереве блока не видны — цвет на неё не ложится
        if (changed > beforeHinges && top is not null) Call(top, "EditRebuild3");
        // включённая сторона или петля подгрузила свои детали — список компонентов читается заново (иначе цвет
        // только что включённой петли не находит её деталь до следующей синхронизации)
        if (sideChanged || changed > beforeHinges) { IndexDocuments(); assemblyComponents.Clear(); }
        // конфигурация порога: подсборка «Стійка нижня, поріг» сама выбирает деталь порога и закривашку
        foreach (var cc in construction?.Configurations ?? Array.Empty<ComponentConfiguration>())
        {
            if (ComponentIn(cc.Assembly, cc.Component) is not { } c)
            {
                missing.Add($"{cc.Assembly} · {cc.Component}");
                continue;
            }
            if (((Component2)c.Component).ReferencedConfiguration == cc.Configuration)
            {
                unchanged++;
                continue;
            }
            if (cc.EveryParentConfiguration)
            {
                // ссылка компонента хранится в каждой конфигурации родителя отдельно: проходим все (у подсборки порога их две —
                // виды профиля), иначе дверь, показывающая другую конфигурацию подсборки, порог не сменит. Активная возвращается.
                var parent = (ModelDoc2)c.Assembly;
                string was = (parent.GetActiveConfiguration() as Configuration)?.Name ?? "", now = was;
                var failed = new List<string>();
                try
                {
                    foreach (string name in (object)parent.GetConfigurationNames() as string[] ?? Array.Empty<string>())
                    {
                        if (name != now) { parent.ShowConfiguration2(name); now = name; }
                        var inThis = ((object)((AssemblyDoc)parent).GetComponents(true) as object[] ?? Array.Empty<object>()).OfType<Component2>()
                            .FirstOrDefault(x => ComponentSwitch.IsInstanceOf(x.Name2 ?? "", cc.Component));
                        if (inThis is null) { failed.Add($"«{name}»: компонента нет"); continue; }
                        if (inThis.ReferencedConfiguration != cc.Configuration) inThis.ReferencedConfiguration = cc.Configuration;
                        if (inThis.ReferencedConfiguration != cc.Configuration) failed.Add($"«{name}»: не переключилась");
                    }
                }
                catch (Exception ex) when (!IsDisconnect(ex)) { failed.Add(ex.Message); }
                finally
                {
                    if (now != was && was.Length > 0) parent.ShowConfiguration2(was);
                    assemblyComponents.Remove(cc.Assembly);   // объекты компонентов после смены конфигураций — заново
                }
                if (failed.Count > 0)
                {
                    missing.Add($"{cc.Component} → «{cc.Configuration}»: {string.Join("; ", failed)}");
                    continue;
                }
                changed++;
                configSwitched = true;
                items.Add($"{cc.Component} → {cc.Configuration} (во всех конфигурациях «{System.IO.Path.GetFileNameWithoutExtension(cc.Assembly)}»)");
                changedPaths.Add(parent.GetPathName() ?? "");
                continue;
            }
            try { Set(c.Component, "ReferencedConfiguration", cc.Configuration); }
            catch (TargetInvocationException ex) when (!IsDisconnect(ex))
            {
                missing.Add($"{cc.Component} → «{cc.Configuration}»: {ex.InnerException?.Message ?? ex.Message}");
                continue;
            }
            changed++;
            configSwitched = true;
            items.Add($"{cc.Component} → {cc.Configuration}");
            changedPaths.Add(Call(c.Assembly, "GetPathName") as string ?? "");
        }
        // сменилась конфигурация подсборки (основа погонажного комплекта) — её детали только что загрузились: список документов и
        // компонентов заново, иначе размеры новой основы в этой же записи не находятся
        if (configSwitched) { IndexDocuments(); assemblyComponents.Clear(); }
        // подсборка показала другую конфигурацию (полотно под другой порог) — сторона в ней могла остаться прежней: повторить
        if (configSwitched && sideConfigs is { Inside.Count: > 0 }) { topIndexed = false; Switch(sideConfigs.Inside, allOrNothing: false); }
        Mark("конфигурации конструкции");
        tSwitch = clock.ElapsedMilliseconds;

        Dictionary<string, List<Component2>>? shownNodes = null;   // включённые подсборки в дереве верхней сборки — для FrameDimension.Shown
        var writtenIn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // документ → конфигурация, в которую записан размер

        // Правила в модели (28.11.2026): размером может управлять уравнение детали от общего файла переменных — ширины и высоты двери.
        // Такой размер приложение не пишет (SolidWorks отвечает «успешно» и ничего не меняет): оно задаёт числа в файле, а деталь
        // перечитывает файл и перестраивается. Расчёт приложения остаётся проверкой: не совпало — предупреждение. Модель без
        // уравнений работает по-прежнему.
        string variablesPath = projectDir.Length > 0 ? System.IO.Path.Combine(projectDir, DoorVariables.FileName) : "";
        bool variablesReady = false;
        if (variables is not null && variablesPath.Length > 0 && System.IO.File.Exists(variablesPath))
        {
            if (!variables.Same(DoorVariables.Parse(System.IO.File.ReadAllText(variablesPath))))
                System.IO.File.WriteAllText(variablesPath, variables.Format(), new System.Text.UTF8Encoding(true));
            variablesReady = true;
        }
        HashSet<string> DrivenIn(object doc)
        {
            string path = Call(doc, "GetPathName") as string ?? "";
            DateTime stamp = path.Length > 0 && System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : default;
            if (_drivenCache.TryGetValue(path, out var hit) && hit.Stamp == stamp) return hit.Driven;
            var driven = new HashSet<string>(StringComparer.Ordinal);
            if (doc is ModelDoc2 model && (object)model.GetEquationMgr() is EquationMgr equations && equations.LinkToFile)
                for (int i = 0, n = equations.GetCount(); i < n; i++)
                    if (!equations.get_GlobalVariable(i) && DoorVariables.LeftSide(equations.get_Equation(i) ?? "") is { } left) driven.Add(left);
            _drivenCache[path] = (stamp, driven);
            return driven;
        }
        var reloaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // документы, уже перечитавшие файл переменных
        var verifyDriven = new List<(object Doc, string Dimension, string? Configuration, double WantedMm, string What, string Key)>();
        foreach (var d in dimensions)
        {
            object? doc;
            if (d.Component.Length == 0)   // размер самой сборки (сопряжение-расстояние в блоке петель)
            {
                doc = ByFile(d.Assembly);
                if (doc is null) { missing.Add($"{d.Assembly} (не загружена)"); continue; }
            }
            else
            {
                if (ComponentIn(d.Assembly, d.Component) is not { } c)
                {
                    missing.Add($"{d.Assembly} · {d.Component}");
                    continue;
                }
                doc = ((Component2)c.Component).GetModelDoc2();
                // погашенный правый оригинал (выбрана левая сторона): пишем в его документ — левое зеркало повторит его
                if (doc is null && ((Component2)c.Component).IsSuppressed())
                    doc = LoadedOrOpened(PathOf(c.Component));
            }
            var dim = doc is null ? null : (object)((ModelDoc2)doc).Parameter(d.Dimension);
            string label = d.Component.Length > 0 ? d.Component : System.IO.Path.GetFileNameWithoutExtension(d.Assembly);
            if (doc is null || dim is null)
            {
                missing.Add($"{label} · {d.Dimension}{(doc is null ? " (деталь не загружена)" : "")}");
                continue;
            }
            // размер одной конфигурации (вид лиштвы): читается и пишется в ней, остальные конфигурации не трогаются
            // Shown — конфигурация детали, которую показывает верхняя сборка; не определилась — размер не пишется (во все нельзя)
            string? configuration = d.Configuration;
            if (configuration == FrameDimension.Shown)
            {
                shownNodes ??= top is null ? new Dictionary<string, List<Component2>>() : ShownAssemblies((ModelDoc2)top);
                configuration = ShownConfiguration(shownNodes, d.Assembly, d.Component);
                if (configuration is null)
                {
                    missing.Add($"{label} · {d.Dimension} (конфигурация детали в верхней сборке не определена)");
                    continue;
                }
            }
            string[]? only = configuration is { } cfg ? new[] { cfg } : null;
            double current = only is null ? ((Dimension)dim).SystemValue * 1000
                : InConfiguration(doc, dim, d.Dimension, only[0]) * 1000;
            if (Math.Abs(current - d.ValueMm) < 0.01)
            {
                unchanged++;
                continue;
            }
            if (DrivenIn(doc).Contains(d.Dimension))
            {
                string drivenPath = Call(doc, "GetPathName") as string ?? "";
                string what = $"{label} · {d.Dimension}{(only is null ? "" : $" [{configuration}]")}";
                string key = $"{drivenPath}|{d.Dimension}|{configuration}|{d.ValueMm.ToString("0.###", CultureInfo.InvariantCulture)}";
                if (!variablesReady)
                {
                    missing.Add($"{what}: размером управляет уравнение, а файла «{DoorVariables.FileName}» в папке проекта нет — размер не изменён");
                    continue;
                }
                if (_drivenMismatch.Contains(key))
                {
                    missing.Add($"{what}: уравнение модели даёт {current.ToString("0.###", CultureInfo.InvariantCulture)}, приложение ждёт {d.ValueMm.ToString("0.###", CultureInfo.InvariantCulture)}");
                    continue;
                }
                if (reloaded.Add(drivenPath)) ((ModelDoc2)doc).GetEquationMgr().UpdateValuesFromExternalEquationFile();
                changed++;
                items.Add($"{what} ← {DoorVariables.FileName}");
                changedPaths.Add(drivenPath);
                if (only is not null) writtenIn[drivenPath] = only[0];
                verifyDriven.Add((doc, d.Dimension, only?[0], d.ValueMm, what, key));
                continue;
            }
            // 2 = swSetValue_InAllConfigurations, 3 = swSetValue_InSpecificConfigurations; 0 — успех
            int status = Convert.ToInt32(Call(dim, "SetSystemValue3", d.ValueMm / 1000, only is null ? 2 : 3, only!) ?? -1, CultureInfo.InvariantCulture);
            if (status != 0) throw new InvalidOperationException($"SolidWorks не принял {d.Dimension} = {d.ValueMm} в «{label}»{(only is null ? "" : $" [{configuration}]")} (код {status}).");
            changed++;
            items.Add($"{label} {d.Dimension}{(only is null ? "" : $" [{configuration}]")} = {d.ValueMm}");
            string writtenPath = Call(doc, "GetPathName") as string ?? "";
            changedPaths.Add(writtenPath);
            if (only is not null) writtenIn[writtenPath] = only[0];
        }

        int constructionSaved = 0;
        var saveErrors = new List<string>();
        var rebuildErrors = new List<RebuildProblem>();   // элементы с ошибками после перестройки: с ними ничего не сохраняется
        var openedForWrite = new List<string>();   // детали, открытые без окна ради записи конструкции — для журнала
        var itemTimes = new List<(string What, long Ms)>();   // время пунктов записи конструкции — самые долгие в журнал
        var rebuildTimes = new List<(string Doc, long Ms)>();   // время перестройки документов — в журнал
        var verifiedLoaded = new List<(string Path, string Signature)>();   // загруженные детали с записанной конструкцией
        long tFrameDims = clock.ElapsedMilliseconds;
        if (construction is not null && top is not null)
            WriteConstruction(construction);

        tDims = clock.ElapsedMilliseconds;
        // перестройка и сохранение — только изменённые документы и сборки над ними (RebuildPlan), снизу вверх;
        // остальное дерево не трогается, поэтому SolidWorks не помечает его «изменён»
        var timer = Stopwatch.StartNew();
        int rebuilt = 0, saved = 0;
        // придержанные прошлой записью документы (ошибки перестройки) — перестроить и проверить заново
        var held = _heldSaves.Where(byPath.ContainsKey).ToList();
        changedPaths.UnionWith(held);
        if ((changed > 0 || held.Count > 0) && top is not null)
        {
            // документ мог быть перезагружен SolidWorks при смене стороны (прежний объект отключён) — берём открытый по пути
            object? Live(string path, object doc)
            {
                try { _ = Call(doc, "GetTitle"); return doc; }
                catch (Exception ex) when (ex is SwCallException or COMException) { return ((SldWorks)app).GetOpenDocumentByName(path); }
            }
            string topPath = byPath.First(x => ReferenceEquals(x.Value, top)).Key;
            // дерево: файл каждого компонента; родитель — по имени («…/Рама 63 мм-1/Стійка…» → «…/Рама 63 мм-1»)
            if (firstTop.Count == 0) { IndexTop(); firstTop = inTop; }
            IndexPaths(firstTop);
            if (!ReferenceEquals(inTop, firstTop)) IndexPaths(inTop);
            var tree = pathByName.Select(x =>
            {
                int slash = x.Key.LastIndexOf('/');
                return new RebuildNode(x.Value, slash < 0 ? null : pathByName.GetValueOrDefault(x.Key[..slash]));
            }).ToList();
            var planned = RebuildPlan.Order(tree, changedPaths, topPath, FrameSide.Mirrors);
            var order = planned.Where(byPath.ContainsKey).Select(p => (Path: p, Doc: byPath[p])).ToList();
            // незагруженные зеркала погашенной стороны — не ошибка: они обновятся от оригинала, когда сторона включится
            var notOpen = planned.Where(p => !byPath.ContainsKey(p) && !FrameSide.Mirrors.ContainsKey(System.IO.Path.GetFileName(p))).ToList();
            if (notOpen.Count > 0)
                missing.Add("не открыты для перестройки: " + string.Join(", ", notOpen.Select(System.IO.Path.GetFileName)));
            foreach (var (path, doc) in order)
            {
                bool part = path.EndsWith(".SLDPRT", StringComparison.OrdinalIgnoreCase);
                var docClock = Stopwatch.StartNew();
                // размер записан в конфигурацию, которая в самом документе не активна (правый оригинал погашенной стороны открыт без
                // окна на своей последней конфигурации): перестраивается только активная, тело нужной остаётся прежним, и зеркало
                // повторяет устаревшую геометрию (28.11.2026: левая стойка отставала от размера на одну запись). Делаем её активной.
                if (part && writtenIn.TryGetValue(path, out string? writtenConfiguration) && doc is ModelDoc2 written &&
                    (written.GetActiveConfiguration() as Configuration)?.Name is { } activeNow && activeNow != writtenConfiguration)
                {
                    written.ShowConfiguration2(writtenConfiguration);
                    items.Add($"{System.IO.Path.GetFileNameWithoutExtension(path)}: активная «{writtenConfiguration}»");
                }
                Call(doc, "ForceRebuild3", !part);   // деталь — целиком, сборка — только свой уровень (дети уже перестроены)
                rebuildTimes.Add((System.IO.Path.GetFileNameWithoutExtension(path), docClock.ElapsedMilliseconds));
                rebuilt++;
            }
            // размеры под уравнениями: модель посчитала сама — сверяем с расчётом приложения
            foreach (var v in verifyDriven)
            {
                if ((object)((ModelDoc2)v.Doc).Parameter(v.Dimension) is not Dimension after) continue;
                // размер под уравнением в неактивной конфигурации таблица параметров отдаёт по активной (29.11.2026: полотно в
                // «поріг [33 мм]» читалось как 2000,052 при верных 2010,052) — сверяем только в активной, иначе — без проверки
                if (v.Configuration is not null && ((v.Doc as ModelDoc2)?.GetActiveConfiguration() as Configuration)?.Name != v.Configuration) continue;
                double got = after.SystemValue * 1000;
                if (Math.Abs(got - v.WantedMm) < 0.01) continue;
                _drivenMismatch.Add(v.Key);
                missing.Add($"{v.What}: уравнение модели даёт {got.ToString("0.###", CultureInfo.InvariantCulture)}, приложение ждёт {v.WantedMm.ToString("0.###", CultureInfo.InvariantCulture)}");
            }
            string projectRoot = System.IO.Path.GetDirectoryName(topPath) ?? "";
            // после переключения конфигурации подсборки (порог) файл детали остаётся в прежней активной конфигурации, а
            // 3D-сцена берёт геометрию детали по активной (иначе — тела без положения компонента): делаем активной ту, что
            // показывает сборка, и сохраняем деталь вместе с остальными
            var saveList = order.ToList();
            // подсборки, чью активную конфигурацию сменили вслед за стороной (уже перестроены)
            saveList.AddRange(sideSaves.Where(x => !saveList.Any(y => string.Equals(y.Path, x.Path, StringComparison.OrdinalIgnoreCase))));
            if (configSwitched)
            {
                var shownParts = new List<(string Path, string Configuration)>();
                foreach (var comp in Call(top, "GetComponents", false) as object[] ?? Array.Empty<object>())
                {
                    if (Convert.ToBoolean(Call(comp, "IsSuppressed"), CultureInfo.InvariantCulture)) continue;
                    string path = PathOf(comp);
                    if (!path.EndsWith(".SLDPRT", StringComparison.OrdinalIgnoreCase) || !IsProjectDocument(path, projectRoot)) continue;
                    // у неразрешённого в верхней сборке компонента конфигурация пустая — берём из сборки проекта, где он разрешён
                    string referenced = Get(comp, "ReferencedConfiguration") as string ?? "";
                    if (referenced.Length == 0)
                        referenced = byPath.Where(x => x.Key.EndsWith(".SLDASM", StringComparison.OrdinalIgnoreCase) && IsProjectDocument(x.Key, projectRoot))
                            .SelectMany(x => Call(x.Value, "GetComponents", false) as object[] ?? Array.Empty<object>())
                            .Where(c => string.Equals(PathOf(c), path, StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(c => NameOf(c).Count(ch => ch == '/'))   // самый верхний контекст: в своей подсборке — её собственная активная
                            .Select(c => Get(c, "ReferencedConfiguration") as string ?? "").FirstOrDefault(r => r.Length > 0) ?? "";
                    if (referenced.Length == 0) continue;
                    shownParts.Add((path, referenced));
                }
                // деталь, показанная сразу в нескольких конфигурациях («Пластина»: 58x100, 58x140 и 58x32.5 — 13 экземпляров), одной
                // «показанной» не имеет: её активную конфигурацию не трогаем. Иначе она переключалась по кругу на каждый экземпляр, и
                // деталь перестраивалась и сохранялась при каждой смене порога (28.11.2026)
                foreach (var (path, referenced) in SingleConfigurations(shownParts))
                {
                    if (!byPath.TryGetValue(path, out var partDoc) || saveList.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase) && x.Doc != partDoc)) continue;
                    var cm = Get(partDoc, "ConfigurationManager");
                    string current = cm is not null && Get(cm, "ActiveConfiguration") is { } ac ? Get(ac, "Name") as string ?? "" : "";
                    if (current == referenced) continue;
                    Call(partDoc, "ShowConfiguration2", referenced);
                    Call(partDoc, "ForceRebuild3", false);
                    items.Add($"{System.IO.Path.GetFileNameWithoutExtension(path)}: активная «{referenced}»");
                    if (!saveList.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) saveList.Add((path, partDoc));
                }
            }
            Call(top, "GraphicsRedraw2");
            timer.Stop();
            tRebuild = clock.ElapsedMilliseconds;

            // проверка перед сохранением: ошибка перестройки хотя бы в одном документе — не сохраняется ни один (деталь
            // без ошибок на диске разошлась бы со сборкой над ней). Изменения остаются в памяти SolidWorks, документы
            // запоминаются: следующая запись перестроит и проверит их снова
            foreach (var (path, doc) in saveList)
                if (Live(path, doc) is { } live) rebuildErrors.AddRange(WhatsWrong(live, path));
            if (rebuildErrors.Count > 0) _heldSaves.UnionWith(saveList.Select(x => x.Path));
            else _heldSaves.Clear();

            // автосохранение: те же документы, по одному; библиотеки (вне папки проекта, «Фурнітура») — никогда
            foreach (var (path, doc) in saveList)
            {
                if (rebuildErrors.Count > 0) break;
                if (!IsProjectDocument(path, projectRoot)) continue;
                var args = new object[] { 1, 0, 0 };   // 1 = swSaveAsOptions_Silent, без связанных документов
                var mods = new ParameterModifier(3); mods[1] = true; mods[2] = true;
                bool ok;
                var target = Live(path, doc);
                if (target is null) continue;   // выгружен — сохранять нечего
                try { ok = Convert.ToBoolean(target.GetType().InvokeMember("Save3", BindingFlags.InvokeMethod, null, target, args, new[] { mods }, CultureInfo.InvariantCulture, null)); }
                catch (TargetInvocationException) { ok = false; }
                catch (COMException) { ok = false; }
                if (ok) saved++;
                else saveErrors.Add($"{System.IO.Path.GetFileName(path)} (код {args[1]})");
            }
        }
        timer.Stop();
        saved += constructionSaved;
        // после сохранения: загруженные детали без изменений — в кэш записи (подпись + время файла)
        foreach (var (path, signature) in verifiedLoaded)
            if (byPath.TryGetValue(path, out var vdoc) && !Convert.ToBoolean(Call(vdoc, "GetSaveFlag"), CultureInfo.InvariantCulture) && System.IO.File.Exists(path))
                _constructionCache[path] = (signature, System.IO.File.GetLastWriteTimeUtc(path));
        long total = clock.ElapsedMilliseconds;
        // этапы — и без изменений (проверка «всё как есть» идёт на каждую правку)
        string stages = $"поиск и переключения {tSwitch} мс{(sideMarks.Count > 0 ? $" [{string.Join(", ", sideMarks)}]" : "")}, размеры {tFrameDims - tSwitch} мс, конструкция {tDims - tFrameDims} мс{(openedForWrite.Count > 0 ? $" (открыто без окна: {string.Join(", ", openedForWrite)})" : "")}" +
                        $"{(itemTimes.Count > 0 ? $" [дольше всех: {string.Join("; ", itemTimes.OrderByDescending(x => x.Ms).Take(6).Select(x => $"{x.What} {x.Ms} мс"))}]" : "")}" +
                        (tRebuild == 0 ? "" : $", перестройка {tRebuild - tDims} мс [{string.Join("; ", rebuildTimes.Select(x => $"{x.Doc} {x.Ms} мс"))}], сохранение {total - tRebuild} мс");
        return new SwDimensionResult(changed, unchanged, missing, rebuilt, timer.Elapsed, saved, saveErrors, stages, items, rebuildErrors);

        // Толщина листа — через определение базовой кромки (размера толщины в деталях нет; запись через «Листовой
        // металл» ничего не меняет), компенсация габарита — размерами кромок, внешний вид — .p2m. Деталь погашенной
        // стороны может быть не загружена: её открываем без окна, пишем, сохраняем и закрываем здесь же.
        // Каждый пункт — сам по себе: ошибка одного попадает в Missing, остальное пишется, а размеры рамы всё равно
        // перестраиваются и сохраняются; открытая здесь деталь с ошибкой закрывается без сохранения.
        void WriteConstruction(ConstructionWrite w)
        {
            string projectRoot = System.IO.Path.GetDirectoryName(PathOf(top!)) ?? "";
            var dispNull = new DispatchWrapper(null);
            var opened = new Dictionary<string, (object Doc, string Path)>(StringComparer.OrdinalIgnoreCase);   // файл → открытая здесь деталь
            var openedChanged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? FindPath(string file) => ProjectFile(projectRoot, file);
            // что должно быть в файле — чтобы не открывать незагруженную деталь, если с прошлой записи она не менялась
            string Signature(string file) => string.Join("|",
                w.Sheets.Where(x => x.Part == file).Select(x => "t=" + x.ThicknessMm.ToString("0.###", CultureInfo.InvariantCulture))
                 .Concat(w.Dimensions.Where(x => x.Part == file).Select(x => x.Dimension + "=" + x.ValueMm.ToString("0.###", CultureInfo.InvariantCulture)))
                 .Concat(w.Parts.Where(x => x.Part == file).Select(x => x.AppearanceFile)));
            var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var constructionFiles = w.Sheets.Select(x => x.Part).Concat(w.Dimensions.Select(x => x.Part)).Concat(w.Parts.Select(x => x.Part)).Distinct().ToList();
            // не загружена или загружена без изменений — и с прошлой записи файл тот же: не трогаем (чтение толщины из
            // определения листового металла — ~0,6 с на деталь при каждой синхронизации)
            foreach (var file in constructionFiles)
                if ((ByFile(file) is not { } loadedDoc || !((ModelDoc2)loadedDoc).GetSaveFlag()) &&
                    FindPath(file) is { } known && _constructionCache.TryGetValue(known, out var hit) &&
                    hit.Signature == Signature(file) && hit.Written == System.IO.File.GetLastWriteTimeUtc(known))
                    skip.Add(file);

            object? Part(string file)
            {
                if (ByFile(file) is { } loaded) return loaded;
                if (opened.TryGetValue(file, out var was)) return was.Doc;
                if (FindPath(file) is not { } path) return null;
                var args = new object[] { path, 1, 1, "", 0, 0 };   // 1 = деталь, 1 = без диалогов
                var mods = new ParameterModifier(6); mods[4] = true; mods[5] = true;
                object? doc;
                Call(app, "DocumentVisible", false, 1);   // без окна: не мешать работе в SolidWorks
                try { doc = app.GetType().InvokeMember("OpenDoc6", BindingFlags.InvokeMethod, null, app, args, new[] { mods }, CultureInfo.InvariantCulture, null); }
                finally { Call(app, "DocumentVisible", true, 1); }
                if (doc is not null) opened[file] = (doc, path);
                openedForWrite.Add(System.IO.Path.GetFileNameWithoutExtension(file));
                return doc;
            }
            void Touched(object doc, string file, string what)
            {
                changed++;
                items.Add($"{System.IO.Path.GetFileNameWithoutExtension(file)}: {what}");
                if (opened.ContainsKey(file))
                {
                    openedChanged.Add(file);
                    // оригинал открыт здесь (погашен) — его зеркала, если загружены, перестраиваются в общем порядке
                    foreach (var mirror in FrameSide.Mirrors.Where(m => string.Equals(m.Value, file, StringComparison.OrdinalIgnoreCase)).Select(m => m.Key))
                        if (ByFile(mirror) is { } m) changedPaths.Add(PathOf(m));
                }
                else changedPaths.Add(PathOf(doc));
            }
            bool Writable(object doc, string what)
            {
                if (IsProjectDocument(PathOf(doc), projectRoot)) return true;
                missing.Add($"{what} (библиотека — не пишется)");
                return false;
            }
            void Item(string file, string what, Action write)
            {
                if (skip.Contains(file)) { unchanged++; return; }
                var itemClock = Stopwatch.StartNew();
                try { write(); }
                catch (Exception ex) when (!IsDisconnect(ex))
                {
                    failed.Add(file);
                    missing.Add($"{what}: {(ex is TargetInvocationException { InnerException: { } inner } ? inner.Message : ex.Message)}");
                }
                itemTimes.Add((what, itemClock.ElapsedMilliseconds));
            }

            try
            {
                foreach (var s in w.Sheets)
                    Item(s.Part, $"{s.Part} · толщина {s.ThicknessMm} мм", () =>
                    {
                        if (Part(s.Part) is not { } doc) { missing.Add($"{s.Part} (нет файла)"); return; }
                        if (!Writable(doc, s.Part)) return;
                        object? flange = BaseFlange((ModelDoc2)doc);
                        if (flange is null) { missing.Add($"{s.Part} · базовая кромка"); return; }
                        var def = Call(flange, "GetDefinition")!;
                        if (Math.Abs(Convert.ToDouble(Get(def, "Thickness"), CultureInfo.InvariantCulture) * 1000 - s.ThicknessMm) < 0.001)
                        {
                            unchanged++;
                            return;
                        }
                        Call(def, "AccessSelections", doc, dispNull);
                        Set(def, "Thickness", s.ThicknessMm / 1000);
                        if (!Convert.ToBoolean(Call(flange, "ModifyDefinition", def, doc, dispNull), CultureInfo.InvariantCulture))
                        {
                            Call(def, "ReleaseSelectionAccess");
                            throw new InvalidOperationException("SolidWorks не принял толщину");
                        }
                        Touched(doc, s.Part, $"лист {s.ThicknessMm} мм");
                    });

                foreach (var d in w.Dimensions)
                    Item(d.Part, $"{d.Part} · {d.Dimension} = {d.ValueMm}", () =>
                    {
                        if (Part(d.Part) is not { } doc) { missing.Add($"{d.Part} (нет файла)"); return; }
                        if (!Writable(doc, d.Part)) return;
                        if ((object)((ModelDoc2)doc).Parameter(d.Dimension) is not Dimension dim) { missing.Add($"{d.Part} · {d.Dimension}"); return; }
                        // в одной конфигурации (высота порога) — её значение и запись только в неё (3 — указанные), иначе во все (2)
                        object? configs = d.Configuration is { } cfg ? new[] { cfg } : null;
                        double now = configs is null
                            ? dim.SystemValue
                            : InConfiguration(doc, dim, d.Dimension, d.Configuration!);
                        if (Math.Abs(now * 1000 - d.ValueMm) < 0.001)
                        {
                            unchanged++;
                            return;
                        }
                        int status = Convert.ToInt32(Call(dim, "SetSystemValue3", d.ValueMm / 1000, configs is null ? 2 : 3, configs!) ?? -1, CultureInfo.InvariantCulture);
                        if (status != 0) throw new InvalidOperationException($"SolidWorks не принял размер (код {status})");
                        Touched(doc, d.Part, $"{d.Dimension} = {d.ValueMm}");
                    });

                // внешний вид: новый .p2m заменяет прежний на той же детали; тот же файл — не трогаем (иначе каждая
                // синхронизация переписывает деталь). Смена вида не ставит флаг «изменён» — сохраняем явно (через changedPaths)
                // вид всей детали (не отдельных граней: оцинковка внутренних граней — тот же файл, что «без краски»)
                bool HasLook(object model, string file) =>
                    Looks(model).Any(l => ConstructionReading.SameAppearance(l.File, file) && l.Entities().Any(IsDocument));
                // вид детали целиком — сущность документ (у граней и компонентов — нет)
                static bool IsDocument(object entity) => entity is ModelDoc2;
                // виды документа (все состояния отображения) — один раз за запись: у детали рамы ~20 видов «Оцинковка»
                // (по виду на грань), а проверка вида идёт на каждую правку; сущности — только у нужных видов, по запросу
                var looksOf = new Dictionary<object, List<(RenderMaterial Material, string File, Func<object[]> Entities)>>(ReferenceEqualityComparer.Instance);
                List<(RenderMaterial Material, string File, Func<object[]> Entities)> Looks(object model)
                {
                    if (looksOf.TryGetValue(model, out var known)) return known;
                    return looksOf[model] = ((object)((ModelDoc2)model).Extension.GetRenderMaterials2(2, null) as object[] ?? Array.Empty<object>()).Cast<RenderMaterial>()
                        .Select(rm =>
                        {
                            object[]? entities = null;
                            return (rm, rm.FileName ?? "", (Func<object[]>)(() => entities ??= (object)rm.GetEntities() as object[] ?? Array.Empty<object>()));
                        }).ToList();
                }
                static string EntityName(object e) => e is Component2 c ? c.Name2 ?? "" : "";
                // стойки и порог красятся только снаружи: внутренним граням — оцинковка видом граней (важнее вида детали).
                // SolidWorks теряет вид граней, когда перестраивает их (правка размеров порога) — нет ни одного — назначить заново
                void EnsureInnerLook(object doc, string part, string bareFile)
                {
                    if (!Rendering.PaintSides.IsFramePart(System.IO.Path.GetFileNameWithoutExtension(part)) || !System.IO.File.Exists(bareFile)) return;
                    bool has = Looks(doc).Any(l => ConstructionReading.SameAppearance(l.File, bareFile) && l.Entities().Any(e => !IsDocument(e)));
                    if (has) return;
                    var faces = new List<(object Face, List<System.Windows.Media.Media3D.Point3D> Tris)>();
                    foreach (var body in Call(doc, "GetBodies2", 0, true) as object[] ?? Array.Empty<object>())
                        foreach (var face in Call(body, "GetFaces") as object[] ?? Array.Empty<object>())
                        {
                            if (Call(face, "GetTessTriangles", true) is not float[] raw || raw.Length < 9) continue;
                            var tris = new List<System.Windows.Media.Media3D.Point3D>(raw.Length / 3);
                            for (int k = 0; k + 2 < raw.Length; k += 3) tris.Add(new(raw[k], raw[k + 1], raw[k + 2]));
                            faces.Add((face, tris));
                        }
                    var inner = Rendering.PaintSides.InnerFaces(faces.Select(f => (IReadOnlyList<System.Windows.Media.Media3D.Point3D>)f.Tris).ToList());
                    var entities = faces.Where((_, i) => inner[i]).Select(f => f.Face).ToList();
                    if (entities.Count == 0) return;
                    AddLook(doc, entities, bareFile);
                    looksOf.Remove(doc);
                    Touched(doc, part, $"оцинковка внутри ({entities.Count} граней)");
                }
                // компоненты в сборке: вид с этим файлом уже стоит именно на них (по именам экземпляров);
                // before — что стояло (для журнала, когда вид переписывается)
                bool CoversComponents(object model, string file, IReadOnlyCollection<string> names, out string before)
                {
                    var covered = new List<string>();
                    var seen = new List<string>();
                    foreach (var (_, fileName, entities) in Looks(model))
                    {
                        var entityNames = entities().Select(EntityName).ToList();
                        seen.Add($"{fileName} → [{string.Join(", ", entityNames.Select(n => n[(n.LastIndexOf('/') + 1)..]))}]");
                        if (!ConstructionReading.SameAppearance(fileName, file)) continue;
                        covered.AddRange(entityNames);
                    }
                    before = seen.Count == 0 ? "видов не было" : string.Join("; ", seen);
                    // SolidWorks отдаёт имя от своей сборки («…/Петля-папа-2/Петля-1») — сравниваем путь по хвосту, не
                    // последнюю часть: у всех петель блока деталь называется одинаково, и средняя оставалась без цвета
                    return names.All(n => covered.Any(c => ConstructionReading.SameInstance(c, n)));
                }
                void AddLook(object model, IEnumerable<object> entities, string file)
                {
                    var ext = Get(model, "Extension")!;
                    var rm = Call(ext, "CreateRenderMaterial", file) ?? throw new InvalidOperationException($"SolidWorks не открыл внешний вид «{file}».");
                    foreach (var entity in entities) Call(rm, "AddEntity", entity);
                    var args = new object[] { rm, 2, null!, 0, 0 };   // 2 = все состояния отображения
                    var mods = new ParameterModifier(5); mods[3] = true; mods[4] = true;
                    if (!Convert.ToBoolean(ext.GetType().InvokeMember("AddDisplayStateSpecificRenderMaterial", BindingFlags.InvokeMethod, null, ext, args, new[] { mods }, CultureInfo.InvariantCulture, null), CultureInfo.InvariantCulture))
                        throw new InvalidOperationException($"SolidWorks не назначил внешний вид «{System.IO.Path.GetFileName(file)}».");
                }
                // виды активного состояния верхней сборки, перекрывающие wanted на компонентах targets: снять; вернуть их файлы
                string RemoveUpperLooks(string wanted, IReadOnlyCollection<string> targets)
                {
                    var ext = Get(top!, "Extension")!;
                    var removed = new List<string>();
                    // SolidWorks отдаёт по одному виду активного состояния за раз — читаем заново, пока перекрывающие есть
                    // виды всех состояний отображения: вид, который SolidWorks не числит в активном, на экране всё равно
                    // перекрывал цвет (старый «color.p2m» на верхнем платике)
                    var handled = new HashSet<object>();
                    for (int pass = 0; pass < 20; pass++)
                    {
                    int before = removed.Count;
                    looksOf.Remove(top!);   // после снятия вида — заново
                    foreach (var (_, fileName, entities) in Looks(top!))   // все состояния
                    {
                        var entityNames = entities().Select(EntityName).ToList();
                        if (!ConstructionReading.OverridesLook(fileName, wanted, entityNames, targets)) continue;
                        // удаление по номеру вида (DeleteDisplayStateSpecificRenderMaterial) отвечает «да», но вид остаётся;
                        // снимается видом с самого компонента верхней сборки (проверено на модели)
                        if (inTop.Count == 0) IndexTop();
                        // только наши компоненты из этого вида (в нём могут быть и чужие — лиштвы)
                        var owners = inTop.Where(x => entityNames.Any(e => ConstructionReading.SameInstance(e, x.Name)) &&
                                                      targets.Any(t => ConstructionReading.SameInstance(x.Name, t)))
                                          .Select(x => x.Component).Where(handled.Add).ToList();
                        if (owners.Count == 0) continue;   // уже сняли с этих компонентов (вид остался на чужих)
                        foreach (var owner in owners) Call(owner, "RemoveMaterialProperty2", 1, null!);   // 1 = эта конфигурация
                        removed.Add(System.IO.Path.GetFileNameWithoutExtension(fileName));
                    }
                    if (removed.Count == before) break;
                    }
                    return string.Join(", ", removed);
                }
                foreach (var a in w.Parts)
                    Item(a.Part, $"{a.Part} · внешний вид", () =>
                    {
                        if (!System.IO.File.Exists(a.AppearanceFile)) { missing.Add($"нет файла внешнего вида {a.AppearanceFile}"); return; }
                        // деталь погашенной стороны не загружена — вид не виден; запишется, когда сторона включится
                        // (открытие без окна ради вида стоило секунды на каждую синхронизацию)
                        if (ByFile(a.Part) is null && !opened.ContainsKey(a.Part)) return;
                        if (Part(a.Part) is not { } doc) { missing.Add($"{a.Part} (нет файла)"); return; }
                        if (!Writable(doc, a.Part)) return;
                        // нержавеющий порог — нержавейка и внутри
                        if (!a.AppearanceFile.EndsWith("Нержавейка.p2m", StringComparison.OrdinalIgnoreCase))
                            EnsureInnerLook(doc, a.Part, construction!.BareLook.Length > 0 ? construction.BareLook
                                : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(a.AppearanceFile) ?? "", "Оцинковка.p2m"));
                        if (HasLook(doc, a.AppearanceFile)) { unchanged++; return; }
                        AddLook(doc, new[] { doc }, a.AppearanceFile);
                        looksOf.Remove(doc);
                        Touched(doc, a.Part, $"вид {System.IO.Path.GetFileNameWithoutExtension(a.AppearanceFile)}");
                    });
                // внешний вид компонентов (полотно, петли): один вид на все видимые компоненты сборки с этим файлом;
                // погашенные пропускаются — включённая позже петля получит вид на следующей записи (проверка по именам)
                foreach (var g in w.Components.GroupBy(x => (x.Assembly, x.AppearanceFile)))
                    Item(g.Key.Assembly, $"{g.Key.Assembly} · внешний вид", () =>
                    {
                        if (!System.IO.File.Exists(g.Key.AppearanceFile)) { missing.Add($"нет файла внешнего вида {g.Key.AppearanceFile}"); return; }
                        var found = g.Select(a => ComponentIn(a.Assembly, a.Component)).ToList();
                        // не найден вложенный компонент погашенного узла (средняя петля при двух петлях) — это не ошибка
                        // непосредственный родитель (узел петли «…/Петля-папа-2»), имена от верхней сборки — с блоком впереди
                        bool ParentSuppressed(ComponentAppearance a) =>
                            a.Component.Contains('/') && ComponentIn(a.Assembly, a.Component[..a.Component.LastIndexOf('/')]) is { } parent &&
                            ((Component2)parent.Component).IsSuppressed();
                        foreach (var (a, c) in g.Zip(found).Where(x => x.Second is null && !ParentSuppressed(x.First))) missing.Add($"{a.Assembly} · {a.Component}");
                        var shown = found.Where(c => c is not null && !((Component2)c.Value.Component).IsSuppressed())
                                         .Select(c => c!.Value).ToList();
                        if (shown.Count == 0) return;
                        var assembly = shown[0].Assembly;
                        if (!Writable(assembly, g.Key.Assembly)) return;
                        var targets = shown.Select(c => NameOf(c.Component)).ToList();
                        // вид верхней сборки на тех же компонентах перекрывает записанный здесь — снимаем его; проверяем
                        // один раз на цвет (чтение видов верхней сборки — около секунды)
                        string upperKey = $"{PathOf(top!)}|{g.Key.Assembly}|{string.Join(",", targets)}";
                        if (!ReferenceEquals(assembly, top) &&
                            !(_upperLooksChecked.TryGetValue(upperKey, out var checkedFile) && checkedFile == g.Key.AppearanceFile))
                        {
                            if (RemoveUpperLooks(g.Key.AppearanceFile, targets) is { Length: > 0 } removed)
                            {
                                changed++;
                                items.Add($"{System.IO.Path.GetFileNameWithoutExtension(PathOf(top!))}: снят перекрывающий вид {removed}");
                                changedPaths.Add(PathOf(top!));
                            }
                            _upperLooksChecked[upperKey] = g.Key.AppearanceFile;
                        }
                        if (CoversComponents(assembly, g.Key.AppearanceFile, targets, out string before)) { unchanged++; return; }
                        // прежний вид этих компонентов в этой сборке — снять, иначе виды копятся и непонятно, какой виден
                        foreach (var c in shown) Call(c.Component, "RemoveMaterialProperty2", 1, null!);   // 1 = эта конфигурация
                        AddLook(assembly, shown.Select(c => c.Component), g.Key.AppearanceFile);
                        looksOf.Remove(assembly);
                        changed++;
                        items.Add($"{System.IO.Path.GetFileNameWithoutExtension(g.Key.Assembly)}: вид {System.IO.Path.GetFileNameWithoutExtension(g.Key.AppearanceFile)} " +
                                  $"на {string.Join(", ", targets)} (было: {before})");
                        changedPaths.Add(PathOf(assembly));
                    });

                // состояния отображения узлов (рама, полотно, порог): цвет выбирается состоянием узла, детали не перекрашиваются
                // (пользователь, 25.11.2026: «цель — изменять состояние отображения»). Состояние компонента SolidWorks позволяет
                // задать и в неактивной сборке; у погашенного узла — нет. Флаг «изменён» при этом не ставится — ставим сами.
                foreach (var s in w.States)
                    Item(s.Assembly, $"{s.Assembly} · {s.Component} → состояние «{s.State}»", () =>
                    {
                        if (ComponentIn(s.Assembly, s.Component) is not { } hit) { missing.Add($"{s.Assembly} · {s.Component}"); return; }
                        var assembly = (ModelDoc2)hit.Assembly;
                        var component = (Component2)hit.Component;
                        if (component.IsSuppressed()) return;
                        if (!Writable(assembly, s.Assembly)) return;
                        var cfg = (Configuration)assembly.GetActiveConfiguration();
                        string[] Own() => ((object)cfg.GetDisplayStates() as object[] ?? Array.Empty<object>()).OfType<string>().ToArray();
                        bool touched = false;
                        if (s.ParentState.Length > 0)
                        {
                            if (!Own().Contains(s.ParentState))
                            {
                                // состояние приложения создаётся копией текущего; состояния красок делает модель — их не выдумываем
                                if (s.ParentState != Model.ConstructionPlan.AppState || !cfg.CreateDisplayState(s.ParentState))
                                {
                                    missing.Add($"{s.Assembly}: нет состояния отображения «{s.ParentState}»");
                                    return;
                                }
                                touched = true;
                                items.Add($"{System.IO.Path.GetFileNameWithoutExtension(s.Assembly)}: создано состояние отображения «{s.ParentState}»");
                            }
                            if (Own().FirstOrDefault() != s.ParentState)
                            {
                                if (!cfg.ApplyDisplayState(s.ParentState)) throw new InvalidOperationException($"SolidWorks не включил состояние «{s.ParentState}»");
                                touched = true;
                            }
                        }
                        // у самого узла должно быть такое состояние
                        bool has = component.GetModelDoc2() is ModelDoc2 child &&
                                   ((object)child.GetConfigurationNames() as object[] ?? Array.Empty<object>()).OfType<string>().Any(n =>
                                       ((object)((Configuration)child.GetConfigurationByName(n)).GetDisplayStates() as object[] ?? Array.Empty<object>())
                                           .OfType<string>().Contains(s.State));
                        if (!has) { missing.Add($"{s.Component}: нет состояния отображения «{s.State}»"); return; }
                        string before = component.ReferencedDisplayState2 ?? "";
                        if (before != s.State)
                        {
                            // вид этой сборки на самом узле перекрыл бы его состояние — снять (в текущем состоянии сборки)
                            component.RemoveMaterialProperty2(1, null);
                            component.ReferencedDisplayState2 = s.State;
                            if ((component.ReferencedDisplayState2 ?? "") != s.State) throw new InvalidOperationException($"SolidWorks не выбрал состояние «{s.State}»");
                            touched = true;
                            items.Add($"{System.IO.Path.GetFileNameWithoutExtension(s.Assembly)}: {s.Component} — состояние «{s.State}» (было: {before})");
                        }
                        // вид верхней сборки на этом узле (так раньше красилось полотно) перекрывает его состояние — снять; один раз
                        // на узел (чтение видов верхней сборки — около секунды)
                        if (!ReferenceEquals(hit.Assembly, top))
                        {
                            string node = NameOf(component);
                            string upperKey = $"{PathOf(top!)}|{s.Assembly}|{node}|состояние";
                            if (!_upperLooksChecked.ContainsKey(upperKey))
                            {
                                if (RemoveUpperLooks("", new[] { node }) is { Length: > 0 } removedLooks)
                                {
                                    changed++;
                                    items.Add($"{System.IO.Path.GetFileNameWithoutExtension(PathOf(top!))}: снят перекрывающий вид {removedLooks} с {s.Component}");
                                    changedPaths.Add(PathOf(top!));
                                }
                                _upperLooksChecked[upperKey] = s.State;
                            }
                        }
                        if (!touched) { unchanged++; return; }
                        changed++;
                        assembly.SetSaveFlag();
                        changedPaths.Add(PathOf(assembly));
                    });

                // состояние отображения верхней сборки показывает выбранные цвета (первое в списке — активное)
                if (w.DisplayState.Length > 0)
                    Item(System.IO.Path.GetFileName(PathOf(top!)), $"состояние отображения «{w.DisplayState}»", () =>
                    {
                        var cfg = Get(Get(top!, "ConfigurationManager")!, "ActiveConfiguration");
                        if (cfg is null || (Call(cfg, "GetDisplayStates") as object[] ?? Array.Empty<object>()).FirstOrDefault() is not string current) return;
                        if (current == w.DisplayState) { unchanged++; return; }
                        if (!Convert.ToBoolean(Call(cfg, "RenameDisplayState", current, w.DisplayState), CultureInfo.InvariantCulture))
                            throw new InvalidOperationException($"SolidWorks не переименовал «{current}»");
                        changed++;
                        items.Add($"состояние отображения «{current}» → «{w.DisplayState}»");
                        changedPaths.Add(PathOf(top!));
                    });
                // свойства верхней сборки (краска: в модели её нет — лист по металлу); тот же текст — не трогаем
                foreach (var p in w.Properties.Where(p => string.Equals(p.Assembly, System.IO.Path.GetFileName(PathOf(top!)), StringComparison.OrdinalIgnoreCase)))
                    Item(p.Assembly, $"свойство «{p.Name}» = {p.Value}", () =>
                    {
                        var cpm = ((ModelDoc2)top!).Extension.get_CustomPropertyManager("");
                        cpm.Get6(p.Name, false, out string value, out _, out _, out _);
                        if (value == p.Value) { unchanged++; return; }
                        cpm.Add3(p.Name, 30, p.Value, 2);   // 30 — текст, 2 — заменить значение
                        changed++;
                        items.Add($"свойство «{p.Name}» = {p.Value}");
                        changedPaths.Add(PathOf(top!));
                    });
                // загруженные детали, записанные без ошибок: запомнить после сохранения (см. ниже) — следующая
                // синхронизация их не перечитывает, пока файл тот же
                foreach (var file in constructionFiles)
                    if (ByFile(file) is { } d && !failed.Contains(file) && !skip.Contains(file)) verifiedLoaded.Add((PathOf(d), Signature(file)));
            }
            finally
            {
                // детали, открытые здесь (погашенная сторона): перестроить, сохранить и всегда закрыть
                foreach (var (file, (doc, path)) in opened)
                {
                    try
                    {
                        if (failed.Contains(file)) continue;   // наполовину записанная — закрывается без сохранения
                        if (openedChanged.Contains(file))
                        {
                            Call(doc, "ForceRebuild3", false);
                            // перестроилась с ошибками — закрывается без сохранения (и в кэш записи не попадает: следующая
                            // синхронизация откроет и проверит её снова)
                            if (WhatsWrong(doc, path) is { Count: > 0 } wrong) { rebuildErrors.AddRange(wrong); continue; }
                            var args = new object[] { 1, 0, 0 };
                            var mods = new ParameterModifier(3); mods[1] = true; mods[2] = true;
                            bool ok;
                            try { ok = Convert.ToBoolean(doc.GetType().InvokeMember("Save3", BindingFlags.InvokeMethod, null, doc, args, new[] { mods }, CultureInfo.InvariantCulture, null)); }
                            catch (TargetInvocationException) { ok = false; }
                            if (!ok) { saveErrors.Add($"{file} (код {args[1]})"); continue; }
                            constructionSaved++;
                        }
                        _constructionCache[path] = (Signature(file), System.IO.File.GetLastWriteTimeUtc(path));
                    }
                    catch (Exception ex) when (!IsDisconnect(ex))
                    {
                        saveErrors.Add($"{file} ({ex.Message})");
                    }
                    finally
                    {
                        Call(app, "CloseDoc", Call(doc, "GetTitle") as string ?? file);
                    }
                }
            }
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
    /// <summary>Папка установки SolidWorks (там шаблоны внешних видов). GetExecutablePath в SolidWorks 2025 отдаёт
    /// папку, а не путь к exe — принимаем оба варианта.</summary>
    public Task<string> GetInstallDirAsync() => Run(() =>
    {
        var app = _app ?? throw new InvalidOperationException("Нет подключения к SolidWorks.");
        string path = Call(app, "GetExecutablePath") as string ?? "";
        return System.IO.Directory.Exists(path) ? path : System.IO.Path.GetDirectoryName(path) ?? "";
    });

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

    private readonly Dictionary<string, Rendering.FlatPattern?> _flatCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Развёртка листового металла детали для вида «2D» — только чтение: развёртка включается в копии файла детали
    /// (во временной папке, без окна), читаются большая плоская грань листа и линии сгиба, копия закрывается без сохранения и
    /// удаляется — модель не меняется. configuration — конфигурация детали (порог — его высоты); нет развёртки — null.
    /// У полотна — десятки секунд (перестройка в развёртку): результат держит вызывающий.</summary>
    public Task<Rendering.FlatPattern?> ReadFlatPatternAsync(string topDocument, string file, string? configuration = null) =>
        Run<Rendering.FlatPattern?>(() =>
        {
            var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
            var docs = OpenDocuments();
            string? source = docs.TryGetValue(file, out var loaded) ? loaded.GetPathName() : null;
            if (source is null)
            {
                string? root = docs.Values.Select(d => d.GetPathName()).FirstOrDefault(p => string.Equals(System.IO.Path.GetFileNameWithoutExtension(p), topDocument, StringComparison.OrdinalIgnoreCase)) is { } topPath
                    ? System.IO.Path.GetDirectoryName(topPath) : null;
                source = root is null ? null : ProjectFile(root, file);
            }
            if (source is null || !System.IO.File.Exists(source)) return null;
            // прочитанная развёртка — пока файл детали тот же (время записи) и та же конфигурация: у полотна чтение — ~50 с
            string cacheKey = $"{source}|{System.IO.File.GetLastWriteTimeUtc(source).Ticks}|{configuration}";
            lock (_flatCache) if (_flatCache.TryGetValue(cacheKey, out var known)) return known;
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FrontDoorDesigner-flat");
            System.IO.Directory.CreateDirectory(dir);
            string copy = System.IO.Path.Combine(dir, $"flat-{Guid.NewGuid():N}.SLDPRT");
            System.IO.File.Copy(source, copy);
            ModelDoc2? doc = null;
            try
            {
                int err = 0, warn = 0;
                app.DocumentVisible(false, 1);   // без окна: не мешать работе в SolidWorks
                try { doc = app.OpenDoc6(copy, 1, 1, configuration ?? "", ref err, ref warn) as ModelDoc2; }
                finally { app.DocumentVisible(true, 1); }
                if (doc is null) return null;
                if (configuration is not null) doc.ShowConfiguration2(configuration);
                var flat = (doc.FeatureManager.GetFeatures(false) as object[] ?? Array.Empty<object>()).Cast<Feature>()
                    .FirstOrDefault(f => f.GetTypeName2() == "FlatPattern");
                if (flat is null) return null;
                flat.SetSuppression2(1, 1, null);   // 1 — включить, 1 — в этой конфигурации
                doc.ForceRebuild3(false);
                // большая плоская грань листа
                Face2? face = null; double area = 0;
                foreach (var body in (((PartDoc)doc).GetBodies2(0, true) as object[] ?? Array.Empty<object>()).Cast<Body2>())
                    foreach (var f in (body.GetFaces() as object[] ?? Array.Empty<object>()).Cast<Face2>())
                    {
                        if (!((Surface)f.GetSurface()).IsPlane()) continue;
                        double a = f.GetArea();
                        if (a > area) { area = a; face = f; }
                    }
                if (face is null) return null;
                var pp = (double[])((Surface)face.GetSurface()).PlaneParams;
                // нормаль — наружу из листа (смотрим на лицо грани, а не сквозь лист: иначе рисунок зеркальный)
                if (face.FaceInSurfaceSense()) { pp[0] = -pp[0]; pp[1] = -pp[1]; pp[2] = -pp[2]; }
                var tess = face.GetTessTriangles(true) as float[] ?? Array.Empty<float>();
                var tris = new List<System.Windows.Media.Media3D.Point3D>(tess.Length / 3);
                for (int i = 0; i + 2 < tess.Length; i += 3) tris.Add(new(tess[i], tess[i + 1], tess[i + 2]));
                // линии сгиба — эскиз под развёрткой (не габаритная рамка), в координаты детали
                var bends = new List<(System.Windows.Media.Media3D.Point3D, System.Windows.Media.Media3D.Point3D)>();
                var mu = (MathUtility)app.GetMathUtility();
                for (var sub = flat.GetFirstSubFeature() as Feature; sub is not null; sub = sub.GetNextSubFeature() as Feature)
                {
                    if (sub.GetTypeName2() != "ProfileFeature" || sub.GetSpecificFeature2() is not Sketch sketch) continue;
                    string name = sub.Name ?? "";
                    if (name.Contains("рамк", StringComparison.OrdinalIgnoreCase) || name.Contains("Box", StringComparison.OrdinalIgnoreCase)) continue;
                    var toModel = sketch.ModelToSketchTransform.Inverse() as MathTransform;
                    System.Windows.Media.Media3D.Point3D Model(SketchPoint sp)
                    {
                        var mp = (MathPoint)mu.CreatePoint(new[] { sp.X, sp.Y, sp.Z });
                        var d = (double[])((MathPoint)mp.MultiplyTransform(toModel)).ArrayData;
                        return new(d[0], d[1], d[2]);
                    }
                    foreach (var seg in (sketch.GetSketchSegments() as object[] ?? Array.Empty<object>()).OfType<SketchLine>())
                        bends.Add((Model((SketchPoint)seg.GetStartPoint2()), Model((SketchPoint)seg.GetEndPoint2())));
                }
                var pattern = Rendering.FlatPattern.From(tris, new System.Windows.Media.Media3D.Vector3D(pp[0], pp[1], pp[2]), bends);
                lock (_flatCache) _flatCache[cacheKey] = pattern;
                return pattern;
            }
            finally
            {
                if (doc is not null) try { app.CloseDoc(doc.GetTitle()); } catch (Exception ex) when (!IsDisconnect(ex)) { }
                try { System.IO.File.Delete(copy); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { }
            }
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
        foreach (double a in LeafSteps(Now(), degrees, min, max))
        {
            dim.SetSystemValue3(LeafLimitRadians(a, lo, hi), 2, null);   // 2 — во всех конфигурациях
            top.EditRebuild3();
            top.GraphicsRedraw2();
        }
        return Math.Round(Now(), 2);
    });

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

    /// <summary>Конфигурации компонентов в их подсборках — и у погашенных (правая стойка при левой стороне): в какой конфигурации детали
    /// писать размеры двери 100. Компонент → конфигурация; не нашлось — нет в словаре.</summary>
    public Task<IReadOnlyDictionary<string, string>> GetReferencedConfigurationsAsync(IReadOnlyList<(string Assembly, string Component)> parts) =>
        Run<IReadOnlyDictionary<string, string>>(() =>
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var docs = OpenDocuments();
            foreach (var (assemblyFile, component) in parts)
            {
                if (!docs.TryGetValue(assemblyFile, out var assembly)) continue;
                var c = Components(assembly, topLevelOnly: true).FirstOrDefault(x => ComponentSwitch.IsInstanceOf(x.Name, component)).Component;
                if (c?.ReferencedConfiguration is { Length: > 0 } cfg) result[component] = cfg;
            }
            return result;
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
        return new SwTypes(title, names, active, Call(doc, "GetPathName") as string ?? "", components);
    });

    /// <summary>Эскиз конфигурации, сохранённый в файле SolidWorks (SldWorks.GetPreviewBitmap) — без переключения
    /// конфигураций. null, если файл не сохранён или для конфигурации нет эскиза.</summary>
    public Task<BitmapSource?> GetPreviewAsync(string configuration) => Run<BitmapSource?>(() =>
    {
        var app = _app ?? throw new InvalidOperationException("Нет подключения к SolidWorks.");
        var doc = ActiveDocument();
        if (Call(doc, "GetPathName") is not string path || path.Length == 0) return null;
        var picture = Call(app, "GetPreviewBitmap", path, configuration);
        if (picture is null) return null;
        long handle = Convert.ToInt64(Get(picture, "Handle") ?? 0, CultureInfo.InvariantCulture);
        if (handle == 0) return null;
        var bitmap = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
            new IntPtr(handle), IntPtr.Zero, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        bitmap.Freeze();
        return bitmap;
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
            var parts = new Dictionary<string, (ModelDoc2 Doc, (Color, double)? Color, int Configs, string Active, float[]? Tess, float[]? Norms, Body2[]? OwnColors, HashSet<TriKey>? Bare)>(StringComparer.OrdinalIgnoreCase);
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
                    parts[path] = info = (partDoc, ColorOf((object)partDoc.MaterialPropertyValues), configs, partActive, tess, norms, ownColors, bare);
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
                var color = ColorOf((object)comp.MaterialPropertyValues) ?? info.Color;
                string name = compName.Length > 0 ? compName : "компонент";
                tPlace += watch.ElapsedMilliseconds - mark;
                mark = watch.ElapsedMilliseconds;
                try
                {
                    // у детали с несколькими конфигурациями экземпляр может показывать не активную — тогда по граням
                    bool sameConfig = info.Configs <= 1 || (referencedViaParent ?? comp.ReferencedConfiguration ?? "") is var referenced &&
                                      (referenced.Length == 0 || referenced == info.Active);
                    if (sameConfig && info.Tess is { Length: >= 9 } raw) { AddTriangles(meshes, name, raw, transform, color, info.Bare, info.Norms); continue; }
                    if (sameConfig && info.OwnColors is { } bodiesWithColors)
                    {
                        foreach (var body in bodiesWithColors)
                        {
                            var own = ColorOf((object)body.MaterialPropertyValues2);
                            AddBodies(meshes, BodyMeshName(name, body.Name ?? "", own is not null), [body], transform, own ?? color, info.Bare);
                        }
                        continue;
                    }
                    if (referencedViaParent is not null) { skipped++; unplaced.Add(compName); continue; }   // тела неразрешённого компонента без положения
                    AddBodies(meshes, name, Bodies((object)comp.GetBodies2(solidBody)).Where(b => !Rendering.PartMeshes.IsWeldBody(b.Name ?? "")), transform, color);
                }
                finally { tMeshes += watch.ElapsedMilliseconds - mark; }
            }
            unplacedAll = unplaced;
        }
        string timing = $"конфигурация {tConfig / 1000.0:0.0} с, компоненты {tComponents / 1000.0:0.0} с, видимость и положение {tPlace / 1000.0:0.0} с, " +
                        $"детали {tParts / 1000.0:0.0} с (из них оцинковка граней {tBare / 1000.0:0.0} с), сетки экземпляров {tMeshes / 1000.0:0.0} с";
        return new SwModelData(title, configuration, meshes, skipped, unplacedAll, timing);
    });

    /// <summary>Размеры детали в указанной её конфигурации (у порога высота и подъём свои в каждой; документ детали отдаёт
    /// значения своей активной конфигурации, а не выбранного порога) — мм; нет детали или размера — NaN. Только чтение.</summary>
    public Task<IReadOnlyList<double>> ReadConfigurationDimensionsAsync(string file, IReadOnlyList<string> dimensions, string configuration) =>
        Run<IReadOnlyList<double>>(() =>
        {
            var app = _app ?? throw new InvalidOperationException("Нет подключения к SolidWorks.");
            var doc = (Call(app, "GetDocuments") as object[] ?? Array.Empty<object>())
                .FirstOrDefault(d => PartName.Same(System.IO.Path.GetFileName(PathOf(d)), file));
            double Read(string name)
            {
                try
                {
                    if (doc is null || Call(doc, "Parameter", name) is not { } dim) return double.NaN;
                    return Math.Round(InConfiguration(doc, dim, name, configuration) * 1000, 3);
                }
                catch (Exception ex) when (!IsDisconnect(ex)) { return double.NaN; }
            }
            return dimensions.Select(Read).ToList();
        });

    /// <summary>Основы погонажного комплекта для карточек вкладки «Погонажний комплект»: левая вертикальная деталь планки и бруса —
    /// сетка в осях верхней сборки, м, и цвет детали. Основа, погашенная в конфигурации комплекта, не загружена — её подсборка
    /// открывается без окна (в модель ничего не пишется) и остаётся открытой, как детали погашенной стороны. Положение — по цепочке
    /// верхняя ← комплект ← подсборка основы ← деталь (у погашенного компонента SolidWorks его отдаёт); нет — без поворота.</summary>
    public Task<IReadOnlyDictionary<MouldingBase, (IReadOnlyList<Point3D> Triangles, Color Color)>> ReadMouldingShapesAsync(string topDocument) =>
        Run<IReadOnlyDictionary<MouldingBase, (IReadOnlyList<Point3D> Triangles, Color Color)>>(() =>
        {
            var result = new Dictionary<MouldingBase, (IReadOnlyList<Point3D> Triangles, Color Color)>();
            var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
            var docs = OpenDocuments();
            if (docs.Values.FirstOrDefault(d => string.Equals(System.IO.Path.GetFileNameWithoutExtension(d.GetPathName()), topDocument, StringComparison.OrdinalIgnoreCase)) is not { } top)
                return result;
            var kit = Components(top, topLevelOnly: true).FirstOrDefault(c => ComponentSwitch.IsInstanceOf(c.Name, MouldingKit.Component)).Component;
            if (kit is null) return result;
            double[] identity = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0];
            double[] Placement(Component2 c) => (object?)c.Transform2?.ArrayData as double[] is { Length: >= 13 } t ? t : identity;
            ModelDoc2? DocOf(Component2 c)
            {
                if (c.GetModelDoc2() is ModelDoc2 loaded) return loaded;
                // только файл в папке проекта: у погашенной основы сохранённый путь может вести в другую копию модели
                string path = InProject(c.GetPathName() ?? "", System.IO.Path.GetDirectoryName(top.GetPathName() ?? "") ?? "") ?? "";
                if (path.Length == 0) return null;
                if (app.GetOpenDocumentByName(path) is ModelDoc2 open) return open;
                int type = path.EndsWith(".SLDASM", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
                int errors = 0, warnings = 0;
                app.DocumentVisible(false, type);
                try { return app.OpenDoc6(path, type, 1, "", ref errors, ref warnings) as ModelDoc2; }   // 1 = без диалогов
                finally { app.DocumentVisible(true, type); }
            }
            if (DocOf(kit) is not ModelDoc2 kitDoc) return result;
            var kitPlacement = Placement(kit);
            foreach (var b in new[] { MouldingBase.Strip, MouldingBase.Brus })
            {
                try
                {
                    var (assembly, partName) = MouldingKit.PicturePart(b);
                    var sub = Components(kitDoc, topLevelOnly: true).FirstOrDefault(c => PartName.Same(System.IO.Path.GetFileName(c.Component.GetPathName() ?? ""), assembly)).Component;
                    if (sub is null || DocOf(sub) is not ModelDoc2 subDoc) continue;
                    var part = Components(subDoc, topLevelOnly: true).FirstOrDefault(c => ComponentSwitch.IsInstanceOf(c.Name, partName)).Component;
                    if (part is null || DocOf(part) is not ModelDoc2 partDoc) continue;
                    if ((object)((PartDoc)partDoc).GetTessTriangles(true) is not float[] { Length: >= 9 } raw) continue;
                    var placement = ModelFitter.ComposeSwTransform(ModelFitter.ComposeSwTransform(Placement(part), Placement(sub)), kitPlacement);
                    var points = new List<Point3D>(raw.Length / 3);
                    for (int i = 0; i + 2 < raw.Length; i += 3)
                        points.Add(ModelFitter.ApplySwTransform(placement, new Point3D(raw[i], raw[i + 1], raw[i + 2])));
                    var color = ColorOf((object)part.MaterialPropertyValues) ?? ColorOf((object)partDoc.MaterialPropertyValues);
                    result[b] = (points, color?.Item1 ?? Color.FromRgb(0xB8, 0xBC, 0xC2));
                }
                catch (COMException) { }   // одна основа не прочиталась — у её карточки останется значок
            }
            return result;
        });

    /// <summary>Сетки детали во всех её конфигурациях (порог 43 / 33 / 23 — в модели сцены только выбранный), в осях верхней
    /// сборки, м. Из кэша на диске (сетки в осях детали; ключ — время записи и размер файла), пока файл тот же; иначе
    /// конфигурации детали по очереди становятся активными и возвращаются как были. SolidWorks после этого считает деталь
    /// изменённой — сохранённая до чтения сохраняется снова (файл проекта), и кэш пишется уже с новым временем файла;
    /// деталь с несохранёнными правками пользователя не сохраняется и не кэшируется.</summary>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<Point3D>>> ReadConfigurationMeshesAsync(string topDocument, string component) =>
        Run<IReadOnlyDictionary<string, IReadOnlyList<Point3D>>>(() =>
        {
            var result = new Dictionary<string, IReadOnlyList<Point3D>>(StringComparer.Ordinal);
            var docs = OpenDocuments();
            if (docs.Values.FirstOrDefault(d => string.Equals(System.IO.Path.GetFileNameWithoutExtension(d.GetPathName()), topDocument, StringComparison.OrdinalIgnoreCase)) is not { } top)
                return result;
            var comp = Components(top, topLevelOnly: false)
                .FirstOrDefault(c => ComponentSwitch.IsInstanceOf(c.Name.Split('/')[^1], component) && !c.Component.IsSuppressed()).Component;
            if (comp?.GetModelDoc2() is not ModelDoc2 part) return result;
            var transform = (object?)comp.Transform2?.ArrayData as double[];
            IReadOnlyList<Point3D> Placed(float[] raw)
            {
                var points = new List<Point3D>(raw.Length / 3);
                for (int i = 0; i + 2 < raw.Length; i += 3)
                {
                    var p = new Point3D(raw[i], raw[i + 1], raw[i + 2]);
                    points.Add(transform is { Length: >= 13 } ? ModelFitter.ApplySwTransform(transform, p) : p);
                }
                return points;
            }
            string path = part.GetPathName() ?? "";
            bool clean = !part.GetSaveFlag();
            if (clean && ReadShapeCache(path) is { } cached)
            {
                foreach (var (name, raw) in cached) result[name] = Placed(raw);
                return result;
            }
            var raws = new Dictionary<string, float[]>(StringComparer.Ordinal);
            var manager = part.ConfigurationManager;
            string active = manager?.ActiveConfiguration?.Name ?? "";
            var names = (object)part.GetConfigurationNames() as string[] ?? Array.Empty<string>();
            try
            {
                foreach (var name in names)
                {
                    // активная — та, что сейчас (цикл уже переключал), а не была до чтения: иначе выбранный порог читался прежним
                    string now = manager?.ActiveConfiguration?.Name ?? "";
                    if (name != now && !part.ShowConfiguration2(name)) continue;
                    // без полной перестройки тесселяция бывает ещё прежней конфигурации (порог 33 отдавался высотой 43)
                    part.ForceRebuild3(false);
                    if ((object)((PartDoc)part).GetTessTriangles(true) is not float[] { Length: >= 9 } raw) continue;
                    raws[name] = raw;
                    result[name] = Placed(raw);
                }
            }
            finally
            {
                if (active.Length > 0) part.ShowConfiguration2(active);
            }
            // была сохранённой — переключение конфигураций пометило её изменённой: сохранить (файл проекта) и запомнить
            if (clean && path.Length > 0 && part.GetSaveFlag())
            {
                int errors = 0, warnings = 0;
                if (part.Save3(1, ref errors, ref warnings)) WriteShapeCache(path, raws);   // 1 = без диалогов
            }
            else if (clean) WriteShapeCache(path, raws);
            return result;
        });

    private static readonly string ShapeCacheDir = System.IO.Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "config-shapes");

    private static string ShapeCacheFile(string path)
    {
        var info = new System.IO.FileInfo(path);
        string key = $"{path.ToUpperInvariant()}|{info.LastWriteTimeUtc.Ticks}|{info.Length}";
        return System.IO.Path.Combine(ShapeCacheDir, Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key))) + ".bin");
    }

    private static Dictionary<string, float[]>? ReadShapeCache(string path)
    {
        try
        {
            if (path.Length == 0 || !System.IO.File.Exists(path) || ShapeCacheFile(path) is not { } file || !System.IO.File.Exists(file)) return null;
            using var r = new System.IO.BinaryReader(System.IO.File.OpenRead(file));
            int n = r.ReadInt32();
            var shapes = new Dictionary<string, float[]>(StringComparer.Ordinal);
            for (int k = 0; k < n; k++)
            {
                string name = r.ReadString();
                var raw = new float[r.ReadInt32()];
                for (int i = 0; i < raw.Length; i++) raw[i] = r.ReadSingle();
                shapes[name] = raw;
            }
            return shapes.Count > 0 ? shapes : null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.EndOfStreamException) { return null; }
    }

    private static void WriteShapeCache(string path, Dictionary<string, float[]> shapes)
    {
        if (path.Length == 0 || shapes.Count == 0) return;
        try
        {
            System.IO.Directory.CreateDirectory(ShapeCacheDir);
            using var w = new System.IO.BinaryWriter(System.IO.File.Create(ShapeCacheFile(path)));
            w.Write(shapes.Count);
            foreach (var (name, raw) in shapes)
            {
                w.Write(name);
                w.Write(raw.Length);
                foreach (var f in raw) w.Write(f);
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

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

    private static void AddBodies(List<RawMesh> meshes, string name, IEnumerable<Body2> bodies, double[]? transform, (Color Color, double Opacity)? color,
        HashSet<TriKey>? bare = null)
    {
        var (c, opacity) = color ?? (Color.FromRgb(0xB8, 0xBC, 0xBA), 1);
        foreach (var body in bodies)
        {
            // у тела нет своей тесселяции целиком — по граням (Face2.GetTessTriangles)
            var points = new List<Point3D>();
            var flags = bare is null ? null : new List<bool>();
            bool oriented = true, mirror = Orientation.Mirrors(transform);
            foreach (var face in ((object)body.GetFaces() as object[] ?? Array.Empty<object>()).Cast<Face2>())
            {
                if ((object)face.GetTessTriangles(true) is not float[] { Length: >= 9 } raw) continue;
                var norms = (object)face.GetTessNorms() as float[];
                bool faceOriented = Orientation.Applies(raw, norms);
                oriented &= faceOriented;
                for (int i = 0; i + 8 < raw.Length; i += 9)
                {
                    bool swap = faceOriented && (Orientation.Against(raw, norms!, i) != mirror);
                    foreach (int v in swap ? new[] { 0, 6, 3 } : new[] { 0, 3, 6 })
                    {
                        var p = new Point3D(raw[i + v], raw[i + v + 1], raw[i + v + 2]);
                        points.Add(transform is { Length: >= 13 } ? ModelFitter.ApplySwTransform(transform, p) : p);
                    }
                }
                if (flags is not null)
                    for (int i = 0; i + 8 < raw.Length; i += 9) flags.Add(bare!.Contains(TriKey.Of(raw, i)));
            }
            if (points.Count >= 3) meshes.Add(new RawMesh(name, points, c, opacity, flags, oriented));
        }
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

    /// <summary>MaterialPropertyValues: [R, G, B, ambient, diffuse, specular, shininess, transparency, emission], значения 0..1; −1 — не задано.</summary>
    private static (Color, double)? ColorOf(object? values)
    {
        if (values is not double[] { Length: >= 8 } v || v[0] < 0) return null;
        static byte B(double x) => (byte)Math.Round(Math.Clamp(x, 0, 1) * 255);
        return (Color.FromRgb(B(v[0]), B(v[1]), B(v[2])), Math.Clamp(1 - v[7], 0.15, 1));
    }

    /// <summary>Сохраняет копию активного документа; формат определяется расширением (.SLDASM, .step, .x_t, .stl).
    /// Возвращает код ошибки swFileSaveError_e (0 — успех).</summary>
    public Task<int> SaveCopyAsync(string path) => Run(() =>
    {
        var doc = ActiveDocument();
        const int currentVersion = 0;   // swSaveAsCurrentVersion
        const int copyOption = 2;       // swSaveAsOptions_Copy
        return Convert.ToInt32(Call(doc, "SaveAs3", path, currentVersion, copyOption) ?? -1, CultureInfo.InvariantCulture);
    });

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
            return await Task.Run(action).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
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
