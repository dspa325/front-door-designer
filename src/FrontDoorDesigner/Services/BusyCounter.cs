using System;
using System.Threading;

namespace FrontDoorDesigner.Services;

/// <summary>Сколько работ сейчас в очереди к SolidWorks (ожидающих и выполняемых). Занято, пока есть хоть одна; Changed —
/// только при смене «занято / свободно» (вызывается в потоке, где сменилось). По нему кнопка закрытия программы активна или нет.</summary>
public sealed class BusyCounter
{
    private int _count;

    public bool IsBusy => Volatile.Read(ref _count) > 0;

    public event Action<bool>? Changed;

    /// <summary>Работа встала в очередь; Dispose — закончилась (повторный Dispose не в счёт).</summary>
    public IDisposable Enter()
    {
        if (Interlocked.Increment(ref _count) == 1) Changed?.Invoke(true);
        return new Ticket(this);
    }

    private void Exit()
    {
        if (Interlocked.Decrement(ref _count) == 0) Changed?.Invoke(false);
    }

    private sealed class Ticket(BusyCounter owner) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) owner.Exit();
        }
    }
}
