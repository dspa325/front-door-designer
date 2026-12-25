using FrontDoorDesigner.Infrastructure;

namespace FrontDoorDesigner.ViewModels;

/// <summary>Тип двери — конфигурация сборки SolidWorks.</summary>
public sealed class SwTypeItem : ObservableObject
{
    private bool _isActive, _isBusy;

    public SwTypeItem(string name)
    {
        Name = name;
    }

    public string Name { get; }

    /// <summary>Активная конфигурация в SolidWorks.</summary>
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    public bool IsBusy { get => _isBusy; set => Set(ref _isBusy, value); }
}

/// <summary>Состояние Live Sync с SolidWorks.</summary>
public enum SyncState { Disconnected, Connecting, Live, Syncing, NoDocument, Paused, Error }

/// <summary>Индикатор связи у названия: Off — нет связи (серый), Idle — ожидание (оранжевый), Busy — идёт передача (зелёный),
/// Hung — завис (красный: ошибка или обмен дольше 90 с).</summary>
public enum LinkIndicator { Off, Idle, Busy, Hung }

public sealed record GlobalVariable(string Name, int Value)
{
    /// <summary>Правая часть уравнения SolidWorks: число без суффикса единиц, в единицах документа (ММГС — мм).
    /// С суффиксом «mm» SolidWorks отклонял уравнение глобальной переменной.</summary>
    public string SwExpression => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public enum LogLevel { Info, Ok, Warn, Error }
