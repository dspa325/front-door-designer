using FrontDoorDesigner.ViewModels;

namespace FrontDoorDesigner.Tests;

/// <summary>Индикатор связи с SolidWorks (пользователь, 16.11.2026): зелёный — идёт передача, оранжевый — ожидание, красный —
/// завис (ошибка или обмен дольше 90 с), серый — нет связи.</summary>
public class LinkIndicatorTests
{
    // Ловит: ожидание показано зелёным, долгий обмен — не красным, ошибка — не красным
    [Theory]
    [InlineData(false, SyncState.Disconnected, false, 0, LinkIndicator.Off)]
    [InlineData(false, SyncState.Connecting, false, 0, LinkIndicator.Idle)]
    [InlineData(true, SyncState.Live, false, 0, LinkIndicator.Idle)]
    [InlineData(true, SyncState.Paused, false, 0, LinkIndicator.Idle)]
    [InlineData(true, SyncState.Syncing, true, 5, LinkIndicator.Busy)]
    [InlineData(true, SyncState.Live, true, 50, LinkIndicator.Busy)]
    [InlineData(true, SyncState.Syncing, true, 91, LinkIndicator.Hung)]
    [InlineData(true, SyncState.Error, false, 0, LinkIndicator.Hung)]
    public void Indicator_reflects_transfer(bool connected, SyncState state, bool busy, int busySeconds, LinkIndicator expected) =>
        Assert.Equal(expected, MainViewModel.LinkOf(connected, state, busy, TimeSpan.FromSeconds(busySeconds)));
}
