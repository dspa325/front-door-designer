using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Controls;

/// <summary>3D-окно: орбитальная камера (ЛКМ — вращение, ПКМ/СКМ — панорама, колесо — масштаб),
/// выбор детали щелчком и 2D-наложение с размерами.</summary>
public partial class DoorViewport : UserControl
{
    public static readonly DependencyProperty ConfigurationProperty = DependencyProperty.Register(
        nameof(Configuration), typeof(DoorConfiguration), typeof(DoorViewport),
        new PropertyMetadata(null, (d, _) => ((DoorViewport)d).ScheduleRebuild()));

    public static readonly DependencyProperty RenderModeProperty = DependencyProperty.Register(
        nameof(RenderMode), typeof(RenderMode), typeof(DoorViewport),
        new PropertyMetadata(RenderMode.Hybrid, (d, _) => ((DoorViewport)d).SyncOverlay()));

    public static readonly DependencyProperty ShowDimensionsProperty = DependencyProperty.Register(
        nameof(ShowDimensions), typeof(bool), typeof(DoorViewport),
        new PropertyMetadata(true, (d, _) =>
        {
            var viewport = (DoorViewport)d;
            viewport.SyncOverlay();
            viewport.FitView();
        }));

    public static readonly DependencyProperty ShowGridProperty = DependencyProperty.Register(
        nameof(ShowGrid), typeof(bool), typeof(DoorViewport),
        new PropertyMetadata(true, (d, _) => ((DoorViewport)d).SyncOverlay()));

    public static readonly DependencyProperty ShowSectionProperty = DependencyProperty.Register(
        nameof(ShowSection), typeof(bool), typeof(DoorViewport),
        new PropertyMetadata(false, (d, _) => ((DoorViewport)d).SyncOverlay()));

