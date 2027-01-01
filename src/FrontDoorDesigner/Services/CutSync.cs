using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using FrontDoorDesigner.Model;
using SolidWorks.Interop.sldworks;

namespace FrontDoorDesigner.Services;

/// <summary>Итог синхронизации вырезов: что убрано и вставлено («деталь: вырез»), что не получилось, время по этапам;
/// Configuration — для какого типа двери (активная конфигурация верхней сборки) это сделано.</summary>
public sealed record CutSyncResult(IReadOnlyList<string> Removed, IReadOnlyList<string> Inserted, IReadOnlyList<string> Problems, TimeSpan Elapsed, string Timing, string Configuration = "")
{
    public bool Changed => Removed.Count + Inserted.Count > 0;
}

/// <summary>Вырезы под установленную фурнитуру: в деталях двери остаются только библиотечные вырезы того, что сейчас стоит
/// (решение 24–25.12.2026). Правила — в свойствах образцов «Бібліотека отворів» (<see cref="CutSample"/>); здесь только
/// исполнение: прочитать образцы, сравнить с деревом деталей показанной двери, убрать лишнее, вставить недостающее.
/// Файлы не сохраняются. Вызывать в потоке, где живёт COM.</summary>
public sealed class CutSync
{
    public const string LibraryFolder = "Бібліотека отворів";
    private static readonly string[] NumberSketches = { "Керування замками", "Керування накладками", "Керування лиштвою" };
    // Обшивка 3 ПК одна на двери 3 ПК 100 и 120, и вести её номера уравнением «Дизайнера» SolidWorks не даёт (31.12.2026).
    // Номера замков и накладки она берёт перед сравнением у внутренней накладки МДФ — туда они доходят уравнениями.
    // Так же получают номера замков замковые стойки 3 ПК (01.01.2027).
    private static readonly string[] FollowingParts = { "Полотно-3-ПК.SLDPRT", "Стійка-замкова-3-ПК-100-мм.SLDPRT", "Стійка-замкова-3-ПК-120-мм.SLDPRT" };
    private const string NumberSource = "Внутрішня.SLDPRT";
    private static readonly string[] FollowedNumbers = { "Осн", "Доп", "Накладка" };
    // swDocPART = 1; swOpenDocOptions: 1 — без вопросов, 2 — только чтение; swFmLibraryFeature = 69
    private const int PartDocument = 1, SilentReadOnly = 3, LibraryFeatureId = 69;
    // swMoveRollbackBarToBeforeFeature = 3, …AfterFeature = 4, …ToEnd = 1; уравнение на все конфигурации = 2; удалить с поглощёнными и потомками = 3
    // проход меняет вырезы, следующий доделывает опоздавшее или вставляет вместо испорченного, последний убеждается, что менять нечего
    private const int Passes = 4;
    // swRebuildOnActivation: 1 — не перестраивать при переходе в окно
    private const int ActivateWithoutRebuild = 1;
    private const int RollbackBefore = 3, RollbackAfter = 4, RollbackToEnd = 1, AllConfigurations = 2, SpecifiedConfigurations = 3, Unsuppress = 1, DeleteAbsorbedAndChildren = 3;
    // swComponentSuppressed = 0 (облегчённый компонент — 1 и 4 — установлен)
    private const int SuppressedComponent = 0;

