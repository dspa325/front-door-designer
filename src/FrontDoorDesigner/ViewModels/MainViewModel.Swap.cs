using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.ViewModels;

/// <summary>Быстрая смена деталей на главном экране (пользователь, 31.12.2026: «может быстрая смена той или иной детали»): замки, броненакладки,
/// лиштва. Щелчок по карточке — сразу выбор и контур на двери; в SolidWorks он уходит, когда щелчки стихли, потом — вырезы из библиотеки,
/// и дверь на экране перечитывается. Модель не сохраняется: это решает человек в SolidWorks.</summary>
public sealed partial class MainViewModel
{
    private static readonly IReadOnlyDictionary<HomeSection, SwapSlot[]> SlotsOf = new Dictionary<HomeSection, SwapSlot[]>
    {
        [HomeSection.Locks] = new[] { SwapSlot.MainLock, SwapSlot.ExtraLock },
        [HomeSection.Armor] = new[] { SwapSlot.MainPlate, SwapSlot.ExtraPlate },
        [HomeSection.Trim] = new[] { SwapSlot.Trim },
    };

    private DoorParts _parts = DoorParts.Empty;
    private readonly Dictionary<SwapSlot, SwapOption> _wanted = new();
    private DispatcherTimer? _swapTimer;
    private bool _isSwapping, _swapDone;
    private string? _swapProblem;
    private Task _swap = Task.CompletedTask;
    private Dictionary<HomeSection, IReadOnlyList<SwapGroup>>? _groups;
    private HomeSection _swapSection = HomeSection.Locks;

    /// <summary>У раздела есть карточки деталей.</summary>
    public static bool HasSwaps(HomeSection section) => SlotsOf.ContainsKey(section);

    /// <summary>Где стоят детали показанной двери.</summary>
    public DoorParts Parts => _parts;

    /// <summary>Они же, но вместо сменяемых — выбранные на карточках: SolidWorks ещё перестраивает, а на экране деталь уже новая.</summary>
    public DoorParts ShownParts
    {
        get
        {
            // «Під 45» — срез в углу: контур по нему, а не по габариту планки
            var parts = Installed(SwapSlot.Trim) is TrimOption { Configuration: TrimChoice.Mitre } mitre ? TrimShapes.With(_parts, mitre) : _parts;
            // замок — раньше накладки: накладка встаёт на его ось
            foreach (var option in _wanted.Values.OrderBy(o => o.Slot))
                parts = option switch
                {
                    LockOption o => LockShapes.With(parts, o),
                    PlateOption o => PlateShapes.With(parts, o, ChosenLock(o.Place)),
                    TrimOption o => TrimShapes.With(parts, o),
                    _ => parts,
                };
            return parts;
        }
    }

    /// <summary>Комплекты накладок, которые на экране уже заменены, — их в сцене не показывать.</summary>
    public IReadOnlyList<string> ReplacedKits => _wanted.Values.OfType<PlateOption>()
        .Select(o => _parts[o.Place == LockPlace.Main ? DoorPart.MainPlate : DoorPart.ExtraPlate]?.Component).OfType<string>().ToList();

    /// <summary>Карточки какого раздела на панели; уходя из раздела, панель гаснет с прежними.</summary>
    public HomeSection SwapSection
    {
        get => _swapSection;
        set
        {
            if (!HasSwaps(value) || !Set(ref _swapSection, value)) return;
            OnPropertyChanged(nameof(SwapGroups));
            RaiseSwap();
        }
    }

    public IReadOnlyList<SwapGroup> SwapGroups => Groups[_swapSection];

    private Dictionary<HomeSection, IReadOnlyList<SwapGroup>> Groups => _groups ??= SlotsOf.ToDictionary(p => p.Key, p => (IReadOnlyList<SwapGroup>)p.Value.Select(NewGroup).ToList());

    private SwapGroup NewGroup(SwapSlot slot)
    {
        var (title, options) = slot switch
        {
            SwapSlot.MainLock => ("part.mainlock", (IEnumerable<SwapOption>)LockChoice.Main),
            SwapSlot.ExtraLock => ("part.extralock", LockChoice.Extra),
            SwapSlot.MainPlate => ("swap.mainplate", PlateChoice.Main),
            SwapSlot.ExtraPlate => ("swap.extraplate", PlateChoice.Extra),
            _ => ("swap.trim", TrimChoice.All),
        };
        return new SwapGroup(slot, title, options, Pick, () => CanSwap(slot));
    }

