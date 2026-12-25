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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains(CutsArgument, StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(await RunCutsAsync());
            return;
        }
        Services.UiWatchdog.Start(Dispatcher);   // паузы окна — в журнал
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow = new MainWindow();
        MainWindow.Show();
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
