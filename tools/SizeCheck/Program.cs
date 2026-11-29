// Проверка размеров всех серий: модель меняет размер по файлу «Двері.txt» так, как считает приложение (таблица типов DoorTypes).
// Для каждого размера двери файл переписывается, каждая деталь с размерами открывается только для чтения, во всех конфигурациях
// размеры сравниваются с ожидаемыми, затем сборки рам перестраиваются во всех конфигурациях — ошибок быть не должно.
// Модель не сохраняется; файл «Двері.txt» в конце возвращается как был (и при ошибке, и по Ctrl+C).
//
// Запуск (SolidWorks запущен, документов в нём не открыто):
//   dotnet run --project tools\SizeCheck                          все серии, набор размеров по умолчанию (≈ 20–30 мин)
//   dotnet run --project tools\SizeCheck -- --current             только текущие числа файла; файл не трогается (≈ 3 мин)
//   dotnet run --project tools\SizeCheck -- --sizes 960x2050,760x1900 --type "2 ПК 90 мм" --no-frames --out отчёт.txt
//   --root <папка модели>  по умолчанию — папка с «Двері.txt» выше папки программы (X:\[Solidworks])
// Код возврата: 0 — всё совпало, 1 — есть расхождения или ошибки, 2 — проверку выполнить не удалось.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using FrontDoorDesigner.Model;
using SolidWorks.Interop.sldworks;
using File = System.IO.File;
using Path = System.IO.Path;
using Directory = System.IO.Directory;
using DirectoryInfo = System.IO.DirectoryInfo;
using SearchOption = System.IO.SearchOption;

Console.OutputEncoding = Encoding.UTF8;
string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
bool current = args.Contains("--current"), noFrames = args.Contains("--no-frames");
string? outFile = Arg("--out"), typeFilter = Arg("--type");

string? root = Arg("--root") ?? FindRoot(AppContext.BaseDirectory);
if (root is null || !File.Exists(Path.Combine(root, DoorVariables.FileName)))
{
    Console.WriteLine($"Не найден файл «{DoorVariables.FileName}». Укажите папку модели: --root <папка>.");
    return 2;
}
root = Path.GetFullPath(root).TrimEnd('\\');
string varsFile = Path.Combine(root, DoorVariables.FileName);
string originalVars = File.ReadAllText(varsFile);
if (DoorVariables.Parse(originalVars) is not { } nowVars)
{
    Console.WriteLine($"В «{varsFile}» не прочитаны «{DoorVariables.Width}» и «{DoorVariables.Height}».");
    return 2;
}

var types = DoorTypes.All.Where(t => typeFilter is null || t.Configuration == typeFilter).ToList();
if (types.Count == 0) { Console.WriteLine($"Тип «{typeFilter}» не найден. Есть: {string.Join(", ", DoorTypes.All.Select(t => t.Configuration))}."); return 2; }
IReadOnlyList<(int Width, int Height)> sizes = current ? [((int)nowVars.WidthMm, (int)nowVars.HeightMm)]
    : Arg("--sizes") is { } sizesText ? SizeCheck.ParseSizes(sizesText) ?? [] : SizeCheck.DefaultSizes(types);
if (sizes.Count == 0) { Console.WriteLine("Размеры не прочитаны: пример --sizes 960x2050,760x1900"); return 2; }

var process = Process.GetProcessesByName("SLDWORKS").FirstOrDefault();
if (process is null || FromRot(process.Id) is not ISldWorks app) { Console.WriteLine("SolidWorks не запущен (или не отвечает)."); return 2; }
if (((object[]?)app.GetDocuments())?.Length > 0)
{
    Console.WriteLine("В SolidWorks открыты документы. Закройте их (с сохранением, если нужно) и повторите: проверка открывает модель сама.");
    return 2;
}

var report = new StringBuilder();
void Say(string line) { Console.WriteLine(line); report.AppendLine(line); }
bool restored = current;
void Restore()
{
    if (restored) return;
    restored = true;
    File.WriteAllText(varsFile, originalVars, new UTF8Encoding(true));
}
Console.CancelKeyPress += (_, _) => Restore();
AppDomain.CurrentDomain.ProcessExit += (_, _) => Restore();
// сторож: SolidWorks держит диалог дольше 20 с — проверка останавливается (иначе прогон висит, пока никто не нажмёт)
var watchdog = new Thread(() => Watch(process.Id, () =>
{
    Say("ОСТАНОВЛЕНО: SolidWorks держит диалог дольше 20 с. Закройте его в SolidWorks.");
    Restore();
    if (outFile is not null) File.WriteAllText(outFile, report.ToString(), new UTF8Encoding(true));
    System.Environment.Exit(2);
})) { IsBackground = true };
watchdog.Start();