    private readonly SldWorks _app;
    // свойства образцов читаются через SolidWorks около секунды на файл — поэтому один раз, пока файл не менялся;
    // хранятся и на диске: первая команда после запуска тоже не ждёт
    private sealed record Known(DateTime Time, long Length, Dictionary<string, string> Properties);
    private static readonly string CacheFile = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "cut-samples.json");
    private static Dictionary<string, Known>? _known;

    public CutSync(SldWorks app) => _app = app;

    private static IEnumerable<T> List<T>(object? array) => (array as Array)?.OfType<T>() ?? Enumerable.Empty<T>();

    private static List<Feature> Tree(ModelDoc2 doc)
    {
        var list = new List<Feature>();
        for (var f = doc.FirstFeature() as Feature; f is not null; f = f.GetNextFeature() as Feature) list.Add(f);
        return list;
    }

    /// <summary>Образцы библиотеки рядом с верхней сборкой; файлы без правил пропускаются, непрочитанные — в problems.</summary>
    public IReadOnlyList<CutSample> ReadLibrary(string root, List<string>? problems = null)
    {
        string folder = Path.Combine(root, LibraryFolder);
        if (!Directory.Exists(folder)) return Array.Empty<CutSample>();
        _known ??= LoadCache();
        bool fresh = false;
        var result = new List<CutSample>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.SLDLFP", SearchOption.AllDirectories))
        {
            if (file.Name.StartsWith("~$", StringComparison.Ordinal)) continue;
            if (!_known.TryGetValue(file.FullName, out var known) || known.Time != file.LastWriteTimeUtc || known.Length != file.Length)
            {
                // не открылся — не запоминать: иначе образец молча выпал бы из всех следующих сверок
                if (Properties(file.FullName) is not { } read) { problems?.Add($"образец не прочитан: {file.Name}"); continue; }
                _known[file.FullName] = known = new Known(file.LastWriteTimeUtc, file.Length, read);
                fresh = true;
            }
            result.AddRange(CutSample.AllFrom(file.FullName, known.Properties));
        }
        if (fresh) SaveCache(_known);
        return result;
    }

    private static Dictionary<string, Known> LoadCache()
    {
        try
        {
            if (File.Exists(CacheFile) && JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllText(CacheFile)) is { } read)
                return new Dictionary<string, Known>(read, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }   // кэш — только ускорение
        return new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);
    }

    private static void SaveCache(Dictionary<string, Known> known)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
            File.WriteAllText(CacheFile, JsonSerializer.Serialize(known));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Свойства файла образца; null — файл не открылся.</summary>
    private Dictionary<string, string>? Properties(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        bool wasOpen = List<ModelDoc2>((object)_app.GetDocuments()).Any(d => string.Equals(d.GetPathName(), path, StringComparison.OrdinalIgnoreCase));
        int errors = 0, warnings = 0;
        _app.DocumentVisible(false, PartDocument);   // образец читается без окна
        try
        {
            if (_app.OpenDoc6(path, PartDocument, SilentReadOnly, "", ref errors, ref warnings) is not ModelDoc2 doc) return null;
            CustomPropertyManager manager = doc.Extension.CustomPropertyManager[""];
            foreach (var name in List<string>((object)manager.GetNames()))
            {
                manager.Get6(name, false, out string value, out string _, out bool _, out bool _);
                values[name] = value ?? "";
            }
            if (!wasOpen) _app.CloseDoc(doc.GetTitle());
        }
        finally { _app.DocumentVisible(true, PartDocument); }
        return values;
    }

    /// <summary>Привести вырезы деталей показанной двери к установленной фурнитуре.</summary>
    public CutSyncResult Run(ModelDoc2 top)
    {
        var clock = Stopwatch.StartNew();
        double last = 0;
        var laps = new List<string>();
        void Lap(string name) { double now = clock.Elapsed.TotalSeconds; if (now - last >= 0.05) laps.Add($"{name} {now - last:0.0}"); last = now; }
        var removed = new List<string>();
        var inserted = new List<string>();
        var problems = new List<string>();
        string topPath = top.GetPathName() ?? "";
        string configuration = (top.GetActiveConfiguration() as Configuration)?.Name ?? "";
        CutSyncResult Result() => new(removed, inserted, problems.Distinct().ToList(), clock.Elapsed, string.Join(", ", laps), configuration);
        var samples = ReadLibrary(Path.GetDirectoryName(topPath) ?? "", problems);
        Lap("библиотека");
        if (samples.Count == 0) problems.Add($"рядом с «{Path.GetFileName(topPath)}» нет образцов в папке «{LibraryFolder}»");
        if (problems.Count > 0) return Result();   // по неполной библиотеке можно убрать нужный вырез

        // имя — у всех компонентов, остальное — только у подходящих: каждый вопрос к SolidWorks стоит около 10 мс
        var components = List<Component2>((object)((AssemblyDoc)top).GetComponents(false)).Select(c => (Component: c, Name: c.Name2 ?? "")).ToList();
        // «Комплект-…-1@Внутр. откр.» — компонент включён и показывает эту конфигурацию (чашка накладки стоит с одной стороны двери)
        bool Installed(string wanted)
        {
            int at = wanted.LastIndexOf('@');
            string name = at > 0 ? wanted[..at].Trim() : wanted, shows = at > 0 ? wanted[(at + 1)..].Trim() : "";
            return components.Any(c => CutCondition.SameComponent(name, c.Name) && c.Component.GetSuppression2() != SuppressedComponent
                                    && (shows.Length == 0 || string.Equals(c.Component.ReferencedConfiguration, shows, StringComparison.OrdinalIgnoreCase)));
        }
        var shown = new Dictionary<string, Component2?>(StringComparer.OrdinalIgnoreCase);
        Component2? Shown(string file)
        {
            if (!shown.TryGetValue(file, out var found)) shown[file] = found = Find(file);
            return found;
        }
        Component2? Find(string file)
        {
            bool Is(Component2 c) => string.Equals(Path.GetFileName(c.GetPathName() ?? ""), file, StringComparison.OrdinalIgnoreCase) && c.GetSuppression2() != SuppressedComponent;
            string title = Path.GetFileNameWithoutExtension(file);
            var named = components.Where(c => CutCondition.SameComponent(title, c.Name[(c.Name.LastIndexOf('/') + 1)..])).ToList();
            return named.Select(c => c.Component).FirstOrDefault(Is) ?? (named.Count > 0 ? null : components.Select(c => c.Component).FirstOrDefault(Is));
        }
        Lap("дерево");

        // Номера замка и накладки доходят до деталей уравнениями «Дизайнера», накладка — на перестроение позже замка
        // (25.12.2026: после смены типа вырез под S.A.P. 206 вставлялся только со второго раза). Поэтому дверь перестраивается
        // до сравнения, а после правок сравнение повторяется.
        var trees = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);   // имена элементов деталей: перечитывать только изменённые
        for (int pass = 0; pass < Passes; pass++)
        {
            top.EditRebuild3();
            Lap("перестроение двери");
            foreach (string file in FollowingParts)
                if (Shown(file) is { } follower && Shown(NumberSource) is { } source) Follow(follower, source, Path.GetFileNameWithoutExtension(file), problems);
            bool changed = false;
            foreach (var group in samples.GroupBy(s => s.Part, StringComparer.OrdinalIgnoreCase))
            {
                // детали нет в показанной двери (другой тип) — её вырезы не нужны и не трогаются
                if (Shown(group.Key) is not { } component) continue;
                string title = Path.GetFileNameWithoutExtension(group.Key);
                if ((object)component.GetModelDoc2() is not ModelDoc2 part) { problems.Add($"{title}: деталь не загружена"); continue; }
                double? Number(string key) => NumberOf(part, key)?.SystemValue * 1000;
                bool first = !trees.TryGetValue(group.Key, out var names);
                if (names is null) trees[group.Key] = names = List<Feature>((object)part.FeatureManager.GetFeatures(true)).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
                var plan = CutPlan.For(group, names, Number, Installed, first ? Sound(part) : null);
                Lap("сравнение");
                if (plan.IsEmpty) continue;
                if (part.IsOpenedReadOnly()) { problems.Add($"{title}: открыта только для чтения, вырезы не изменены"); continue; }
                changed = true;
                Quietly(part, () => Apply(part, plan, title, removed, inserted, problems, Lap));
                trees.Remove(group.Key);
            }
            if (!changed) break;
            int error = 0;
            _app.ActivateDoc3(topPath, false, ActivateWithoutRebuild, ref error);   // перестроение — в начале следующего прохода
            Lap("окно сборки");
            if (problems.Count == 0) continue;
            top.EditRebuild3();   // не получилось — повтор того же не поможет, только перестроить дверь
            Lap("перестроение двери");
            break;
        }
        return Result();
    }

    private static Dimension? NumberOf(ModelDoc2 part, string key) =>
        NumberSketches.Select(sketch => (object)part.Parameter($"{key}@{sketch}") as Dimension).FirstOrDefault(d => d is not null);

    /// <summary>Переписать в деталь 3 ПК номера, которые уже дошли до накладки МДФ. Вырезы от них зависят только через правила образцов.</summary>
    private static void Follow(Component2 follower, Component2 source, string title, List<string> problems)
    {
        if ((object)follower.GetModelDoc2() is not ModelDoc2 to || (object)source.GetModelDoc2() is not ModelDoc2 from) return;   // незагруженную деталь назовёт сравнение
        foreach (string key in FollowedNumbers)
        {
            if (NumberOf(from, key) is not { } wanted || NumberOf(to, key) is not { } own || Math.Abs(wanted.SystemValue - own.SystemValue) < 1e-7) continue;
            own.SetSystemValue3(wanted.SystemValue, AllConfigurations, null);
            if (Math.Abs(wanted.SystemValue - own.SystemValue) >= 1e-7) problems.Add($"{title}: номер «{key}» не записан");
        }
    }

    /// <summary>Цела ли вставка: элемент без ошибки и все её формулы на месте и такие же, как сейчас в образце. Прерванная команда могла
    /// оставить вырез без формул — на случайном месте; а в самом образце размер могли поправить (25.12.2026).</summary>
    private static Func<CutSample, bool> Sound(ModelDoc2 part)
    {
        HashSet<string>? formulas = null;
        List<Feature>? tree = null;
        return sample =>
        {
            tree ??= List<Feature>((object)part.FeatureManager.GetFeatures(true)).Where(f => f.GetTypeName2() == "LibraryFeature").ToList();
            if (tree.Where(f => sample.Owns(f.Name)).Any(f => f.GetErrorCode2(out bool _) != 0)) return false;
            if (formulas is null)
            {
                var equations = part.GetEquationMgr();
                formulas = Enumerable.Range(0, equations.GetCount()).Select(i => CutSample.Compact(equations.Equation[i] ?? "")).ToHashSet(StringComparer.Ordinal);
            }
            return sample.Formulas.All(f => formulas.Contains(CutSample.Compact(f)));
        };
    }

    /// <summary>Без перерисовки окна и дерева и с признаком «идёт команда»: серия вызовов извне проходит заметно быстрее.</summary>
    private void Quietly(ModelDoc2 part, Action work)
    {
        int error = 0;
        _app.ActivateDoc3(part.GetPathName(), false, ActivateWithoutRebuild, ref error);
        var view = part.ActiveView as ModelView;
        bool command = _app.CommandInProgress;
        try
        {
            _app.CommandInProgress = true;
            if (view is not null) view.EnableGraphicsUpdate = false;
            part.FeatureManager.EnableFeatureTree = false;
            work();
        }
        finally
        {
            part.FeatureManager.EnableFeatureTree = true;
            if (view is not null) view.EnableGraphicsUpdate = true;
            _app.CommandInProgress = command;
        }
    }

    /// <summary>Добавить формулы вставки; false — какую-то SolidWorks не принял.</summary>
    private static bool AddFormulas(EquationMgr equations, CutSample sample, string title, List<string> problems)
    {
        foreach (var equation in sample.Formulas)
        {
            int count = equations.GetCount();
            equations.Add3(-1, equation, false, AllConfigurations, null);
            // сразу после создания элемента SolidWorks иногда отвечает отказом — следующая попытка, в конец списка, проходит; когда
            // памяти мало, он занят дольше (01.01.2027: замок 12.11 остался без выреза после двух отказов подряд) — ждём до 1,5 с
            foreach (int pause in new[] { 0, 100, 200, 400, 800 })
            {
                if (equations.GetCount() > count) break;
                if (pause > 0) System.Threading.Thread.Sleep(pause);
                equations.Add3(count, equation, false, AllConfigurations, null);
            }
            if (equations.GetCount() > count) continue;
            problems.Add($"{title}: «{sample.Name}» — не принята формула {equation}");
            return false;
        }
        return true;
    }

    /// <summary>Откатить дерево так, чтобы вставки места place остались действующими, а всё ниже них — откаченным.</summary>
    private static bool RollBelow(ModelDoc2 part, string place)
    {
        var tree = Tree(part);
        int at = tree.FindIndex(f => f.Name == place);
        if (at < 0) return false;
        int next = at + 1;
        while (next < tree.Count && tree[next].GetTypeName2() == "LibraryFeature") next++;
        return next == at + 1 || next >= tree.Count
            ? part.FeatureManager.EditRollback(RollbackAfter, place)
            : part.FeatureManager.EditRollback(RollbackBefore, tree[next].Name);
    }

    private static void Remove(ModelDoc2 part, EquationMgr equations, List<CutSample> samples, string title, List<string> removed, List<string> problems)
    {
        var names = Delete(part, equations, samples);
        foreach (var s in samples)
            if (names.Any(s.Owns)) problems.Add($"{title}: «{s.Name}» не удалён"); else removed.Add($"{title}: {s.Name}");
    }

    /// <summary>Удалить вставки образцов вместе с формулами; возвращает имена оставшихся элементов дерева.</summary>
    private static List<string> Delete(ModelDoc2 part, EquationMgr equations, List<CutSample> samples)
    {
        var targets = samples.SelectMany(s => s.Targets).ToHashSet(StringComparer.Ordinal);
        for (int i = equations.GetCount() - 1; i >= 0; i--)
            if (targets.Contains(CutSample.LeftSide(equations.Equation[i] ?? ""))) equations.Delete(i);
        part.ClearSelection2(true);
        foreach (var f in Tree(part).Where(f => samples.Any(s => s.Owns(f.Name)))) f.Select2(true, 0);
        part.Extension.DeleteSelection2(DeleteAbsorbedAndChildren);
        return Tree(part).Select(f => f.Name).ToList();
    }

    internal void Apply(ModelDoc2 part, CutPlan plan, string title, List<string> removed, List<string> inserted, List<string> problems, Action<string> lap)
    {
        lap("окно детали");
        var equations = part.GetEquationMgr();
        var done = new List<CutSample>();
        // Вырезы одного места дерева меняются за один откат, пока всё, что ниже (гибы), откачено: деталь перестраивается
        // один раз — при возврате в конец.
        foreach (string place in plan.Remove.Concat(plan.Insert).Select(s => s.After).Distinct(StringComparer.Ordinal))
        {
            var remove = plan.Remove.Where(s => s.After == place).ToList();
            var insert = plan.Insert.Where(s => s.After == place).ToList();
            bool rolled = place.Length > 0;
            if (rolled && !RollBelow(part, place))
            {
                problems.Add($"{title}: нет элемента «{place}», вырезы не изменены: {string.Join(", ", remove.Concat(insert).Select(s => s.Name))}");
                continue;
            }
            lap("откат");
            try
            {
                // Сначала вставка, потом удаление: после удаления SolidWorks сам возвращает дерево в конец, и следующий
                // вырез встал бы на уже согнутую деталь (25.12.2026). Старый и новый вырезы в эту минуту есть оба.
                var placed = new List<CutSample>();
                var broken = new List<CutSample>();   // вставились не до конца — убрать, чтобы не остались на случайном месте
                foreach (var sample in insert)
                {
                    string? why;
                    try { why = Insert(part, sample); }
                    catch (COMException ex) { why = ex.Message; }
                    if (why is null) { placed.Add(sample); continue; }
                    problems.Add($"{title}: «{sample.Name}» не вставлен — {why}");
                    broken.Add(sample);
                }
                if (insert.Count > 0) lap("вставка");
                foreach (var sample in placed)   // управляющие эскизы стоят в начале дерева — формулы считаются сразу
                    if (AddFormulas(equations, sample, title, problems)) done.Add(sample); else broken.Add(sample);
                if (placed.Count > 0) equations.EvaluateAll();
                if (broken.Count > 0) Delete(part, equations, broken);
                if (remove.Count > 0) Remove(part, equations, remove, title, removed, problems);
                lap("формулы и удаление");
            }
            finally { if (rolled) part.FeatureManager.EditRollback(RollbackToEnd, ""); }
            lap("возврат дерева");
        }
        part.EditRebuild3();
        lap("перестроение детали");

        var tree = Tree(part);
        foreach (var s in done)
        {
            var own = tree.FirstOrDefault(f => s.Owns(f.Name));
            if (own is null) problems.Add($"{title}: «{s.Name}» пропал после вставки");
            else if (own.GetErrorCode2(out bool _) != 0) problems.Add($"{title}: «{s.Name}» с ошибкой");
            else inserted.Add($"{title}: {s.Name}");
        }
    }

    /// <summary>Вставить один образец; null — получилось, иначе — почему нет.</summary>
    private static string? Insert(ModelDoc2 part, CutSample sample)
    {
        var tree = Tree(part);
        var planes = tree.Where(f => f.GetTypeName2() == "RefPlane").ToList();
        var references = sample.References.Select(name => planes.FirstOrDefault(p => CutSample.SamePlane(name, p.Name))).ToList();
        if (references.Count == 0 || references.Any(r => r is null)) return $"нет плоскостей «{string.Join("; ", sample.References)}»";
        if ((object)part.FeatureManager.CreateDefinition(LibraryFeatureId) is not LibraryFeatureData data) return "SolidWorks не создал описание вставки";
        if (!data.Initialize(sample.Path)) return "образец не читается";
        data.LinkToLibraryPart = true;
        part.ClearSelection2(true);
        var plane = planes.FirstOrDefault(p => CutSample.SamePlane(sample.Placement, p.Name));
        bool onPlane = plane is not null;
        if (plane is not null) plane.Select2(false, 0);
        else if (LargestFace(part, sample.Placement) is { } face) ((Entity)face).Select4(false, null);
        else return $"не найдена «{sample.Placement}»";
        // Вставке на плоскость хватает привязок, заданных заранее: отдельная правка готовой вставки перестраивает всю деталь
        // (около 10 с на вырез). На грани так нельзя: опора терялась при следующем перестроении двери (эскиз с кодом 51).
        var links = references.Select(r => new DispatchWrapper(r)).ToArray();
        data.SetReferences(links);
        if ((object)part.FeatureManager.CreateFeature(data) is not Feature feature) return "SolidWorks отказал во вставке";
        if (onPlane && !HasLostSketch(feature)) { ShowEverywhere(part, feature); return null; }
        var definition = (LibraryFeatureData)feature.GetDefinition();
        definition.AccessSelections(part, null);
        definition.SetReferences(links);
        if (!feature.ModifyDefinition(definition, part, null)) return "привязки не приняты";
        ShowEverywhere(part, feature);
        return null;
    }

    /// <summary>Включить вставку во всех конфигурациях детали: SolidWorks вставляет её при одной активной, а в других может
    /// оставить погашенной (25.12.2026: в замковой стойке — в одной из семи), тогда у другого типа двери выреза не будет.</summary>
    private static void ShowEverywhere(ModelDoc2 part, Feature library)
    {
        var configurations = List<string>((object)part.GetConfigurationNames()).ToArray();
        void Show(Feature f)
        {
            if (List<bool>((object)f.IsSuppressed2(SpecifiedConfigurations, configurations)).Any(off => off)) f.SetSuppression2(Unsuppress, AllConfigurations, null);
        }
        Show(library);
        for (var f = library.GetFirstSubFeature() as Feature; f is not null; f = f.GetNextSubFeature() as Feature)
        {
            Show(f);
            for (var sketch = f.GetFirstSubFeature() as Feature; sketch is not null; sketch = sketch.GetNextSubFeature() as Feature) Show(sketch);
        }
    }

    /// <summary>Потерял ли опору эскиз вставки. Код самого выреза здесь не признак: пока рядом старый вырез, резать может быть нечего.</summary>
    private static bool HasLostSketch(Feature library)
    {
        for (var f = library.GetFirstSubFeature() as Feature; f is not null; f = f.GetNextSubFeature() as Feature)
            for (var sketch = f.GetFirstSubFeature() as Feature; sketch is not null; sketch = sketch.GetNextSubFeature() as Feature)
                if (sketch.GetErrorCode2(out bool _) != 0) return true;
        return false;
    }

    /// <summary>«грань +X»: наибольшая плоская грань с такой нормалью — стенка под замок (в замковой стойке так во всех конфигурациях).</summary>
    private static Face2? LargestFace(ModelDoc2 part, string placement)
    {
        var words = placement.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || words[1].Length != 2 || "XYZ".IndexOf(words[1][1]) is not (>= 0 and var axis)) return null;
        double sign = words[1][0] == '-' ? -1 : 1;
        Face2? largest = null;
        double area = 0;
        foreach (var body in List<Body2>((object)((PartDoc)part).GetBodies2(0, true)))
            foreach (var face in List<Face2>((object)body.GetFaces()))
            {
                if ((object)face.Normal is not double[] normal || Math.Abs(normal[axis] - sign) > 0.001 || !((Surface)face.GetSurface()).IsPlane()) continue;
                if (face.GetArea() is var own && own > area) (largest, area) = (face, own);
            }
        return largest;
    }
}