    /// <summary>Деталь показанной двери можно менять отсюда. Замки и накладки — там, где вырезы полотна уже следуют за ними; лиштва — у любого типа.</summary>
    public bool CanSwap(SwapSlot slot) => slot == SwapSlot.Trim
        ? Installed(slot) is not null
        : LockChoice.CanSwap(ExternalName) && _parts[DoorPart.MainLock] is not null;

    public bool IsSwapping { get => _isSwapping; private set { if (Set(ref _isSwapping, value)) RaiseSwap(); } }

    /// <summary>Идущая смена детали: закрытие окна ждёт её.</summary>
    public Task SwapFinished => _swap;

    /// <summary>Строка под карточками: что происходит или почему выбор не прошёл.</summary>
    public string SwapStatus => _swapProblem is { } problem ? Strings.Instance[problem]
                              : IsSwapping || _wanted.Count > 0 ? Strings.Instance["swap.busy"]
                              : _swapDone ? Strings.Instance["swap.done"]
                              : !SlotsOf[_swapSection].Any(CanSwap) ? Strings.Instance["swap.no." + _swapSection.ToString().ToLowerInvariant()] : "";

    public bool SwapFailed => _swapProblem is not null;

    private void RaiseSwap()
    {
        foreach (string name in new[] { nameof(SwapStatus), nameof(SwapFailed) }) OnPropertyChanged(name);
    }

    /// <summary>Что стоит в показанной двери; деталь не из списка — null.</summary>
    public SwapOption? Installed(SwapSlot slot) => slot switch
    {
        SwapSlot.MainLock => LockChoice.Installed(LockPlace.Main, _parts[DoorPart.MainLock]?.Component),
        SwapSlot.ExtraLock => LockChoice.Installed(LockPlace.Extra, _parts[DoorPart.ExtraLock]?.Component),
        SwapSlot.MainPlate => PlateChoice.Installed(LockPlace.Main, _parts[DoorPart.MainPlate]?.Component),
        SwapSlot.ExtraPlate => _parts[DoorPart.ExtraLock] is null ? null : PlateChoice.Installed(LockPlace.Extra, _parts[DoorPart.ExtraPlate]?.Component),
        _ => TrimShapes.StyleOf(_parts),
    };

    private SwapOption? Chosen(SwapSlot slot) => _wanted.GetValueOrDefault(slot) ?? Installed(slot);

    private LockOption? ChosenLock(LockPlace place) => Chosen(place == LockPlace.Main ? SwapSlot.MainLock : SwapSlot.ExtraLock) as LockOption;

    // к выбранному замку: накладка другого рода не предлагается
    private bool Fits(SwapOption option) => option is not PlateOption plate || ChosenLock(plate.Place) is not { } own || PlateChoice.Fits(plate, own.Kind);

    // новая геометрия на экране — детали и выбранные карточки по ней
    private void ReadParts()
    {
        _parts = DoorParts.Of(_externalModel);
        OnPropertyChanged(nameof(Parts));
        MarkCards();
    }

    private void MarkCards()
    {
        foreach (var slot in _wanted.Keys.ToList())
            if (_wanted[slot] == Installed(slot) || !Fits(_wanted[slot])) _wanted.Remove(slot);
        bool known = _parts[DoorPart.MainLock] is not null;
        foreach (var group in Groups.Values.SelectMany(g => g))
            group.Mark(known || group.Slot == SwapSlot.Trim ? Chosen(group.Slot) : null, known || group.Slot == SwapSlot.Trim ? Installed(group.Slot) : null, Fits);
        OnPropertyChanged(nameof(ShownParts));
        RaiseSwap();
    }

    private void Pick(SwapOption option)
    {
        _swapProblem = null;
        _swapDone = false;
        if (!_sw.IsConnected)
        {
            _swapProblem = "swap.offline";
            RaiseSwap();
            return;
        }
        _wanted[option.Slot] = option;
        MarkCards();
        if (_swapTimer is null)
        {
            _swapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _swapTimer.Tick += (_, _) => TrySwap();
        }
        _swapTimer.Stop();
        _swapTimer.Start();
    }