Say($"Модель: {root}; файл: {varsFile} (сейчас {nowVars.WidthMm:0}×{nowVars.HeightMm:0})");
Say($"Типы: {string.Join(", ", types.Select(t => t.Configuration))}; размеры: {string.Join(", ", sizes.Select(s => $"{s.Width}×{s.Height}"))}");
int failures = 0, checkedValues = 0;
var paths = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
string? PathOf(string file)
{
    if (!paths.TryGetValue(file, out var p))
        paths[file] = p = Directory.EnumerateFiles(root, file, SearchOption.AllDirectories)
            // временные файлы SolidWorks, папки-копии («_демо-…») и папка приложения — не модель
            .Where(x => !x.Contains("\\~$") && !x.Contains("\\_") && !x.Contains("\\Front Door Designer\\")).OrderBy(x => x.Length).FirstOrDefault();
    return p;
}
var started = Stopwatch.StartNew();
try
{
    foreach (var size in sizes)
    {
        var fitting = types.Where(t => SizeCheck.Fits(t, size)).ToList();
        if (fitting.Count == 0) continue;
        Say($"=== {size.Width}×{size.Height}");
        foreach (var type in fitting)
        {
            // серия — своя у каждого типа: по ней общая лиштва выбирает правило
            if (!current) File.WriteAllText(varsFile, new DoorVariables(size.Width, size.Height, type.Name.ProfileMm).Format(), new UTF8Encoding(true));
            foreach (string component in SizeCheck.Components(type))
                CheckPart(type, component, size);
            if (!noFrames) CheckFrame(type);
            CheckKit(type, size);
            // лиштва при --current — только для серии, что стоит в файле
            if (!current || nowVars.SeriesMm == type.Name.ProfileMm) CheckArchitrave(type, size);
        }
    }
}
catch (COMException ex)
{
    Say("Проверка прервана: SolidWorks не ответил (" + ex.Message + ").");
    failures++;
}
finally
{
    Restore();
    foreach (var d in Docs()) try { app.CloseDoc(d.GetPathName()); } catch (COMException) { }
}
Say(failures == 0 ? $"ИТОГ: все {checkedValues} значений совпали с таблицей типов, сборки рам без ошибок ({started.Elapsed:mm\\:ss})"
                  : $"ИТОГ: расхождений и ошибок — {failures}, проверено значений {checkedValues} ({started.Elapsed:mm\\:ss})");
if (outFile is not null) File.WriteAllText(outFile, report.ToString(), new UTF8Encoding(true));
return failures == 0 ? 0 : 1;

