using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner;

public partial class App : Application
{
    /// <summary>Запуск без окна: только команда вырезов в активной сборке SolidWorks — так её вызывает макрос.</summary>
    public const string CutsArgument = "--cuts";

    /// <summary>Запуск без окна, для проверки: толщина полотна показанной двери активной сборки — в журнал. С двумя числами
    /// («--leaf 16 12») — сначала записать накладки МДФ такой толщины, снаружи и изнутри. Модель не сохраняется.</summary>
    public const string LeafArgument = "--leaf";

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains(CutsArgument, StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(await RunCutsAsync());
            return;
        }
        if (e.Args.Contains(LeafArgument, StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(await RunLeafAsync(e.Args));
            return;
        }
        Services.UiWatchdog.Start(Dispatcher);   // паузы окна — в журнал
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    // без окон и сообщений: всё в журнал — команду запускают из скрипта
    private static async Task<int> RunLeafAsync(string[] args)
    {
        var sw = new SolidWorksService();
        try
        {
            await sw.ConnectAsync(mayStart: false);
            string top = (await sw.GetTypesAsync()).Document;
            var sheets = args.Select(a => int.TryParse(a, out int mm) ? mm : 0).Where(mm => mm > 0).ToList();
            if (sheets.Count == 2)
            {
                var written = await sw.ApplyLeafMdfAsync(top, sheets[0], sheets[1]);
                Journal.Append(written.Errors.Count > 0 ? "Error" : "Info", $"--leaf · МДФ {sheets[0]} / {sheets[1]}: записано {written.Written}, без изменений {written.Same}, " +
                               $"накладок {written.Documents}, перестроение {written.Rebuild.TotalSeconds:0.0} с. {string.Join("; ", written.Errors)}");
            }
            var leaf = await sw.ReadLeafAsync(top);
            if (leaf is null) Journal.Append("Info", $"--leaf · «{top}»: накладок МДФ в показанной двери нет.");
            else
            {
                var thickness = new Model.LeafThickness(leaf.BetweenMm, leaf.OuterMdfMm, leaf.InnerMdfMm);
                Journal.Append("Info", $"--leaf · «{top}»: " + Localization.LeafText.Describe(Localization.Strings.Instance, thickness,
                                           Model.HardwareFit.Check(thickness, leaf.Hardware)).Replace(Environment.NewLine, " ") +
                                       $" Место: замок {leaf.Hardware.LockOuterMm:0.0} / {leaf.Hardware.LockInnerMm:0.0}, задвижка {leaf.Hardware.LatchInnerMm:0.0}, " +
                                       $"накладки {string.Join(", ", (leaf.Hardware.Cylinders ?? Array.Empty<Model.CylinderPlate>()).Select(p => $"{p.Name} {p.OutsideMm} / {p.InsideMm}"))}. " +
                                       $"Стоит: {string.Join(", ", leaf.Hardware.Installed)}.");
            }
            return 0;
        }
        catch (Exception ex)
        {
            Journal.Append("Error", "--leaf: " + ex.Message);
            return 2;
        }
    }

    private static async Task<int> RunCutsAsync()
    {
        var sw = new SolidWorksService();
        try
        {
            await sw.ConnectAsync(mayStart: false);
            if (!await sw.IsTurnFreeAsync()) return 0;   // макрос нажали второй раз или приложение ещё меняет вырезы — вторая команда не нужна
            await sw.ShowStatusAsync("Вирізи під фурнітуру: оновлюю…");
            var result = await sw.SyncCutsAsync();
            Journal.Append("Info", $"Макрос · вырезы под фурнитуру за {result.Elapsed.TotalSeconds:0.0} с: убрано {result.Removed.Count}, вставлено {result.Inserted.Count}. " +
                                   $"{string.Join("; ", result.Removed.Select(r => "− " + r).Concat(result.Inserted.Select(i => "+ " + i)))} Время: {result.Timing}.");
            foreach (var problem in result.Problems) Journal.Append("Error", "Макрос · вырезы: " + problem);
            await sw.ShowStatusAsync(result.Problems.Count > 0 ? $"Вирізи: проблем {result.Problems.Count} — {result.Problems[0]}"
                                   : result.Changed ? $"Вирізи оновлено: прибрано {result.Removed.Count}, вставлено {result.Inserted.Count} ({result.Elapsed.TotalSeconds:0} с)"
                                   : "Вирізи відповідають фурнітурі");
            if (result.Problems.Count == 0) return 0;
            MessageBox.Show(string.Join(Environment.NewLine, result.Problems), "Вирізи під фурнітуру", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
        catch (Exception ex)
        {
            Journal.Append("Error", "Макрос · вырезы: " + ex.Message);
            MessageBox.Show(ex.Message, "Вирізи під фурнітуру", MessageBoxButton.OK, MessageBoxImage.Error);
            return 2;
        }
        finally { sw.Disconnect(); }
    }
}