    // SolidWorks занят записью, вырезами или чтением — следующая попытка через 0,6 с
    private void TrySwap()
    {
        if (IsSwapping || IsCutting || _syncing || IsTypeLoading) return;
        _swapTimer!.Stop();
        if (_wanted.Count > 0) _ = _swap = SwapAsync();
    }

    // проверка — не повод ронять смену: не ответил SolidWorks — запись в журнал
    private async Task<IReadOnlyList<string>> WrongAfterSwapAsync()
    {
        try { return await _sw.WrongAfterSwapAsync(_typesDocument); }
        catch (Exception ex) { AddLog("Смена детали: проверка после смены — " + ShortError(ex), LogLevel.Warn); return Array.Empty<string>(); }
    }

    private static string LogName(SwapOption option) => option switch
    {
        LockOption o => $"{LockChoice.ComponentOf(o.Place)} — «{o.Configuration}»",
        PlateOption o => $"накладка {(o.Place == LockPlace.Main ? "осн." : "доп.")} замка — «{o.Component ?? "без накладки"}»",
        _ => $"{TrimChoice.Component} — «{option.Key}»",
    };

    private async Task SwapAsync()
    {
        if (!_sw.IsConnected || Types.FirstOrDefault(t => t.IsActive) is not { } shown || !_wanted.Keys.All(CanSwap)) { _wanted.Clear(); MarkCards(); return; }
        var wanted = _wanted.Values.OrderBy(o => o.Slot).ToList();
        IsSwapping = true;
        _syncing = true;   // запись размера ждёт
        SyncState = SyncState.Syncing;
        bool written = false, warned = false;
        try
        {
            var result = await _sw.ApplySwapAsync(_typesDocument, shown.Name, wanted);
            written = true;
            _lastSync = DateTime.Now;
            AddLog($"Смена детали: {string.Join(", ", wanted.Select(LogName))}; перестроение {result.Rebuild.TotalSeconds:0.0} с. Модель не сохранена.", LogLevel.Ok);
        }
        catch (Exception ex) when (SolidWorksService.IsDisconnect(ex))
        {
            _syncing = false;
            _wanted.Clear();
            IsSwapping = false;
            OnDisconnected();
            MarkCards();
            return;
        }
        catch (Exception ex)
        {
            AddLog("Смена детали: " + ShortError(ex), LogLevel.Error);
            _swapProblem = "swap.failed";
        }
        finally { _syncing = false; }

        try
        {
            if (written)
            {
                // вырезы прежнего замка и накладки — прочь, новых — на место; если они менялись, дверь перечитана там же.
                // Под лиштву библиотечных вырезов нет: её отверстия в стойках ведут уравнения модели
                var before = _externalModel;
                if (wanted.Any(o => o.Slot != SwapSlot.Trim)) await (_cuts = SyncCutsAsync(byHand: false));
                if (_sw.IsConnected && await WrongAfterSwapAsync() is { Count: > 0 } wrong)
                {
                    warned = true;
                    AddLog($"Смена детали: после смены в модели неверно: {string.Join("; ", wrong.Take(10))}.", LogLevel.Error);
                }
                if (ReferenceEquals(before, _externalModel) && _sw.IsConnected) await LoadTypeAsync(shown);
            }
            // выбранное этой записью, но не вставшее — не держать на карточке: на ней то, что в модели
            foreach (var option in wanted)
                if (_wanted.GetValueOrDefault(option.Slot) == option && Installed(option.Slot) != option)
                {
                    _wanted.Remove(option.Slot);
                    _swapProblem = "swap.failed";
                }
            _swapDone = written && _swapProblem is null;
            if (_swapDone && warned) _swapProblem = "swap.check";
        }
        finally
        {
            IsSwapping = false;
            UpdateConnectedState();
            MarkCards();
        }
        if (_wanted.Count > 0) { _swapTimer!.Stop(); _swapTimer.Start(); }   // пока шла запись, выбрали другое
    }
}
