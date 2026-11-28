using FrontDoorDesigner.ViewModels;

namespace FrontDoorDesigner.Tests;

/// <summary>Крупный вид детали: правки — в приложении сразу, в SolidWorks — одним разом при выходе (Esc).</summary>
public class SyncHoldTests
{
    // Ловит: каждая правка в крупном виде через 0,7 с уходила в SolidWorks (перестройка и сохранение — секунды на каждую)
    [Fact]
    public void Edits_wait_for_exit_and_go_once()
    {
        var hold = new SyncHold();
        Assert.True(hold.Request());          // крупный вид закрыт — отправлять сразу

        hold.Hold("было");
        Assert.False(hold.Request());         // открыт — копить
        Assert.False(hold.Request());
        Assert.True(hold.Pending);

        Assert.True(hold.Release("стало"));   // Esc — отправить один раз
        Assert.False(hold.Pending);
        Assert.False(hold.Release("стало"));  // повторный выход — нечего
    }

    [Fact]
    public void Nothing_edited_nothing_sent()
    {
        var hold = new SyncHold();
        hold.Hold("было");
        Assert.False(hold.Release("было"));
    }

    // Ловит: в крупном виде поменяли и вернули как было — после Esc всё равно шла запись в SolidWorks (секунды перестройки).
    // Пользователь: «после того как стойка отдала управление — проверить, есть ли изменения, и только потом отправить»
    [Fact]
    public void Changed_and_changed_back_sends_nothing()
    {
        var before = new FrontDoorDesigner.Model.FrameConstruction { PostPaintMm = 0.05 };
        var hold = new SyncHold();
        hold.Hold(before);
        Assert.False(hold.Request());                                     // 0,05 → 0,10
        Assert.False(hold.Request());                                     // 0,10 → 0,05
        Assert.False(hold.Release(before with { PostPaintMm = 0.05 }));    // как было — не отправлять
        Assert.False(hold.Pending);

        hold.Hold(before);
        hold.Request();
        Assert.True(hold.Release(before with { PostPaintMm = 0.1 }));      // изменилось — отправить
    }

    // Ловит: правка (порог 33: 50,1 → 51) сделана, пока шла прошлая запись; отправка отложилась, крупный вид открыли снова —
    // и при выходе «ничего не изменилось с входа»: правка так и не ушла в SolidWorks. Сравнивать — с тем, что записано
    [Fact]
    public void Edit_not_yet_written_is_sent_after_reopening()
    {
        var hold = new SyncHold();
        hold.Written("50,1");                 // в модели — 50,1
        hold.Hold("51");                      // открыли снова, правка 51 уже в настройках, но не записана
        Assert.False(hold.Request());         // отложенная запись пришла во время удержания
        Assert.True(hold.Release("51"));      // выход: в модели не то, что в настройках, — отправить

        hold.Written("51");
        hold.Hold("51");
        hold.Request();
        Assert.False(hold.Release("51"));     // уже записано — не отправлять
    }

    // Ловит: программу закрыли с открытым крупным видом (или пока выход доигрывал) — правка так и не ушла в SolidWorks
    [Fact]
    public void Closing_takes_pending_edits_out_of_the_hold()
    {
        var hold = new SyncHold();
        hold.Hold("41");
        hold.Request();                       // 31 → 41, ждёт выхода
        Assert.True(hold.Reset());            // закрытие: отправить
        Assert.True(hold.Request());          // удержания больше нет — запись идёт сразу
        Assert.False(hold.Reset());           // правок нет — нечего
    }

    // из одного крупного вида в другой (стойка → порог) — держать, пока закрыты оба
    [Fact]
    public void Nested_holds_release_on_the_last()
    {
        var hold = new SyncHold();
        hold.Hold("было");
        hold.Hold("между");                   // второй крупный вид — снимок остаётся с первого
        hold.Request();
        Assert.False(hold.Release("стало"));
        Assert.True(hold.Release("стало"));
    }
}
