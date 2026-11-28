namespace FrontDoorDesigner.ViewModels;

/// <summary>Удержание Live Sync, пока открыт крупный вид детали: правки видны в приложении сразу, в SolidWorks уходят одним
/// разом после выхода (Esc) — и только если настройки и правда изменились (поменяли и вернули как было — не отправлять).
/// Вложенные удержания (из одного крупного вида в другой) — до выхода из последнего; снимок — с первого входа.</summary>
public sealed class SyncHold
{
    private int _holds;
    private object? _before, _written;

    /// <summary>Записано в SolidWorks: настройки, с которыми прошла последняя запись. При выходе сравнивается с ними —
    /// правка, сделанная во время прошлой записи и отложенная, не теряется оттого, что с входа ничего не менялось.</summary>
    public void Written(object config) => _written = config;

    /// <summary>За время удержания были правки — при выходе сравнить и, если изменилось, отправить.</summary>
    public bool Pending { get; private set; }

    /// <summary>Вход в крупный вид: before — настройки на входе (сравниваются при выходе по значению).</summary>
    public void Hold(object before)
    {
        if (_holds++ == 0) _before = before;
    }

    /// <summary>Правка: можно ли отправлять сейчас (нет — запомнить до выхода).</summary>
    public bool Request()
    {
        if (_holds == 0) return true;
        Pending = true;
        return false;
    }

    /// <summary>Закрытие программы: удержание снимается целиком (крупный вид ещё открыт или выход доигрывает); true — за
    /// время удержания были правки, их надо отправить сейчас.</summary>
    public bool Reset()
    {
        bool pending = Pending;
        _holds = 0;
        Pending = false;
        _before = null;
        return pending;
    }

    /// <summary>Выход: true — правки были и настройки отличаются от записанных в SolidWorks (до первой записи — от тех, что
    /// на входе), — отправить сейчас.</summary>
    public bool Release(object now)
    {
        if (_holds == 0 || --_holds > 0) return false;
        bool send = Pending && !Equals(_written ?? _before, now);
        Pending = false;
        _before = null;
        return send;
    }
}
