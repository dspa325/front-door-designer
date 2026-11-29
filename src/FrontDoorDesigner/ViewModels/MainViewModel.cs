using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using FrontDoorDesigner.Infrastructure;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.ViewModels;

public sealed class MainViewModel : ObservableObject
{

    private readonly SolidWorksService _sw = new();
    private DoorConfiguration _config = new();
    // последние настройки каждого типа (фурнитура, петли, отделка…) — переживают перезапуск
    private readonly Dictionary<string, DoorConfiguration> _remembered = LastConfigStore.Load(LastConfigStore.DefaultPath);
    private RenderMode _mode = RenderMode.Realistic;
    private bool _showDimensions, _showGrid = true, _showSection;
    private SceneBackdrop _backdrop = SceneBackdrop.Scene;
    // превью открывается видом из помещения
    private ViewPreset _view = ViewPreset.Inside;
    private string? _selectedPart;
    private int _triangles;
    private FinishZone _zone = FinishZone.Overlay;
    private FinishFilter _finishFilter = FinishFilter.All;
    private string _finishSearch = "";
    private bool _isSwConnected;
    private readonly DispatcherTimer _syncDebounce;
    private readonly DispatcherTimer _heartbeat;
    private readonly DispatcherTimer _syncClock;
    private SyncState _syncState = SyncState.Disconnected;
    private bool _liveSyncEnabled = true;
    private string? _activeDocument;
    private bool _hasDoorVariables;
    private DateTime? _lastSync;
    private string _syncError = "";
    private string _revision = "";
    private bool _probing, _syncing, _pendingSync, _autoConnectTried;
    private SwTypeItem? _selectedType;
    private string _typesDocument = "";
    private string _typesPath = "";   // файл сборки: рядом с ним ищутся фото типов
    private FittedModel? _externalModel;
    private FittedModel? _baseModel;   // геометрия типа как она пришла из SolidWorks — растяжка всегда от неё
    private int? _profileMm;           // серия профиля типа в сцене — по ней монтажный размер переводится в раму
    private (HingeSide Side, int Count)? _modelHinges;   // петли в загруженной из SolidWorks модели сцены
    // модели сцены, уже загруженные из SolidWorks для типа в сцене, по стороне и количеству петель:
    // повторное переключение — мгновенно (размеры догоняет растяжка)
    private readonly Dictionary<(HingeSide Side, int Count), FittedModel> _sceneModels = new();
    private int? _modelSill;              // порог в загруженной из SolidWorks модели сцены (null — не известен)
    // дверь 100: в какой конфигурации каждая деталь рамы, полотна и накладок (читается при загрузке типа) — туда и пишутся размеры
    private IReadOnlyDictionary<string, string> _partConfigs = new Dictionary<string, string>();
    // тип в сцене по таблице типов (DoorTypes): по нему пишутся и читаются ширина и высота; нет в таблице — размеры деталей не пишутся
    private DoorType? _doorType;
    private (bool On, MouldingBase Base)? _modelKit;   // погонажный комплект в модели сцены: включён ли и основа (null — нет в сборке)
    private string? _appearanceDir;       // папка внешних видов, для которой файлы .p2m уже созданы
    private PowderZone _powderZone = PowderZone.Frame;
    private IReadOnlyList<SillCard>? _sillCards;

    private FittedModel? CachedScene((HingeSide Side, int Count) key)
    {
        if (_sceneModels.TryGetValue(key, out var model)) return model;
        if (key.Count == 2 && _sceneModels.TryGetValue((key.Side, 3), out var three))   // две петли = три без средней
            return _sceneModels[key] = three with { Meshes = three.Meshes.Where(m => !FrameHinges.IsMiddleHingePart(m.Name)).ToList() };
        return null;
    }
    private string? _externalName;
    private string _rebuildInfo = "Перестроение: —";
    private List<GlobalVariable> _variables = new();
    private List<PropertyRow> _partProperties = new();
    private string _partTitle = "";

    /// <summary>Программу можно закрыть: нет обмена с SolidWorks (пользователь: «нет передачи — кнопка активна и светится красным,
    /// есть — серая и неактивная»).</summary>
    // ===== Индикатор связи у названия (пользователь, 16.11.2026): зелёный — передаёт, оранжевый — ожидание, красный — завис =====

    /// <summary>Обмен дольше этого — «завис» (самые долгие нормальные: развёртка полотна ~50 с, смена стороны ~25 с).</summary>
    public static readonly TimeSpan HungAfter = TimeSpan.FromSeconds(90);

    public static LinkIndicator LinkOf(bool connected, SyncState state, bool busy, TimeSpan busyFor) =>
        state == SyncState.Error ? LinkIndicator.Hung
        : busy && busyFor > HungAfter ? LinkIndicator.Hung
        : busy ? LinkIndicator.Busy
        : connected || state == SyncState.Connecting ? LinkIndicator.Idle
        : LinkIndicator.Off;

    private DateTime? _busySince;
    private readonly System.Windows.Threading.DispatcherTimer _linkTimer;
    private LinkIndicator _link = LinkIndicator.Off;

    public LinkIndicator Link
    {
        get => _link;
        private set => Set(ref _link, value);
    }

    private void UpdateLink() =>
        Link = LinkOf(IsSwConnected, SyncState, !CanClose, _busySince is { } t ? DateTime.Now - t : TimeSpan.Zero);

    public bool CanClose
    {
        get => _canClose;
        private set => Set(ref _canClose, value);
    }
    private bool _canClose = true;
    private readonly System.Windows.Threading.DispatcherTimer _closeIdle;

    public MainViewModel()
    {
        // кнопка закрытия: обмен с SolidWorks начался — сразу неактивна; закончился — активна после 0,4 с тишины (короткие
        // обращения идут подряд — иначе кнопка мигала бы на каждом)
        _closeIdle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _closeIdle.Tick += (_, _) => { _closeIdle.Stop(); if (!_sw.Transfer.IsBusy) { CanClose = true; _busySince = null; UpdateLink(); } };
        _sw.Transfer.Changed += busy => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_sw.Transfer.IsBusy) { _closeIdle.Stop(); CanClose = false; _busySince ??= DateTime.Now; UpdateLink(); }
            else { _closeIdle.Stop(); _closeIdle.Start(); }
        });
        // долгий обмен — красным: проверка раз в 2 с
        _linkTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _linkTimer.Tick += (_, _) => UpdateLink();
        _linkTimer.Start();

        FinishesView = new ListCollectionView(Catalog.Finishes.ToList()) { Filter = FilterFinish };

        ConnectCommand = new AsyncRelayCommand(ConnectAsync);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync);
        ToggleDoorCommand = new RelayCommand(() =>
        {
            IsDoorOpen = !IsDoorOpen;
            // модель с пределом «Відкривання» — и в SolidWorks: открыть на 110°, закрыть
            // пока выключено: закрывание шло через внутреннюю сторону, полотно отрывалось от петли (09.11.2026)
            if (MoveLeafInSolidWorks && double.IsFinite(LeafPoseDegrees) && _sw.IsConnected) _ = MoveLeafAsync(IsDoorOpen ? DoorOpenSwDegrees : 0);
        });
        PrevTypeCommand = new RelayCommand(() => StepType(-1), () => Types.Count > 1 && !IsTypeLoading);
        NextTypeCommand = new RelayCommand(() => StepType(1), () => Types.Count > 1 && !IsTypeLoading);
        TurnHomeSideCommand = new RelayCommand(() => HomeView = OtherSide(HomeView));
        ToggleHingeCommand = new RelayCommand(() => Hinge = OtherHinge(Hinge));
        ToggleSwingCommand = new RelayCommand(() => Swing = OtherSwing(Swing));
        RefreshTypeCommand = new RelayCommand(() => _ = RefreshTypeAsync());   // кнопка не гаснет на время чтения — она в это время зелёная
        ToggleLiveSyncCommand = new RelayCommand(() => LiveSyncEnabled = !LiveSyncEnabled);
        SyncIndicatorCommand = new AsyncRelayCommand(async () =>
        {
            if (!_sw.IsConnected) await ConnectAsync();
            else LiveSyncEnabled = !LiveSyncEnabled;
        });

        // Live Sync: изменения уходят в SolidWorks через 0,7 с после последней правки,
        // раз в 3 с проверяется связь и активный документ, раз в секунду обновляется «N с назад»
        _syncDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _syncDebounce.Tick += async (_, _) =>
        {
            _syncDebounce.Stop();
            // картинки панели ещё считаются (после загрузки) — запись подождёт их, не дольше 15 с: SolidWorks при записи
            // занимает процессор, и карточки стоек на двух ядрах считались ~7 с вместо ~1
            if (!_syncAfter.IsCompleted) await Task.WhenAny(_syncAfter, Task.Delay(TimeSpan.FromSeconds(15)));
            await LiveSyncAsync();
        };
        _heartbeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _heartbeat.Tick += async (_, _) => await HeartbeatAsync();
        _syncClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _syncClock.Tick += (_, _) =>
        {
            if (_lastSync is not null && SyncState == SyncState.Live) RaiseSyncChanged();
        };

        RebuildDerived();
        AddLog("Готово к работе. Если SolidWorks запущен, подключение произойдёт автоматически.", LogLevel.Info);
        _heartbeat.Start();
        _syncClock.Start();
        _ = HeartbeatAsync();
    }

    // ===== Команды =====
    public ICommand ConnectCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand ToggleDoorCommand { get; }
    public ICommand PrevTypeCommand { get; }
    public ICommand NextTypeCommand { get; }
    /// <summary>Домик на главном экране: каждый щелчок разворачивает дверь — «Снаружи» ↔ «Внутри».</summary>
    public ICommand TurnHomeSideCommand { get; }

    /// <summary>Значок под «180°» на главном экране: петли слева ↔ справа.</summary>
    public ICommand ToggleHingeCommand { get; }

    /// <summary>Значок под «180°» на главном экране: открывание внутрь ↔ наружу.</summary>
    public ICommand ToggleSwingCommand { get; }
    /// <summary>Главный экран: перечитать дверь из SolidWorks (добавили или подвинули детали) — без перезапуска приложения.</summary>
    public ICommand RefreshTypeCommand { get; }
    public ICommand ToggleLiveSyncCommand { get; }
    public ICommand SyncIndicatorCommand { get; }

    // ===== Конфигурация =====
    public DoorConfiguration Config
    {
        get => _config;
        private set
        {
            var old = _config;
            if (!Set(ref _config, value)) return;
            RebuildDerived();
            // цвет рамы, полотна, материал порога или краска (есть / нет) сменились — модели сцены перекрашиваются сразу
            if (_baseModel is not null &&
                (ConstructionLook.Key(old.FrameSpec), old.LeafFinishId, old.ArchitraveFinishId) !=
                (ConstructionLook.Key(value.FrameSpec), value.LeafFinishId, value.ArchitraveFinishId))
            {
                _baseModel = Paint(_baseModel);
                foreach (var key in _sceneModels.Keys.ToList()) _sceneModels[key] = Paint(_sceneModels[key]);
                if (ExternalModel is not null) ExternalModel = Paint(ExternalModel);
            }
            foreach (var card in _sillCards ?? Array.Empty<SillCard>()) card.Refresh();
            // модель из SolidWorks следует за размерами двери (растяжка от исходной геометрии), проём — за моделью;
            // в полях — монтажный размер из заказа, рама по ушкам получается по таблице серии (S63: ширина +2 мм)
            if (_baseModel is not null && ExternalModel is not null)
            {
                // петли сменились: если модель с такими петлями уже была (или «2» получается из «3») — сразу, без SolidWorks
                bool swapped = false;
                var hinges = (value.Hinge, value.HingeCount);
                if (_modelHinges is { } shown && shown != hinges && CachedScene(hinges) is { } cached)
                {
                    _baseModel = cached;
                    _modelHinges = hinges;
                    swapped = true;
                }
                var (orderFrameWidth, orderFrameHeight) = MountingSize.ToFrame(_profileMm, value.WidthMm, value.HeightMm);
                var (targetWidth, targetHeight) = SceneTarget(_sceneOrigin, orderFrameWidth, orderFrameHeight);
                var (frameWidth, frameHeight) = ModelFitter.FrameSize(ExternalModel);
                if (swapped || Math.Abs(frameWidth - targetWidth) > 0.5 || Math.Abs(frameHeight - targetHeight) > 0.5)
                    ExternalModel = ModelFitter.StretchToFrame(_baseModel, targetWidth, targetHeight);
            }
            OnPropertyChanged(string.Empty);
            ScheduleLiveSync();
        }
    }

    public DoorLayout Layout => new(Config.WidthMm, Config.HeightMm, Config.Construction);
    public DoorModel ModelInfo => Catalog.FindModel(Config.ModelCode);
    public Finish LeafFinish => Catalog.FindFinish(Config.LeafFinishId);
    public Finish FrameFinish => PowderColors.AsFinish(Config.FrameSpec.FrameColor);
    public Finish ArchitraveFinish => Catalog.FindFinish(Config.ArchitraveFinishId);

