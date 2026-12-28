// Проверка размеров через сборку «Дизайнер» — так же, как размер двери задаёт приложение (SolidWorksService.ApplyDoorSizeAsync).
// Для каждого типа двери (конфигурации «Дизайнера») и каждого размера: в управляющие размеры «Ширина» и «Висота» эскиза
// «Керування розмірами» всех открытых документов модели пишется размер двери, сборка перестраивается, затем:
//   — в сборке не должно быть ошибок («Что неверно»), все документы должны показывать один и тот же размер двери;
//   — размеры деталей показанной двери сравниваются с таблицей типов (DoorTypes), наличник — с правилом Architrave,
//     погонажный комплект — с MouldingKit. Каждый размер читается в той конфигурации детали, на которую ссылается сборка.
// Модель не сохраняется: в конце все документы закрываются без сохранения.
// До 28.12.2026 проверка открывала каждую деталь отдельно и меняла размер файлом «Двері.txt» — детали с файлом больше не связаны.
//
// Запуск (SolidWorks запущен, документов в нём не открыто):
//   dotnet run --project tools\SizeCheck                          все типы, набор размеров по умолчанию (долго: ~1 мин на размер типа)
//   dotnet run --project tools\SizeCheck -- --current             только размер, который сейчас стоит в модели; ничего не пишется
//   dotnet run --project tools\SizeCheck -- --sizes 960x2050,860x2020 --type "2 ПК 100 мм" --out отчёт.txt
//   --type   имя типа («2 ПК 100 мм» — все его пороги) или конфигурация «Дизайнера» целиком («2 ПК 100 мм · поріг 57»)
//   --root <папка модели>  по умолчанию — папка с «Дизайнер.SLDASM» выше папки программы (X:\[Solidworks])
//   --pid <номер процесса SLDWORKS>  если SolidWorks запущено несколько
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
using DirectoryInfo = System.IO.DirectoryInfo;

Console.OutputEncoding = Encoding.UTF8;
string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
bool current = args.Contains("--current");
string? outFile = Arg("--out"), typeFilter = Arg("--type");

string? root = Arg("--root") ?? FindRoot(AppContext.BaseDirectory);
if (root is null || !File.Exists(Path.Combine(root, FrameSide.TypesAssembly)))
{
    Console.WriteLine($"Не найдена сборка «{FrameSide.TypesAssembly}». Укажите папку модели: --root <папка>.");
    return 2;
}
root = Path.GetFullPath(root).TrimEnd('\\');
string topPath = Path.Combine(root, FrameSide.TypesAssembly);

IReadOnlyList<(int Width, int Height)>? asked = Arg("--sizes") is { } sizesText ? SizeCheck.ParseSizes(sizesText) : null;
if (Arg("--sizes") is not null && asked is null) { Console.WriteLine("Размеры не прочитаны: пример --sizes 960x2050,760x1900"); return 2; }

var running = Process.GetProcessesByName("SLDWORKS");
Process? process = Arg("--pid") is { } pidText && int.TryParse(pidText, out int pid) ? running.FirstOrDefault(p => p.Id == pid)
    : running.Length == 1 ? running[0] : null;
if (process is null)
{
    Console.WriteLine(running.Length == 0 ? "SolidWorks не запущен."
        : $"Запущено несколько SolidWorks ({string.Join(", ", running.Select(p => p.Id))}) — укажите нужный: --pid <номер>.");
    return 2;
}
if (FromRot(process.Id) is not ISldWorks app) { Console.WriteLine("SolidWorks не отвечает."); return 2; }
if (((object[]?)app.GetDocuments())?.Length > 0)
{
    Console.WriteLine("В SolidWorks открыты документы. Закройте их (с сохранением, если нужно) и повторите: проверка открывает модель сама.");
    return 2;
}

var report = new StringBuilder();
void Say(string line) { Console.WriteLine(line); report.AppendLine(line); }
void CloseAll() { try { app.CloseAllDocuments(true); } catch (COMException) { } }   // true — и несохранённые: без сохранения
// сторож: SolidWorks держит диалог дольше 20 с — проверка останавливается (иначе прогон висит, пока никто не нажмёт)
var watchdog = new Thread(() => Watch(process.Id, () =>
{
    Say("ОСТАНОВЛЕНО: SolidWorks держит диалог дольше 20 с. Закройте его в SolidWorks.");
    if (outFile is not null) File.WriteAllText(outFile, report.ToString(), new UTF8Encoding(true));
    System.Environment.Exit(2);
})) { IsBackground = true };
watchdog.Start();

