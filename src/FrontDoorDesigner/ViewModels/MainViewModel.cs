using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using FrontDoorDesigner.Infrastructure;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{

    private readonly SolidWorksService _sw = new();
    private DoorConfiguration _config = new();
    // последние настройки каждого типа (фурнитура, петли, отделка…) — переживают перезапуск
    private readonly Dictionary<string, DoorConfiguration> _remembered = LastConfigStore.Load(LastConfigStore.DefaultPath);
    private bool _isSwConnected;
    private readonly DispatcherTimer _syncDebounce;
    private readonly DispatcherTimer _heartbeat;
    private readonly DispatcherTimer _syncClock;
    private SyncState _syncState = SyncState.Disconnected;
    // 23.12.2026: при запуске запись в SolidWorks на паузе. Модель с ноября сильно изменилась, запись размеров под нынешнюю
    // модель ещё не проверена — включается только вручную щелчком по индикатору связи (SyncIndicatorCommand).
    // связь с SolidWorks при запуске выключена; FDD_LIVE_SYNC=1 — включена сразу (для проверок окна на копии модели)
    private bool _liveSyncEnabled = Environment.GetEnvironmentVariable("FDD_LIVE_SYNC") == "1";
    private string? _activeDocument;
    private bool _hasDoorVariables;
    private DateTime? _lastSync;
    private string _syncError = "";
    private string _revision = "";
    private bool _probing, _syncing, _pendingSync, _autoConnectTried;
    private SwTypeItem? _selectedType;
    private string _typesDocument = "";
    // полный путь сборки с типами: сохранённые сцены — по нему (у пробной копии модели то же название «Дизайнер»)
    private string _typesPath = "";
    private FittedModel? _externalModel;
    private FittedModel? _baseModel;   // геометрия типа как она пришла из SolidWorks — растяжка всегда от неё
    private int? _profileMm;           // серия профиля типа в сцене — по ней монтажный размер переводится в раму
    // дверь 100: в какой конфигурации каждая деталь рамы, полотна и накладок (читается при загрузке типа) — туда и пишутся размеры
    // тип в сцене по таблице типов (DoorTypes): по нему пишутся и читаются ширина и высота; нет в таблице — размеры деталей не пишутся
    private DoorType? _doorType;
    private (bool On, MouldingBase Base)? _modelKit;   // погонажный комплект в модели сцены: включён ли и основа (null — нет в сборке)
    private string? _externalName;
    private string _rebuildInfo = "Перестроение: —";
    private List<GlobalVariable> _variables = new();

    /// <summary>Программу можно закрыть: нет обмена с SolidWorks (пользователь: «нет передачи — кнопка активна и светится красным,
    /// есть — серая и неактивная»).</summary>
    // ===== Индикатор связи у названия (пользователь, 16.11.2026): зелёный — передаёт, оранжевый — ожидание, красный — завис =====

    /// <summary>Обмен дольше этого — «завис» (самый долгий нормальный — загрузка типа, ~20 с).</summary>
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
        // текстуры дерева — в фоне с самого запуска, пока идёт подключение к SolidWorks и чтение двери: к постройке сцены готовы
        var startConfig = _config;
        _ = Task.Run(() => Rendering.DoorSceneBuilder.WarmTextures(startConfig));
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

        ToggleDoorCommand = new RelayCommand(() =>
        {
            IsDoorOpen = !IsDoorOpen;
            // модель с пределом «Відкривання» — и в SolidWorks: открыть на 110°, закрыть
            // пока выключено: закрывание шло через внутреннюю сторону, полотно отрывалось от петли (09.11.2026)
            if (MoveLeafInSolidWorks && double.IsFinite(LeafPoseDegrees) && _sw.IsConnected) _ = MoveLeafAsync(IsDoorOpen ? DoorOpenSwDegrees : 0);
        }, () => !IsTypeLoading);   // пока модель читается (на экране может быть сохранённая сцена) — замок ждёт
        PrevTypeCommand = new RelayCommand(() => StepType(-1), () => Types.Count > 1 && !IsTypeLoading);
        NextTypeCommand = new RelayCommand(() => StepType(1), () => Types.Count > 1 && !IsTypeLoading);
        SyncCutsCommand = new AsyncRelayCommand(() => _cuts = SyncCutsAsync(byHand: true), () => !IsTypeLoading);   // пока модель читается, нажатие молча пропадало (25.12.2026)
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
    public ICommand ToggleDoorCommand { get; }
    public ICommand PrevTypeCommand { get; }
    public ICommand NextTypeCommand { get; }
    public ICommand SyncIndicatorCommand { get; }
    /// <summary>Привести вырезы в деталях двери к установленной фурнитуре.</summary>
    public ICommand SyncCutsCommand { get; }

    // ===== Конфигурация =====
    public DoorConfiguration Config
    {
        get => _config;
        private set
        {
            if (!Set(ref _config, value)) return;
            RebuildDerived();
            // модель из SolidWorks следует за размерами двери (растяжка от исходной геометрии), проём — за моделью;
            // в полях — монтажный размер из заказа, рама по ушкам получается по таблице серии (S63: ширина +2 мм)
            if (_baseModel is not null && ExternalModel is not null)
            {
                var (orderFrameWidth, orderFrameHeight) = MountingSize.ToFrame(_profileMm, value.WidthMm, value.HeightMm);
                var (targetWidth, targetHeight) = SceneTarget(_sceneOrigin, orderFrameWidth, orderFrameHeight);
                var (frameWidth, frameHeight) = ModelFitter.FrameSize(ExternalModel);
                if (Math.Abs(frameWidth - targetWidth) > 0.5 || Math.Abs(frameHeight - targetHeight) > 0.5)
                    ExternalModel = ModelFitter.StretchToFrame(_baseModel, targetWidth, targetHeight);
            }
            OnPropertyChanged(string.Empty);
            ScheduleLiveSync();
        }
    }

    public DoorLayout Layout => new(Config.WidthMm, Config.HeightMm, Config.Construction);
    public DoorModel ModelInfo => Catalog.FindModel(Config.ModelCode);
    public Finish LeafFinish => Catalog.FindFinish(Config.LeafFinishId);
    public Finish ArchitraveFinish => Catalog.FindFinish(Config.ArchitraveFinishId);

    // ===== Главный экран (в стиле Tesla): дверь прямо, сверху — замок, тип и индикатор связи =====
    private bool _isDoorOpen;

    /// <summary>Дверь на главном экране открыта (замок в строке сверху: открытый замок — открыть дверь).</summary>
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

    // угол полотна в модели — сразу после чтения сеток: по нему сетки приводятся к закрытой двери, замок — по нему
    private async Task<double> ReadLeafAngleAsync()
    {
        try { return await _sw.ReadLeafOpenAngleAsync(); }
        catch (Exception ex) when (!SolidWorksService.IsDisconnect(ex)) { return double.NaN; }
    }

    // до показа новой модели: как полотно стоит в сетках сцены (после приведения к закрытой двери — 0) и открыт ли замок
    private void SetLeafPose(double modelDegrees, bool closedInScene)
    {
        LeafPoseDegrees = double.IsFinite(modelDegrees) && closedInScene ? 0 : modelDegrees;
        if (double.IsFinite(modelDegrees)) IsDoorOpen = modelDegrees > 1;
    }

    // замок в окне — полотно и в SolidWorks (в фоне: перестройка — секунды)
    private async Task MoveLeafAsync(double degrees)
    {
        try
        {
            double now = await _sw.SetLeafOpenAngleAsync(degrees);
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

    /// <summary>Надпись сверху — тип двери, как «Model 3» на экране Tesla.</summary>
    public string HomeTitle => HomeTitleFor(SelectedType?.Name, Types.FirstOrDefault(t => t.IsActive)?.Name);

    /// <summary>Тип читается из SolidWorks — на главном экране под надписью «Загрузка…», стрелки ждут.</summary>
    public bool IsTypeLoading => _typeLoading > 0;

    /// <summary>Ход загрузки двери из SolidWorks, 0…1 — отметки этапов (<see cref="Views.LoadingLetters"/>): по нему красятся буквы
    /// надписи загрузки.</summary>
    public double LoadProgress
    {
        get => _loadProgress;
        private set => Set(ref _loadProgress, value);
    }
    private double _loadProgress;

    /// <summary>Из SolidWorks читается ДРУГОЙ тип, чем показан: дверь прежнего типа на экране прячется до новой сцены.</summary>
    public bool IsTypeSwitching
    {
        get => _isTypeSwitching;
        private set => Set(ref _isTypeSwitching, value);
    }
    private bool _isTypeSwitching;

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
        _cutsAfterLoad = true;   // у другого типа может стоять другая фурнитура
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

    /// <summary>Модель из SolidWorks в проёме сцены; null — процедурная дверь конфигуратора.</summary>
    public FittedModel? ExternalModel
    {
        get => _externalModel;
        private set { if (Set(ref _externalModel, value)) ReadParts(); }
    }

    public string? ExternalName
    {
        get => _externalName;
        private set { if (Set(ref _externalName, value)) MarkCards(); }
    }

    // ===== Шаг 2: размеры =====
    /// <summary>Пределы полей: для типа из SolidWorks — таблица монтажных размеров его серии, иначе — каталог.</summary>
    private (int MinWidth, int MaxWidth, int MinHeight, int MaxHeight) SizeLimits =>
        _baseModel is not null && _doorType is { } described ? described.Limits
            : MountingSize.Limits(_baseModel is null ? null : _profileMm, Config.Construction);

    public int WidthMm => Config.WidthMm;

    public int HeightMm => Config.HeightMm;

    // быстрые щелчки «+ / −» (пользователь, 13.11.2026: «приложение при каждом клике подвисает»): сначала только число,
    // дверь (растяжка модели, сцена) — одним разом, когда щелчки стихли
    private int? _previewWidth, _previewHeight;

    /// <summary>Ширина под кнопками: набранная щелчками, ещё не применённая к двери, — или текущая.</summary>
    public int WidthShown => _previewWidth ?? WidthMm;

    public int HeightShown => _previewHeight ?? HeightMm;

    public void PreviewSize(int dWidth, int dHeight)
    {
        // модель ещё читается (на экране может быть сохранённая сцена): размер, набранный сейчас, после чтения пропал бы
        if (IsTypeLoading) return;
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

    // ===== Толщина полотна: накладки МДФ =====
    // металл полотна и стоящая фурнитура — по модели (читаются вместе с типом); накладок в показанной двери нет — _hasMdf = false
    private bool _hasMdf;
    private double? _leafBetweenMm;
    private LeafHardware _hardware = LeafHardware.None;
    // толщина накладок в модели на момент чтения типа и после каждой удачной записи
    private (int Outer, int Inner)? _modelMdf;

    /// <summary>В показанной двери есть накладки МДФ — толщину листа можно менять.</summary>
    public bool HasMdf => _hasMdf;

    public int OuterMdfMm => Config.OuterMdfMm;

    public int InnerMdfMm => Config.InnerMdfMm;

    /// <summary>Толщина полотна: металл и обе накладки; металл не прочитан — null (тогда и предупреждений нет).</summary>
    public LeafThickness? Leaf => _hasMdf && _leafBetweenMm is double between ? new LeafThickness(between, Config.OuterMdfMm, Config.InnerMdfMm) : null;

    public bool HasLeafTotal => Leaf is not null;

    public double LeafTotalMm => Leaf?.TotalMm ?? 0;

    /// <summary>Что из штатной фурнитуры не подходит к этой толщине (пользователь, 31.12.2026: «предупреждение типа короткие болты»).</summary>
    public IReadOnlyList<HardwareFit.Note> LeafNotes => Leaf is { } leaf ? HardwareFit.Check(leaf, _hardware) : Array.Empty<HardwareFit.Note>();

    public bool LeafWarns => LeafNotes.Any(n => n.Warns);

    /// <summary>Подсказка у толщины полотна: из чего она сложена и что не подходит.</summary>
    public string LeafDetail => Leaf is { } leaf ? Localization.LeafText.Describe(Localization.Strings.Instance, leaf, LeafNotes) : "";

    /// <summary>Накладка МДФ — на соседний лист ряда (толще или тоньше). В SolidWorks уходит так же, как размер двери: когда
    /// мышь ушла с кнопок.</summary>
    public void StepMdf(bool outer, int direction)
    {
        if (IsTypeLoading || !_hasMdf) return;
        int now = outer ? Config.OuterMdfMm : Config.InnerMdfMm, next = LeafThickness.Step(now, direction);
        if (next == now) return;
        Config = outer ? Config with { OuterMdfMm = next } : Config with { InnerMdfMm = next };
    }

    /// <summary>Толщина накладок МДФ — в модель, если она отличается от прочитанной (или записанной в прошлый раз). Возвращает
    /// true, если модель изменилась (сцену надо перечитать).</summary>
    private async Task<bool> PushMdfAsync(string prefix)
    {
        int outer = Config.OuterMdfMm, inner = Config.InnerMdfMm;
        if (!_hasMdf || _modelMdf is not { } inModel || (inModel.Outer == outer && inModel.Inner == inner)) return false;
        var result = await _sw.ApplyLeafMdfAsync(_typesDocument, outer, inner);
        _lastSync = DateTime.Now;
        if (result.Documents == 0)
        {
            AddLog($"{prefix}в показанной двери нет накладок МДФ — толщина {outer} / {inner} мм не записана.", LogLevel.Warn);
            return false;
        }
        _modelMdf = (outer, inner);
        if (result.Written == 0) return false;
        AddLog($"{prefix}МДФ {outer} мм снаружи и {inner} мм изнутри — в SolidWorks, перестроение " +
               $"{result.Rebuild.TotalSeconds.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"))} с. Модель не сохранена.", LogLevel.Ok);
        if (LeafWarns) AddLog(prefix + LeafDetail.Replace(Environment.NewLine, " "), LogLevel.Warn);
        if (result.Errors.Count > 0)
            AddLog($"{prefix}после перестроения в модели ошибки: {string.Join("; ", result.Errors.Take(10))}{(result.Errors.Count > 10 ? "; …" : "")}.", LogLevel.Error);
        return true;
    }

    public HandleOption SelectedHandle => Catalog.FindHandle(Config.HandleId);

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

    public string SwVersion => IsSwConnected ? $"SolidWorks {SolidWorksService.FormatRevision(_revision)}" : "";

    public string RebuildInfo
    {
        get => _rebuildInfo;
        private set => Set(ref _rebuildInfo, value);
    }

    // ===== Логика =====

    private void RebuildDerived()
    {
        _variables = BuildVariables();
    }

    private List<GlobalVariable> BuildVariables()
    {
        var l = Layout;
        var handle = SelectedHandle;
        var list = new List<GlobalVariable>
        {
            new("Door_Width", l.Width),
            new("Door_Height", l.Height),
            new("Leaf_Width", l.LeafWidth),
            new("Leaf_Height", l.LeafHeight),
        };
        if (l.SideCount > 0) list.Add(new("Sidelight_Width", DoorLayout.SideWidth));
        if (l.HasTransom) list.Add(new("Transom_Height", DoorLayout.TransomHeight));
        list.Add(new("Profile_Width", DoorLayout.Profile));
        list.Add(new("Frame_Depth", DoorLayout.Depth));
        if (handle.LengthMm > 0) list.Add(new("Handle_Length", handle.LengthMm));
        list.Add(new("Inlay_Count", ModelInfo.InlayCount));
        list.Add(new("Hinge_Right", Config.Hinge == HingeSide.Right ? 1 : 0));   // 1 — петли справа
        return list;
    }

    private void AddLog(string text, LogLevel level)
    {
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
            LoadProgress = Views.LoadingLetters.Connected;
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

    /// <summary>Размер двери — в модель через API (23.12.2026, пользователь: «не через Двері.txt… через API передавай»): управляющие
    /// размеры «Ширина» и «Висота» в деталях, затем перестроение. Модель не сохраняется. Возвращает true, если размер в модели
    /// изменился (сцену надо перечитать).</summary>
    // размер двери в модели на момент чтения типа и после каждой удачной записи
    private (int Width, int Height)? _modelSize;

    private async Task<bool> PushSizeAsync(string prefix)
    {
        var writeClock = System.Diagnostics.Stopwatch.StartNew();
        var result = await _sw.ApplyDoorSizeAsync(_typesDocument, Config.WidthMm, Config.HeightMm);
        _lastSync = DateTime.Now;
        if (result.Documents == 0)
        {
            AddLog($"{prefix}в модели нет управляющих размеров «{DoorVariables.Width}» и «{DoorVariables.Height}» (эскиз «{DoorVariables.Sketch}») — " +
                   $"размер {Config.WidthMm}×{Config.HeightMm} не записан.", LogLevel.Warn);
            return false;
        }
        if (result.Shown == 0)
        {
            AddLog($"{prefix}в стойках показанной двери нет управляющих размеров (эскиз «{DoorVariables.Sketch}») — они есть только в {result.Documents} " +
                   $"документах других типов и общих деталях. Размер {Config.WidthMm}×{Config.HeightMm} в модель НЕ записан.", LogLevel.Warn);
            // на экране — снова размер модели: набранный размер в неё не попал, показывать его нельзя
            if (_modelSize is { } inModel && (inModel.Width != Config.WidthMm || inModel.Height != Config.HeightMm))
            {
                _typeLoading++;   // правка не от пользователя — в SolidWorks её не отправлять
                try { Config = Config with { WidthMm = inModel.Width, HeightMm = inModel.Height }; }
                finally { _typeLoading--; }
            }
            return false;
        }
        string seconds = (writeClock.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"));
        if (result.Written == 0)
        {
            AddLog($"{prefix}размер {Config.WidthMm}×{Config.HeightMm} в модели уже такой (документов {result.Documents}), {seconds} с.", LogLevel.Info);
            return false;
        }
        RebuildInfo = $"Перестроение {result.Rebuild.TotalSeconds.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"))} с";
        AddLog($"{prefix}размер {Config.WidthMm}×{Config.HeightMm} — в SolidWorks за {seconds} с: документов {result.Documents}, записано размеров {result.Written}, " +
               $"без изменений {result.Same}. {RebuildInfo}. Модель не сохранена.", LogLevel.Ok);
        // ошибки после перестроения — в журнал; сцена всё равно перечитывается: видно, что получилось
        _modelSize = (Config.WidthMm, Config.HeightMm);
        if (result.Errors.Count > 0)
            AddLog($"{prefix}после перестроения в модели ошибки: {string.Join("; ", result.Errors.Take(10))}{(result.Errors.Count > 10 ? "; …" : "")}.", LogLevel.Error);
        return true;
    }

    // ===== Live Sync =====

    // размер набирают кнопками «+ / −»: правки — в приложении сразу, в SolidWorks — одним разом, когда мышь ушла с кнопок, в фоне
    private readonly SyncHold _syncHold = new();

    public void HoldLiveSync() => _syncHold.Hold(Config);

    // мышь ушла с кнопок размера: отправить — только если настройки отличаются от тех, что были при входе
    public void ReleaseLiveSync()
    {
        if (_syncHold.Release(Config)) ScheduleLiveSync();
    }

    /// <summary>Есть правки, ещё не ушедшие в SolidWorks (ждут, пока отпустят кнопки размера, паузы после правки или идёт запись).</summary>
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
        var writing = Config;   // с чем идёт запись: после неё — «что в модели» для удержания правок размера
        bool resized = false;   // размер в модели изменился — геометрию сцены перечитать
        try
        {
            if (_baseModel is not null)
            {
                resized = await PushSizeAsync("Live Sync · ");
                resized |= await PushMdfAsync("Live Sync · ");
                _syncHold.Written(writing);
                Remember(writing);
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
        // модель перестроилась с новым размером — показать её настоящую геометрию, а не растянутую прежнюю
        // (правок было две подряд — ширина и высота: перечитать после последней записи, а не пропустить совсем, 24.12.2026)
        _reloadAfterSync |= resized;
        if (_pendingSync)
        {
            _pendingSync = false;
            ScheduleLiveSync();
        }
        else if (_reloadAfterSync && Types.FirstOrDefault(t => t.IsActive) is { } shown)
        {
            _reloadAfterSync = false;
            await LoadTypeAsync(shown);
        }
    }

    // размер в модели изменился, сцена ещё не перечитана (ждёт, пока уйдут отложенные правки)
    private bool _reloadAfterSync;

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
                Types.Add(new SwTypeItem(name) { IsActive = active });
            }
            AddLog($"Типы из «{types.Document}»: {types.Configurations.Count} за {clock.ElapsedMilliseconds / 1000.0:0.0} с.", LogLevel.Info);
            if (ExternalModel is null) LoadProgress = Views.LoadingLetters.Types;
        }
        catch (Exception ex)
        {
            AddLog("Не удалось прочитать конфигурации: " + ShortError(ex), LogLevel.Error);
        }
        OnPropertyChanged(nameof(HomeTitle));
        // в сцене ещё нет модели (запуск) — начать с активной конфигурации SolidWorks, иначе «2 ПК 63 мм»
        if (ExternalModel is null && StartTypeName(Types.Select(t => t.Name).ToList(), Types.FirstOrDefault(t => t.IsActive)?.Name) is { } start)
            SelectedType = Types.First(t => t.Name == start);
    }

    /// <summary>Выбор типа: активирует конфигурацию в SolidWorks, забирает её геометрию и ставит модель в проём.</summary>
    private async Task LoadTypeAsync(SwTypeItem item)
    {
        if (item.IsBusy || !_sw.IsConnected) return;
        item.IsBusy = true;
        _typeLoading++;
        OnPropertyChanged(nameof(IsTypeLoading));
        CommandManager.InvalidateRequerySuggested();   // стрелки, замок и вырезы неактивны, пока модель читается
        // другой тип: прежняя дверь прячется сразу (подпись уже новая — 24.12.2026: «показан 90 а подписан как 63»)
        IsTypeSwitching = ExternalName is not null && item.Name != ExternalName;
        if (IsTypeSwitching || ExternalModel is null) LoadProgress = Views.LoadingLetters.Types;
        // мгновенный показ: сцена этого типа с прошлого раза — сразу; чтение из SolidWorks идёт следом и заменит её, если модель
        // изменилась (пользователь, 24.12.2026 — загрузка 8–10 с, из них приложение почти ничего не может ускорить)
        string sceneFile = SceneCache.FileFor(_typesPath.Length > 0 ? _typesPath.ToUpperInvariant() : _typesDocument, item.Name);
        SceneCache.Entry? saved = null;
        bool sceneConfirmed = false;   // модель прочитана из SolidWorks — на экране то, что в ней
        if (IsTypeSwitching || ExternalModel is null)
        {
            var savedClock = System.Diagnostics.Stopwatch.StartNew();
            saved = await Task.Run(() => SceneCache.Load(sceneFile));
            if (saved is not null)
            {
                _baseModel = null;   // размер сохранённой сцены не растягивать
                _modelSize = null;   // размер модели станет известен после чтения
                Config = Config with { WidthMm = saved.WidthMm, HeightMm = saved.HeightMm };
                ExternalName = item.Name;
                IsDoorOpen = saved.DoorOpen;
                IsTypeSwitching = false;
                ExternalModel = saved.Model;
                LoadProgress = Views.LoadingLetters.Model;
                AddLog($"Тип «{item.Name}»: показана сохранённая сцена ({saved.Model.Meshes.Count} тел, {savedClock.ElapsedMilliseconds} мс) — модель читается из SolidWorks.", LogLevel.Info);
            }
        }
        // время этапов — в журнал: загрузка — десятки обращений к SolidWorks, видно, что из них дорого
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var stages = new List<string>();
        long last = 0;
        void Stage(string name) { stages.Add($"{name} {(clock.ElapsedMilliseconds - last) / 1000.0:0.0} с"); last = clock.ElapsedMilliseconds; }
        try
        {
            var data = await _sw.LoadModelAsync(_typesDocument, item.Name);
            Stage($"сетки ({data.Timing})");
            LoadProgress = Math.Max(LoadProgress, Views.LoadingLetters.Meshes);
            foreach (var t in Types) t.IsActive = ReferenceEquals(t, item);
            OnPropertyChanged(nameof(HomeTitle));
            // модель может быть сохранена с открытым полотном — сцена строится по закрытой двери (стороны накладок, дерево, посадка)
            double leafDegrees = await ReadLeafAngleAsync();
            var pose = LeafPose.Close(data.Meshes, leafDegrees);
            if (pose.TurnedDeg != 0)
                AddLog($"Тип «{item.Name}»: в модели полотно открыто на {(double.IsFinite(leafDegrees) ? leafDegrees : Math.Abs(pose.TurnedDeg)):0.#}° — в сцене закрыто " +
                       $"(с полотном довернуто деталей: {pose.OnLeaf}{(pose.BackOnFrame.Count > 0 ? $"; возвращены на раму: {string.Join(", ", pose.BackOnFrame.Select(n => n.Split('/').Last()).Distinct())}" : "")}).", LogLevel.Info);
            var fit = ModelFitter.Fit(pose.Meshes);   // цвета и декор — как в модели
            Stage("вписывание");
            if (data.MissingPictures is { Count: > 0 } noPicture)
                AddLog($"Тип «{item.Name}»: у внешнего вида нет картинки на диске — деталь показана цветом по умолчанию: {string.Join("; ", noPicture)}.", LogLevel.Warn);
            if (data.Unplaced is { Count: > 0 } lost)
                AddLog($"В SolidWorks у компонентов нет положения в сборке — в сцене пропущены: {string.Join(", ", lost.Select(n => n.Split('/').Last()))}. " +
                       "Переоткройте сборку в SolidWorks.", LogLevel.Warn);
            if (fit is null)
            {
                _baseModel = null;
                ExternalModel = null;
                ExternalName = null;
                AddLog($"Тип «{item.Name}»: в конфигурации нет видимой геометрии.", LogLevel.Warn);
                return;
            }
            // в поля — монтажный размер из заказа: рама по ушкам (часть в стене) минус припуск серии
            _profileMm = MountingSize.ProfileOf(item.Name, _typesDocument);
            _doorType = DoorTypes.Of(item.Name);
            var (frameWidth, frameHeight) = ModelFitter.FrameSize(fit);
            var (orderWidth, orderHeight) = MountingSize.FromFrame(_profileMm, frameWidth, frameHeight);
            int w = (int)Math.Round(orderWidth), h = (int)Math.Round(orderHeight);
            // размер — из самих размеров деталей рамы, если они есть: замер по геометрии сбивается развёрнутым полотном,
            // наличником и т. п., а первая синхронизация записала бы неверный размер в модель
            _frontPostMm = null;
            // размер двери — из переменных модели «Ширина» и «Висота» (от них детали рамы, полотна и МДФ считают свои размеры):
            // это и есть монтажный размер, точно (пользователь, 23.12.2026: дверь 860×2020, а по геометрии сцены выходило 862×2018)
            var modelSize = await _sw.ReadDoorSizeAsync(_typesDocument);
            if (modelSize is { } ms)
            {
                (w, h) = ((int)Math.Round(ms.Width), (int)Math.Round(ms.Height));
                if (ms.Disagree > 0)
                    AddLog($"Тип «{item.Name}»: размер двери по переменным модели {w}×{h} мм, но {ms.Disagree} из {ms.Agree + ms.Disagree} просмотренных документов " +
                           "называют другой — они не перечитали переменные.", LogLevel.Warn);
            }
            if (modelSize is null && DoorTypes.LoadPlan(_doorType) is { Count: > 0 } sizePlan)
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
            LoadProgress = Math.Max(LoadProgress, Views.LoadingLetters.Sizes);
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
            // нет в сборке — его длины не пишутся
            var kitShown = await _sw.IsComponentVisibleAsync(MouldingKit.Switch(true).Assembly, MouldingKit.Component);
            var kitBase = MouldingKit.BaseOf(await _sw.GetComponentConfigurationAsync(FrameSide.TypesAssembly, MouldingKit.Component)) ?? basis.MouldingBase;
            // конструкция — тоже из модели (порог, листы, нержавейка, краски): перезапуск не возвращает значения по
            // умолчанию поверх модели; краска не отделима от листа — остаётся своя, металл = лист − краска
            var spec = basis.FrameSpec;
            if (ConstructionPlan.Places(_profileMm, hinge) is { } places)
            {
                var read = await _sw.ReadConstructionAsync(places);
                Stage("конструкция");
                spec = ConstructionReading.Apply(spec, read);
                // полки стоек — из каждой детали: стенка петлевой («Front@Стінка») — ширина лицевой стойки, по ней наличник
                // (FrontPostNow); не прочиталось — расчётная
                foreach (var part in ProfileFlanges.Posts)
                {
                    var (file, dims) = ProfileFlanges.ReadPlan(part);
                    var (values, _) = await _sw.ReadPartAsync(_typesDocument, file, dims);
                    spec = spec.WithOffsets(part, ProfileFlanges.FromModel(spec, part, values));
                }
                Stage("стойки");
            }
            _modelKit = kitShown is bool kitOn ? (kitOn, kitBase) : null;
            // толщина полотна — тоже из модели: накладки МДФ, металл между ними и какая фурнитура стоит (для предупреждения о длинах)
            var leafRead = await _sw.ReadLeafAsync(_typesDocument);
            Stage("толщина");
            _hasMdf = leafRead is not null;
            _leafBetweenMm = leafRead is { } betweenRead && double.IsFinite(betweenRead.BetweenMm) ? betweenRead.BetweenMm : null;
            _hardware = leafRead?.Hardware ?? LeafHardware.None;
            int outerMdf = leafRead is null ? basis.OuterMdfMm : (int)Math.Round(leafRead.OuterMdfMm),
                innerMdf = leafRead is null ? basis.InnerMdfMm : (int)Math.Round(leafRead.InnerMdfMm);
            _modelMdf = leafRead is null ? null : (outerMdf, innerMdf);
            // размер двери — по раме модели (без ограничений каталога: это реальная модель).
            // Дверь показывается только теперь, когда из модели прочитано всё: размер, петли, конструкция и цвета. Раньше она
            // появлялась сразу, с размером по умолчанию (1480×2200) — растянутая «чужая» дверь на время чтения или навсегда, если чтение оборвалось
            _baseModel = null;   // новый размер не должен растягивать прежнюю модель перед заменой
            Config = basis with { Construction = ConstructionType.Single, WidthMm = w, HeightMm = h, Hinge = hinge, HingeCount = hingeCount, FrameSpec = spec,
                                   MouldingKit = kitShown ?? false, MouldingBase = kitBase, OuterMdfMm = outerMdf, InnerMdfMm = innerMdf };
            // настройки могли не измениться (та же дверь перечитана), а накладки или фурнитура в модели — да
            foreach (string leafProperty in new[] { nameof(HasMdf), nameof(HasLeafTotal), nameof(LeafTotalMm), nameof(LeafWarns), nameof(LeafDetail) })
                OnPropertyChanged(leafProperty);
            if (LeafWarns) AddLog($"Тип «{item.Name}»: " + LeafDetail.Replace(Environment.NewLine, " "), LogLevel.Warn);
            Stage("конфигурация двери");
            Stage("покраска");
            ExternalName = item.Name;
            Stage("имя");
            _modelSize = (w, h);
            _baseModel = fit;
            SetLeafPose(leafDegrees, closedInScene: pose.TurnedDeg != 0);
            // сцена на экране уже та же (сохранённая, модель не менялась) — не перестраивать её заново
            string sceneHash = await Task.Run(() => SceneCache.HashOf(fit));
            bool sameScene = saved is not null && saved.Hash == sceneHash && ReferenceEquals(ExternalModel, saved.Model);
            if (sameScene) _baseModel = saved!.Model;
            else ExternalModel = fit;
            sceneConfirmed = true;
            if (saved is null || saved.Hash != sceneHash || saved.WidthMm != w || saved.HeightMm != h || saved.DoorOpen != IsDoorOpen)
            {
                var entry = new SceneCache.Entry(fit, w, h, IsDoorOpen, sceneHash);
                _ = Task.Run(() => { try { SceneCache.Save(sceneFile, entry); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } });
            }
            if (saved is not null) AddLog($"Тип «{item.Name}»: {(sameScene ? "модель не менялась — сохранённая сцена оставлена" : "модель изменилась — сцена заменена прочитанной")}.", LogLevel.Info);
            LoadProgress = Views.LoadingLetters.Model;
            {
                var (geomWidth, geomHeight) = ModelFitter.FrameSize(fit);
                var (loadedFrameWidth, loadedFrameHeight) = MountingSize.ToFrame(_profileMm, w, h);
                _sceneOrigin = new SceneOrigin(geomWidth, geomHeight, loadedFrameWidth, loadedFrameHeight);
            }
            Stage("модель в сцену");
            int triangles = fit.Meshes.Sum(m => m.Triangles.Count) / 3;
            AddLog($"Загрузка «{item.Name}»: {clock.ElapsedMilliseconds / 1000.0:0.0} с — {string.Join(", ", stages)}.", LogLevel.Info);
            AddLog($"Тип «{item.Name}» в сцене: {fit.Meshes.Count} тел, {triangles:N0} треугольников, монтажный размер {w}×{h} мм, рама по ушкам {frameWidth:0}×{frameHeight:0} мм, " +
                   $"габарит {fit.WidthMm:0}×{fit.HeightMm:0} мм" +
                   (data.Skipped > 0 ? $"; без геометрии (облегчённые): {data.Skipped}." : "."), LogLevel.Ok);
        }
        catch (Exception ex) when (SolidWorksService.IsDisconnect(ex))
        {
            OnDisconnected();
        }
        catch (Exception ex)
        {
            AddLog($"Тип «{item.Name}»: {ShortError(ex)}", LogLevel.Error);
        }
        finally
        {
            // сохранённая сцена показана, а модель прочитать не удалось: дверь без подтверждения на экране не остаётся
            if (saved is not null && !sceneConfirmed && ReferenceEquals(ExternalModel, saved.Model))
            {
                ExternalModel = null;
                LoadProgress = 0;
                AddLog($"Тип «{item.Name}»: модель из SolidWorks прочитать не удалось — сохранённая сцена убрана с экрана.", LogLevel.Warn);
            }
            item.IsBusy = false;
            _typeLoading--;
            OnPropertyChanged(nameof(IsTypeLoading));
            IsTypeSwitching = false;
            CommandManager.InvalidateRequerySuggested();
        }
        if (_cutsAfterLoad)
        {
            _cutsAfterLoad = false;
            if (LiveSyncEnabled) await (_cuts = SyncCutsAsync(byHand: false));
        }
    }

    // ===== Вырезы под фурнитуру =====

    // тип сменили стрелкой: после загрузки сверить вырезы с фурнитурой этого типа
    private bool _cutsAfterLoad;
    private bool _isCutting;
    private Task _cuts = Task.CompletedTask;

    /// <summary>Идущая команда вырезов: закрытие окна ждёт её — прерванная оставила бы деталь откаченной, а SolidWorks без перерисовки.</summary>
    public Task CutsFinished => _cuts;
    private string _cutsDetail = "";

    /// <summary>Идёт замена вырезов в SolidWorks.</summary>
    public bool IsCutting { get => _isCutting; private set { if (Set(ref _isCutting, value)) OnPropertyChanged(nameof(CutsDetail)); } }

    /// <summary>Подсказка кнопки вырезов: что она делает, а после команды — чем кончилось.</summary>
    public string CutsDetail => IsCutting ? Localization.Strings.Instance["cuts.busy"]
                              : _cutsDetail.Length > 0 ? _cutsDetail : Localization.Strings.Instance["cuts.sync"];

    /// <summary>В деталях двери остаются только библиотечные вырезы установленной фурнитуры (решение 25.12.2026): лишние убираются,
    /// недостающие вставляются. byHand — кнопкой; иначе — сверка после смены типа, пишет в журнал только если что-то менялось.</summary>
    private async Task SyncCutsAsync(bool byHand)
    {
        if (IsCutting || _syncing || IsTypeLoading || !_sw.IsConnected || _typesDocument.Length == 0) return;
        IsCutting = true;
        _syncing = true;   // запись размера ждёт, пока меняются вырезы
        SyncState = SyncState.Syncing;
        CutSyncResult? result = null;
        try
        {
            result = await _sw.SyncCutsAsync(_typesDocument);
        }
        catch (Exception ex) when (SolidWorksService.IsDisconnect(ex))
        {
            _syncing = false;
            IsCutting = false;
            OnDisconnected();
            return;
        }
        catch (Exception ex)
        {
            AddLog("Вырезы: " + ShortError(ex), LogLevel.Error);
        }
        finally { _syncing = false; }

        var text = Localization.Strings.Instance;
        if (result is null || result.Problems.Count > 0) _cutsDetail = text["cuts.failed"];
        else _cutsDetail = result.Changed ? string.Format(text["cuts.done"], result.Removed.Count, result.Inserted.Count) : byHand ? text["cuts.same"] : "";
        IsCutting = false;
        if (result is not null)
        {
            string seconds = result.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"));
            if (result.Changed || byHand)
                AddLog($"Вырезы под фурнитуру за {seconds} с: убрано {result.Removed.Count}, вставлено {result.Inserted.Count}. " +
                       $"{(result.Removed.Count > 0 ? "Убраны — " + string.Join("; ", result.Removed) + ". " : "")}{(result.Inserted.Count > 0 ? "Вставлены — " + string.Join("; ", result.Inserted) + ". " : "")}" +
                       $"Время: {result.Timing}. Модель не сохранена.", LogLevel.Ok);
            foreach (var problem in result.Problems) AddLog("Вырезы: " + problem, LogLevel.Error);
        }
        UpdateConnectedState();
        await RefreshStatusAsync();
        if (_pendingSync)
        {
            _pendingSync = false;
            _reloadAfterSync |= result?.Changed == true;
            ScheduleLiveSync();
        }
        // тип могли сменить в самом SolidWorks: показать тот, для которого сделаны вырезы, а не возвращать прежний
        else if (result is not null && Types.FirstOrDefault(t => t.Name == result.Configuration) is { IsActive: false } other) SelectedType = other;
        else if (result?.Changed == true && Types.FirstOrDefault(t => t.IsActive) is { } shown) await LoadTypeAsync(shown);   // показать новые вырезы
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
        LoadProgress = 0;
        _activeDocument = null;
        _hasDoorVariables = false;
        _lastSync = null;
        SyncState = SyncState.Disconnected;
        if (wasConnected) AddLog("Связь с SolidWorks потеряна.", LogLevel.Warn);
        RaiseSyncChanged();
    }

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
        OnPropertyChanged(nameof(SyncDetail));
        OnPropertyChanged(nameof(SwVersion));
    }

    private static string ShortError(Exception ex)
    {
        var e = ex is System.Reflection.TargetInvocationException { InnerException: not null } t ? t.InnerException! : ex;
        string message = e.Message.Trim();
        return message.Length > 90 ? message[..90] + "…" : message;
    }
}
