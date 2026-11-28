using System;
using System.Threading;
using System.Threading.Tasks;

namespace FrontDoorDesigner.Services;

/// <summary>Фоновый расчёт с пониженным приоритетом потока (покраска граней, картинки панели): на двух ядрах ноутбука он
/// не отнимает процессор у окна, пока SolidWorks перестраивает модель, — окно отвечает.</summary>
public static class LowPriority
{
    public static Task Run(Action work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { work(); done.SetResult(); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "LowPriority" };
        thread.Start();
        return done.Task;
    }
}
