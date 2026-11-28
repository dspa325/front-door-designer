using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace FrontDoorDesigner.Services;

/// <summary>Сторож окна: фоновый поток каждые 100 мс спрашивает окно; не отвечало дольше 0,5 с — запись в журнал «Окно не
/// отвечало N мс». После ~5 с Windows подменяет зависшее окно «призраком» с обычной рамкой — окно дёргается.</summary>
public static class UiWatchdog
{
    public static void Start(Dispatcher ui)
    {
        var thread = new Thread(() =>
        {
            while (!ui.HasShutdownStarted)
            {
                var clock = Stopwatch.StartNew();
                var answered = new ManualResetEventSlim();
                ui.BeginInvoke(DispatcherPriority.Send, () => answered.Set());
                while (!answered.Wait(100))
                    if (ui.HasShutdownStarted) return;
                long ms = clock.ElapsedMilliseconds;
                if (ms >= 500) Journal.Append("Warn", $"Окно не отвечало {ms} мс");
                Thread.Sleep(100);
            }
        }) { IsBackground = true, Name = "UiWatchdog" };
        thread.Start();
    }
}