void CheckPart(DoorType type, string component, (int Width, int Height) size)
{
    string file = SizeCheck.PartFile(component);
    string label = $"{type.Configuration} · {component}";
    if (PathOf(file) is not { } path) { Say($"  СБОЙ {label}: файла {file} нет в модели"); failures++; return; }
    var doc = Open(path, 1);
    if (doc is null) { Say($"  СБОЙ {label}: не открылся"); failures++; return; }
    var problems = new List<string>();
    try
    {
        var eq = (EquationMgr)doc.GetEquationMgr();
        string linked = eq.LinkToFile ? eq.FilePath ?? "" : "";
        if (linked.Length == 0) problems.Add("уравнения не связаны с файлом");
        else if (!string.Equals(Path.GetFullPath(linked), varsFile, StringComparison.OrdinalIgnoreCase)) problems.Add($"связан с другим файлом: {linked}");
        // ручной порядок решения уравнений даёт предупреждение на папке «Рівняння» (порог 100, 29.11.2026) — ошибки перестройки его не видят
        if (!eq.AutomaticSolveOrder) problems.Add("выключен автоматический порядок решения уравнений");
        var driven = Enumerable.Range(0, eq.GetCount()).Where(i => !eq.get_GlobalVariable(i))
            .Select(i => DoorVariables.LeftSide(eq.get_Equation(i) ?? "")).OfType<string>().ToHashSet(StringComparer.Ordinal);
        eq.UpdateValuesFromExternalEquationFile();
        foreach (string cfg in SizeCheck.ConfigurationsToCheck(type, (string[])doc.GetConfigurationNames()))
        {
            if (((Configuration)doc.GetActiveConfiguration()).Name != cfg) doc.ShowConfiguration2(cfg);
            doc.ForceRebuild3(false);
            foreach (var want in SizeCheck.Expected(type, size.Width, size.Height, component, cfg))
            {
                if (!driven.Contains(want.Dimension))
                {
                    if (want.Required) problems.Add($"{want.Dimension}: не под уравнением");
                    continue;
                }
                if (doc.Parameter(want.Dimension) is not Dimension dim) { problems.Add($"{want.Dimension}: размера нет"); continue; }
                double got = Math.Round(dim.SystemValue * 1000, 3);
                checkedValues++;
                if (Math.Abs(got - want.Mm) >= 0.01) problems.Add($"[{cfg}] {want.Dimension} = {Mm(got)}, по таблице {Mm(want.Mm)}");
            }
            if (Errors(doc) is { Length: > 0 } errors) problems.Add($"[{cfg}] ошибки перестройки: {errors}");
            if (EquationWarning(doc)) problems.Add($"[{cfg}] предупреждение на уравнениях");
        }
    }
    finally { app.CloseDoc(path); }
    problems = problems.Distinct().ToList();
    if (problems.Count > 0) { failures++; Say($"  СБОЙ {label}: {string.Join("; ", problems)}"); }
    else Say($"  OK   {label}");
}

// лиштва (общая для 63 и 100, правило — по «Серія» из файла): длины в каждом виде, сечение во всех конфигурациях
void CheckArchitrave(DoorType type, (int Width, int Height) size)
{
    var plan = SizeCheck.Architrave(type, size.Width, size.Height);
    foreach (var part in plan.GroupBy(d => d.Component))
    {
        string label = $"{type.Configuration} · лиштва · {part.Key}";
        if (PathOf(SizeCheck.PartFile(part.Key)) is not { } path) { Say($"  СБОЙ {label}: файла нет в модели"); failures++; continue; }
        var doc = Open(path, 1);
        if (doc is null) { Say($"  СБОЙ {label}: не открылся"); failures++; continue; }
        var problems = new List<string>();
        try
        {
            var eq = (EquationMgr)doc.GetEquationMgr();
            if (!eq.LinkToFile || !string.Equals(Path.GetFullPath(eq.FilePath ?? ""), varsFile, StringComparison.OrdinalIgnoreCase))
                problems.Add("уравнения не связаны с файлом переменных");
            if (!eq.AutomaticSolveOrder) problems.Add("выключен автоматический порядок решения уравнений");
            eq.UpdateValuesFromExternalEquationFile();
            var styles = part.Where(d => d.Configuration is not null).Select(d => d.Configuration!).Distinct().ToList();
            foreach (string cfg in styles)
            {
                if (((Configuration)doc.GetActiveConfiguration()).Name != cfg && !doc.ShowConfiguration2(cfg)) { problems.Add($"нет вида «{cfg}»"); continue; }
                doc.ForceRebuild3(false);
                foreach (var want in part.Where(d => d.Configuration is null || d.Configuration == cfg))
                {
                    if (doc.Parameter(want.Dimension) is not Dimension dim) { problems.Add($"{want.Dimension}: размера нет"); continue; }
                    double got = Math.Round(dim.SystemValue * 1000, 3);
                    checkedValues++;
                    if (Math.Abs(got - want.ValueMm) >= 0.01) problems.Add($"[{cfg}] {want.Dimension} = {Mm(got)}, по правилу {Mm(want.ValueMm)}");
                }
                if (Errors(doc) is { Length: > 0 } errors) problems.Add($"[{cfg}] ошибки перестройки: {errors}");
                if (EquationWarning(doc)) problems.Add($"[{cfg}] предупреждение на уравнениях");
            }
        }
        finally { app.CloseDoc(path); }
        if (problems.Count > 0) { failures++; Say($"  СБОЙ {label}: {string.Join("; ", problems.Distinct())}"); }
        else Say($"  OK   {label}");
    }
}

