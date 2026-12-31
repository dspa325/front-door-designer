using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.ViewModels;

/// <summary>Быстрая смена замков на главном экране (пользователь, 31.12.2026: «может быстрая смена той или иной детали»).
/// Щелчок по карточке — сразу выбор; в SolidWorks он уходит, когда щелчки стихли: замок — конфигурацией своей сборки, за ним накладка
/// и засувка (уравнения модели), потом вырезы из библиотеки, и дверь на экране перечитывается. Модель не сохраняется.</summary>
public sealed partial class MainViewModel
{
    private DoorParts _parts = DoorParts.Empty;
    private readonly Dictionary<LockPlace, LockOption> _wantedLocks = new();
    private DispatcherTimer? _swapTimer;
    private bool _isSwapping, _swapDone;
    private string? _swapProblem;
    private Task _swap = Task.CompletedTask;
    private IReadOnlyList<SwapGroup>? _lockGroups;

    /// <summary>Где стоят детали показанной двери.</summary>
    public DoorParts Parts => _parts;

    /// <summary>Они же, но замки — выбранные на карточках: SolidWorks ещё перестраивает, а на экране замок уже новый.</summary>
    public DoorParts ShownParts => _wantedLocks.Values.Aggregate(_parts, LockShapes.With);

    public IReadOnlyList<SwapGroup> LockGroups =>
        _lockGroups ??= new[] { LockPlace.Main, LockPlace.Extra }.Select(p => new SwapGroup(p, PickLock, () => CanSwapLocks)).ToList();

    /// <summary>У показанной двери замки можно менять отсюда.</summary>
    public bool CanSwapLocks => LockChoice.CanSwap(ExternalName) && _parts[DoorPart.MainLock] is not null;

    public bool IsSwapping { get => _isSwapping; private set { if (Set(ref _isSwapping, value)) RaiseSwap(); } }

    /// <summary>Идущая смена замка: закрытие окна ждёт её.</summary>
    public Task SwapFinished => _swap;

    /// <summary>Строка под карточками: что происходит или почему выбор не прошёл.</summary>
    public string SwapStatus => _swapProblem is { } problem ? Strings.Instance[problem]
                              : IsSwapping || _wantedLocks.Count > 0 ? Strings.Instance["swap.busy"]
                              : _swapDone ? Strings.Instance["swap.done"]
                              : !CanSwapLocks ? Strings.Instance["swap.only100"] : "";

    public bool HasSwapStatus => SwapStatus.Length > 0;
    public bool SwapFailed => _swapProblem is not null;

    private void RaiseSwap()
    {
        foreach (string name in new[] { nameof(CanSwapLocks), nameof(SwapStatus), nameof(HasSwapStatus), nameof(SwapFailed) }) OnPropertyChanged(name);
    }

    private LockOption? InstalledLock(LockPlace place) =>
        LockChoice.Installed(place, _parts[place == LockPlace.Main ? DoorPart.MainLock : DoorPart.ExtraLock]?.Component);

    // новая геометрия на экране — детали и выбранные карточки по ней
    private void ReadParts()
    {
        _parts = DoorParts.Of(_externalModel);
        OnPropertyChanged(nameof(Parts));
        MarkLocks();
    }

    private void MarkLocks()
    {
        foreach (var place in _wantedLocks.Keys.ToList())
            if (_wantedLocks[place] == InstalledLock(place)) _wantedLocks.Remove(place);
        foreach (var group in LockGroups)
        {
            var installed = _parts[DoorPart.MainLock] is null ? null : InstalledLock(group.Place);
            group.Mark(_wantedLocks.GetValueOrDefault(group.Place) ?? installed, installed);
        }
        OnPropertyChanged(nameof(ShownParts));
        RaiseSwap();
    }

    private void PickLock(LockOption option)
    {
        _swapProblem = null;
        _swapDone = false;
        if (!_sw.IsConnected)
        {
            _swapProblem = "swap.offline";
            RaiseSwap();
            return;
        }
        _wantedLocks[option.Place] = option;
        MarkLocks();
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
        if (_wantedLocks.Count > 0) _ = _swap = SwapLocksAsync();
    }

    // проверка — не повод ронять смену: не ответил SolidWorks — запись в журнал
    private async Task<IReadOnlyList<string>> WrongAfterSwapAsync()
    {
        try { return await _sw.WrongAfterSwapAsync(_typesDocument); }
        catch (Exception ex) { AddLog("Замки: проверка после смены — " + ShortError(ex), LogLevel.Warn); return Array.Empty<string>(); }
    }

    private async Task SwapLocksAsync()
    {
        if (!_sw.IsConnected || Types.FirstOrDefault(t => t.IsActive) is not { } shown || !CanSwapLocks) { _wantedLocks.Clear(); MarkLocks(); return; }
        var wanted = _wantedLocks.Values.ToList();
        IsSwapping = true;
        _syncing = true;   // запись размера ждёт
        SyncState = SyncState.Syncing;
        bool written = false, warned = false;
        try
        {
            var result = await _sw.ApplyLocksAsync(_typesDocument, shown.Name, wanted);
            written = true;
            _lastSync = DateTime.Now;
            AddLog($"Замки: {string.Join(", ", wanted.Select(o => $"{LockChoice.ComponentOf(o.Place)} — «{o.Configuration}»"))}; перестроение {result.Rebuild.TotalSeconds:0.0} с. Модель не сохранена.", LogLevel.Ok);
        }
        catch (Exception ex) when (SolidWorksService.IsDisconnect(ex))
        {
            _syncing = false;
            _wantedLocks.Clear();
            IsSwapping = false;
            OnDisconnected();
            MarkLocks();
            return;
        }
        catch (Exception ex)
        {
            AddLog("Замки: " + ShortError(ex), LogLevel.Error);
            _swapProblem = "swap.failed";
        }
        finally { _syncing = false; }

        try
        {
            if (written)
            {
                // вырезы прежнего замка — прочь, нового — на место; если они менялись, дверь перечитана там же
                var before = _externalModel;
                await (_cuts = SyncCutsAsync(byHand: false));
                if (_sw.IsConnected && await WrongAfterSwapAsync() is { Count: > 0 } wrong)
                {
                    warned = true;
                    AddLog($"Замки: после смены в модели неверно: {string.Join("; ", wrong.Take(10))}.", LogLevel.Error);
                }
                if (ReferenceEquals(before, _externalModel) && _sw.IsConnected) await LoadTypeAsync(shown);
            }
            // выбранное этой записью, но не вставшее — не держать на карточке: на ней то, что в модели
            foreach (var option in wanted)
                if (_wantedLocks.GetValueOrDefault(option.Place) == option && InstalledLock(option.Place) != option)
                {
                    _wantedLocks.Remove(option.Place);
                    _swapProblem = "swap.failed";
                }
            _swapDone = written && _swapProblem is null;
            if (_swapDone && warned) _swapProblem = "swap.check";
        }
        finally
        {
            IsSwapping = false;
            UpdateConnectedState();
            MarkLocks();
        }
        if (_wantedLocks.Count > 0) { _swapTimer!.Stop(); _swapTimer.Start(); }   // пока шла запись, выбрали другой
    }
}
