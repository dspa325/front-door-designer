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
    private bool _selected, _waiting, _shown = true;

    internal SwapCard(SwapOption option, Action<SwapOption> pick, Func<bool> can)
    {
        Option = option;
        PickCommand = new RelayCommand(() => pick(option), can);
    }

    internal SwapOption Option { get; }
    public string Title => TitleOf(Option, Strings.Instance);
    public string Subtitle => SubtitleOf(Option, Strings.Instance);
    public string? Picture => Option.Picture is { } name ? $"pack://application:,,,/FrontDoorDesigner;component/Assets/hardware/{name}.png" : null;

    /// <summary>Вместо картинки — рисунок: стык лиштвы или «нет детали».</summary>
    public string? Sketch => Option switch
    {
        TrimOption { Configuration: TrimChoice.OnTop } => "M6,78 V6 H54 V78 H42 V18 H18 V78 Z M6,18 H18 M42,18 H54",
        TrimOption { Configuration: TrimChoice.Between } => "M6,78 V6 H54 V78 H42 V18 H18 V78 Z M18,6 V18 M42,6 V18",
        TrimOption => "M6,78 V6 H54 V78 H42 V18 H18 V78 Z M6,6 L18,18 M54,6 L42,18",
        _ when Option.Picture is null => "M22,2 A20,20 0 1 1 21.9,2 Z M8,36 L36,8",
        _ => null,
    };

    /// <summary>Рисунок детали (темнее), а не знак «ничего нет».</summary>
    public bool IsPart => Option is not (LockOption { Kind: LockKind.None } or PlateOption { Component: null });
    public ICommand PickCommand { get; }
    public bool IsSelected { get => _selected; internal set => Set(ref _selected, value); }
    public bool IsWaiting { get => _waiting; internal set => Set(ref _waiting, value); }

    /// <summary>Накладка не под тот замок, что стоит, — карточки нет.</summary>
    public bool IsShown { get => _shown; internal set => Set(ref _shown, value); }

    public static string TitleOf(SwapOption option, Strings text) => option switch
    {
        LockOption { Kind: LockKind.None } => text["lock.none"],
        LockOption o => o.Title,
        PlateOption { Component: null } => text["plate.none"],
        PlateOption p => p.Title,
        _ => option.Key,
    };

    public static string SubtitleOf(SwapOption option, Strings text) => option switch
    {
        LockOption { Kind: LockKind.Cylinder } => text["kind.cylinder"],
        LockOption { Kind: LockKind.Lever } => text["kind.lever"],
        PlateOption { Look: var look } => look.StartsWith("plate.", StringComparison.Ordinal) ? text[look] : look,
        _ => "",
    };
}

/// <summary>Ряд карточек с заголовком: «Основний замок», «Накладка додаткового замка», «Стиль лиштви».</summary>
public sealed class SwapGroup : ObservableObject
{
    private readonly string _titleKey;
    private bool _empty;

    internal SwapGroup(SwapSlot slot, string titleKey, IEnumerable<SwapOption> options, Action<SwapOption> pick, Func<bool> can)
    {
        Slot = slot;
        _titleKey = titleKey;
        Cards = options.Select(o => new SwapCard(o, pick, can)).ToList();
    }

    internal SwapSlot Slot { get; }
    public string Title => Strings.Instance[_titleKey];
    public IReadOnlyList<SwapCard> Cards { get; }

    /// <summary>Выбирать не из чего: доп. замка нет — и накладки к нему нет.</summary>
    public bool IsEmpty { get => _empty; private set => Set(ref _empty, value); }

    internal void Mark(SwapOption? chosen, SwapOption? installed, Func<SwapOption, bool> fits)
    {
        foreach (var card in Cards)
        {
            card.IsShown = fits(card.Option);
            card.IsSelected = card.Option == chosen;
            card.IsWaiting = card.Option == chosen && chosen != installed;
        }
        IsEmpty = Cards.All(c => !c.IsShown);
    }
}