// погонажный комплект двери 100: каждая деталь — в конфигурациях обеих основ; затем сборка комплекта в обеих конфигурациях
void CheckKit(DoorType type, (int Width, int Height) size)
{
    var plan = SizeCheck.Kit(type, size.Width, size.Height);
    foreach (var part in plan.GroupBy(d => d.Component))
    {
        string label = $"{type.Configuration} · комплект · {part.Key}";
        if (PathOf(SizeCheck.PartFile(part.Key)) is not { } path) { Say($"  СБОЙ {label}: файла нет в модели"); failures++; continue; }
        var doc = Open(path, 1);
        if (doc is null) { Say($"  СБОЙ {label}: не открылся"); failures++; continue; }
        var problems = new List<string>();
        try
        {
            var eq = (EquationMgr)doc.GetEquationMgr();
            if (!eq.LinkToFile || !string.Equals(Path.GetFullPath(eq.FilePath ?? ""), varsFile, StringComparison.OrdinalIgnoreCase))
                problems.Add("уравнения не связаны с файлом переменных");
            if (!eq.AutomaticSolveOrder) problems.Add("выключен автоматический порядок решения уравнений");
            eq.UpdateValuesFromExternalEquationFile();
            foreach (var want in part)
            {
                if (((Configuration)doc.GetActiveConfiguration()).Name != want.Configuration && !doc.ShowConfiguration2(want.Configuration))
                {
                    problems.Add($"нет конфигурации «{want.Configuration}»");
                    continue;
                }
                doc.ForceRebuild3(false);
                if (doc.Parameter(want.Dimension) is not Dimension dim) { problems.Add($"{want.Dimension}: размера нет"); continue; }
                double got = Math.Round(dim.SystemValue * 1000, 3);
                checkedValues++;
                if (Math.Abs(got - want.ValueMm) >= 0.01) problems.Add($"[{want.Configuration}] {want.Dimension} = {Mm(got)}, по правилу {Mm(want.ValueMm)}");
                if (Errors(doc) is { Length: > 0 } errors) problems.Add($"[{want.Configuration}] ошибки перестройки: {errors}");
                if (EquationWarning(doc)) problems.Add($"[{want.Configuration}] предупреждение на уравнениях");
            }
        }
        finally { app.CloseDoc(path); }
        if (problems.Count > 0) { failures++; Say($"  СБОЙ {label}: {string.Join("; ", problems.Distinct())}"); }
        else Say($"  OK   {label}");
    }
    if (plan.Count == 0 || noFrames) return;
    string kitLabel = $"{type.Configuration} · сборка {MouldingKit.Component}";
    if (PathOf(MouldingKit.Component + ".SLDASM") is not { } kitPath) { Say($"  СБОЙ {kitLabel}: файла нет в модели"); failures++; return; }
    var kit = Open(kitPath, 2);
    if (kit is null) { Say($"  СБОЙ {kitLabel}: не открылась"); failures++; return; }
    var kitProblems = new List<string>();
    try
    {
        foreach (var p in Docs().Where(d => d.GetType() == 1)) ((EquationMgr)p.GetEquationMgr()).UpdateValuesFromExternalEquationFile();
        foreach (string cfg in new[] { MouldingKit.StripConfiguration, MouldingKit.BrusConfiguration })
        {
            // уже активная конфигурация: ShowConfiguration2 возвращает false
            if (((Configuration)kit.GetActiveConfiguration()).Name != cfg && !kit.ShowConfiguration2(cfg)) { kitProblems.Add($"нет конфигурации «{cfg}»"); continue; }
            kit.ForceRebuild3(false);
            if (Errors(kit) is { Length: > 0 } errors) kitProblems.Add($"[{cfg}] {errors}");
        }
    }
    finally { foreach (var d in Docs()) try { app.CloseDoc(d.GetPathName()); } catch (COMException) { } }
    if (kitProblems.Count > 0) { failures++; Say($"  СБОЙ {kitLabel}: ошибки перестройки {string.Join("; ", kitProblems)}"); }
    else Say($"  OK   {kitLabel}");
}

