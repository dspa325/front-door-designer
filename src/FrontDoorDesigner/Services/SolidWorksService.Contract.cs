using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using SolidWorks.Interop.sldworks;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Services;

public sealed partial class SolidWorksService
{
    /// <summary>Сверка имён: есть ли в модели компоненты, размеры, конфигурации и сопряжения, которые ждёт код
    /// (<see cref="ModelContract.Collect"/>). Только чтение: ничего не пишется, не перестраивается и не сохраняется.
    /// Документы, которых нет в памяти (погашенная сторона, другая серия), открываются без окна только для чтения и
    /// закрываются здесь же. Компонент ищется так же, как при записи: по имени без номера экземпляра, иначе по файлу.
    /// Имя, вложенное в погашенный узел («Блок-петлів-права-папа-1/Петля-папа-2/Петля-1»), проверить нельзя — оно уходит
    /// в Unverified, а не в Missing.</summary>
    public Task<ContractReport> CheckContractAsync(string topDocument, IReadOnlyList<ContractItem> items) => Run(() =>
    {
        var app = (SldWorks)(_app ?? throw new InvalidOperationException("Нет подключения к SolidWorks."));
        var clock = Stopwatch.StartNew();
        var loaded = new Dictionary<string, ModelDoc2>(StringComparer.OrdinalIgnoreCase);
        void IndexLoaded()
        {
            loaded.Clear();
            foreach (var o in (object)app.GetDocuments() as object[] ?? Array.Empty<object>())
                if (o is ModelDoc2 d && d.GetPathName() is { Length: > 0 } p) loaded[p] = d;
        }
        IndexLoaded();
        string topPath = loaded.Keys.FirstOrDefault(p => string.Equals(System.IO.Path.GetFileNameWithoutExtension(p), topDocument, StringComparison.OrdinalIgnoreCase))
                         ?? throw new InvalidOperationException($"В SolidWorks не открыта сборка «{topDocument}».");
        string root = System.IO.Path.GetDirectoryName(topPath) ?? "";

        // файлы проекта по имени: папка приложения и служебные папки («_демо…») — не модель
        var files = new Dictionary<string, List<string>>(PartName.Comparer);
        foreach (string path in System.IO.Directory.EnumerateFiles(root, "*.SLD*", System.IO.SearchOption.AllDirectories))
        {
            string name = System.IO.Path.GetFileName(path);
            string first = path[(root.TrimEnd('\\').Length + 1)..].Split('\\')[0];
            if (name.StartsWith("~$", StringComparison.Ordinal) || first.StartsWith('_') || first == "Front Door Designer") continue;
            if (!name.EndsWith(".SLDPRT", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".SLDASM", StringComparison.OrdinalIgnoreCase)) continue;
            if (!files.TryGetValue(name, out var list)) files[name] = list = new List<string>();
            list.Add(path);
        }
        var notes = files.Where(f => f.Value.Count > 1)
            .Select(f => $"несколько файлов с одним именем «{f.Key}»: {string.Join("; ", f.Value.Select(p => p[(root.Length + 1)..]))}").ToList();

        var opened = new List<string>();
        var docs = new Dictionary<string, ModelDoc2?>(PartName.Comparer);
        ModelDoc2? Doc(string file)
        {
            if (file.Length == 0) return null;
            if (docs.TryGetValue(file, out var known)) return known;
            var doc = loaded.FirstOrDefault(x => PartName.Same(System.IO.Path.GetFileName(x.Key), file)).Value;
            if (doc is null && files.TryGetValue(file, out var paths))
            {
                int type = paths[0].EndsWith(".SLDASM", StringComparison.OrdinalIgnoreCase) ? 2 : 1;   // 2 — сборка, 1 — деталь
                int errors = 0, warnings = 0;
                app.DocumentVisible(false, type);
                try { doc = app.OpenDoc6(paths[0], type, 1 | 2, "", ref errors, ref warnings); }   // без диалогов, только чтение
                finally { app.DocumentVisible(true, type); }
                if (doc is not null)
                {
                    opened.Add(paths[0]);
                    if (type == 2) IndexLoaded();   // сборка подгрузила свои детали
                }
            }
            return docs[file] = doc;
        }

        var components = new Dictionary<ModelDoc2, List<(string Name, Component2 Component)>>(ReferenceEqualityComparer.Instance);
        List<(string Name, Component2 Component)> ComponentsOf(ModelDoc2 assembly)
        {
            if (!components.TryGetValue(assembly, out var list))
                components[assembly] = list = ((object)((AssemblyDoc)assembly).GetComponents(false) as object[] ?? Array.Empty<object>())
                    .OfType<Component2>().Select(c => (c.Name2 ?? "", c)).ToList();
            return list;
        }

        // null и причина: reason начинается с «?» — проверить нельзя (родитель погашен), иначе компонента нет
        Component2? Find(ContractItem item, out string reason)
        {
            reason = "";
            if (Doc(item.Assembly) is not { } assembly) { reason = "сборка не найдена ни в памяти, ни в папке проекта"; return null; }
            if (assembly.GetType() != 2) { reason = "это не сборка"; return null; }
            var all = ComponentsOf(assembly);
            if (item.Component.Contains('/'))
            {
                if (all.FirstOrDefault(x => x.Name == item.Component).Component is { } nested) return nested;
                // самый длинный существующий кусок пути: погашен — дальше дерево не читается
                var parts = item.Component.Split('/');
                for (int n = parts.Length - 1; n >= 1; n--)
                {
                    string prefix = string.Join('/', parts.Take(n));
                    if (all.FirstOrDefault(x => x.Name == prefix).Component is not { } parent) continue;
                    reason = parent.IsSuppressed() ? $"?узел «{prefix}» погашен — вложенное не читается" : $"в узле «{prefix}» нет «{string.Join('/', parts.Skip(n))}»";
                    return null;
                }
                reason = $"нет узла «{parts[0]}»";
                return null;
            }
            var top = all.Where(x => !x.Name.Contains('/')).ToList();
            var hit = top.FirstOrDefault(x => ComponentSwitch.IsInstanceOf(x.Name, item.Component)).Component
                      ?? top.FirstOrDefault(x => ComponentSwitch.IsFileOf(x.Component.GetPathName() ?? "", item.Component)).Component;
            if (hit is null) reason = "компонента нет в сборке";
            return hit;
        }

        ModelDoc2? DocOf(Component2 component) =>
            (object)component.GetModelDoc2() as ModelDoc2 ?? Doc(System.IO.Path.GetFileName(component.GetPathName() ?? ""));

        string? CheckDimension(ModelDoc2? doc, string dimension, string? configuration)
        {
            if (doc is null) return "документ детали не найден";
            if ((object)doc.Parameter(dimension) is null) return "размера нет";
            if (configuration is not null && !((object)doc.GetConfigurationNames() as string[] ?? Array.Empty<string>()).Contains(configuration))
                return $"нет конфигурации «{configuration}»";
            return null;
        }

        var missing = new List<ContractMiss>();
        var unverified = new List<ContractMiss>();
        void Miss(ContractItem item, string reason)
        {
            if (reason.StartsWith('?')) unverified.Add(new ContractMiss(item, reason[1..]));
            else missing.Add(new ContractMiss(item, reason));
        }

        // Привязка зеркала читается в каждой его конфигурации, а переключать конфигурации загруженной детали нельзя (документ станет
        // «изменён»): читаем по временной копии файла, открытой без окна только для чтения, и сразу её закрываем.
        int temporary = 0;
        IReadOnlyList<string> MirrorProblems(string mirrorFile, string originalFile)
        {
            if (!files.TryGetValue(mirrorFile, out var mirrorPaths) || !files.TryGetValue(originalFile, out var originalPaths))
                return Array.Empty<string>();   // нет файла — об этом скажет проверка файлов деталей
            var originalConfigurations = (object)app.GetConfigurationNames(originalPaths[0]) as string[] ?? Array.Empty<string>();
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FrontDoorDesigner-mirror");
            System.IO.Directory.CreateDirectory(dir);
            string copy = System.IO.Path.Combine(dir, $"mirror-{Guid.NewGuid():N}.SLDPRT");
            System.IO.File.Copy(mirrorPaths[0], copy);
            ModelDoc2? doc = null;
            var links = new List<MirrorLink>();
            try
            {
                int errors = 0, warnings = 0;
                app.DocumentVisible(false, 1);
                try { doc = app.OpenDoc6(copy, 1, 1 | 2, "", ref errors, ref warnings); }
                finally { app.DocumentVisible(true, 1); }
                if (doc is null) return new[] { $"привязка не прочитана: копия зеркала не открылась (код {errors})" };
                temporary++;
                static string At(object? array, int i) => array is Array a && i < a.Length ? a.GetValue(i)?.ToString() ?? "" : "";
                foreach (string configuration in (object)doc.GetConfigurationNames() as string[] ?? Array.Empty<string>())
                {
                    if (!originalConfigurations.Contains(configuration)) continue;
                    doc.ShowConfiguration2(configuration);
                    doc.Extension.ListExternalFileReferences2(out object models, out _, out object features, out _, out object statuses, out _, out _, out _, out object names);
                    int count = models is Array all ? all.Length : 0, found = 0;
                    for (int i = 0; i < count; i++)
                    {
                        if (!PartName.Same(System.IO.Path.GetFileName(At(models, i)), originalFile)) continue;
                        // ссылка погашенного элемента (у лиштвы на каждую конфигурацию своя цепочка) в этой конфигурации не действует
                        if ((object)((PartDoc)doc).FeatureByName(At(features, i)) is Feature feature && feature.IsSuppressed()) continue;
                        links.Add(new MirrorLink(configuration, At(names, i), int.TryParse(At(statuses, i), out int status) ? status : -1));
                        found++;
                    }
                    if (found == 0) links.Add(new MirrorLink(configuration, "", -1));
                }
            }
            catch (Exception ex) when (!IsDisconnect(ex))
            {
                return new[] { $"привязка не прочитана: {ex.Message}" };
            }
            finally
            {
                if (doc is not null) try { app.CloseDoc(copy); } catch (Exception ex) when (!IsDisconnect(ex)) { notes.Add($"не закрыта временная копия зеркала: {ex.Message}"); }
                try { System.IO.File.Delete(copy); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { }
            }
            return MirrorCheck.Problems(links, originalConfigurations);
        }

        int checkedCount = 0;
        try
        {
            foreach (var item in items)
            {
                checkedCount++;
                if (item.Kind == ContractKind.MirrorLink)
                {
                    foreach (string problem in MirrorProblems(item.Component, item.Name)) Miss(item, problem);
                    continue;
                }
                string? reason = null;
                switch (item.Kind)
                {
                    case ContractKind.Component:
                        if (Find(item, out string why) is null) reason = why;
                        break;
                    case ContractKind.Dimension when item.Component.Length == 0:   // размер самой сборки
                        reason = CheckDimension(Doc(item.Assembly), item.Name, item.Configuration);
                        break;
                    case ContractKind.Dimension:
                        reason = Find(item, out why) is { } c ? CheckDimension(DocOf(c), item.Name, item.Configuration) : why;
                        break;
                    case ContractKind.PartDimension:
                        reason = CheckDimension(Doc(item.Component), item.Name, item.Configuration);
                        break;
                    case ContractKind.Configuration:
                        if (Find(item, out why) is not { } cc) reason = why;
                        else if (DocOf(cc) is not { } target) reason = "документ компонента не найден";
                        else if (!((object)target.GetConfigurationNames() as string[] ?? Array.Empty<string>()).Contains(item.Name)) reason = "такой конфигурации у компонента нет";
                        break;
                    case ContractKind.Mate:
                        if (Doc(item.Assembly) is not { } mateDoc) reason = "сборка не найдена ни в памяти, ни в папке проекта";
                        else if ((object)((AssemblyDoc)mateDoc).FeatureByName(item.Name) is not Feature) reason = "сопряжения с таким именем нет";
                        break;
                    case ContractKind.PartFile:
                        if (!files.ContainsKey(item.Component) && !loaded.Keys.Any(p => PartName.Same(System.IO.Path.GetFileName(p), item.Component)))
                            reason = "файла нет в папке проекта";
                        break;
                }
                if (reason is not null) Miss(item, reason);
            }
        }
        finally
        {
            // открытое здесь — закрыть (в обратном порядке: сначала детали, открытые после своих сборок)
            foreach (string path in Enumerable.Reverse(opened))
                try { app.CloseDoc(path); } catch (Exception ex) when (!IsDisconnect(ex)) { notes.Add($"не закрыт «{System.IO.Path.GetFileName(path)}»: {ex.Message}"); }
        }
        return new ContractReport(checkedCount, missing, unverified, notes, opened.Count + temporary, clock.Elapsed);
    });
}
