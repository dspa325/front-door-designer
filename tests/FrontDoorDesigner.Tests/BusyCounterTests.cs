using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Идёт ли обмен с SolidWorks: по нему кнопка закрытия программы активна (красная) или нет (серая).</summary>
public class BusyCounterTests
{
    // Ловит: кнопка закрытия активна во время передачи — закрытие обрывало запись в SolidWorks. Занято, пока хоть одна
    // работа в очереди (и ожидающая, и выполняемая); сообщение — только при смене «занято / свободно»
    [Fact]
    public void Busy_while_any_work_is_queued_or_running()
    {
        var counter = new BusyCounter();
        var changes = new List<bool>();
        counter.Changed += busy => changes.Add(busy);
        Assert.False(counter.IsBusy);

        var first = counter.Enter();
        var second = counter.Enter();
        Assert.True(counter.IsBusy);
        first.Dispose();
        Assert.True(counter.IsBusy);
        second.Dispose();
        second.Dispose();   // повторное освобождение — не в счёт
        Assert.False(counter.IsBusy);

        Assert.Equal(new[] { true, false }, changes);
    }
}