// ===== Шаг 1: модель =====
    public IReadOnlyList<DoorModel> Models => Catalog.Models;

    public DoorModel SelectedModel
    {
        get => ModelInfo;
        set
        {
            if (value is not null) Config = Config with { ModelCode = value.Code };
        }
    }

    // ===== Главный экран (в стиле Tesla): дверь под углом, сверху — тип, справа — «Снаружи / Внутри» =====
    private ViewPreset _homeView = ViewPreset.HomeOutside;
    private bool _isDoorOpen;

    /// <summary>Дверь на главном экране открыта (замок в строке сверху: открытый замок — открыть дверь).</summary>
    /// <summary>На сколько открыто полотно в модели SolidWorks, ° (0 — закрыто); NaN — не известно. Открыто — замок в окне
    /// открыт и полотно в сцене стоит так же (пользователь: «если полотно в SolidWorks открыто, замок должен быть открытым»).</summary>
    public double LeafOpenDegrees
    {
        get => _leafOpenDegrees;
        private set => Set(ref _leafOpenDegrees, value);
    }
    private double _leafOpenDegrees = double.NaN;

    /// <summary>Угол полотна в SolidWorks, когда из модели брались сетки сцены (полотно в сцене стоит так), °; NaN — не известен
    /// (тогда в SolidWorks замком не открываем).</summary>
    public double LeafPoseDegrees
    {
        get => _leafPoseDegrees;
        private set { if (Set(ref _leafPoseDegrees, value)) OnPropertyChanged(nameof(DoorOpenDegrees)); }
    }
    private double _leafPoseDegrees = double.NaN;

    /// <summary>Замок поворачивает полотно и в SolidWorks (значением предела «Відкривання» — только наружу).</summary>
    private const bool MoveLeafInSolidWorks = true;

    /// <summary>Открыть замком в SolidWorks — на столько (пользователь: «110°»; предел модели — 0…110°).</summary>
    public const double DoorOpenSwDegrees = 110;

    /// <summary>На сколько полотно открыто в сцене, когда замок открыт: модель с пределом — как в SolidWorks, иначе — 75°.</summary>
    public double DoorOpenDegrees => double.IsFinite(LeafPoseDegrees) ? DoorOpenSwDegrees : Rendering.LeafSwing.OpenAngle;

    // угол полотна — до показа новой модели: сцена строится уже с ним, замок — по нему
    private async Task ReadLeafAngleAsync()
    {
        double deg;
        try { deg = await _sw.ReadLeafOpenAngleAsync(); }
        catch (Exception ex) when (!SolidWorksService.IsDisconnect(ex)) { deg = double.NaN; }
        LeafOpenDegrees = deg;
        LeafPoseDegrees = deg;
        if (double.IsFinite(deg)) IsDoorOpen = deg > 1;
    }

    // замок в окне — полотно и в SolidWorks (в фоне: перестройка — секунды)
    private async Task MoveLeafAsync(double degrees)
    {
        try
        {
            double now = await _sw.SetLeafOpenAngleAsync(degrees);
            LeafOpenDegrees = now;
            AddLog($"Полотно в SolidWorks: {(degrees < 0.5 ? "закрыто" : $"открыто на {now:0.#}°")}.", LogLevel.Info);
        }
        catch (Exception ex) when (!SolidWorksService.IsDisconnect(ex))
        {
            AddLog("Полотно в SolidWorks не повернулось: " + ShortError(ex), LogLevel.Warn);
        }
    }

    public bool IsDoorOpen
    {
        get => _isDoorOpen;
        set => Set(ref _isDoorOpen, value);
    }

/// <summary>Ракурс главного экрана: HomeOutside или HomeInside (разворот на 180°).</summary>
    public ViewPreset HomeView
    {
        get => _homeView;
        set
        {
            if (value is not (ViewPreset.HomeOutside or ViewPreset.HomeInside) || !Set(ref _homeView, value)) return;
            OnPropertyChanged(nameof(IsHomeInside));
        }
    }

    public static HingeSide OtherHinge(HingeSide side) => side == HingeSide.Left ? HingeSide.Right : HingeSide.Left;

    public static SwingDirection OtherSwing(SwingDirection swing) =>
        swing == SwingDirection.Inward ? SwingDirection.Outward : SwingDirection.Inward;

    public static ViewPreset OtherSide(ViewPreset side) =>
        side == ViewPreset.HomeInside ? ViewPreset.HomeOutside : ViewPreset.HomeInside;

    // сечение профиля, с которым загружена модель сцены (глубина рамы, ширина стоек, правки полок, правки деталей — пластин)
    private Section? _modelSection;

    /// <summary>Сцена при загрузке: геометрия рамы (по ушкам — в сцене бывает и стартовый брус, добор) и размер рамы по
    /// деталям. Правка размера растягивает сцену на разницу размеров, а не до размера по геометрии.</summary>
    public sealed record SceneOrigin(double GeomWidth, double GeomHeight, double FrameWidth, double FrameHeight);

    private SceneOrigin? _sceneOrigin;

    /// <summary>Куда растянуть сцену для размера рамы frame: на разницу с размером при загрузке; без отсчёта — до размера.</summary>
    public static (double Width, double Height) SceneTarget(SceneOrigin? origin, double frameWidth, double frameHeight) =>
        origin is null ? (frameWidth, frameHeight)
            : (origin.GeomWidth + frameWidth - origin.FrameWidth, origin.GeomHeight + frameHeight - origin.FrameHeight);

    // лицевая стойка, прочитанная из модели при загрузке (S100; у S63 — из профиля конструкции)
    private double? _frontPostMm;

    /// <summary>Лицевая стойка сейчас: S63 — стенка замковой стойки по настройкам профиля (правится в приложении), иначе — из модели.</summary>
    private double? FrontPostNow() =>
        _profileMm == 63 && ProfileFlanges.Dimensions(Config.FrameSpec).FirstOrDefault(d => d.Dimension == "Front@Стінка") is { } web
            ? web.ValueMm : _frontPostMm;

    // что в геометрии рамы правится в крупном виде: полки каждой стойки и порога, детали рамы — изменилось, сцену перечитать
    private sealed record Section(FlangeOffsets Hinge, FlangeOffsets Top, FlangeOffsets Lock, SillSpec Sill43, SillSpec Sill33, SillSpec Sill23,
                                  IReadOnlyList<PartDimension> Parts, IReadOnlyList<SheetThickness> Sheets);

    private static Section SectionOf(FrameConstruction c) =>
        new(c.HingePost, c.TopPost, c.LockPost, c.Sill43 with { MetalMm = 0, PaintMm = 0 }, c.Sill33 with { MetalMm = 0, PaintMm = 0 },
            c.Sill23 with { MetalMm = 0, PaintMm = 0 }, c.PartEdits, c.PartSheets);

    /// <summary>Какой тип перечитать по «Обновить»: тот, что сейчас в сцене; до первой загрузки — выбранный.</summary>
    public static SwTypeItem? RefreshTarget(IEnumerable<SwTypeItem> types, SwTypeItem? selected) =>
        types.FirstOrDefault(t => t.IsActive) ?? selected;

    // прежняя дверь остаётся на экране, пока новая не прочитана целиком
    private Task RefreshTypeAsync() =>
        RefreshTarget(Types, SelectedType) is { } item ? LoadTypeAsync(item) : Task.CompletedTask;

    public bool IsHomeInside => _homeView == ViewPreset.HomeInside;

    /// <summary>Надпись сверху — тип двери, как «Model 3» на экране Tesla.</summary>
    public string HomeTitle => FocusTitle ?? HomeTitleFor(SelectedType?.Name, Types.FirstOrDefault(t => t.IsActive)?.Name);

    /// <summary>Деталь крупно — её имя вместо названия двери сверху (пользователь: «имя подставляй за место названия двери»).</summary>
    public string? FocusTitle
    {
        get => _focusTitle;
        set { if (_focusTitle == value) return; _focusTitle = value; OnPropertyChanged(nameof(HomeTitle)); }
    }

    private string? _focusTitle;

    /// <summary>Тип читается из SolidWorks — на главном экране под надписью «Загрузка…», стрелки ждут.</summary>
    public bool IsTypeLoading => _typeLoading > 0;

    private int _typeLoading;

    /// <summary>Тип при запуске, если активной конфигурации SolidWorks нет (не прочиталась).</summary>
    public const string ShowcaseType = "2 ПК 63 мм";

    /// <summary>С какого типа начать при запуске: активная конфигурация SolidWorks (переключать её незачем), если её тип
    /// показан; иначе «2 ПК 63 мм»; иначе первый.</summary>
    public static string? StartTypeName(IReadOnlyList<string> names, string? active) =>
        active is not null && names.Contains(active) ? active
        : names.Contains(ShowcaseType) ? ShowcaseType
        : names.FirstOrDefault();

    /// <summary>Стрелки главного экрана: предыдущий / следующий тип из тех, что уже есть в SolidWorks, — загружается его
    /// дверь и в SolidWorks включается его конфигурация.</summary>
    private void StepType(int direction)
    {
        if (IsTypeLoading) return;
        string? current = Types.FirstOrDefault(t => t.IsActive)?.Name ?? SelectedType?.Name;
        if (NextTypeName(Types.Select(t => t.Name).ToList(), current, direction) is not { } next || next == current) return;
        HomeTypeStepped?.Invoke(direction);
        SelectedType = Types.First(t => t.Name == next);
    }

    /// <summary>Стрелкой выбран другой тип (+1 — следующий, −1 — предыдущий): главный экран показывает дверь заново.</summary>
    public event Action<int>? HomeTypeStepped;

    /// <summary>Следующее имя типа по кругу; если текущего нет в списке — первое («вперёд») или последнее («назад»).</summary>
    public static string? NextTypeName(IReadOnlyList<string> names, string? current, int direction)
    {
        int index = NextTypeIndex(current is null ? -1 : names.ToList().IndexOf(current), names.Count, direction);
        return index < 0 ? null : names[index];
    }

    /// <summary>Петли справа (как сейчас в модели) — камера главного экрана встаёт слева, со стороны замка.</summary>
    public bool IsHingeRight => Config.Hinge == HingeSide.Right;
    public bool IsSwingInward => Config.Swing == SwingDirection.Inward;

    /// <summary>Следующий индекс по кругу; без текущего (−1) «вперёд» — первый, «назад» — последний.</summary>
    public static int NextTypeIndex(int current, int count, int direction)
    {
        if (count <= 0) return -1;
        if (current < 0) return direction >= 0 ? 0 : count - 1;
        return ((current + Math.Sign(direction)) % count + count) % count;
    }

    /// <summary>Выбранный тип, иначе активная конфигурация SolidWorks, иначе «Тип не выбран».</summary>
    public static string HomeTitleFor(string? selected, string? active) =>
        !string.IsNullOrWhiteSpace(selected) ? selected.Trim()
        : !string.IsNullOrWhiteSpace(active) ? active.Trim()
        : "Тип не выбран";

    // ===== Шаг 1: типы из SolidWorks =====
    public ObservableCollection<SwTypeItem> Types { get; } = new();

    public SwTypeItem? SelectedType
    {
        get => _selectedType;
        set
        {
            if (!Set(ref _selectedType, value) || value is null) return;
            OnPropertyChanged(nameof(HomeTitle));
            _ = LoadTypeAsync(value);
        }
    }

    public bool HasTypes => Types.Count > 0;

    public string TypesHint => Types.Count > 0
        ? $"Конфигурации сборки «{_typesDocument}» в SolidWorks"
        : IsSwConnected
            ? "В активном документе SolidWorks нет конфигураций."
            : "Подключите SolidWorks — здесь появятся типы дверей из конфигураций сборки.";

    /// <summary>Модель из SolidWorks в проёме сцены; null — процедурная дверь конфигуратора.</summary>
    public FittedModel? ExternalModel
    {
        get => _externalModel;
        private set => Set(ref _externalModel, value);
    }

    public string? ExternalName
    {
        get => _externalName;
        private set => Set(ref _externalName, value);
    }

    // ===== Шаг 2: размеры =====
    /// <summary>Пределы полей: для типа из SolidWorks — таблица монтажных размеров его серии, иначе — каталог.</summary>
    private (int MinWidth, int MaxWidth, int MinHeight, int MaxHeight) SizeLimits =>
        _baseModel is not null && _doorType is { } described ? described.Limits
            : MountingSize.Limits(_baseModel is null ? null : _profileMm, Config.Construction);

    public int WidthMm
    {
        get => Config.WidthMm;
        set => Config = Config with { WidthMm = Math.Clamp(value, SizeLimits.MinWidth, SizeLimits.MaxWidth) };
    }

    public int HeightMm
    {
        get => Config.HeightMm;
        set => Config = Config with { HeightMm = Math.Clamp(value, SizeLimits.MinHeight, SizeLimits.MaxHeight) };
    }

    // быстрые щелчки «+ / −» (пользователь, 13.11.2026: «приложение при каждом клике подвисает»): сначала только число,
    // дверь (растяжка модели, сцена, панель) — одним разом, когда щелчки стихли
    private int? _previewWidth, _previewHeight;

    /// <summary>Ширина под кнопками: набранная щелчками, ещё не применённая к двери, — или текущая.</summary>
    public int WidthShown => _previewWidth ?? WidthMm;

    public int HeightShown => _previewHeight ?? HeightMm;

    public void PreviewSize(int dWidth, int dHeight)
    {
        if (dWidth != 0) _previewWidth = Math.Clamp(WidthShown + dWidth, SizeLimits.MinWidth, SizeLimits.MaxWidth);
        if (dHeight != 0) _previewHeight = Math.Clamp(HeightShown + dHeight, SizeLimits.MinHeight, SizeLimits.MaxHeight);
        OnPropertyChanged(nameof(WidthShown));
        OnPropertyChanged(nameof(HeightShown));
    }

    /// <summary>Набранный щелчками размер — двери (одной сменой конфигурации).</summary>
    public void ApplySizePreview()
    {
        if (_previewWidth is null && _previewHeight is null) return;
        int w = WidthShown, h = HeightShown;
        _previewWidth = _previewHeight = null;
        if (w != WidthMm || h != HeightMm) Config = Config with { WidthMm = w, HeightMm = h };
        else { OnPropertyChanged(nameof(WidthShown)); OnPropertyChanged(nameof(HeightShown)); }
    }

    public int WidthMin => SizeLimits.MinWidth;
    public int WidthMax => SizeLimits.MaxWidth;
    public int HeightMin => SizeLimits.MinHeight;
    public int HeightMax => SizeLimits.MaxHeight;
    public string LeafSizeText => $"{Layout.LeafWidth} × {Layout.LeafHeight} × {DoorLayout.LeafThickness} мм";

    public IReadOnlyList<ConstructionOption> Constructions => Catalog.Constructions;

    public ConstructionOption SelectedConstruction
    {
        get => Catalog.Constructions.First(c => c.Type == Config.Construction);
        set
        {
            if (value is null || value.Type == Config.Construction) return;
            // сохраняем размер створки, пересчитывая общий габарит под новую конструкцию
            var old = Layout;
            var t = value.Type;
            int w = Math.Clamp(old.LeafWidth + DoorLayout.WidthOverhead(t), DoorLayout.MinWidth(t), DoorLayout.MaxWidth(t));
            int h = Math.Clamp(old.LeafHeight + DoorLayout.HeightOverhead(t), DoorLayout.MinHeight(t), DoorLayout.MaxHeight(t));
            Config = Config with { Construction = t, WidthMm = w, HeightMm = h };
        }
    }

    public HingeSide Hinge
    {
        get => Config.Hinge;
        set => Config = Config with { Hinge = value };
    }

    // количество петель: 2 или 3 (при двух в SolidWorks гасится средняя)
    public bool TwoHinges
    {
        get => Config.HingeCount == 2;
        set { if (value) Config = Config with { HingeCount = 2 }; }
    }

    public bool ThreeHinges
    {
        get => Config.HingeCount == 3;
        set { if (value) Config = Config with { HingeCount = 3 }; }
    }

    // погонажный комплект (МДФ → «Погонажний комплект», пользователь 23.11.2026): переключатель включает или гасит весь комплект,
    // карточки выбирают основу — конфигурацию комплекта («Монтажна П-обр. планка» / «Стартовий брус»)
    public IReadOnlyList<MouldingCard> MouldingCards =>
    [
        new(MouldingBase.Strip, Localization.Strings.Instance["ext.strip"]),
        new(MouldingBase.Brus, Localization.Strings.Instance["ext.brus"]),
    ];

    public MouldingCard? SelectedMouldingCard
    {
        get => MouldingCards.FirstOrDefault(c => c.Base == Config.MouldingBase);
        set { if (value is not null && value.Base != Config.MouldingBase) Config = Config with { MouldingBase = value.Base }; }
    }

    public bool MouldingKitOn
    {
        get => Config.MouldingKit;
        set { if (value != Config.MouldingKit) Config = Config with { MouldingKit = value }; }
    }

    /// <summary>Комплект есть в сборке (тип загружен) — переключатель работает.</summary>
    public bool MouldingKitAvailable => _modelKit is not null;

    /// <summary>Металл планки и ширина добора — у основы «планка» (пока только показываются).</summary>
    public bool StripSizesShown => Config.MouldingBase == MouldingBase.Strip;

    /// <summary>Основу выбирают у включённого комплекта.</summary>
    public bool MouldingCardsEnabled => MouldingKitAvailable && Config.MouldingKit;

    /// <summary>Левые вертикальные детали планки и бруса по модели — картинки карточек (как у стоек); пусто — значки.</summary>
    public IReadOnlyDictionary<MouldingBase, (IReadOnlyList<Point3D> Triangles, Color Color)> MouldingShapes { get; private set; } =
        new Dictionary<MouldingBase, (IReadOnlyList<Point3D> Triangles, Color Color)>();

    private async Task RefreshMouldingShapesAsync()
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            MouldingShapes = await _sw.ReadMouldingShapesAsync(_typesDocument);
            AddLog($"Планка и брус для картинок: {clock.ElapsedMilliseconds / 1000.0:0.0} с, прочитано {MouldingShapes.Count} из 2.", LogLevel.Info);
            OnPropertyChanged(nameof(MouldingShapes));
        }
        catch (Exception)   // нет SolidWorks или занят — у карточек остаются значки
        {
        }
    }

    public double StripMetalMm
    {
        get => Config.StripMetalMm;
        set => Config = Config with { StripMetalMm = Math.Clamp(Math.Round(value, 2), Dobor.MinMetalMm, Dobor.MaxMetalMm) };
    }

    public double DoborWidthMm
    {
        get => Config.DoborWidthMm;
        set => Config = Config with { DoborWidthMm = Math.Clamp(Math.Round(value, 1), Dobor.MinWidthMm, Dobor.MaxWidthMm) };
    }

    /// <summary>Паз планки под добор 12 мм при выбранном металле.</summary>
    public double StripSlotMm => Dobor.Slot(Config.StripMetalMm);

    /// <summary>Комплект (вкл./выкл., основа) отличается от модели сцены — нужна запись в SolidWorks.</summary>
    private bool KitPending => _baseModel is not null && MouldingKit.Differs(_modelKit, Config.MouldingKit, Config.MouldingBase);

    public SwingDirection Swing
    {
        get => Config.Swing;
        set => Config = Config with { Swing = value };
    }

    // ===== Тип конструкции («Тип 5») =====

    private void UpdateFrameSpec(Func<FrameConstruction, FrameConstruction> change) => Config = Config with { FrameSpec = change(Config.FrameSpec) };

    /// <summary>Полка профиля (номер в срезе, всего полок) была shownMm, введено wantedMm — в спецификацию рамы:
    /// глубина, ширина или смещение своего размера; уходит в SolidWorks, как остальная конструкция.</summary>
    /// <summary>В сцене — выбранный порог: правка полки порога считается от его показанной геометрии. Сразу после выбора
    /// другого порога в сцене ещё прежний (SolidWorks перестраивает), и правка высоты легла бы не на тот порог (43 → 23: 4,2).</summary>
    public bool SceneShowsSelectedSill => _modelSill == Config.FrameSpec.SillHeight;

    /// <summary>Размеры полок детали прочитаны из модели: только тогда её полки можно править (правка от исходных
    /// записала бы не то: 67 → 41 записало 15).</summary>
    public bool FlangesRead(ProfilePart part) => _flangesRead.Contains(part);
    private HashSet<ProfilePart> _flangesRead = new();

    /// <summary>Полка (номер в срезе, всего полок) детали part была shownMm, введено wantedMm: размер только этой детали
    /// (у каждой стойки и порога свои значения; общие — только цвет, толщина металла и краска).</summary>
    public void SetProfileFlange(ProfilePart part, int index, int count, double shownMm, double wantedMm)
    {
        // ровно введённое (от нынешних настроек, а не от числа в поле — оно могло устареть: «ввожу 50 вместо 50,1, захожу —
        // опять 50,1»); каждая правка — в журнал: что было в настройках, что в поле, что введено
        var before = ProfileFlanges.Shown(Config.FrameSpec, part, index, count);
        UpdateFrameSpec(c => ProfileFlanges.EditTo(c, part, index, count, shownMm, wantedMm));
        var role = ProfileFlanges.Role(ProfileFlanges.IsSill(part), index, count);
        var after = ProfileFlanges.Shown(Config.FrameSpec, part, index, count);
        AddLog($"Правка полки: {part}, полка {index + 1}/{count} ({role}): " +
               $"было {before?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—"} (в поле {shownMm.ToString("0.##", CultureInfo.CurrentCulture)}), " +
               $"введено {wantedMm.ToString("0.##", CultureInfo.CurrentCulture)}, стало {after?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—"}.", LogLevel.Info);
    }

    /// <summary>Пороги всех высот по модели (в сцене — только выбранный): высота → сетка в осях сборки, м. Для картинок
    /// порогов в панели — как картинка стойки; пусто — нет SolidWorks (картинки — готовые рисунки).</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<Point3D>> SillShapes { get; private set; } = new Dictionary<int, IReadOnlyList<Point3D>>();

    private async Task RefreshSillShapesAsync()
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var read = await _sw.ReadConfigurationMeshesAsync(_typesDocument, "Поріг-2-ПК-63-мм");
            AddLog($"Пороги всех высот для картинок: {clock.ElapsedMilliseconds / 1000.0:0.0} с.", LogLevel.Info);
            SillShapes = read
                .Select(kv => (Height: int.TryParse(System.Text.RegularExpressions.Regex.Match(kv.Key, @"\d+").Value, out int h) ? h : 0, Mesh: kv.Value))
                .Where(x => x.Height > 0).ToDictionary(x => x.Height, x => x.Mesh);
            OnPropertyChanged(nameof(SillShapes));
        }
        catch (Exception)   // нет SolidWorks или занят — остаются прежние картинки
        {
        }
    }

    /// <summary>Пластины рамы (58×32,5, 58×100, 58×140) — картинки в «Рамі» и правка размеров детали.</summary>
    public IReadOnlyList<PlatePart> Plates => PlateParts.All;

    /// <summary>Модель для картинок деталей: без растяжки под размер двери (детали — в своих размерах).</summary>
    public FittedModel? PartsModel => _baseModel ?? ExternalModel;

    /// <summary>Петля «папа» — её правимые размеры (детали проекта; левая петля — зеркало и меняется вместе с правой).</summary>
    public IReadOnlyList<PartDim> HingeDims => HingeParts.Male;

    /// <summary>Размеры детали из SolidWorks (порядок — как у dims) и толщина листа sheetFile; нет подключения — NaN / null.
    /// Размеры одной детали читаются одним заходом; незагруженная деталь открывается без окна на время чтения.</summary>
    // развёртка, что читается сейчас: повторный щелчок «2D» ждёт ту же, а не ставит в очередь SolidWorks ещё одну (полотно — ~50 с)
    private readonly Dictionary<string, Task<Rendering.FlatPattern?>> _flatReads = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Развёртка листовой детали для вида «2D» (копия детали в SolidWorks, модель не меняется); нет связи или
    /// развёртки — null.</summary>
    public Task<Rendering.FlatPattern?> ReadFlatPatternAsync(string file, string? configuration = null)
    {
        string key = file + "|" + configuration;
        if (_flatReads.TryGetValue(key, out var running)) return running;
        async Task<Rendering.FlatPattern?> Read()
        {
            try { return await _sw.ReadFlatPatternAsync(_typesDocument, file, configuration); }
            catch (Exception) { return null; }   // нет подключения или SolidWorks занят
            finally { _flatReads.Remove(key); }
        }
        var task = Read();
        if (!task.IsCompleted) _flatReads[key] = task;
        return task;
    }

    public async Task<(IReadOnlyList<double> Values, double? SheetMm)> ReadPartDimsAsync(IReadOnlyList<PartDim> dims, string? sheetFile)
    {
        var values = dims.Select(_ => double.NaN).ToArray();
        double? sheet = null;
        try
        {
            // размеры одной детали в одной конфигурации — одним заходом (у пластин деталь общая, конфигурация своя)
            foreach (var group in dims.Select((d, i) => (Dim: d, Index: i)).GroupBy(x => (x.Dim.File, x.Dim.Configuration)))
            {
                var (read, sheetMm) = await _sw.ReadPartAsync(_typesDocument, group.Key.File, group.Select(x => x.Dim.Dimension).ToList(), group.Key.Configuration);
                int k = 0;
                foreach (var x in group) values[x.Index] = k < read.Count ? read[k++] : double.NaN;
                if (string.Equals(group.Key.File, sheetFile, StringComparison.OrdinalIgnoreCase)) sheet = sheetMm;
            }
            if (sheetFile is not null && !dims.Any(d => string.Equals(d.File, sheetFile, StringComparison.OrdinalIgnoreCase)))
                sheet = (await _sw.ReadPartAsync(_typesDocument, sheetFile, [])).SheetMm;
        }
        catch (Exception)   // нет подключения или SolidWorks занят — поля без значений
        {
        }
        return (values, sheet);
    }

    /// <summary>Размер детали — в спецификацию рамы и в SolidWorks (деталь общая: пластина меняется во всех стойках,
    /// петля — во всех петлях блока, левая — вместе с правой).</summary>
    public void SetPartDimension(PartDim dim, double mm) =>
        UpdateFrameSpec(c => PlateParts.WithDimension(c, dim, Math.Clamp(mm, 0.1, 1000)));

    /// <summary>Толщина листа детали (листовой металл).</summary>
    public void SetPartSheet(string file, double mm) =>
        UpdateFrameSpec(c => PlateParts.WithSheet(c, file, Math.Clamp(mm, 0.3, 10)));

    /// <summary>Высота порога — ближайшая из бывающих (43, 33, 23): высоту переключает конфигурация порога.</summary>
    public void SetSillHeight(double mm) =>
        UpdateFrameSpec(c => c with { SillHeight = FrameConstruction.SillHeights.MinBy(h => Math.Abs(h - mm)) });

    public double PostMetalMm
    {
        get => Config.FrameSpec.PostMetalMm;
        set => UpdateFrameSpec(c => c with { PostMetalMm = ThicknessInput.Step(value, 0, ThicknessInput.MinMetalMm, ThicknessInput.MaxMetalMm) });
    }

    public double PostPaintMm
    {
        get => Config.FrameSpec.PostPaintMm;
        set => UpdateFrameSpec(c => c with { PostPaintMm = ThicknessInput.Step(value, 0, ThicknessInput.MinPaintMm, ThicknessInput.MaxPaintMm) });
    }

    /// <summary>Полотно: металл (в SolidWorks — лист детали полотна) и краска с одной стороны — как у стоек.</summary>
    public double LeafMetalMm
    {
        get => Config.FrameSpec.LeafMetalMm;
        set => UpdateFrameSpec(c => c with { LeafMetalMm = ThicknessInput.Step(value, 0, ThicknessInput.MinMetalMm, ThicknessInput.MaxMetalMm) });
    }

    public double LeafPaintMm
    {
        get => Config.FrameSpec.LeafPaintMm;
        set => UpdateFrameSpec(c => c with { LeafPaintMm = ThicknessInput.Step(value, 0, ThicknessInput.MinPaintMm, ThicknessInput.MaxPaintMm) });
    }

    /// <summary>Детали полотна по чертежу — от размера двери и порога. Обшивка (само полотно) есть в SolidWorks — её картинка
    /// из модели (<see cref="LeafSkinCard"/>); остальных деталей в SolidWorks пока нет — профиль по чертежу.</summary>
    public IReadOnlyList<LeafPartCard> LeafPartCards =>
        LeafParts.For(Config.WidthMm, Config.HeightMm, Config.FrameSpec.SillHeight, Config.FrameSpec.LeafEdits).Where(p => p.Key != "skin")
            .Select(p => new LeafPartCard(p, Localization.Strings.Instance[p.TitleKey], LeafParts.BlankText(p))).ToList();

    /// <summary>Деталь полотна с правками (крупно); нет такой — null.</summary>
    public LeafPart? LeafPartOf(string key) =>
        LeafParts.For(Config.WidthMm, Config.HeightMm, Config.FrameSpec.SillHeight, Config.FrameSpec.LeafEdits).FirstOrDefault(p => p.Key == key);

    /// <summary>Правка детали полотна крупно: поле («length», «width», «seg0»…), было на экране, введено — мм.</summary>
    public void EditLeafPart(string key, string field, double shownMm, double wantedMm) =>
        UpdateFrameSpec(c => LeafParts.Edit(c, key, field, shownMm, Math.Clamp(wantedMm, 0.1, 5000)));

    /// <summary>Краски полотна и петель для картинки полотна, «#RRGGBB».</summary>
    public string LeafColorHex => PowderColors.Find(Config.FrameSpec.LeafColor).Hex;
    public string HingeColorHex => PowderColors.Find(Config.FrameSpec.HingeColor).Hex;
    public string FemaleHingeColorHex => PowderColors.Find(Config.FrameSpec.FemaleHingeColor).Hex;

    /// <summary>Порог, под который считаются детали полотна (выбирается в «Рамі»).</summary>
    public string LeafSillText => string.Format(Localization.Strings.Instance["leaf.sill"], Config.FrameSpec.SillHeight);

    /// <summary>Обшивка: название и развёртка («1091,5 × 2038»); картинка — деталь полотна из SolidWorks.</summary>
    public LeafPartCard LeafSkinCard =>
        LeafParts.For(Config.WidthMm, Config.HeightMm, Config.FrameSpec.SillHeight).Where(p => p.Key == "skin")
            .Select(p => new LeafPartCard(p, Localization.Strings.Instance[p.TitleKey], LeafParts.BlankText(p))).First();

    /// <summary>Готовый лист полотна: «0,6 + 2 × 0,25 = 1,1 мм».</summary>
    public string LeafFinishedText => string.Format(Localization.Strings.Instance["leaf.finished"],
        ConstructionText.Mm(Config.FrameSpec.LeafMetalMm), ConstructionText.Mm(Config.FrameSpec.LeafPaintMm), ConstructionText.Mm(Config.FrameSpec.LeafFinishedMm));

    /// <summary>Зазор полотна до рамы после покраски (настройки): ступеньки стоек и порога отходят на зазор − 3 + краска.</summary>
    public double LeafGapMm
    {
        get => Config.FrameSpec.LeafGapMm;
        set => UpdateFrameSpec(c => c with { LeafGapMm = ThicknessInput.Step(value, 0, ThicknessInput.MinGapMm, ThicknessInput.MaxGapMm) });
    }

    public string PostSheetText => ConstructionText.Mm(Config.FrameSpec.PostSheetMm);
    public string FrameColorKey => Config.FrameSpec.FrameColor;

    public IReadOnlyList<SillCard> SillCards => _sillCards ??=
        FrameConstruction.SillHeights.Select(h => new SillCard(h, () => Config.FrameSpec, c => UpdateFrameSpec(_ => c))).ToList();

    public SillCard? SelectedSillCard
    {
        get => SillCards.FirstOrDefault(c => c.Height == Config.FrameSpec.SillHeight);
        set { if (value is not null) UpdateFrameSpec(c => c with { SillHeight = value.Height }); }
    }

    public bool SillStainless
    {
        get => Config.FrameSpec.SillMaterial == SillMaterial.Stainless;
        set => UpdateFrameSpec(c => c with { SillMaterial = value ? SillMaterial.Stainless : SillMaterial.Paint });
    }

    public bool SillPainted
    {
        get => !SillStainless;
        set => SillStainless = !value;
    }

    // цвета стойки: краски и последней — нержавейка (вместо отдельного выбора «Матеріал» у порога). Отмечено два цвета:
    // RAL — стойки и пластины (и порог, если не нержавейка), нержавейка — только порог
    public IReadOnlyList<PowderSwatch> FrameSwatches => _frameSwatches ??= FrameSwatchesOf(PowderSwatches);
    private IReadOnlyList<PowderSwatch>? _frameSwatches;

    public IReadOnlyList<PowderSwatch> SelectedFrameSwatches => SelectedSwatches(Config.FrameSpec, FrameSwatches);

    /// <summary>Щелчок по цвету в списке стойки.</summary>
    public void PickFrameSwatch(PowderSwatch swatch) => UpdateFrameSpec(c => PickSwatch(c, swatch));

    public static IReadOnlyList<PowderSwatch> FrameSwatchesOf(IReadOnlyList<PowderSwatch> powders) => powders.Append(PowderSwatch.Stainless).ToList();

    /// <summary>Отмеченные: RAL стоек и, если порог нержавеющий, нержавейка.</summary>
    public static IReadOnlyList<PowderSwatch> SelectedSwatches(FrameConstruction c, IReadOnlyList<PowderSwatch> swatches) =>
        swatches.Where(s => s.IsStainless ? c.SillMaterial == SillMaterial.Stainless : s.Code == c.FrameColor).ToList();

    /// <summary>Нержавейка — порог нержавеющий / снова крашеный (повторный щелчок); RAL — цвет стоек, нержавейку не трогает.</summary>
    public static FrameConstruction PickSwatch(FrameConstruction c, PowderSwatch swatch) =>
        swatch.IsStainless
            ? c with { SillMaterial = c.SillMaterial == SillMaterial.Stainless ? SillMaterial.Paint : SillMaterial.Stainless }
            : c with { FrameColor = swatch.Code };

    public PowderZone PowderZone
    {
        get => _powderZone;
        set
        {
            if (!Set(ref _powderZone, value)) return;
            OnPropertyChanged(nameof(SelectedPowder));
            OnPropertyChanged(nameof(IsFrameZone));
            OnPropertyChanged(nameof(PowderTitle));
        }
    }

    public bool IsFrameZone => PowderZone == FrontDoorDesigner.Model.PowderZone.Frame;
    public string PowderTitle => IsFrameZone ? "ПОРОШКОВАЯ КРАСКА РАМЫ" : "ПОРОШКОВАЯ КРАСКА ПОЛОТНА";

    public IReadOnlyList<PowderSwatch> PowderSwatches { get; } = PowderColors.All.Select(c => new PowderSwatch(c)).ToList();

    public PowderSwatch? SelectedPowder
    {
        get
        {
            string code = PowderZone == FrontDoorDesigner.Model.PowderZone.Frame ? Config.FrameSpec.FrameColor : Config.FrameSpec.LeafColor;
            return PowderSwatches.FirstOrDefault(s => s.Code == code);
        }
        set
        {
            if (value is null) return;
            UpdateFrameSpec(c => PowderZone == FrontDoorDesigner.Model.PowderZone.Frame ? c with { FrameColor = value.Code } : c with { LeafColor = value.Code });
        }
    }

    // ===== Главный экран, «Отделка»: рама и полотно — порошковые краски, накладки и лиштва — декоры каталога =====
    public PowderSwatch? SelectedFramePowder
    {
        get => PowderSwatches.FirstOrDefault(s => s.Code == Config.FrameSpec.FrameColor);
        set { if (value is not null) UpdateFrameSpec(c => c with { FrameColor = value.Code }); }
    }

    public PowderSwatch? SelectedLeafPowder
    {
        get => PowderSwatches.FirstOrDefault(s => s.Code == Config.FrameSpec.LeafColor);
        set { if (value is not null) UpdateFrameSpec(c => c with { LeafColor = value.Code }); }
    }

    public IReadOnlyList<Finish> AllFinishes => Catalog.Finishes;

    public Finish SelectedOverlayFinish
    {
        get => LeafFinish;
        set { if (value is not null) Config = Config with { LeafFinishId = value.Id }; }
    }

    public Finish SelectedArchitraveFinish
    {
        get => ArchitraveFinish;
        set { if (value is not null) Config = Config with { ArchitraveFinishId = value.Id }; }
    }

    /// <summary>Цвет петель (шаг «Размеры», под количеством петель) — те же порошковые краски, что у рамы.</summary>
    public PowderSwatch? SelectedHingePowder
    {
        get => PowderSwatches.FirstOrDefault(s => s.Code == Config.FrameSpec.HingeColor);
        set { if (value is not null) UpdateFrameSpec(c => c with { HingeColor = value.Code }); }
    }

    /// <summary>Цвет петель «мама» (на полотне) — свой, во вкладке «Полотно».</summary>
    public PowderSwatch? SelectedFemaleHingePowder
    {
        get => PowderSwatches.FirstOrDefault(s => s.Code == Config.FrameSpec.FemaleHingeColor);
        set { if (value is not null) UpdateFrameSpec(c => c with { FemaleHingeColor = value.Code }); }
    }

    /// <summary>Папка внешних видов (.p2m) — «Внешний вид» рядом со сборкой типов.</summary>
    private string? AppearanceDir => string.IsNullOrEmpty(_typesPath) ? null : Path.Combine(Path.GetDirectoryName(_typesPath) ?? "", "Внешний вид");

    /// <summary>Папки внешних видов проекта: «Покраска» и «Материал» (нет — «Внешний вид»).</summary>
    private AppearanceFolders? Appearances => string.IsNullOrEmpty(_typesPath) ? null : AppearanceFolders.Of(Path.GetDirectoryName(_typesPath) ?? "");

    private ConstructionWrite ConstructionPlanNow() =>
        Appearances is { } folders ? ConstructionPlan.For(_profileMm ?? 0, Config.FrameSpec, folders, Config.Hinge) : ConstructionWrite.Empty;

    /// <summary>Модель сцены в цветах рамы и полотна (не дожидаясь SolidWorks).</summary>
    private FittedModel Paint(FittedModel model) =>
        ModelFitter.Recolor(model, name => ConstructionLook.ColorOf(name, Config.FrameSpec, LeafFinish.Base, ArchitraveFinish.Base));
    public IReadOnlyList<GlobalVariable> Variables => _variables;

    // ===== Шаг 3: отделка =====
    public FinishZone Zone
    {
        get => _zone;
        set
        {
            if (!Set(ref _zone, value)) return;
            OnPropertyChanged(nameof(SelectedFinish));
            OnPropertyChanged(nameof(ZoneLabel));
        }
    }

    public string ZoneLabel => Zone == FinishZone.Overlay ? "Накладки" : "Наличник";

    public ICollectionView FinishesView { get; }

    public Finish SelectedFinish
    {
        get => Zone == FinishZone.Overlay ? LeafFinish : ArchitraveFinish;
        set
        {
            if (value is null) return;
            Config = Zone == FinishZone.Overlay ? Config with { LeafFinishId = value.Id } : Config with { ArchitraveFinishId = value.Id };
        }
    }

    public string FinishSearch
    {
        get => _finishSearch;
        set
        {
            if (Set(ref _finishSearch, value ?? "")) FinishesView.Refresh();
        }
    }

    public FinishFilter FinishFilter
    {
        get => _finishFilter;
        set
        {
            if (Set(ref _finishFilter, value)) FinishesView.Refresh();
        }
    }

    public bool InsideSameAsOutside
    {
        get => Config.InsideSameAsOutside;
        set => Config = Config with { InsideSameAsOutside = value };
    }

    // ===== Шаг 4: фурнитура =====
    public IReadOnlyList<HandleOption> Handles => Catalog.Handles;
    public IReadOnlyList<CatalogOption> Locks => Catalog.Locks;
    public IReadOnlyList<CatalogOption> HingeOptions => Catalog.Hinges;

    public HandleOption SelectedHandle
    {
        get => Catalog.FindHandle(Config.HandleId);
        set
        {
            if (value is not null) Config = Config with { HandleId = value.Id };
        }
    }

    public CatalogOption SelectedLock
    {
        get => Catalog.FindLock(Config.LockId);
        set
        {
            if (value is not null) Config = Config with { LockId = value.Id };
        }
    }

    public CatalogOption SelectedHinge
    {
        get => Catalog.FindHinge(Config.HingeId);
        set
        {
            if (value is not null) Config = Config with { HingeId = value.Id };
        }
    }

    public SecurityClass Security
    {
        get => Config.Security;
        set => Config = Config with { Security = value };
    }

