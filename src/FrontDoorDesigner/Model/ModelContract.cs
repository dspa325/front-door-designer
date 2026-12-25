using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FrontDoorDesigner.Model;

/// <summary>Что именно код ждёт от модели: компонент в сборке, размер детали компонента, размер детали по файлу, конфигурация
/// компонента, файл детали.</summary>
public enum ContractKind { Component, Dimension, PartDimension, Configuration, PartFile, MirrorLink }

/// <summary>Одно имя модели SolidWorks, на которое опирается код. Assembly — файл сборки, Component — компонент в ней (у
/// PartDimension и PartFile — файл детали), Name — размер или конфигурация, Configuration — конфигурация детали, в
/// которой пишется размер (null — любая). Source — какой план это имя выдал.</summary>
public sealed record ContractItem(ContractKind Kind, string Assembly, string Component, string Name, string? Configuration, string Source)
{
    public string Key => $"{Kind}|{PartName.Normalize(Assembly)}|{Component}|{Name}|{Configuration}";
}

/// <summary>Имя, которого в модели нет (или которое не удалось проверить), и почему.</summary>
public sealed record ContractMiss(ContractItem Item, string Reason);

/// <summary>Итог сверки: сколько имён проверено, чего нет в модели, что проверить не удалось (родитель погашен), замечания
/// (одноимённые файлы), сколько документов пришлось открыть без окна.</summary>
public sealed record ContractReport(int Checked, IReadOnlyList<ContractMiss> Missing, IReadOnlyList<ContractMiss> Unverified,
                                    IReadOnlyList<string> Notes, int Opened, TimeSpan Elapsed);