void CheckFrame(DoorType type)
{
    string label = $"{type.Configuration} · сборка {Path.GetFileNameWithoutExtension(SizeCheck.FrameAssembly(type))}";
    if (PathOf(SizeCheck.FrameAssembly(type)) is not { } path) { Say($"  СБОЙ {label}: файла нет в модели"); failures++; return; }
    var doc = Open(path, 2);
    if (doc is null) { Say($"  СБОЙ {label}: не открылась"); failures++; return; }
    var problems = new List<string>();
    try
    {
        // детали в памяти перечитывают файл: сборка открыта после записи нового размера
        foreach (var part in Docs().Where(d => d.GetType() == 1)) ((EquationMgr)part.GetEquationMgr()).UpdateValuesFromExternalEquationFile();
        foreach (string cfg in (string[])doc.GetConfigurationNames())
        {
            if (((Configuration)doc.GetActiveConfiguration()).Name != cfg) doc.ShowConfiguration2(cfg);
            doc.ForceRebuild3(false);
            if (Errors(doc) is { Length: > 0 } errors) problems.Add($"[{cfg}] {errors}");
        }
    }
    finally { foreach (var d in Docs()) try { app.CloseDoc(d.GetPathName()); } catch (COMException) { } }
    if (problems.Count > 0) { failures++; Say($"  СБОЙ {label}: ошибки перестройки {string.Join("; ", problems)}"); }
    else Say($"  OK   {label}");
}

ModelDoc2? Open(string path, int docType)
{
    int errors = 0, warnings = 0;
    app.DocumentVisible(false, docType);
    try { return (ModelDoc2?)app.OpenDoc6(path, docType, 1 | 2, "", ref errors, ref warnings); }   // 1 — без диалогов, 2 — только чтение
    finally { app.DocumentVisible(true, docType); }
}

List<ModelDoc2> Docs() => (((object[]?)app.GetDocuments()) ?? []).Cast<ModelDoc2>().ToList();

static string Errors(ModelDoc2 doc)
{
    doc.Extension.GetWhatsWrong(out object features, out object _, out object warnings);
    if (features is not object[] { Length: > 0 } list) return "";
    var warn = warnings as Array;
    return string.Join(", ", list.Select((f, i) => (Name: ((Feature)f).Name, Warn: warn is not null && i < warn.Length && Convert.ToBoolean(warn.GetValue(i))))
                                 .Where(x => !x.Warn).Select(x => x.Name));
}

// папка «Рівняння» с ошибкой или предупреждением (сами размеры при этом могут быть верными)
static bool EquationWarning(ModelDoc2 doc)
{
    for (var f = (Feature?)doc.FirstFeature(); f is not null; f = (Feature?)f.GetNextFeature())
        if (f.GetTypeName2() == "EqnFolder") return f.GetErrorCode2(out bool _) != 0;
    return false;
}

static string Mm(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

static string? FindRoot(string start)
{
    for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, DoorVariables.FileName))) return dir.FullName;
    return null;
}

static object? FromRot(int pid)
{
    if (GetRunningObjectTable(0, out var table) != 0 || CreateBindCtx(0, out var context) != 0) return null;
    table.EnumRunning(out var monikers);
    var one = new IMoniker[1];
    while (monikers.Next(1, one, IntPtr.Zero) == 0)
    {
        try
        {
            one[0].GetDisplayName(context, null, out string name);
            if (name.TrimStart('!') == $"SolidWorks_PID_{pid}" && table.GetObject(one[0], out object found) == 0) return found;
        }
        catch (COMException) { }
    }
    return null;
}

static void Watch(int pid, Action stop)
{
    var seen = new Dictionary<IntPtr, DateTime>();
    while (true)
    {
        Thread.Sleep(3000);
        var now = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner != pid || !IsWindowVisible(h)) return true;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() == "#32770") now.Add(h);
            return true;
        }, IntPtr.Zero);
        foreach (var h in seen.Keys.Except(now).ToList()) seen.Remove(h);
        foreach (var h in now)
        {
            if (!seen.TryGetValue(h, out var since)) seen[h] = DateTime.UtcNow;
            else if ((DateTime.UtcNow - since).TotalSeconds >= 20) { stop(); return; }
        }
    }
}

[DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable table);
[DllImport("ole32.dll")] static extern int CreateBindCtx(int reserved, out IBindCtx context);
[DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);

delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
