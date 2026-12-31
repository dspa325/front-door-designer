using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using FrontDoorDesigner.Infrastructure;
using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.ViewModels;

/// <summary>Карточка детали на выбор: картинка из модели и название. IsWaiting — выбрана, а в SolidWorks ещё не встала.</summary>
public sealed class SwapCard : ObservableObject
{
    private readonly LockOption _option;
    private bool _selected, _waiting;

    internal SwapCard(LockOption option, Action<LockOption> pick, Func<bool> can)
    {
        _option = option;
        PickCommand = new RelayCommand(() => pick(option), can);
    }

    internal LockOption Option => _option;
    public string Title => _option.Kind == LockKind.None ? Strings.Instance["lock.none"] : _option.Title;
    public string Subtitle => _option.Kind switch
    {
        LockKind.Cylinder => Strings.Instance["kind.cylinder"],
        LockKind.Lever => Strings.Instance["kind.lever"],
        _ => "",
    };
    public string? Picture => _option.Picture is { } name ? $"pack://application:,,,/FrontDoorDesigner;component/Assets/hardware/{name}.png" : null;
    public bool HasPicture => _option.Picture is not null;
    public ICommand PickCommand { get; }
    public bool IsSelected { get => _selected; internal set => Set(ref _selected, value); }
    public bool IsWaiting { get => _waiting; internal set => Set(ref _waiting, value); }
}

/// <summary>Ряд карточек с заголовком: «Основний замок», «Додатковий замок».</summary>
public sealed class SwapGroup
{
    private readonly string _titleKey;

    internal SwapGroup(LockPlace place, Action<LockOption> pick, Func<bool> can)
    {
        Place = place;
        _titleKey = place == LockPlace.Main ? "part.mainlock" : "part.extralock";
        Cards = LockChoice.For(place).Select(o => new SwapCard(o, pick, can)).ToList();
    }

    internal LockPlace Place { get; }
    public string Title => Strings.Instance[_titleKey];
    public IReadOnlyList<SwapCard> Cards { get; }

    internal void Mark(LockOption? chosen, LockOption? installed)
    {
        foreach (var card in Cards)
        {
            card.IsSelected = card.Option == chosen;
            card.IsWaiting = card.Option == chosen && chosen != installed;
        }
    }
}