    public static readonly DependencyProperty SelectedPartProperty = DependencyProperty.Register(
        nameof(SelectedPart), typeof(string), typeof(DoorViewport),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((DoorViewport)d).SyncOverlay()));

    public static readonly DependencyProperty BackdropProperty = DependencyProperty.Register(
        nameof(Backdrop), typeof(SceneBackdrop), typeof(DoorViewport),
        new PropertyMetadata(SceneBackdrop.Scene, (d, _) => ((DoorViewport)d).OnBackdropChanged()));

    public static readonly DependencyProperty ViewProperty = DependencyProperty.Register(
        nameof(View), typeof(ViewPreset), typeof(DoorViewport),
        new FrameworkPropertyMetadata(ViewPreset.Front, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((DoorViewport)d).OnViewChanged((ViewPreset)e.NewValue)));

    /// <summary>Модель из SolidWorks, посаженная в проём; null — процедурная дверь конфигуратора.</summary>
    public static readonly DependencyProperty ExternalModelProperty = DependencyProperty.Register(
        nameof(ExternalModel), typeof(FittedModel), typeof(DoorViewport),
        new PropertyMetadata(null, (d, _) => ((DoorViewport)d).ScheduleRebuild()));

    public static readonly DependencyProperty ExternalNameProperty = DependencyProperty.Register(
        nameof(ExternalName), typeof(string), typeof(DoorViewport), new PropertyMetadata(null));

    public static readonly DependencyProperty TriangleCountProperty = DependencyProperty.Register(
        nameof(TriangleCount), typeof(int), typeof(DoorViewport), new PropertyMetadata(0));

    /// <summary>Петли справа (снаружи) — ракурс главного экрана зеркалится, камера встаёт со стороны замка.</summary>
    public static readonly DependencyProperty HingeOnRightProperty = DependencyProperty.Register(
        nameof(HingeOnRight), typeof(bool), typeof(DoorViewport), new PropertyMetadata(false, (d, _) => ((DoorViewport)d).SetView(((DoorViewport)d).View)));

    /// <summary>Полотно открыто (только в шоуруме: полотно — отдельная группа с осью на петлях).</summary>
    public static readonly DependencyProperty IsDoorOpenProperty = DependencyProperty.Register(
        nameof(IsDoorOpen), typeof(bool), typeof(DoorViewport), new PropertyMetadata(false, (d, _) => ((DoorViewport)d).SwingLeaf(animate: true)));

    /// <summary>Смена ракурса — плавным поворотом камеры (главный экран: «Снаружи» ↔ «Внутри»), а не скачком.</summary>
    public static readonly DependencyProperty AnimateTurnsProperty = DependencyProperty.Register(
        nameof(AnimateTurns), typeof(bool), typeof(DoorViewport), new PropertyMetadata(false));

    /// <summary>Шоурум: масштаб двери (1 — обычный; у левого края — крупнее). Низ двери на экране стоит на месте, дверь растёт вверх.</summary>
    public static readonly DependencyProperty ShowroomScaleProperty = DependencyProperty.Register(
        nameof(ShowroomScale), typeof(double), typeof(DoorViewport), new PropertyMetadata(1.0, (d, _) => ((DoorViewport)d).FitView()));

    public double ShowroomScale
    {
        get => (double)GetValue(ShowroomScaleProperty);
        set => SetValue(ShowroomScaleProperty, value);
    }

    /// <summary>Шоурум: сдвиг кадра вправо, px — дверь уезжает влево (щелчок по двери на главном экране).</summary>
    public static readonly DependencyProperty ShowroomShiftProperty = DependencyProperty.Register(
        nameof(ShowroomShift), typeof(double), typeof(DoorViewport), new PropertyMetadata(0.0, (d, _) => ((DoorViewport)d).FitView()));

    public double ShowroomShift
    {
        get => (double)GetValue(ShowroomShiftProperty);
        set => SetValue(ShowroomShiftProperty, value);
    }

    private const double ToolbarInset = 36;

    private DoorScene? _scene;
    private double _yaw, _pitch = 3, _distance = 6;
    private Point3D _target = new(0, 1.1, 0);
    private Point _down, _last;
    private bool _orbiting, _panning, _moved, _needsFit = true;

    // плавный поворот камеры: от/до, длительность, часы
    private double _fromYaw, _toYaw, _fromPitch, _toPitch, _turnMs;
    private Stopwatch? _turnClock;

    public DoorViewport()
    {
        InitializeComponent();
        Overlay.ProjectorFactory = CreateProjector;
        // камера — в осях двери: в шоуруме поворачивается дверь, а рёбра стыков заданы в её осях
        Overlay.CameraFactory = () => SceneVisual.Transform.Inverse is { } toDoor ? toDoor.Transform(Camera.Position) : Camera.Position;

        Surface.MouseDown += OnMouseDown;
        Surface.MouseMove += OnMouseMove;
        Surface.MouseUp += OnMouseUp;
        Surface.MouseWheel += (_, e) =>
        {
            if (Backdrop != SceneBackdrop.Showroom) Zoom(e.Delta > 0 ? 0.9 : 1.1);
        };
        SizeChanged += (_, _) =>
        {
            // шоурум (главный экран) кадр перестраивает всегда: по рамке двери на экране стоят кнопки и панель, у края — сдвиг;
            // конфигуратор — только до первой подгонки (не сбрасывать приближение пользователя)
            if (_needsFit || Backdrop == SceneBackdrop.Showroom) FitView();
            else Overlay.InvalidateVisual();
        };
    }

    public DoorConfiguration? Configuration
    {
        get => (DoorConfiguration?)GetValue(ConfigurationProperty);
        set => SetValue(ConfigurationProperty, value);
    }

    public RenderMode RenderMode
    {
        get => (RenderMode)GetValue(RenderModeProperty);
        set => SetValue(RenderModeProperty, value);
    }

    public bool ShowDimensions
    {
        get => (bool)GetValue(ShowDimensionsProperty);
        set => SetValue(ShowDimensionsProperty, value);
    }

    public bool ShowGrid
    {
        get => (bool)GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    public bool ShowSection
    {
        get => (bool)GetValue(ShowSectionProperty);
        set => SetValue(ShowSectionProperty, value);
    }

    public string? SelectedPart
    {
        get => (string?)GetValue(SelectedPartProperty);
        set => SetValue(SelectedPartProperty, value);
    }

    public SceneBackdrop Backdrop
    {
        get => (SceneBackdrop)GetValue(BackdropProperty);
        set => SetValue(BackdropProperty, value);
    }

    public ViewPreset View
    {
        get => (ViewPreset)GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    public FittedModel? ExternalModel
    {
        get => (FittedModel?)GetValue(ExternalModelProperty);
        set => SetValue(ExternalModelProperty, value);
    }

    public string? ExternalName
    {
        get => (string?)GetValue(ExternalNameProperty);
        set => SetValue(ExternalNameProperty, value);
    }

    public int TriangleCount
    {
        get => (int)GetValue(TriangleCountProperty);
        set => SetValue(TriangleCountProperty, value);
    }

    public bool HingeOnRight
    {
        get => (bool)GetValue(HingeOnRightProperty);
        set => SetValue(HingeOnRightProperty, value);
    }

    public bool IsDoorOpen
    {
        get => (bool)GetValue(IsDoorOpenProperty);
        set => SetValue(IsDoorOpenProperty, value);
    }

    /// <summary>Угол, на который открыто полотно в модели SolidWorks (°, 0 — закрыто); NaN — не известен.</summary>
    public static readonly DependencyProperty ModelLeafAngleProperty = DependencyProperty.Register(
        nameof(ModelLeafAngle), typeof(double), typeof(DoorViewport), new PropertyMetadata(double.NaN, (d, _) => ((DoorViewport)d).SwingLeaf(animate: false)));

    public double ModelLeafAngle
    {
        get => (double)GetValue(ModelLeafAngleProperty);
        set => SetValue(ModelLeafAngleProperty, value);
    }

    /// <summary>На сколько открыто полотно, когда замок открыт, ° (модель SolidWorks с пределом — 110, иначе 75).</summary>
    public static readonly DependencyProperty OpenDegreesProperty = DependencyProperty.Register(
        nameof(OpenDegrees), typeof(double), typeof(DoorViewport), new PropertyMetadata(LeafSwing.OpenAngle));

    public double OpenDegrees
    {
        get => (double)GetValue(OpenDegreesProperty);
        set => SetValue(OpenDegreesProperty, value);
    }

    /// <summary>Полотно поворачивается на петлях: плавный разгон и замедление (CubicEase EaseInOut), как у двери с доводчиком.</summary>
    private void SwingLeaf(bool animate, bool? open = null)
    {
        if (_scene?.LeafRotation is not { } rotation) return;
        double to = _scene.LeafClosedAngle + ((open ?? IsDoorOpen) ? _scene.LeafOpenSign * LeafSwing.OpenAngle : 0);
        // угол открывания полотна в SolidWorks известен (предел «Відкривання»): закрыть — довернуть назад на него, открыть —
        // как в модели (полотно в сцене стоит так же, как в SolidWorks); по граням полотна угол за 90° не различается
        if (double.IsFinite(ModelLeafAngle))
            to = _scene.LeafSwingSign * (((open ?? IsDoorOpen) ? OpenDegrees : 0) - ModelLeafAngle);
        if (!animate)
        {
            rotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
            rotation.Angle = to;
            NotePose();
            return;
        }
        int swingNumber = ++_swing;
        _swinging = true;
        NotePose();
        var swing = new System.Windows.Media.Animation.DoubleAnimation(to, new Duration(TimeSpan.FromMilliseconds(LeafSwingMs)))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut },
        };
        rotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, swing);
        // линии стыков на полотне едут вместе с ним — перерисовывать, пока оно поворачивается
        var clock = Stopwatch.StartNew();
        BeginMotion();
        void Redraw(object? s, EventArgs e)
        {
            Overlay.InvalidateVisual();
            if (clock.Elapsed.TotalSeconds <= 1.8) return;
            CompositionTarget.Rendering -= Redraw;
            EndMotion();
            if (swingNumber != _swing) return;   // пока полотно ехало, его повернули снова
            _swinging = false;
            NotePose();
        }
        CompositionTarget.Rendering += Redraw;
    }

    public bool AnimateTurns
    {
        get => (bool)GetValue(AnimateTurnsProperty);
        set => SetValue(AnimateTurnsProperty, value);
    }

    /// <summary>Появление двери: камера доворачивается в ракурс из угла, смещённого на fromYaw градусов
    /// (−40 — заход слева, +40 — справа).</summary>
    public void PlayIntro(double fromYaw = -40)
    {
        // заход — в ракурс вида (а не в угол, куда дверь повернули мышью или куда шёл прежний поворот)
        var (yaw, pitch) = ViewAngles.For(View, HingeOnRight);
        _yaw = ViewAngles.TurnTarget(_yaw, yaw) + fromYaw;
        TurnTo(yaw, pitch, 1300);
    }

    /// <summary>Шоурум: щелчок (без перетаскивания) по двери — имя детали, в которую попали; мимо двери — null.</summary>
    public event Action<string?>? PartClicked;

    /// <summary>Дверь стоит прямо, закрыта и не движется: к её деталям можно подвести линии (<see cref="FrontPoint"/>).</summary>
    public bool IsFront => _scene is not null && _turnClock is null && !_swinging && !IsDoorOpen && !(_orbiting && _moved) &&
                           Math.Abs(Math.IEEERemainder(_yaw, 360)) < 0.5;

    /// <summary>Дверь повернули, открыли, закрыли или она встала на место.</summary>
    public event EventHandler? PoseChanged;

    private bool _swinging, _wasFront;

    private void NotePose()
    {
        if (_wasFront == IsFront) return;
        _wasFront = IsFront;
        PoseChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Где на экране точка двери (м, оси сцены), когда дверь стоит прямо.</summary>
    public Point FrontPoint(Point3D p) =>
        ViewAngles.FrontPoint(p, _distance, _target.X, _target.Y, Camera.FieldOfView, ActualWidth, ActualHeight);

    /// <summary>Повернуть дверь прямо, если её крутили.</summary>
    public void TurnFront()
    {
        if (_scene is null || _turnClock is not null || Math.Abs(Math.IEEERemainder(_yaw, 360)) < 0.5) return;
        var (yaw, pitch) = ViewAngles.For(View);
        TurnTo(ViewAngles.TurnTarget(_yaw, yaw), pitch, 600);
    }

    /// <summary>Плавно приблизить дверь (scale) и сдвинуть её влево на shift пикселей; 1 и 0 — обычный вид.</summary>
    public void ZoomTo(double scale, double shift, double ms = 480)
    {
        if (!IsLoaded || ms <= 0)
        {
            BeginAnimation(ShowroomScaleProperty, null);
            BeginAnimation(ShowroomShiftProperty, null);
            (ShowroomScale, ShowroomShift) = (scale, shift);
            return;
        }
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };
        var time = new Duration(TimeSpan.FromMilliseconds(ms));
        BeginMotion();
        var move = new System.Windows.Media.Animation.DoubleAnimation(shift, time) { EasingFunction = ease };
        move.Completed += (_, _) => EndMotion();
        BeginAnimation(ShowroomScaleProperty, new System.Windows.Media.Animation.DoubleAnimation(scale, time) { EasingFunction = ease });
        BeginAnimation(ShowroomShiftProperty, move);
    }

    /// <summary>Шоурум: где дверь на экране при виде в лоб — к ней привязаны кнопки главного экрана.</summary>
    public Rect DoorBounds { get; private set; } = Rect.Empty;

    public event EventHandler? DoorBoundsChanged;

    // кэш-картинка сцены (CacheMode на главном экране) — на время движения выключена: иначе каждый кадр поворота 3D ещё раз
    // перерисовывается в картинку во весь экран; в покое — снова кэш (анимации поверх сцены её не перерисовывают)
    private int _motion;
    private CacheMode? _restingCache;

    /// <summary>Дверь в движении (поворот, сдвиг к краю и обратно): без кэш-картинки, иначе каждый кадр рисуется дважды.
    /// Каждому BeginMotion — свой EndMotion.</summary>
    public void BeginMotion()
    {
        if (_motion++ > 0) return;
        _restingCache = CacheMode;
        CacheMode = null;
    }

    public void EndMotion()
    {
        if (_motion == 0 || --_motion > 0) return;
        CacheMode = _restingCache;
    }

    private void StopTurn()
    {
        if (_turnClock is null) return;
        CompositionTarget.Rendering -= OnTurnFrame;
        _turnClock = null;
        EndMotion();
    }

    private void TurnTo(double yaw, double pitch, double ms)
    {
        (_fromYaw, _fromPitch) = (_yaw, _pitch);
        (_toYaw, _toPitch, _turnMs) = (ViewAngles.TurnTarget(_yaw, yaw), pitch, ms);
        if (_turnClock is null) { CompositionTarget.Rendering += OnTurnFrame; BeginMotion(); }
        _turnClock = Stopwatch.StartNew();
        _frames.Clear();
        _lastFrame = TimeSpan.Zero;
        Overlay.RenderMs = 0;
        _frameWorkMs = 0;
        _cpuAtStart = Process.GetCurrentProcess().TotalProcessorTime;
    }

    private double _frameWorkMs;   // время своего кода в кадрах поворота (FitView и т. п.)
    private TimeSpan _cpuAtStart;   // время процессора приложения в начале поворота

    // кадры поворота — в журнал (частота и худший кадр): плавность вращения меряется, а не на глаз
    private readonly System.Collections.Generic.List<double> _frames = new();
    private TimeSpan _lastFrame;

    private void LogFrames()
    {
        if (_frames.Count < 2) return;
        var sorted = _frames.OrderBy(x => x).ToList();
        Services.Journal.Append("Info", $"Поворот камеры {_turnMs:0} мс: кадров {_frames.Count + 1}, в среднем {_frames.Average():0.0} мс ({1000 / _frames.Average():0} к/с), " +
            $"95% кадров до {sorted[(int)(sorted.Count * 0.95)]:0.0} мс, худший {sorted[^1]:0.0} мс; на кадр: свой код {_frameWorkMs / (_frames.Count + 1):0.0} мс, " +
            $"слой линий {Overlay.RenderMs / (_frames.Count + 1):0.0} мс; процессор приложения {(Process.GetCurrentProcess().TotalProcessorTime - _cpuAtStart).TotalMilliseconds / _turnMs * 100:0} % одного ядра; " +
            $"треугольников {TriangleCount:N0}, " +
            $"ускорение WPF: уровень {RenderCapability.Tier >> 16}");
    }

    // кубическое «разгон — торможение» (EaseInOut)
    private void OnTurnFrame(object? sender, EventArgs e)
    {
        if (_turnClock is null) return;
        if (e is RenderingEventArgs re)
        {
            if (re.RenderingTime == _lastFrame) return;   // тот же кадр (событие приходит несколько раз)
            if (_lastFrame != TimeSpan.Zero) _frames.Add((re.RenderingTime - _lastFrame).TotalMilliseconds);
            _lastFrame = re.RenderingTime;
        }
        double t = Math.Min(1, _turnClock.Elapsed.TotalMilliseconds / _turnMs);
        double k = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        _yaw = _fromYaw + (_toYaw - _fromYaw) * k;
        _pitch = _fromPitch + (_toPitch - _fromPitch) * k;
        var work = Stopwatch.StartNew();
        FitView();
        _frameWorkMs += work.Elapsed.TotalMilliseconds;
        if (t < 1) return;
        CompositionTarget.Rendering -= OnTurnFrame;
        _turnClock = null;
        EndMotion();
        NotePose();
        LogFrames();
    }

    private const double LeafSwingMs = 1600, SideTurnMs = 1100;
    private int _swing;
    // номер текущего разворота: новый разворот отменяет недоделанные шаги прежнего
    private int _sideTurn;

    // «Снаружи» ↔ «Внутри» при открытой двери: полотно закрывается, дверь поворачивается, полотно открывается снова
    private async void OnViewChanged(ViewPreset preset)
    {
        int turn = ++_sideTurn;
        bool leafOpen = IsDoorOpen && AnimateTurns && IsLoaded && _scene?.LeafRotation is not null;
        var (turnAt, reopenAt) = ViewAngles.TurnSteps(leafOpen, LeafSwingMs, SideTurnMs);
        if (leafOpen)
        {
            SwingLeaf(animate: true, open: false);
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromMilliseconds(turnAt));
            if (turn != _sideTurn) return;
        }
        SetView(preset);
        if (reopenAt is not { } reopen) return;
        await System.Threading.Tasks.Task.Delay(TimeSpan.FromMilliseconds(reopen - turnAt));
        if (turn == _sideTurn) SwingLeaf(animate: true);   // в положение по замку: если дверь за это время закрыли — останется закрытой
    }

    public void SetView(ViewPreset preset)
    {
        var (yaw, pitch) = ViewAngles.For(preset, HingeOnRight);
        if (AnimateTurns && _scene is not null && IsLoaded)
        {
            TurnTo(yaw, pitch, SideTurnMs);
            return;
        }
        (_yaw, _pitch) = (yaw, pitch);
        FitView();
    }

    public void Zoom(double factor)
    {
        _distance = Math.Clamp(_distance * factor, 0.8, 40);
        UpdateCamera();
    }

    public void FitView()
    {
        if (_scene is null || ActualWidth < 2 || ActualHeight < 2)
        {
            _needsFit = true;
            return;
        }
        _needsFit = false;
        double aspect = ActualWidth / ActualHeight;
        double tanH = Math.Tan(Camera.FieldOfView / 2 * Math.PI / 180);
        double tanV = tanH / aspect;
        if (Backdrop == SceneBackdrop.Showroom)
        {
            // главный экран: камера по эталонной двери (~59 % высоты кадра, чуть ниже середины) — дверь другого размера видна больше или меньше
            double targetY;
            (_distance, targetY) = ViewAngles.ShowroomCamera(Camera.FieldOfView, aspect, _scene.Depth);
            // крупнее в k раз: камера ближе в k раз, взгляд ниже в k раз — низ двери на экране там же
            double k = Math.Max(0.1, ShowroomScale);
            _distance /= k;
            targetY /= k;
            // сдвиг: камера смотрит правее двери на ShowroomShift пикселей — дверь на экране левее (и при вращении тоже)
            double metersPerPx = 2 * _distance * tanH / ActualWidth;
            // камера шоурума всегда смотрит вдоль −Z (поворачивается дверь, см. UpdateCamera) — «вправо по экрану» это +X
            _target = new Point3D(0, targetY, 0) + new Vector3D(1, 0, 0) * (ShowroomShift * metersPerPx);
            UpdateCamera();
            var bounds = ViewAngles.DoorRect(_scene.W, _scene.H, _distance, _target.Y, Camera.FieldOfView, ActualWidth, ActualHeight);
            bounds.Offset(-ShowroomShift, 0);
            if (bounds != DoorBounds)
            {
                DoorBounds = bounds;
                DoorBoundsChanged?.Invoke(this, EventArgs.Empty);
            }
            return;
        }
        // запас по краям: кашпо в сцене, размерные линии и выноска
        bool dims = ShowDimensions;
        double needH = _scene.H / 2 + 0.3 + (dims ? 0.3 : 0);
        double needW = _scene.W / 2 + (Backdrop == SceneBackdrop.Scene ? 1.05 : 0.5) + (dims ? 0.3 : 0);
        // справа поверх превью лежит панель вида — центрируем модель в оставшейся области
        double needWPx = ActualWidth - 2 * ToolbarInset;
        double tanHFit = tanH * Math.Max(0.3, needWPx / ActualWidth);
        _distance = Math.Max(needH / tanV, needW / tanHFit) + _scene.Depth;
        double worldPerPx = 2 * _distance * tanH / ActualWidth;
        double yaw = _yaw * Math.PI / 180;
        var right = new Vector3D(Math.Cos(yaw), 0, -Math.Sin(yaw));
        _target = new Point3D(0, _scene.H / 2 - 0.08, 0) + right * (ToolbarInset * worldPerPx);
        UpdateCamera();
    }

    // смена конфигурации и модели идут пачкой (загрузка типа: конфигурация, модель, стартовый размер) — одна сборка сцены
    // на пачку, перед отрисовкой, а не по сборке (~1 с) на каждое свойство
    private bool _rebuildScheduled;

    private void ScheduleRebuild()
    {
        if (_rebuildScheduled) return;
        _rebuildScheduled = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
        {
            if (!_rebuildScheduled) return;
            Rebuild();
        });
    }

    /// <summary>Сцена 3D-вида: только дверь из SolidWorks. Нет модели — нет и двери (null): нарисованная дверь мелькала при
    /// запуске — вид становился видимым с моделью раньше, чем перестраивался, и показывал прежний кадр.</summary>
    public static DoorScene? SceneFor(DoorConfiguration cfg, SceneBackdrop backdrop, FittedModel? external, string? externalName) =>
        external is null ? null : DoorSceneBuilder.Build(cfg, backdrop, external, externalName);

    private FittedModel? _preparing, _prepareFailed;

    private void Rebuild()
    {
        _rebuildScheduled = false;
        var cfg = Configuration;
        if (cfg is null) return;
        // покраска граней рамы по новой модели — секунды: считается в фоне, окно отвечает (кольцо крутится, прежняя сцена
        // на месте); готово — сцена строится заново, уже быстро
        if (ExternalModel is { } external && !ReferenceEquals(_prepareFailed, external) && !DoorSceneBuilder.IsPrepared(cfg, external))
        {
            if (ReferenceEquals(_preparing, external)) return;
            _preparing = external;
            System.Threading.Tasks.Task.Run(() => DoorSceneBuilder.Prepare(cfg, external)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                if (t.IsFaulted) _prepareFailed = external;   // не вышло — построить как раньше, в окне
                if (ReferenceEquals(_preparing, external)) _preparing = null;
                ScheduleRebuild();
            }));
            return;
        }
        var buildClock = Stopwatch.StartNew();
        var built = SceneFor(cfg, Backdrop, ExternalModel, ExternalName);
        if (built is not null && buildClock.ElapsedMilliseconds > 300)
            Services.Journal.Append("Info", $"Сцена построена за {buildClock.ElapsedMilliseconds} мс");
        if (built is not { } scene)
        {
            _scene = null;
            SceneVisual.Content = null;
            Overlay.Scene = null;
            Overlay.InvalidateVisual();
            TriangleCount = 0;
            _needsFit = true;
            return;
        }
        bool sizeChanged = _scene is null || Math.Abs(_scene.W - scene.W) > 1e-6 || Math.Abs(_scene.H - scene.H) > 1e-6;
        _scene = scene;
        _sceneModel = ExternalModel;
        _hidden.Clear();
        _hiddenNames = Array.Empty<string>();
        SceneVisual.Content = scene.Model;
        SwingLeaf(animate: false);   // новая сцена — сразу в текущем положении полотна
        Overlay.Scene = scene;
        TriangleCount = scene.Triangles;
        if (_needsFit || sizeChanged) FitView();
        else UpdateCamera();
        SceneReady?.Invoke(this, EventArgs.Empty);
    }

    // ── детали, которых на экране уже нет ────────────────────────────────────

    private readonly System.Collections.Generic.Dictionary<GeometryModel3D, (Material? Front, Material? Back)> _hidden = new();
    private System.Collections.Generic.IReadOnlyList<string> _hiddenNames = Array.Empty<string>();
    private FittedModel? _sceneModel;   // по какой модели построена сцена

    /// <summary>Не показывать компоненты верхнего уровня: на их месте уже нарисована выбранная деталь. Пустой список — вернуть; если
    /// пришла новая модель, прежние не возвращаются: через секунды будет новая сцена.</summary>
    public void HideComponents(System.Collections.Generic.IReadOnlyList<string> names)
    {
        if (_scene is null || (names.Count < _hiddenNames.Count && !ReferenceEquals(_sceneModel, ExternalModel))) return;
        _hiddenNames = names;
        foreach (var (model, name) in _scene.MeshNames)
        {
            bool hide = names.Contains(name.Split('/')[0]);
            if (hide == _hidden.ContainsKey(model)) continue;
            if (hide)
            {
                _hidden[model] = (model.Material, model.BackMaterial);
                model.Material = model.BackMaterial = null;
            }
            else if (_hidden.Remove(model, out var was)) (model.Material, model.BackMaterial) = was;
        }
    }

    /// <summary>Сцена с дверью из SolidWorks построена (перестройка — несколько секунд): главный экран только теперь убирает
    /// кольцо загрузки и начинает заход двери — иначе окно секунды стояло пустым, а заход начинался с середины.</summary>
    public event EventHandler? SceneReady;

    public bool HasScene => _scene is not null;

    /// <summary>В сцене есть полотно, которое можно открыть (у рам без полотна — «3 ПК» — замок на экране не нужен).</summary>
    public bool HasLeaf => _scene?.LeafRotation is not null;

    private void OnBackdropChanged()
    {
        // шоурум: свой фон даёт главный экран (светлый, с переходом в пол) — окно 3D прозрачное
        bool showroom = Backdrop == SceneBackdrop.Showroom;
        if (showroom) Surface.Background = Brushes.Transparent;
        else Surface.SetResourceReference(Panel.BackgroundProperty, "B.ViewportBg");
        // шоурум: дверь только вращают мышью и открывают щелчком
        Surface.Cursor = showroom ? Cursors.Hand : Cursors.SizeAll;
        Rebuild();
        SyncOverlay();
        FitView();
    }

    private void SyncOverlay()
    {
        bool studio = Backdrop == SceneBackdrop.Studio;
        Overlay.Mode = RenderMode;
        Overlay.ShowDimensions = ShowDimensions;
        Overlay.ShowGrid = ShowGrid && studio;
        Overlay.ShowTriad = studio;
        Overlay.ShowSeams = Backdrop == SceneBackdrop.Showroom;
        Overlay.ShowSection = ShowSection;
        Overlay.SelectedPart = SelectedPart;
        View3D.Opacity = RenderMode == RenderMode.Wireframe ? 0.07 : 1.0;
        Overlay.InvalidateVisual();
    }

    private void UpdateCamera()
    {
        // ограничения (не ниже пола, точка взгляда над полом, предел отдаления) — в CameraRig, покрыты тестами.
        // Шоурум — поворотный стол: камера стоит на месте, а дверь поворачивается вокруг своей вертикальной оси на −yaw
        // (камера по кругу на yaw = дверь на −yaw). Иначе у левого края (точка взгляда сдвинута вправо) дверь ходит по кругу.
        bool turntable = Backdrop == SceneBackdrop.Showroom;
        var rig = CameraRig.Constrain(turntable ? 0 : _yaw, _pitch, _distance, _target);
        SceneVisual.Transform = turntable && _yaw != 0
            ? new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), -_yaw))
            : Transform3D.Identity;
        (_pitch, _distance, _target) = (rig.Pitch, rig.Distance, rig.Target);
        Camera.Position = rig.Position;
        Camera.NearPlaneDistance = CameraRig.NearPlane(rig.Distance);   // точность глубины: без полос на стыке полотна и рамы
        Camera.LookDirection = rig.Target - rig.Position;
        Camera.UpDirection = new Vector3D(0, 1, 0);
        Overlay.InvalidateVisual();
        NotePose();
    }

    private Func<Point3D, Point?>? CreateProjector()
    {
        if (SceneVisual.Content is null) return null;
        GeneralTransform3DTo2D? transform;
        try
        {
            transform = SceneVisual.TransformToAncestor(View3D);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        if (transform is null) return null;
        return p => transform.TryTransform(p, out var q) ? q : null;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        _down = _last = e.GetPosition(Surface);
        _moved = false;
        bool showroom = Backdrop == SceneBackdrop.Showroom;
        if (showroom && e.ChangedButton != MouseButton.Left) return;
        if (e.ChangedButton == MouseButton.Left)
        {
            if (e.ClickCount == 2 && !showroom)
            {
                FitView();
                return;
            }
            _orbiting = true;
        }
        else
        {
            _panning = true;
        }
        Surface.CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_orbiting && !_panning) return;
        var p = e.GetPosition(Surface);
        var delta = p - _last;
        _last = p;
        if ((p - _down).Length > 3 && !_moved) { _moved = true; BeginMotion(); }
        if (!_moved) return;

        if (_orbiting)
        {
            StopTurn();
            _yaw -= delta.X * 0.35;
            // шоурум: только вокруг вертикальной оси — дверь стоит ровно
            if (Backdrop != SceneBackdrop.Showroom) _pitch = Math.Clamp(_pitch + delta.Y * 0.3, -15, 80);
        }
        else
        {
            var look = Camera.LookDirection;
            look.Normalize();
            var right = Vector3D.CrossProduct(look, new Vector3D(0, 1, 0));
            right.Normalize();
            var up = Vector3D.CrossProduct(right, look);
            double tanV = Math.Tan(Camera.FieldOfView / 2 * Math.PI / 180) / Math.Max(0.1, ActualWidth / Math.Max(1, ActualHeight));
            double scale = _distance * tanV * 2 / Math.Max(1, ActualHeight);
            _target += (-delta.X * right + delta.Y * up) * scale;
        }
        UpdateCamera();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        bool click = _orbiting && !_moved;
        if ((_orbiting || _panning) && _moved) EndMotion();
        _orbiting = _panning = false;
        Surface.ReleaseMouseCapture();
        if (!click) return;
        if (Backdrop == SceneBackdrop.Showroom)
        {
            PartClicked?.Invoke(PartAt(e.GetPosition(View3D)));
            return;
        }
        SelectAt(e.GetPosition(View3D));
    }

    // деталь двери под мышью (пол, тень и отражение — не дверь)
    private string? PartAt(Point point) =>
        _scene is not null &&
        VisualTreeHelper.HitTest(View3D, point) is RayMeshGeometry3DHitTestResult { ModelHit: GeometryModel3D model }
            ? _scene.MeshNames.GetValueOrDefault(model) ?? (_scene.Lookup.TryGetValue(model, out var part) ? part.Key : null)
            : null;

    private void SelectAt(Point point)
    {
        string? key = null;
        if (_scene is not null &&
            VisualTreeHelper.HitTest(View3D, point) is RayMeshGeometry3DHitTestResult hit &&
            hit.ModelHit is GeometryModel3D model &&
            _scene.Lookup.TryGetValue(model, out var part))
        {
            key = part.Key;
        }
        SelectedPart = key;
    }
}