// габарит полотна сверяется с допуском: гибы дают сотые доли миллиметра
const double LeafBoxTolerance = 0.1;
int failures = 0, checkedValues = 0;
var started = Stopwatch.StartNew();
try
{
    int openErrors = 0, openWarnings = 0;
    var top = (ModelDoc2?)app.OpenDoc6(topPath, 2, 1, "", ref openErrors, ref openWarnings);   // 2 — сборка, 1 — без диалогов
    if (top is null) { Console.WriteLine($"«{topPath}» не открылась (код {openErrors})."); return 2; }
    app.ActivateDoc3(top.GetTitle(), false, 2, ref openErrors);   // 2 — не перестраивать при активации
    var assembly = (AssemblyDoc)top;
    assembly.ResolveAllLightWeightComponents(false);

    var doors = ((string[])top.GetConfigurationNames())
        .Select(c => (Configuration: c, Type: DoorTypes.Of(c)))
        .Where(d => d.Type is not null && (typeFilter is null || d.Configuration == typeFilter || d.Type.Configuration == typeFilter))
        .Select(d => (d.Configuration, Type: d.Type!)).ToList();
    if (doors.Count == 0)
    {
        Console.WriteLine($"Тип «{typeFilter}» не найден. Конфигурации «Дизайнера»: {string.Join(", ", (string[])top.GetConfigurationNames())}.");
        return 2;
    }
    var modelSize = ReadSize();
    IReadOnlyList<(int Width, int Height)> sizes = current
        ? modelSize is { } now ? [((int)Math.Round(now.Width), (int)Math.Round(now.Height))] : []
        : asked ?? SizeCheck.DefaultSizes(doors.Select(d => d.Type).Distinct());
    if (sizes.Count == 0) { Console.WriteLine($"В модели нет управляющих размеров «{DoorVariables.Width}» и «{DoorVariables.Height}»."); return 2; }

    Say($"Модель: {root}" + (modelSize is { } m0 ? $" (сейчас {Mm(m0.Width)}×{Mm(m0.Height)})" : ""));
    Say($"Двери: {string.Join(", ", doors.Select(d => d.Configuration))}; размеры: {string.Join(", ", sizes.Select(s => $"{s.Width}×{s.Height}"))}");

    foreach (var (configuration, type) in doors)
    {
        var fitting = sizes.Where(s => current || SizeCheck.Fits(type, s)).ToList();
        if (fitting.Count == 0) continue;
        if (ActiveConfiguration(top) != configuration && !top.ShowConfiguration2(configuration))
        {
            Say($"=== {configuration}"); Say("  СБОЙ: конфигурация «Дизайнера» не показалась"); failures++;
            continue;
        }
        foreach (var size in fitting)
        {
            Say($"=== {configuration} · {size.Width}×{size.Height}");
            if (!current && Apply(size) is { } refused) { Say($"  СБОЙ запись размера: {refused}"); failures++; continue; }
            top.ForceRebuild3(false);
            CheckDoor(configuration, type, size);
        }
    }

    // ---- что проверяется у одной двери одного размера
    void CheckDoor(string configuration, DoorType type, (int Width, int Height) size)
    {
        if (Errors(top) is { Length: > 0 } wrong) { Say($"  СБОЙ ошибки в сборке: {wrong}"); failures++; }
        else Say("  OK   сборка без ошибок");

        if (ReadSize() is not { } read) { Say("  СБОЙ размер двери: управляющих размеров нет"); failures++; }
        else if (Math.Abs(read.Width - size.Width) >= 0.01 || Math.Abs(read.Height - size.Height) >= 0.01 || read.Disagree > 0)
        {
            Say($"  СБОЙ размер двери: модель показывает {Mm(read.Width)}×{Mm(read.Height)}" +
                (read.Disagree > 0 ? $", другой размер — в {read.Disagree} документах" : ""));
            failures++;
        }
        else Say($"  OK   размер двери один во всех документах ({read.Agree})");

        var shown = ShownParts();
        string? leafConfiguration = SizeCheck.LeafOf(type) is { } leaf && shown.TryGetValue(SizeCheck.ModelPart(leaf), out var leaves)
            ? leaves[0].ReferencedConfiguration : null;
        Compare("детали двери", SizeCheck.Shown(type, configuration, size.Width, size.Height, leafConfiguration), shown, required: true);
        if (SizeCheck.LeafBox(type, configuration, size.Width, size.Height) is { } box && SizeCheck.LeafOf(type) is { } leafPart) CheckLeafBox(SizeCheck.ModelPart(leafPart), box, shown);
        Compare("наличник", SizeCheck.Architrave(type, size.Width, size.Height), shown, required: false);
        Compare("погонажный комплект", SizeCheck.Kit(type, size.Width, size.Height), shown, required: false);
    }

    // полотно без размеров наружного контура (дверь 100): габарит детали в её осях — высота, ширина, толщина по убыванию
    void CheckLeafBox(string file, (double WidthMm, double HeightMm) want, Dictionary<string, List<Component2>> shown)
    {
        if (!shown.TryGetValue(file, out var leaves)) { Say($"  СБОЙ полотно: {file} — детали нет в показанной двери"); failures++; return; }
        string cfg = leaves[0].ReferencedConfiguration;
        if (leaves[0].GetModelDoc2() is not ModelDoc2 doc || !InConfiguration(doc, cfg)) { Say($"  СБОЙ полотно: {file} [{cfg}] не открылось"); failures++; return; }
        if (((PartDoc)doc).GetPartBox(true) is not double[] { Length: 6 } b) { Say($"  СБОЙ полотно: {file} — габарит не прочитан"); failures++; return; }
        var extents = new[] { b[3] - b[0], b[4] - b[1], b[5] - b[2] }.Select(v => Math.Round(v * 1000, 3)).OrderByDescending(v => v).ToArray();
        checkedValues += 2;
        bool ok = Math.Abs(extents[0] - want.HeightMm) < LeafBoxTolerance && Math.Abs(extents[1] - want.WidthMm) < LeafBoxTolerance;
        if (ok) Say($"  OK   полотно: габарит {Mm(extents[1])} × {Mm(extents[0])}");
        else { Say($"  СБОЙ полотно: {file} [{cfg}] габарит {Mm(extents[1])} × {Mm(extents[0])}, по таблице {Mm(want.WidthMm)} × {Mm(want.HeightMm)}"); failures++; }
    }

    // размеры плана — у показанных деталей, каждый в конфигурации, на которую ссылается сборка. required — детали должны
    // быть показаны (детали двери); иначе деталь, которой сейчас нет на экране (наличник «Без лиштви»), пропускается
    void Compare(string group, IReadOnlyList<FrameDimension> plan, Dictionary<string, List<Component2>> shown, bool required)
    {
        if (plan.Count == 0) return;
        var problems = new List<string>();
        int values = 0, skipped = 0;
        foreach (var part in plan.GroupBy(d => d.Component))
        {
            string file = SizeCheck.ModelPart(part.Key);
            if (!shown.TryGetValue(file, out var components))
            {
                if (required && !SizeCheck.Optional(part.Key)) problems.Add($"{file}: детали нет в показанной двери"); else skipped++;
                continue;
            }
            foreach (var component in components.GroupBy(c => c.ReferencedConfiguration).Select(g => g.First()))
            {
                string cfg = component.ReferencedConfiguration;
                if (component.GetModelDoc2() is not ModelDoc2 doc) { problems.Add($"{file}: деталь не загружена"); continue; }
                // размер читается в активной конфигурации детали: в неактивной SolidWorks отдаёт размер под уравнением нулём
                if (!InConfiguration(doc, cfg)) { problems.Add($"{file}: конфигурация «{cfg}» не показалась"); continue; }
                foreach (var want in part.Where(d => d.Configuration is null || d.Configuration == FrameDimension.Shown || d.Configuration == cfg))
                {
                    string name = SizeCheck.ModelDimension(part.Key, want.Dimension);
                    if ((object)doc.Parameter(name) is not Dimension dim) { problems.Add($"{file}: размера {name} нет"); continue; }
                    double got = Math.Round(dim.SystemValue * 1000, 3);
                    values++;
                    if (Math.Abs(got - want.ValueMm) >= 0.01) problems.Add($"{file} [{cfg}] {name} = {Mm(got)}, по таблице {Mm(want.ValueMm)}");
                }
                if (Errors(doc) is { Length: > 0 } partErrors) problems.Add($"{file} [{cfg}] ошибки перестройки: {partErrors}");
            }
        }
        checkedValues += values;
        if (problems.Count > 0) { failures += problems.Count; foreach (string p in problems.Distinct()) Say($"  СБОЙ {group}: {p}"); }
        if (values > 0 && problems.Count == 0) Say($"  OK   {group}: {values} значений");
        else if (values > 0) Say($"       {group}: проверено значений {values}");
        if (values == 0 && problems.Count == 0) Say($"  —    {group}: не показан — пропущен");
        else if (skipped > 0) Say($"       {group}: не показано деталей — {skipped}");
    }

    // показанные (не погашенные) детали сборки по имени файла без расширения
    Dictionary<string, List<Component2>> ShownParts()
    {
        var map = new Dictionary<string, List<Component2>>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in ((object[]?)assembly.GetComponents(false) ?? []).Cast<Component2>())
        {
            if (component.GetSuppression2() == 0) continue;   // 0 — погашен
            string path = component.GetPathName() ?? "";
            if (!path.EndsWith(".SLDPRT", StringComparison.OrdinalIgnoreCase)) continue;
            string key = Path.GetFileNameWithoutExtension(path);
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            list.Add(component);
        }
        return map;
    }

    // документы папки модели с управляющими размерами
    IEnumerable<(ModelDoc2 Doc, Dimension Width, Dimension Height)> Sized()
    {
        foreach (var doc in (((object[]?)app.GetDocuments()) ?? []).Cast<ModelDoc2>())
        {
            if (!(doc.GetPathName() ?? "").StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            if ((object)doc.Parameter($"{DoorVariables.Width}@{DoorVariables.Sketch}") is Dimension w &&
                (object)doc.Parameter($"{DoorVariables.Height}@{DoorVariables.Sketch}") is Dimension h) yield return (doc, w, h);
        }
    }

    // размер двери по модели: пара, которую называет большинство документов; Disagree — сколько называют другую
    (double Width, double Height, int Agree, int Disagree)? ReadSize()
    {
        var seen = new Dictionary<(double, double), int>();
        foreach (var (_, w, h) in Sized())
        {
            var key = (Math.Round(w.SystemValue * 1000, 3), Math.Round(h.SystemValue * 1000, 3));
            seen[key] = seen.GetValueOrDefault(key) + 1;
        }
        if (seen.Count == 0) return null;
        var best = seen.OrderByDescending(p => p.Value).First();
        return (best.Key.Item1, best.Key.Item2, best.Value, seen.Values.Sum() - best.Value);
    }

    // размер двери — как пишет приложение: «Ширина» и «Висота» во всех документах, во всех конфигурациях; null — записано
    string? Apply((int Width, int Height) size)
    {
        int documents = 0;
        foreach (var (doc, w, h) in Sized())
        {
            documents++;
            foreach (var (dim, name, value) in new[] { (w, DoorVariables.Width, size.Width), (h, DoorVariables.Height, size.Height) })
            {
                if (Math.Abs(dim.SystemValue * 1000 - value) < 0.0005) continue;
                int status = dim.SetSystemValue3(value / 1000.0, 2, null);   // 2 — во всех конфигурациях; 0 — успех
                if (status != 0) return $"SolidWorks не принял {name} = {value} в «{doc.GetTitle()}» (код {status})";
            }
        }
        return documents == 0 ? "в открытых документах нет управляющих размеров" : null;
    }
}
catch (COMException ex)
{
    Say("Проверка прервана: SolidWorks не ответил (" + ex.Message + ").");
    failures++;
}
finally
{
    CloseAll();
}
Say(failures == 0 ? $"ИТОГ: все {checkedValues} значений совпали с таблицей, сборка без ошибок ({started.Elapsed:mm\\:ss})"
                  : $"ИТОГ: расхождений и ошибок — {failures}, проверено значений {checkedValues} ({started.Elapsed:mm\\:ss})");
if (outFile is not null) File.WriteAllText(outFile, report.ToString(), new UTF8Encoding(true));
return failures == 0 ? 0 : 1;

static string ActiveConfiguration(ModelDoc2 doc) => ((Configuration)doc.GetActiveConfiguration()).Name;

// деталь — в названной конфигурации (уже активная: ShowConfiguration2 возвращает false)
static bool InConfiguration(ModelDoc2 doc, string configuration) =>
    ActiveConfiguration(doc) == configuration || (doc.ShowConfiguration2(configuration) && ActiveConfiguration(doc) == configuration);

// элементы с ошибками (предупреждения не считаются) — «Что неверно»
static string Errors(ModelDoc2 doc)
{
    doc.Extension.GetWhatsWrong(out object features, out object _, out object warnings);
    if (features is not object[] { Length: > 0 } list) return "";
    var warn = warnings as Array;
    return string.Join(", ", list.Select((f, i) => (Name: ((Feature)f).Name, Warn: warn is not null && i < warn.Length && Convert.ToBoolean(warn.GetValue(i))))
                                 .Where(x => !x.Warn).Select(x => x.Name));
}

static string Mm(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

static string? FindRoot(string start)
{
    for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, FrameSide.TypesAssembly))) return dir.FullName;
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