/// <summary>Договор между кодом и моделью: все имена компонентов, размеров и конфигураций, которые выдают планы записи
/// и чтения. Имена не дублируются здесь руками — они собираются вызовом тех же планов по всем вариантам двери (тип, сторона,
/// количество петель, порог), поэтому новая строка в таблице типов попадает в сверку сама. Сверяет с моделью служба
/// (<c>SolidWorksService.CheckContractAsync</c>), только чтением.</summary>
public static class ModelContract
{
    public static IReadOnlyList<ContractItem> Collect()
    {
        var items = new Dictionary<string, ContractItem>(StringComparer.Ordinal);
        void Add(ContractKind kind, string assembly, string component, string name, string? configuration, string source)
        {
            var item = new ContractItem(kind, assembly, component, name, configuration, source);
            items.TryAdd(item.Key, item);
        }
        void Component(string assembly, string component, string source)
        {
            if (component.Length > 0) Add(ContractKind.Component, assembly, component, "", null, source);
        }
        void Dims(IEnumerable<FrameDimension> dims, string source)
        {
            foreach (var d in dims)
            {
                Component(d.Assembly, d.Component, source);
                Add(ContractKind.Dimension, d.Assembly, d.Component, d.Dimension, d.Configuration == FrameDimension.Shown ? null : d.Configuration, source);
            }
        }
        void Switches(IEnumerable<ComponentSwitch> switches, string source)
        {
            foreach (var s in switches) Component(s.Assembly, s.Component, source);
        }
        void Configs(IEnumerable<ComponentConfiguration> configs, string source)
        {
            foreach (var c in configs)
            {
                Component(c.Assembly, c.Component, source);
                Add(ContractKind.Configuration, c.Assembly, c.Component, c.Configuration, null, source);
            }
        }
        void PartDims(IEnumerable<PartDimension> dims, string source)
        {
            foreach (var d in dims) Add(ContractKind.PartDimension, "", d.Part, d.Dimension, d.Configuration, source);
        }

        var noConfigs = new Dictionary<string, string>();
        foreach (var type in DoorTypes.All)
        {
            int profile = type.Name.ProfileMm;
            string t = type.Configuration;
            int width = (type.Limits.MinWidth + type.Limits.MaxWidth) / 2, height = (type.Limits.MinHeight + type.Limits.MaxHeight) / 2;
            // планы по серии профиля (петли, чтение конструкции, сторона, наличник…) — у 2 ПК 63 и 100; у остальных — только размеры типа
            if (!DoorTypes.IsSeriesPlanned(type))
            {
                Dims(DoorTypes.Plan(type, new SizeInput(width, height, 0, HingeSide.Right, 3, noConfigs)), $"{t}: размеры двери");
                Dims(DoorTypes.ReadPlan(type), $"{t}: чтение размера двери");
                continue;
            }
            foreach (var side in new[] { HingeSide.Right, HingeSide.Left })
            {
                string s = side == HingeSide.Left ? "ліва" : "права";
                foreach (int count in new[] { 3, 2 })
                    foreach (int sill in FrameConstruction.SillHeights)
                    {
                        Dims(DoorTypes.Plan(type, new SizeInput(width, height, sill, side, count, noConfigs)), $"{t} · {s}: размеры двери");
                        Switches(FrameHinges.Plan(profile, side, count), $"{t} · {s}: петли");
                    }
                Dims(Architrave.Plan(profile, width, height), $"{t}: наличник");
                foreach (var kit in new[] { MouldingBase.Strip, MouldingBase.Brus })
                    Dims(MouldingKit.Plan(profile, profile == 100 ? Door100.Frame(width, height) : null, true, kit), $"{t}: погонажный комплект");
                Switches(FrameSide.Plan(profile, side), $"{t} · {s}: сторона петель");
                // конструкция читается при загрузке типа: детали стоек, порога и полотна, высота порога (конфигурация детали
                // порога в её подсборке), состояния узлов рамы, полотна и порога, детали петель (их цвет)
                if (ConstructionPlan.Places(profile, side) is { } places)
                {
                    string reading = $"{t} · {s}: чтение конструкции";
                    foreach (string part in places.Posts.Append(places.Sill).Append(places.LeafPart)) Add(ContractKind.PartFile, "", part, "", null, reading);
                    Configs(FrameConstruction.SillHeights.Select(h =>
                        new ComponentConfiguration(places.SillHeightAssembly, places.SillHeightComponent, ProfileFlanges.SillConfiguration(h))), reading);
                    Component(places.DoorAssembly, places.FrameNode, reading);
                    Component(places.DoorAssembly, places.LeafNode, reading);
                    Component(places.SillAssembly, places.SillComponent, reading);
                    foreach (string hinge in places.Hinges.Concat(places.FemaleHinges ?? [])) Component(places.HingeAssembly, hinge, reading);
                }
                if (FrameSide.ConfigPlan(profile, side) is { } plan)
                {
                    Configs(plan.Configurations, $"{t} · {s}: сторона конфигурациями");
                    Switches(plan.Rest, $"{t} · {s}: фурнитура стороны");
                    Switches(plan.Inside, $"{t} · {s}: детали в подсборках");
                }
            }
            Dims(DoorTypes.ReadPlan(type), $"{t}: чтение размера двери");
            Dims(FrameDimensions.ReadPlan(profile), $"{t}: чтение рамы");
        }

        // зеркальные детали и их оригиналы — по именам файлов: по ним зеркало перестраивается вслед за оригиналом
        foreach (var (mirror, original) in FrameSide.Mirrors)
        {
            Add(ContractKind.PartFile, "", mirror, "", null, "зеркальные детали");
            Add(ContractKind.PartFile, "", original, "", null, "зеркальные детали");
            // привязка: Component — зеркало, Name — оригинал; каждая конфигурация зеркала должна следить за одноимённой (MirrorCheck)
            Add(ContractKind.MirrorLink, "", mirror, original, null, "зеркало повторяет размеры оригинала");
        }

        Switches([MouldingKit.Switch(true)], "погонажный комплект");
        Configs([MouldingKit.Configuration(MouldingBase.Strip), MouldingKit.Configuration(MouldingBase.Brus)], "погонажный комплект: основа");

        // полки стоек — читаются при загрузке типа (пороги приложение больше не читает)
        foreach (var part in ProfileFlanges.Posts)
        {
            var (file, dims) = ProfileFlanges.ReadPlan(part);
            PartDims(dims.Select(d => new PartDimension(file, d, 0, null)), "полки профиля");
        }

        return items.Values.OrderBy(i => i.Kind).ThenBy(i => i.Assembly, StringComparer.Ordinal).ThenBy(i => i.Component, StringComparer.Ordinal)
                    .ThenBy(i => i.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Имя для отчёта: «сборка · компонент · размер [конфигурация]».</summary>
    public static string Label(ContractItem i)
    {
        string where = string.Join(" · ", new[] { i.Assembly, i.Component, i.Name }.Where(x => x.Length > 0));
        return i.Configuration is { } c ? $"{where} [{c}]" : where;
    }

    private static string KindTitle(ContractKind kind) => kind switch
    {
        ContractKind.Component => "Компоненты",
        ContractKind.Dimension => "Размеры деталей в сборках",
        ContractKind.PartDimension => "Размеры деталей по файлу",
        ContractKind.Configuration => "Конфигурации",
        ContractKind.MirrorLink => "Привязка зеркал к оригиналам",
        _ => "Файлы деталей",
    };

    /// <summary>Отчёт текстом: итог, затем чего нет в модели — по видам, с причиной и планом, который это имя ждёт.</summary>
    public static string Describe(ContractReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Сверка имён: проверено {r.Checked}, нет в модели {r.Missing.Count}, не удалось проверить {r.Unverified.Count} " +
                      $"(открыто без окна документов: {r.Opened}, {r.Elapsed.TotalSeconds:0.0} с).");
        void Section(string title, IReadOnlyList<ContractMiss> list)
        {
            if (list.Count == 0) return;
            sb.AppendLine().AppendLine(title);
            foreach (var group in list.GroupBy(m => m.Item.Kind).OrderBy(g => g.Key))
            {
                sb.AppendLine($"  {KindTitle(group.Key)} ({group.Count()}):");
                foreach (var m in group) sb.AppendLine($"    {Label(m.Item)} — {m.Reason} (ждёт: {m.Item.Source})");
            }
        }
        Section("НЕТ В МОДЕЛИ:", r.Missing);
        Section("НЕ ПРОВЕРЕНО:", r.Unverified);
        if (r.Notes.Count > 0)
        {
            sb.AppendLine().AppendLine("ЗАМЕЧАНИЯ:");
            foreach (var n in r.Notes) sb.AppendLine("  " + n);
        }
        return sb.ToString();
    }
}