public ObservableCollection<LogEntry> Log { get; } = new();

    // ===== 3D-окно =====
    public RenderMode Mode
    {
        get => _mode;
        set
        {
            if (Set(ref _mode, value)) OnPropertyChanged(nameof(ShowWireframe));
        }
    }

    /// <summary>Каркас и сетка триангуляции поверх модели.</summary>
    public bool ShowWireframe
    {
        get => Mode != RenderMode.Realistic;
        set => Mode = value ? RenderMode.Hybrid : RenderMode.Realistic;
    }

    public bool ShowDimensions
    {
        get => _showDimensions;
        set => Set(ref _showDimensions, value);
    }

    public bool ShowGrid
    {
        get => _showGrid;
        set => Set(ref _showGrid, value);
    }

    public bool ShowSection
    {
        get => _showSection;
        set => Set(ref _showSection, value);
    }

    public SceneBackdrop Backdrop
    {
        get => _backdrop;
        set => Set(ref _backdrop, value);
    }

    public ViewPreset View
    {
        get => _view;
        set => Set(ref _view, value);
    }

public string DimsText => $"{Config.WidthMm} × {Config.HeightMm} мм";

    public int Triangles
    {
        get => _triangles;
        set
        {
            if (Set(ref _triangles, value)) OnPropertyChanged(nameof(TrianglesText));
        }
    }

    public string TrianglesText => $"Треугольников: {Triangles.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))}";

    // ===== Дерево и свойства =====
    public ObservableCollection<FeatureNode> Tree { get; } = new();

    public string? SelectedPart
    {
        get => _selectedPart;
        set
        {
            if (!Set(ref _selectedPart, value)) return;
            SyncTreeSelection();
            UpdatePartInfo();
        }
    }

    public string PartTitle => _partTitle;
    public IReadOnlyList<PropertyRow> PartProperties => _partProperties;
    public string AssemblyName => $"Дверь_{ModelInfo.Code}.SLDASM";

    // ===== Итог =====
    public string Summary => ExternalName is not null
        ? $"{ExternalName} · {Config.WidthMm}×{Config.HeightMm} · SolidWorks"
        : $"{ModelInfo.Code} «{ModelInfo.Name}» · {Config.WidthMm}×{Config.HeightMm} · {LeafFinish.Name}";
    public double MassKg => EstimateMass();
    public string MassText => $"≈ {MassKg.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"))} кг";

    // ===== SolidWorks =====
    public bool IsSwConnected
    {
        get => _isSwConnected;
        private set { if (Set(ref _isSwConnected, value)) { OnPropertyChanged(nameof(SwVersion)); UpdateLink(); } }   // версия — на экране загрузки
    }

    public SyncState SyncState
    {
        get => _syncState;
        private set
        {
            if (Set(ref _syncState, value)) { RaiseSyncChanged(); UpdateLink(); }
        }
    }

    public bool LiveSyncEnabled
    {
        get => _liveSyncEnabled;
        set
        {
            if (!Set(ref _liveSyncEnabled, value)) return;
            AddLog(value ? "Live Sync включён." : "Live Sync на паузе — изменения не отправляются.", LogLevel.Info);
            if (_sw.IsConnected) UpdateConnectedState();
            RaiseSyncChanged();
        }
    }

    /// <summary>Модель синхронизируется с SolidWorks прямо сейчас (для плашки «LIVE» на превью).</summary>
    public bool IsLive => SyncState is SyncState.Live or SyncState.Syncing;

    public string SyncTitle => SyncState switch
    {
        SyncState.Disconnected => "SOLIDWORKS",
        SyncState.Connecting => "ПОДКЛЮЧЕНИЕ…",
        SyncState.Paused => "LIVE SYNC · ПАУЗА",
        SyncState.Error => "ОШИБКА СВЯЗИ",
        _ => "LIVE SYNC",
    };

    public string SyncDetail => SyncState switch
    {
        SyncState.Disconnected => "не подключён · нажмите, чтобы подключить",
        SyncState.Connecting => "поиск запущенного SolidWorks",
        SyncState.Live => $"{_activeDocument} · {SyncAgo()}",
        SyncState.Syncing => $"{_activeDocument} · синхронизация…",
        SyncState.NoDocument => _activeDocument is null ? "нет открытого документа" : $"{_activeDocument} · нет переменных Door_*",
        SyncState.Paused => $"{_activeDocument ?? "нет документа"} · нажмите, чтобы продолжить",
        _ => _syncError,
    };

    public string SwStatus => IsSwConnected
        ? $"SolidWorks {SolidWorksService.FormatRevision(_revision)} · {(LiveSyncEnabled ? "Live Sync" : "Live Sync на паузе")}{(_activeDocument is null ? "" : " · " + _activeDocument)}"
        : "SolidWorks не подключён";

    public string SwVersion => IsSwConnected ? $"SolidWorks {SolidWorksService.FormatRevision(_revision)}" : "";

    public string LiveSyncText => LiveSyncEnabled ? "ВКЛ" : "ВЫКЛ";

    /// <summary>Одно слово для индикатора в шапке; подробности — в подсказке.</summary>
    public string SyncShort => SyncState switch
    {
        SyncState.Live => "LIVE",
        SyncState.Syncing => "SYNC",
        SyncState.Connecting => "ПОДКЛЮЧЕНИЕ",
        SyncState.Paused => "ПАУЗА",
        SyncState.Error => "ОШИБКА",
        SyncState.NoDocument => "SOLIDWORKS",
        _ => "GO LIVE",
    };

    public string RebuildInfo
    {
        get => _rebuildInfo;
        private set => Set(ref _rebuildInfo, value);
    }

    // ===== Логика =====

    private bool FilterFinish(object item)
    {
        if (item is not Finish f) return false;
        if (FinishFilter == FinishFilter.Wood && f.Kind != FinishKind.Wood) return false;
        if (FinishFilter == FinishFilter.Ral && f.Kind != FinishKind.Ral) return false;
        return _finishSearch.Length == 0 ||
               f.Name.Contains(_finishSearch, StringComparison.CurrentCultureIgnoreCase) ||
               f.Code.Contains(_finishSearch, StringComparison.CurrentCultureIgnoreCase);
    }

    private void RebuildDerived()
    {
        _variables = BuildVariables();
        BuildTree();
        UpdatePartInfo();
    }

    private List<GlobalVariable> BuildVariables()
    {
        var l = Layout;
        var handle = SelectedHandle;
        var list = new List<GlobalVariable>
        {
            new("Door_Width", l.Width, "мм", "ввод"),
            new("Door_Height", l.Height, "мм", "ввод"),
            new("Leaf_Width", l.LeafWidth, "мм", $"\"Door_Width\" − {DoorLayout.WidthOverhead(l.Type)}"),
            new("Leaf_Height", l.LeafHeight, "мм", $"\"Door_Height\" − {DoorLayout.HeightOverhead(l.Type)}"),
        };
        if (l.SideCount > 0) list.Add(new("Sidelight_Width", DoorLayout.SideWidth, "мм", $"константа ×{l.SideCount}"));
        if (l.HasTransom) list.Add(new("Transom_Height", DoorLayout.TransomHeight, "мм", "константа"));
        list.Add(new("Profile_Width", DoorLayout.Profile, "мм", "профиль 80×90"));
        list.Add(new("Frame_Depth", DoorLayout.Depth, "мм", "профиль 80×90"));
        if (handle.LengthMm > 0) list.Add(new("Handle_Length", handle.LengthMm, "мм", handle.Series));
        list.Add(new("Inlay_Count", ModelInfo.InlayCount, "", ModelInfo.Code));
        list.Add(new("Hinge_Right", Config.Hinge == HingeSide.Right ? 1 : 0, "", "1 — петли справа"));
        return list;
    }

    private void BuildTree()
    {
        var l = Layout;
        var model = ModelInfo;
        var handle = SelectedHandle;
        var root = new FeatureNode(AssemblyName, FeatureKind.Assembly, null, "По умолчанию");
        root.Add(new FeatureNode("Справочная геометрия", FeatureKind.Folder) { IsExpanded = false });
        root.Add(new FeatureNode("Коробка_80x90", FeatureKind.Part, "frame", FrameFinish.Code));

        var leaf = new FeatureNode($"Створка_{l.LeafWidth}x{l.LeafHeight}", FeatureKind.Part, "leaf");
        leaf.Add(new FeatureNode("Эскиз_Контур", FeatureKind.Sketch, "leaf"));
        leaf.Add(new FeatureNode("Бобышка_Полотно", FeatureKind.Feature, "leaf", $"{DoorLayout.LeafThickness} мм"));
        if (model.InlayCount > 0) leaf.Add(new FeatureNode("Фрезеровка_Пазы", FeatureKind.Feature, "inlays", $"×{model.InlayCount}"));
        leaf.Add(new FeatureNode("Внешний вид", FeatureKind.Appearance, "leaf", LeafFinish.Code));
        root.Add(leaf);

        if (model.InlayCount > 0) root.Add(new FeatureNode("Накладка_Нерж", FeatureKind.Part, "inlays", $"×{model.InlayCount}"));
        if (model.GlassStrip) root.Add(new FeatureNode("Стекло_вставка", FeatureKind.Part, "glass-strip"));
        if (l.SideCount > 0) root.Add(new FeatureNode($"Боковая_вставка_{DoorLayout.SideWidth}", FeatureKind.Part, "sidelight", $"×{l.SideCount}"));
        if (l.HasTransom) root.Add(new FeatureNode("Фрамуга", FeatureKind.Part, "transom"));
        root.Add(new FeatureNode($"Ручка_{handle.Series.Replace(' ', '_')}", FeatureKind.Part, "handle",
            handle.LengthMm > 0 ? $"L{handle.LengthMm}" : ""));
        root.Add(new FeatureNode("Замок", FeatureKind.Part, null, SelectedLock.Short));
        root.Add(new FeatureNode("Петли", FeatureKind.Part, null, SelectedHinge.Short));
        root.Add(new FeatureNode("Порог_Al_20", FeatureKind.Part, "threshold"));
        root.Add(new FeatureNode("Сопряжения", FeatureKind.Mates, null, $"({root.Children.Count(c => c.Kind == FeatureKind.Part) * 3})")
        {
            IsExpanded = false,
        });

        Tree.Clear();
        Tree.Add(root);
        SyncTreeSelection();
    }

    private void SyncTreeSelection()
    {
        bool found = false;
        foreach (var node in Flatten(Tree))
        {
            bool match = !found && _selectedPart is not null && node.PartKey == _selectedPart && node.Kind == FeatureKind.Part;
            node.IsSelected = match;
            found |= match;
        }
    }

    private static IEnumerable<FeatureNode> Flatten(IEnumerable<FeatureNode> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            foreach (var c in Flatten(n.Children)) yield return c;
        }
    }

    private void UpdatePartInfo()
    {
        var l = Layout;
        var handle = SelectedHandle;
        string title;
        var rows = new List<PropertyRow>();
        switch (_selectedPart)
        {
            case "leaf":
                title = $"Створка_{l.LeafWidth}x{l.LeafHeight}";
                rows.Add(new("Тип", "Деталь · SLDPRT"));
                rows.Add(new("Габарит", $"{l.LeafWidth}×{l.LeafHeight}×{DoorLayout.LeafThickness}"));
                rows.Add(new("Отделка", $"{LeafFinish.Name}, {LeafFinish.Code}"));
                rows.Add(new("Масса", Kg(l.LeafWidth / 1000.0 * l.LeafHeight / 1000.0 * 32)));
                break;
            case "frame":
                title = "Коробка_80x90";
                rows.Add(new("Тип", "Деталь · SLDPRT"));
                rows.Add(new("Профиль", "80×90, Al, терморазрыв"));
                rows.Add(new("Отделка", $"{FrameFinish.Name}, {FrameFinish.Code}"));
                rows.Add(new("Погонаж", $"{FrameLength(l):0.00} м"));
                break;
            case "handle":
                title = $"Ручка {handle.Series}";
                rows.Add(new("Тип", "Компонент библиотеки"));
                rows.Add(new("Модель", handle.Name));
                rows.Add(new("Параметры", handle.Spec));
                rows.Add(new("Сторона", Config.Hinge == HingeSide.Right ? "слева" : "справа"));
                break;
            case "sidelight":
                title = $"Боковая_вставка_{DoorLayout.SideWidth}";
                rows.Add(new("Тип", "Деталь · SLDPRT"));
                rows.Add(new("Стекло", "4-16-4, сатинат"));
                rows.Add(new("Размер", $"{DoorLayout.SideWidth}×{l.Height - DoorLayout.Profile - DoorLayout.Threshold}"));
                rows.Add(new("Кол-во", l.SideCount.ToString()));
                break;
            case "inlays":
                title = "Накладка_Нерж";
                rows.Add(new("Тип", "Деталь · SLDPRT"));
                rows.Add(new("Материал", "AISI 304, шлифовка"));
                rows.Add(new("Сечение", "6×6 мм"));
                rows.Add(new("Кол-во", ModelInfo.InlayCount.ToString()));
                break;
            case "threshold":
                title = "Порог_Al_20";
                rows.Add(new("Тип", "Деталь · SLDPRT"));
                rows.Add(new("Материал", "Al, анодирование"));
                rows.Add(new("Длина", $"{l.Width - 2 * DoorLayout.Profile} мм"));
                break;
            case "glass-strip":
                title = "Стекло_вставка";
                rows.Add(new("Тип", "Деталь · SLDPRT"));
                rows.Add(new("Стекло", "Триплекс 44.2, сатинат"));
                break;
            case "transom":
                title = "Фрамуга";
                rows.Add(new("Тип", "Деталь · SLDPRT"));
                rows.Add(new("Размер", $"{l.Width - 2 * DoorLayout.Profile}×{DoorLayout.TransomHeight}"));
                break;
            default:
                title = AssemblyName;
                rows.Add(new("Тип", "Сборка · SLDASM"));
                rows.Add(new("Габарит", $"{l.Width}×{l.Height}×{DoorLayout.Depth}"));
                rows.Add(new("Масса", MassText));
                rows.Add(new("Класс", Config.Security.ToString()));
                break;
        }
        _partTitle = title;
        _partProperties = rows;
        OnPropertyChanged(nameof(PartTitle));
        OnPropertyChanged(nameof(PartProperties));
    }

    private static double FrameLength(DoorLayout l) =>
        (2.0 * l.Height + l.Width + l.SideCount * (l.Height - DoorLayout.Profile) + (l.HasTransom ? l.Width : 0)) / 1000.0;

    /// <summary>Оценка массы по погонажу профиля и площадям (уточняется расчётом SolidWorks).</summary>
    private double EstimateMass()
    {
        var l = Layout;
        double leaf = l.LeafWidth / 1000.0 * l.LeafHeight / 1000.0 * 32;
        double glass = l.SideCount * DoorLayout.SideWidth / 1000.0 * (l.Height - 100) / 1000.0 +
                       (l.HasTransom ? (l.Width - 160) / 1000.0 * DoorLayout.TransomHeight / 1000.0 : 0);
        double handle = SelectedHandle.LengthMm > 0 ? 1.2 + SelectedHandle.LengthMm / 1000.0 : 1.1;
        return FrameLength(l) * 3.4 + leaf + glass * 20 + handle + 4.5;
    }

    private static string Kg(double value) => $"≈ {value.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"))} кг";

    private void AddLog(string text, LogLevel level)
    {
        Log.Insert(0, new LogEntry(DateTime.Now.ToString("HH:mm:ss"), text, level));
        while (Log.Count > 60) Log.RemoveAt(Log.Count - 1);
        Journal.Append(level.ToString(), text);   // и в файл — сравнивать «до» и «после» правок
    }

    // ===== SolidWorks =====

    private async Task ConnectAsync()
    {
        if (_sw.IsConnected || SyncState == SyncState.Connecting) return;
        SyncState = SyncState.Connecting;
        AddLog("Подключение к SolidWorks…", LogLevel.Info);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _revision = await _sw.ConnectAsync();
            IsSwConnected = true;
            AddLog($"Подключено: SolidWorks {SolidWorksService.FormatRevision(_revision)} ({_revision}) за {clock.ElapsedMilliseconds / 1000.0:0.0} с.", LogLevel.Ok);
            await RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            _sw.Disconnect();
            IsSwConnected = false;
            _syncError = ShortError(ex);
            SyncState = SyncState.Error;
            AddLog("Не удалось подключиться: " + _syncError, LogLevel.Error);
        }
    }

    /// <summary>Ручная отправка («Отправить в SolidWorks»): недостающие переменные добавляются в документ.</summary>
    private async Task ApplyAsync()
    {
        if (!_sw.IsConnected) await ConnectAsync();
        if (!_sw.IsConnected)
        {
            AddLog("Параметры не отправлены: нет связи с SolidWorks.", LogLevel.Warn);
            return;
        }
        _syncDebounce.Stop();
        _syncing = true;
        SyncState = SyncState.Syncing;
        try
        {
            var plan = FramePlan();
            if (plan.Count > 0)
            {
                await PushFrameAsync(plan, "");
            }
            else
            {
                if (KitPending) await PushFrameAsync(plan, "");
                var result = await _sw.ApplyVariablesAsync(SwVariables(), addMissing: true);
                _lastSync = DateTime.Now;
                RebuildInfo = $"Перестроение {result.Rebuild.TotalSeconds.ToString("0.00", CultureInfo.GetCultureInfo("ru-RU"))} с";
                AddLog($"«{result.Document}»: обновлено переменных — {result.Updated}, добавлено — {result.Added}. {RebuildInfo}.", LogLevel.Ok);
            }
        }
        catch (Exception ex) when (SolidWorksService.IsDisconnect(ex))
        {
            _syncing = false;
            OnDisconnected();
            return;
        }
        catch (Exception ex)
        {
            _syncError = ShortError(ex);
            AddLog("Ошибка SolidWorks: " + _syncError, LogLevel.Error);
        }
        finally
        {
            _syncing = false;
        }
        await RefreshStatusAsync();
    }

    /// <summary>Размеры рамы типа в сцене: для серий с известными правилами приложение само пишет их в детали.</summary>
    private IReadOnlyList<FrameDimension> FramePlan() =>
        _baseModel is null ? Array.Empty<FrameDimension>()
            // размеры двери — один расчёт для всех типов по таблице (пользователь, 24.11.2026): рама, полотно, накладки МДФ
            : [.. DoorTypes.Plan(_doorType, new SizeInput(Config.WidthMm, Config.HeightMm, Config.FrameSpec.SillHeight, Config.Hinge, Config.HingeCount, _partConfigs)),
               .. Architrave.Plan(_profileMm, Config.WidthMm, Config.HeightMm, FrontPostNow()),   // лиштва: ширина = лицевая − 1, длины по серии
               // погонажный комплект — от той же рамы: длины основы, добора и телескопического наличника
               .. MouldingKit.Plan(_profileMm, _doorType is { Name: { Contours: 2, ProfileMm: 100 } } ? Door100.Frame(Config.WidthMm, Config.HeightMm) : null,
                                   Config.MouldingKit && _modelKit is not null, Config.MouldingBase)];

    /// <summary>Полки, высота и подъём порога height — из его конфигурации; читать только активную (неактивная — нули).
    /// Known — все полки прочитались (тогда порог правится).</summary>
    private async Task<(FrameConstruction Spec, bool Known)> ReadSillAsync(FrameConstruction spec, int height)
    {
        var part = ProfileFlanges.SillPart(height);
        var (file, dims) = ProfileFlanges.ReadPlan(part);
        var values = await _sw.ReadConfigurationDimensionsAsync(file, [.. dims, ProfileFlanges.SillHeightDim, ProfileFlanges.SillRiseDim],
            ProfileFlanges.SillConfiguration(height));
        var flanges = values.Take(dims.Count).ToList();
        // ноль — не размер (так SolidWorks отдаёт неактивную конфигурацию): не прочитано
        if (flanges.Any(v => v <= 0)) return (spec, false);
        spec = spec.WithOffsets(part, ProfileFlanges.FromModel(spec, part, flanges));
        if (values.Count == dims.Count + 2)
        {
            double sillMm = values[dims.Count], riseMm = values[dims.Count + 1];
            var sill = spec.Sill(height);
            if (!double.IsNaN(sillMm) && Math.Abs(sillMm - height) < 6) sill = sill with { HeightTweakMm = Math.Round(sillMm - height, 3) };
            spec = spec.WithSill(height, sill with { RiseTweakMm = ProfileFlanges.RiseTweak(height, riseMm, spec.SillGapShiftMm(height)) });
        }
        return (spec, ProfileFlanges.Known(flanges));
    }

    private async Task PushFrameAsync(IReadOnlyList<FrameDimension> plan, string prefix)
    {
        // снимок до первого await: пока SolidWorks пишет, Config может смениться (быстрый выбор другого окна порога);
        // запись, решение о перечитывании сцены и пометки «что в модели» — по снимку, иначе сцена запомнит не тот порог
        var hinges = (Side: Config.Hinge, Count: Config.HingeCount);
        // монтажный размер — в файл переменных модели (если её детали считают длины уравнениями; иначе сервис файл не трогает)
        // серия — по ней общая лиштва в модели выбирает правило 63 или 100
        var doorVariables = new DoorVariables(Config.WidthMm, Config.HeightMm, _doorType?.Name.ProfileMm ?? _profileMm);
        int sill = Config.FrameSpec.SillHeight;
        var kit = (On: Config.MouldingKit, Base: Config.MouldingBase);
        var section = SectionOf(Config.FrameSpec);
        var construction = ConstructionPlanNow();
        // основа комплекта — конфигурация «Погонажний-комплект-1» (только включённому: погашенному SolidWorks её не меняет)
        if (_modelKit is not null)
            construction = construction with { Configurations = [.. construction.Configurations, .. MouldingKit.Configurations(kit.On, kit.Base)] };
        var pushedSize = MountingSize.ToFrame(_profileMm, Config.WidthMm, Config.HeightMm);   // размер, который уходит в модель
        // файлы внешних видов (.p2m) — один раз на папку; существующие не перезаписываются
        if (AppearanceDir is { } dir && _appearanceDir != dir && _profileMm == 63)
        {
            try
            {
                int created = PowderAppearance.EnsureFiles(Appearances ?? new AppearanceFolders(dir, dir), await _sw.GetInstallDirAsync());
                _appearanceDir = dir;
                if (created > 0) AddLog($"{prefix}созданы внешние виды порошковой краски: {created} в «{dir}».", LogLevel.Info);
            }
            catch (Exception ex) when (!SolidWorksService.IsDisconnect(ex))
            {
                AddLog($"{prefix}внешние виды не созданы: {ShortError(ex)}", LogLevel.Warn);
            }
        }
        var writeClock = System.Diagnostics.Stopwatch.StartNew();
        var result = await _sw.ApplyFrameAsync(_typesDocument, FrameSide.Plan(_profileMm, hinges.Side), plan,
                                               [.. FrameHinges.Plan(_profileMm, hinges.Side, hinges.Count), .. FrameSide.TrimPlan(_profileMm, hinges.Side),
                                                .. _modelKit is null ? Array.Empty<ComponentSwitch>() : [MouldingKit.Switch(kit.On)]], construction,
                                               FrameSide.Mates(_profileMm, hinges.Side), FrameSide.LeafShift(_profileMm, sill, Config.HeightMm),
                                               FrameSide.ConfigPlan(_profileMm, hinges.Side), doorVariables);
        _lastSync = DateTime.Now;
        // время каждой записи — и без изменений (она идёт на каждую правку): сравнивать до/после оптимизаций
        AddLog($"{prefix}запись в SolidWorks: {writeClock.ElapsedMilliseconds / 1000.0:0.0} с, изменено {result.Changed}, без изменений {result.Unchanged} ({result.Stages}).", LogLevel.Info);
        if (result.Changed > 0)
        {
            RebuildInfo = $"Перестроение {result.Rebuild.TotalSeconds.ToString("0.00", CultureInfo.GetCultureInfo("ru-RU"))} с";
            AddLog($"{prefix}рама {Config.WidthMm}×{Config.HeightMm}, петли {(Config.Hinge == HingeSide.Right ? "справа" : "слева")} ×{Config.HingeCount}: изменено — {result.Changed}, " +
                   $"перестроено и сохранено документов — {result.Rebuilt}/{result.Saved}. {RebuildInfo}" +
                   (result.Stages.Length > 0 ? $" ({result.Stages})." : ".") +
                   (result.Items is { Count: > 0 } items ? $" Изменено: {string.Join("; ", items.Take(12))}{(items.Count > 12 ? "; …" : "")}." : ""), LogLevel.Ok);
        }
        if (result.SaveErrors is { Count: > 0 } errors)
            AddLog($"{prefix}не сохранены: {string.Join("; ", errors)}.", LogLevel.Warn);
        if (result.Missing.Count > 0)
            AddLog($"{prefix}не найдено в SolidWorks: {string.Join("; ", result.Missing)}.", LogLevel.Warn);
        if (result.Changed == 0 && result.Saved > 0)
            AddLog($"{prefix}ошибок перестройки больше нет — сохранено документов: {result.Saved}.", LogLevel.Ok);
        // модель перестроилась с ошибками: сервис ничего не сохранил. Полный список — в журнал, состояние связи — «ошибка»
        // (исключение ловят ApplyAsync и LiveSyncAsync); следующая запись перестроит и проверит эти документы снова
        if (result.RebuildErrors is { Count: > 0 } broken)
        {
            AddLog($"{prefix}модель перестроилась с ошибками — документы не сохранены: {RebuildCheck.Describe(broken)}. " +
                   "Верните размер или исправьте элемент в SolidWorks: сохранение повторится при следующей записи.", LogLevel.Error);
            throw new InvalidOperationException($"ошибки перестройки, не сохранено: {RebuildCheck.Describe(broken, 1)}");
        }

        // петли и порог в 3D-сцене: деталей другой стороны (и погашенной петли), другой высоты порога в загруженной
        // модели нет — забираем модель заново
        bool sillChanged = _profileMm == 63 && _modelSill != sill;
        // сечение профиля (двойной щелчок по стойке/порогу) — геометрия рамы другая, модель тоже забираем заново
        bool sectionChanged = _profileMm == 63 && _modelSection is { } shownSection && shownSection != section;
        // погонажный комплект включили, выключили или сменили основу — в загруженной модели его состояние другое
        bool stripChanged = MouldingKit.Differs(_modelKit, kit.On, kit.Base);
        if ((_modelHinges != hinges || sillChanged || sectionChanged || stripChanged) && ExternalName is { } type)
        {
            try
            {
                var data = await _sw.LoadModelAsync(_typesDocument, type);
                if (ModelFitter.Fit(data.Meshes) is { } loaded)
                {
                    var fit = Paint(loaded);
                    // модели с другим порогом (сечением, планкой) больше не годятся
                    if (sillChanged || sectionChanged || stripChanged) _sceneModels.Clear();
                    _modelSill = sill;
                    if (_modelKit is not null) _modelKit = kit;
                    _modelSection = section;
                    _modelHinges = hinges;
                    _sceneModels[hinges] = fit;
                    _baseModel = fit;
                    var (frameWidth, frameHeight) = MountingSize.ToFrame(_profileMm, Config.WidthMm, Config.HeightMm);
                    var (geomWidth, geomHeight) = ModelFitter.FrameSize(fit);
                    _sceneOrigin = new SceneOrigin(geomWidth, geomHeight, pushedSize.WidthMm, pushedSize.HeightMm);
                    (frameWidth, frameHeight) = SceneTarget(_sceneOrigin, frameWidth, frameHeight);
                    await ReadLeafAngleAsync();
                    ExternalModel = ModelFitter.StretchToFrame(fit, frameWidth, frameHeight);
                    _ = RefreshSillShapesAsync();
                    // порог стал активным впервые — его размеры теперь читаются (у неактивной конфигурации — нули)
                    var sillPart = ProfileFlanges.SillPart(sill);
                    if (!_flangesRead.Contains(sillPart) && Config.FrameSpec.SillHeight == sill &&
                        await ReadSillAsync(Config.FrameSpec, sill) is { Known: true } sillRead)
                    {
                        _flangesRead = [.. _flangesRead, sillPart];
                        Config = Config with { FrameSpec = Config.FrameSpec.WithOffsets(sillPart, sillRead.Spec.Offsets(sillPart)).WithSill(sill,
                            Config.FrameSpec.Sill(sill) with { HeightTweakMm = sillRead.Spec.Sill(sill).HeightTweakMm, RiseTweakMm = sillRead.Spec.Sill(sill).RiseTweakMm }) };
                        _modelSection = SectionOf(Config.FrameSpec);   // это уже модель — сцену заново не забирать
                        AddLog($"{prefix}Размеры порога {sill} прочитаны из его конфигурации.", LogLevel.Info);
                    }
                    AddLog($"{prefix}3D-сцена обновлена из SolidWorks: петли {(hinges.Side == HingeSide.Right ? "справа" : "слева")} ×{hinges.Count}, порог {sill} мм.", LogLevel.Info);
                }
            }
            catch (Exception ex) when (!SolidWorksService.IsDisconnect(ex))
            {
                AddLog($"{prefix}3D-сцена не обновлена: {ShortError(ex)}", LogLevel.Warn);
            }
        }
    }

    // ===== Live Sync =====

    // крупный вид детали открыт: правки — в приложении сразу, в SolidWorks — одним разом при выходе (Esc), в фоне
    private readonly SyncHold _syncHold = new();

    public void HoldLiveSync() => _syncHold.Hold(Config);

    // запись в SolidWorks — после этого (картинки панели досчитываются); правки не теряются, просто начнутся позже
    private Task _syncAfter = Task.CompletedTask;

    public void SyncAfter(Task work) => _syncAfter = work;

    // вышли из крупного вида: отправить — только если настройки отличаются от тех, что были при входе
    public void ReleaseLiveSync()
    {
        if (_syncHold.Release(Config)) ScheduleLiveSync();
    }

    /// <summary>Есть правки, ещё не ушедшие в SolidWorks (ждут выхода из крупного вида, паузы после правки или идёт запись).</summary>
    public bool HasUnsentEdits => _sw.IsConnected && LiveSyncEnabled && (_syncHold.Pending || _syncDebounce.IsEnabled || _pendingSync || _syncing);

    /// <summary>Закрытие программы: дождаться идущей записи и отправить отложенные правки. Раньше закрытие их теряло молча
    /// (задняя стенка петлевой стойки осталась 31 вместо 41 — сопряжения петель и лиштвы в SolidWorks не сошлись).</summary>
    public async Task FlushLiveSyncAsync()
    {
        if (!_sw.IsConnected || !LiveSyncEnabled) return;
        bool need = _syncHold.Reset() | _syncDebounce.IsEnabled | _pendingSync;
        _syncDebounce.Stop();
        _pendingSync = false;
        while (_syncing) await Task.Delay(100);
        if (need)
        {
            AddLog("Закрытие: неотправленные правки — в SolidWorks.", LogLevel.Info);
            await LiveSyncAsync();
        }
    }

    /// <summary>Записанное в модель — последние настройки типа в сцене: после перезапуска приложение начинает с них.</summary>
    private void Remember(DoorConfiguration written)
    {
        if (ExternalName is not { Length: > 0 } type) return;
        _remembered[type] = written;
        try { LastConfigStore.Save(LastConfigStore.DefaultPath, _remembered); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddLog("Последние настройки не сохранены: " + ex.Message, LogLevel.Warn);
        }
    }

    private void ScheduleLiveSync()
    {
        // тип читается из модели — это не правка: ничего в модель не пишется (раньше запуск записывал размер и сохранял)
        if (_typeLoading > 0) return;
        if (!_syncHold.Request()) return;
        if (!_sw.IsConnected || !LiveSyncEnabled) return;
        _syncDebounce.Stop();
        _syncDebounce.Start();
    }

    /// <summary>Автоматическая отправка после правки. Трогает только документ с переменными Door_*
    /// и только существующие переменные — чужие модели не меняются.</summary>
    private async Task LiveSyncAsync()
    {
        if (!_sw.IsConnected || !LiveSyncEnabled) return;
        if (_syncing)
        {
            _pendingSync = true;
            return;
        }
        _syncing = true;
        SyncState = SyncState.Syncing;
        // SolidWorks при перестройке и сохранении может забрать активное окно — тогда клавиши (Esc) уходили ему; было
        // активно приложение — после записи вернуть активность ему
        var window = System.Windows.Application.Current?.MainWindow;
        bool wasActive = window?.IsActive == true;
        var writing = Config;   // с чем идёт запись: после неё — «что в модели» для удержания в крупном виде
        try
        {
            var plan = FramePlan();
            if (plan.Count > 0)
            {
                await PushFrameAsync(plan, "Live Sync · ");
                _syncHold.Written(writing);
                Remember(writing);
            }
            else
            {
                // тип без своих размеров рамы: из переключателей пишется только погонажный комплект
                if (KitPending) await PushFrameAsync(plan, "Live Sync · ");
                var result = await _sw.ApplyVariablesAsync(SwVariables(), addMissing: false);
                Remember(writing);
                if (result.Updated > 0)
                {
                    _lastSync = DateTime.Now;
                    RebuildInfo = $"Перестроение {result.Rebuild.TotalSeconds.ToString("0.00", CultureInfo.GetCultureInfo("ru-RU"))} с";
                    AddLog($"Live Sync · «{result.Document}»: обновлено переменных — {result.Updated}. {RebuildInfo}.", LogLevel.Ok);
                }
                else if (_hasDoorVariables)
                {
                    _lastSync = DateTime.Now;
                }
            }
        }
        catch (Exception ex) when (SolidWorksService.IsDisconnect(ex))
        {
            _syncing = false;
            OnDisconnected();
            return;
        }
        catch (Exception ex)
        {
            _syncing = false;
            _syncError = ShortError(ex);
            SyncState = SyncState.Error;
            AddLog("Live Sync: " + _syncError, LogLevel.Error);
            return;
        }
        finally
        {
            _syncing = false;
            if (wasActive && window is { IsActive: false, WindowState: not System.Windows.WindowState.Minimized }) window.Activate();
        }

        await RefreshStatusAsync();
        if (_pendingSync)
        {
            _pendingSync = false;
            ScheduleLiveSync();
        }
    }

    /// <summary>Пульс: автоподключение к запущенному SolidWorks и контроль активного документа.</summary>
    private async Task HeartbeatAsync()
    {
        if (_probing || _syncing) return;
        _probing = true;
        try
        {
            if (!_sw.IsConnected)
            {
                if (!SolidWorksService.IsProcessRunning())
                {
                    _autoConnectTried = false;
                    return;
                }
                if (!_autoConnectTried && SyncState != SyncState.Connecting)
                {
                    _autoConnectTried = true;
                    await ConnectAsync();
                }
                return;
            }
            await RefreshStatusAsync();
        }
        finally
        {
            _probing = false;
        }
    }

    private async Task RefreshStatusAsync()
    {
        SwProbe probe;
        try
        {
            probe = await _sw.ProbeAsync();
        }
        catch (Exception ex)
        {
            _syncError = ShortError(ex);
            SyncState = SyncState.Error;
            return;
        }
        if (!probe.Alive)
        {
            OnDisconnected();
            return;
        }
        if (probe.Document != _activeDocument)
        {
            _activeDocument = probe.Document;
            if (_activeDocument is not null)
                AddLog($"Активный документ SolidWorks: «{_activeDocument}»" + (probe.HasDoorVariables ? "." : " — без переменных Door_*, Live Sync его не меняет."), LogLevel.Info);
        }
        _hasDoorVariables = probe.HasDoorVariables;
        UpdateConnectedState();
        RaiseSyncChanged();
        if (probe.Document is not null && probe.Document != _typesDocument) await LoadTypesAsync();
    }

    // ===== Типы из SolidWorks =====

    private async Task LoadTypesAsync()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var types = await _sw.GetTypesAsync();
            _typesDocument = types.Document;
            _typesPath = types.Path;
            Types.Clear();
            // только типы, дверь которых в сборке уже есть, и активная конфигурация; остальные не показываются
            var built = DoorTypeName.ShownTypes(types.Configurations, types.Components ?? [], types.Active);
            if (built.Count < types.Configurations.Count)
                AddLog($"Типы без двери в сборке не показываются: {string.Join(", ", types.Configurations.Except(built))}.", LogLevel.Info);
            foreach (var name in built)
            {
                bool active = name == types.Active;
                Types.Add(new SwTypeItem(name) { IsActive = active, Status = active ? "активная конфигурация" : "конфигурация SolidWorks" });
            }
            AddLog($"Типы из «{types.Document}»: {types.Configurations.Count} за {clock.ElapsedMilliseconds / 1000.0:0.0} с.", LogLevel.Info);
        }
        catch (Exception ex)
        {
            AddLog("Не удалось прочитать конфигурации: " + ShortError(ex), LogLevel.Error);
        }
        OnPropertyChanged(nameof(HasTypes));
        OnPropertyChanged(nameof(TypesHint));
        OnPropertyChanged(nameof(HomeTitle));
        clock.Restart();
        await LoadPreviewsAsync();
        AddLog($"Превью типов — {clock.ElapsedMilliseconds / 1000.0:0.0} с.", LogLevel.Info);
        // в сцене ещё нет модели (запуск) — начать с активной конфигурации SolidWorks, иначе «2 ПК 63 мм»
        if (ExternalModel is null && StartTypeName(Types.Select(t => t.Name).ToList(), Types.FirstOrDefault(t => t.IsActive)?.Name) is { } start)
            SelectedType = Types.First(t => t.Name == start);
    }

    /// <summary>Превью карточек: сначала фото «&lt;имя конфигурации&gt;.jpg» рядом со сборкой (или в «Фото»),
    /// иначе эскиз из файла SolidWorks; где нет ни того ни другого — карточка покажет схему профиля.</summary>
    private async Task LoadPreviewsAsync()
    {
        int found = 0, photos = 0;
        string assembly = _typesPath;
        foreach (var item in Types.ToList())
        {
            try
            {
                // фото читается в фоне: папка может быть на Google Drive
                var photo = await Task.Run(() => TypePhotos.Find(assembly, item.Name) is { } path ? TypePhotos.Load(path) : null);
                if (photo is not null)
                {
                    item.Preview = photo;
                    photos++;
                    continue;
                }
            }
            catch (Exception ex)
            {
                AddLog($"Фото типа «{item.Name}» не прочитано: {ex.Message}", LogLevel.Warn);
            }
            try
            {
                var preview = await _sw.GetPreviewAsync(item.Name);
                if (preview is null) continue;
                item.Preview = preview;
                found++;
            }
            catch (Exception ex) when (!SolidWorksService.IsDisconnect(ex))
            {
                // эскиза нет — не ошибка: останется схема профиля
            }
        }
        if (Types.Count > 0)
            AddLog($"Превью типов: фото {photos}, эскизы из файла {found} из {Types.Count}" +
                   (photos < Types.Count && assembly.Length > 0 ? $"; фото кладите как «<тип>.jpg» в {Path.GetDirectoryName(assembly)} или в «{TypePhotos.Folder}»." : "."), LogLevel.Info);
    }

    /// <summary>Наличник типа по правилу — ширина = лицевая стойка − 1, длины по размеру двери; в SolidWorks пишется только
    /// лиштва (остальное при загрузке не трогается). true — что-то изменилось.</summary>
    private async Task<bool> ApplyArchitraveAsync(string type, int widthMm, int heightMm)
    {
        var plan = Architrave.Plan(_profileMm, widthMm, heightMm, _profileMm == 63 ? _frontPostMm ?? FrontPostNow() : _frontPostMm);
        if (plan.Count == 0 || !_sw.IsConnected || !LiveSyncEnabled) return false;
        try
        {
            var result = await _sw.ApplyFrameAsync(_typesDocument, [], plan);
            if (result.Missing.Count > 0)
                AddLog($"Наличник «{type}»: не найдено в SolidWorks: {string.Join("; ", result.Missing)}.", LogLevel.Warn);
            if (result.RebuildErrors is { Count: > 0 } broken)
                AddLog($"Наличник «{type}»: модель перестроилась с ошибками — документы не сохранены: {RebuildCheck.Describe(broken)}.", LogLevel.Error);
            if (result.Changed > 0)
                AddLog($"Наличник «{type}»: ширина {plan.First(d => d.Dimension is "D2@Ескіз1" or "D1@Ескіз1").ValueMm:0.#} мм (лицевая стойка − 1), длины под {widthMm}×{heightMm} — изменено {result.Changed}.", LogLevel.Ok);
            return result.Changed > 0;
        }
        catch (Exception ex) when (!SolidWorksService.IsDisconnect(ex))
        {
            AddLog($"Наличник «{type}» не перестроен: {ShortError(ex)}", LogLevel.Warn);
            return false;
        }
    }

    /// <summary>Выбор типа: активирует конфигурацию в SolidWorks, забирает её геометрию и ставит модель в проём.</summary>
    private async Task LoadTypeAsync(SwTypeItem item)
    {
        if (item.IsBusy || !_sw.IsConnected) return;
        item.IsBusy = true;
        _typeLoading++;
        OnPropertyChanged(nameof(IsTypeLoading));
        item.Status = "загрузка из SolidWorks…";
        // время этапов — в журнал: загрузка — десятки обращений к SolidWorks, видно, что из них дорого
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var stages = new List<string>();
        long last = 0;
        void Stage(string name) { stages.Add($"{name} {(clock.ElapsedMilliseconds - last) / 1000.0:0.0} с"); last = clock.ElapsedMilliseconds; }
        try
        {
            var data = await _sw.LoadModelAsync(_typesDocument, item.Name);
            Stage($"сетки ({data.Timing})");
            foreach (var t in Types)
            {
                t.IsActive = ReferenceEquals(t, item);
                t.InScene = false;
                if (!t.IsActive && !t.IsEmpty) t.Status = "конфигурация SolidWorks";
            }
            OnPropertyChanged(nameof(HomeTitle));
            var fit = ModelFitter.Fit(data.Meshes) is { } raw ? Paint(raw) : null;   // сразу в цветах рамы и полотна
            Stage("вписывание");
            if (data.Unplaced is { Count: > 0 } lost)
                AddLog($"В SolidWorks у компонентов нет положения в сборке — в сцене пропущены: {string.Join(", ", lost.Select(n => n.Split('/').Last()))}. " +
                       "Переоткройте сборку в SolidWorks.", LogLevel.Warn);
            if (fit is null)
            {
                item.IsEmpty = true;
                item.Status = "пусто — в конфигурации нет геометрии";
                _baseModel = null;
                ExternalModel = null;
                ExternalName = null;
                AddLog($"Тип «{item.Name}»: в конфигурации нет видимой геометрии.", LogLevel.Warn);
                return;
            }

            item.IsEmpty = false;
            item.InScene = true;
            // в поля — монтажный размер из заказа: рама по ушкам (часть в стене) минус припуск серии
            _profileMm = MountingSize.ProfileOf(item.Name, _typesDocument);
            _doorType = DoorTypes.Of(item.Name);
            var (frameWidth, frameHeight) = ModelFitter.FrameSize(fit);
            var (orderWidth, orderHeight) = MountingSize.FromFrame(_profileMm, frameWidth, frameHeight);
            int w = (int)Math.Round(orderWidth), h = (int)Math.Round(orderHeight);
            // размер — из самих размеров деталей рамы, если они есть: замер по геометрии сбивается развёрнутым полотном,
            // наличником и т. п., а первая синхронизация записала бы неверный размер в модель
            _frontPostMm = null;
            // дверь 100: конфигурации деталей рамы, полотна и накладок — в них приложение пишет размеры
            _partConfigs = _doorType is { } sized ? await _sw.GetReferencedConfigurationsAsync(sized.Parts) : new Dictionary<string, string>();
            if (_doorType is { } scoped &&
                scoped.Parts.Where(part => !_partConfigs.ContainsKey(part.Component)).Select(part => part.Component).ToList() is { Count: > 0 } unreadConfigs)
                AddLog($"Тип «{item.Name}»: не прочитаны конфигурации {string.Join(", ", unreadConfigs)} — их размеры приложение не меняет.", LogLevel.Warn);
            if (DoorTypes.LoadPlan(_doorType) is { Count: > 0 } sizePlan)
            {
                var sizeRead = await _sw.ReadDimensionsAsync(sizePlan);
                _frontPostMm = FrameDimensions.FrontPost(_doorType?.Name.ProfileMm, sizeRead);
                // деталь не нашлась (переименована, удалена) — сказать прямо, а не молча мерить дверь по геометрии сцены
                var notFound = sizeRead.Where(d => !double.IsFinite(d.ValueMm))
                                   .Select(d => $"{d.Assembly} · {(d.Component.Length > 0 ? d.Component : d.Dimension)}").Distinct().ToList();
                if (notFound.Count > 0)
                    AddLog($"Тип «{item.Name}»: в модели не найдены {string.Join("; ", notFound)} — их размеры приложение не читает и не меняет " +
                           "(деталь переименована или удалена?).", LogLevel.Warn);
                if (DoorTypes.OrderSize(_doorType, sizeRead) is { } bySize)
                {
                    if (Math.Abs(bySize.Width - w) > 2 || Math.Abs(bySize.Height - h) > 2)
                        AddLog($"Тип «{item.Name}»: по геометрии сцены {w}×{h} мм, по размерам деталей рамы {bySize.Width}×{bySize.Height} мм — берётся по деталям.", LogLevel.Warn);
                    (w, h) = bySize;
                }
                else
                    AddLog($"Тип «{item.Name}»: размер рамы по деталям не прочитан — монтажный {w}×{h} мм взят по геометрии сцены и может быть неточным.", LogLevel.Warn);
            }
            Stage("размер рамы");
            // наличник — по правилу (ширина = лицевая стойка − 1, длины по размеру): лиштва общая для типов, после другого типа
            // в ней его размеры. Пишется только она; изменилась — геометрия сцены забирается заново
            if (await ApplyArchitraveAsync(item.Name, w, h) && await _sw.LoadModelAsync(_typesDocument, item.Name) is { } again &&
                ModelFitter.Fit(again.Meshes) is { } refit)
            {
                data = again;
                fit = Paint(refit);
                (frameWidth, frameHeight) = ModelFitter.FrameSize(fit);
            }
            Stage("наличник");
            item.Status = $"в сцене · монтажный {w}×{h} мм · рама по ушкам {frameWidth:0}×{frameHeight:0}";
            if (_doorType is null)
                AddLog($"Тип «{item.Name}» не описан в таблице типов приложения — ширину и высоту его деталей приложение не пишет.", LogLevel.Warn);
            // основа — запомненные настройки этого типа (фурнитура, открывание, отделка…), размеры и прочее — из модели
            var basis = LastConfigStore.Basis(_remembered, item.Name, Config);
            // сторона петель — как сейчас в модели (по левой петлевой стойке): загрузка типа ничего в модели не переключает
            var hinge = basis.Hinge;
            // модель, переведённая на конфигурации стороны, — по конфигурации двери («Ліва»/«Права»); старая — по левой петлевой стойке
            if (FrameSide.ConfigPlan(_profileMm, HingeSide.Left)?.Configurations[0] is { } doorSide &&
                FrameSide.SideOf(await _sw.GetComponentConfigurationAsync(doorSide.Assembly, doorSide.Component)) is { } configured)
                hinge = configured;
            else if (FrameSide.Plan(_profileMm, HingeSide.Left) is { Count: > 0 } sides &&
                await _sw.IsComponentVisibleAsync(sides[0].Assembly, sides[0].Component) is bool leftShown)
                hinge = leftShown ? HingeSide.Left : HingeSide.Right;
            // количество петель — тоже как в модели: средняя петля блока этой стороны включена → 3, погашена → 2
            var hingeCount = basis.HingeCount;
            // как блок показывает верхняя сборка: сам документ блока может стоять в конфигурации другой стороны (пустой)
            if (FrameHinges.Middle(FrameHinges.Plan(_profileMm, hinge, 3)) is { } middle &&
                (await _sw.IsVisibleInAsync(FrameSide.TypesAssembly, middle.Assembly, middle.Component)
                 ?? await _sw.IsComponentVisibleAsync(middle.Assembly, middle.Component)) is bool middleShown)
                hingeCount = middleShown ? 3 : 2;
            Stage("петли");
            // погонажный комплект — как в модели: включён / погашен, основа — по его конфигурации (у погашенного — запомненная);
            // нет в сборке — переключатель неактивен
            var kitShown = await _sw.IsComponentVisibleAsync(MouldingKit.Switch(true).Assembly, MouldingKit.Component);
            var kitBase = MouldingKit.BaseOf(await _sw.GetComponentConfigurationAsync(FrameSide.TypesAssembly, MouldingKit.Component)) ?? basis.MouldingBase;
            // конструкция — тоже из модели (порог, листы, нержавейка, краски): перезапуск не возвращает значения по
            // умолчанию поверх модели; краска не отделима от листа — остаётся своя, металл = лист − краска
            var spec = basis.FrameSpec;
            int? modelSill = null;
            if (ConstructionPlan.Places(_profileMm, hinge) is { } places)
            {
                var read = await _sw.ReadConstructionAsync(places);
                Stage("конструкция");
                spec = ConstructionReading.Apply(spec, read);
                if (read.SillHeight == spec.SillHeight) modelSill = spec.SillHeight;
                // полки, глубина и ширина — у каждой стойки и каждого порога свои: читаются из каждой детали (порог — в
                // конфигурации своей высоты: документ детали отдаёт свою активную). Иначе первая запись вернула бы исходные
                // размеры поверх правок; не прочиталось — деталь не правится
                var known = new HashSet<ProfilePart>();
                foreach (var part in ProfileFlanges.Posts)
                {
                    var (file, dims) = ProfileFlanges.ReadPlan(part);
                    var (values, _) = await _sw.ReadPartAsync(_typesDocument, file, dims);
                    spec = spec.WithOffsets(part, ProfileFlanges.FromModel(spec, part, values));
                    if (ProfileFlanges.Known(values)) known.Add(part);
                }
                Stage("стойки");
                // порог — только тот, что сейчас в модели (активная конфигурация детали): размеры неактивной конфигурации
                // SolidWorks отдаёт нулями (глубина порогов 43 и 33 читалась как 0 — правка «51» считалась от нуля). Другие
                // пороги дочитываются, когда становятся активными (после выбора, при перечитывании сцены)
                if (modelSill is int active && await ReadSillAsync(spec, active) is { Known: true } sillRead)
                {
                    spec = sillRead.Spec;
                    known.Add(ProfileFlanges.SillPart(active));
                }
                _flangesRead = known;
                Stage("порог");
            }
            _modelHinges = (hinge, hingeCount);
            _modelKit = kitShown is bool kitOn ? (kitOn, kitBase) : null;
            _sceneModels.Clear();
            _modelSill = modelSill;   // null — высота порога не прочиталась: после первой записи сцена перечитывается
            _modelSection = SectionOf(spec);
            // размер двери — по раме модели (без ограничений каталога: это реальная модель).
            // Дверь показывается только теперь, когда из модели прочитано всё: размер, петли, конструкция и цвета. Раньше она
            // появлялась сразу, с размером по умолчанию (1480×2200) — растянутая «чужая» дверь на время чтения или навсегда, если чтение оборвалось
            _baseModel = null;   // новый размер не должен растягивать прежнюю модель перед заменой
            Config = basis with { Construction = ConstructionType.Single, WidthMm = w, HeightMm = h, Hinge = hinge, HingeCount = hingeCount, FrameSpec = spec,
                                   MouldingKit = kitShown ?? false, MouldingBase = kitBase };
            Stage("конфигурация двери");
            fit = Paint(fit);   // цвета рамы, полотна и отделки — уже прочитанные из модели
            Stage("покраска");
            _sceneModels[(hinge, hingeCount)] = fit;
            ExternalName = item.Name;
            Stage("имя");
            _baseModel = fit;
            await ReadLeafAngleAsync();
            ExternalModel = fit;
            {
                var (geomWidth, geomHeight) = ModelFitter.FrameSize(fit);
                var (loadedFrameWidth, loadedFrameHeight) = MountingSize.ToFrame(_profileMm, w, h);
                _sceneOrigin = new SceneOrigin(geomWidth, geomHeight, loadedFrameWidth, loadedFrameHeight);
            }
            Stage("модель в сцену");
            _ = RefreshSillShapesAsync();
            _ = RefreshMouldingShapesAsync();
            Stage("сцена");
            item.Preview ??= ThumbnailRenderer.Render(fit);
            int triangles = fit.Meshes.Sum(m => m.Triangles.Count) / 3;
            AddLog($"Загрузка «{item.Name}»: {clock.ElapsedMilliseconds / 1000.0:0.0} с — {string.Join(", ", stages)}.", LogLevel.Info);
            AddLog($"Тип «{item.Name}» в сцене: {fit.Meshes.Count} тел, {triangles:N0} треугольников, монтажный размер {w}×{h} мм, рама по ушкам {frameWidth:0}×{frameHeight:0} мм, " +
                   $"габарит {fit.WidthMm:0}×{fit.HeightMm:0} мм" +
                   (data.Skipped > 0 ? $"; без геометрии (облегчённые): {data.Skipped}." : "."), LogLevel.Ok);
        }
        catch (Exception ex) when (SolidWorksService.IsDisconnect(ex))
        {
            item.Status = "нет связи с SolidWorks";
            OnDisconnected();
        }
        catch (Exception ex)
        {
            item.Status = "ошибка: " + ShortError(ex);
            AddLog($"Тип «{item.Name}»: {ShortError(ex)}", LogLevel.Error);
        }
        finally
        {
            item.IsBusy = false;
            _typeLoading--;
            OnPropertyChanged(nameof(IsTypeLoading));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void UpdateConnectedState()
    {
        if (_syncing) return;
        SyncState = !LiveSyncEnabled ? SyncState.Paused : _hasDoorVariables ? SyncState.Live : SyncState.NoDocument;
    }

    private void OnDisconnected()
    {
        bool wasConnected = IsSwConnected;
        _sw.Disconnect();
        _syncDebounce.Stop();
        IsSwConnected = false;
        _activeDocument = null;
        _hasDoorVariables = false;
        _lastSync = null;
        SyncState = SyncState.Disconnected;
        if (wasConnected) AddLog("Связь с SolidWorks потеряна.", LogLevel.Warn);
        RaiseSyncChanged();
    }

    private List<(string Name, string Expression)> SwVariables() => _variables.Select(v => (v.Name, v.SwExpression)).ToList();

    private string SyncAgo()
    {
        if (_lastSync is not DateTime t) return "на связи";
        var ago = DateTime.Now - t;
        if (ago.TotalSeconds < 5) return "синхронизировано только что";
        if (ago.TotalSeconds < 60) return $"синхр. {(int)ago.TotalSeconds} с назад";
        return $"синхр. {(int)ago.TotalMinutes} мин назад";
    }

    private void RaiseSyncChanged()
    {
        OnPropertyChanged(nameof(SyncTitle));
        OnPropertyChanged(nameof(SyncDetail));
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(SwStatus));
        OnPropertyChanged(nameof(SwVersion));
        OnPropertyChanged(nameof(LiveSyncText));
        OnPropertyChanged(nameof(SyncShort));
    }

    private static string ShortError(Exception ex)
    {
        var e = ex is System.Reflection.TargetInvocationException { InnerException: not null } t ? t.InnerException! : ex;
        string message = e.Message.Trim();
        return message.Length > 90 ? message[..90] + "…" : message;
    }
}
