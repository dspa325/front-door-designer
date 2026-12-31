using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Views;

/// <summary>Главный экран: появление двери (проявление + доворот камеры) при каждом показе, кнопки окна.</summary>
public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        // пришла модель из SolidWorks — показать её тем же появлением
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is System.ComponentModel.INotifyPropertyChanged old) old.PropertyChanged -= OnModelChanged;
            if (e.NewValue is System.ComponentModel.INotifyPropertyChanged now) now.PropertyChanged += OnModelChanged;
            if (e.OldValue is ViewModels.MainViewModel oldVm) oldVm.HomeTypeStepped -= OnTypeStepped;
            if (e.NewValue is ViewModels.MainViewModel vm) vm.HomeTypeStepped += OnTypeStepped;
            ShowModelState();
        };
        Stage.DoorBoundsChanged += (_, _) => PlaceViewSwitch();
        SizeChanged += (_, _) => ScaleUi();
        Stage.SceneReady += OnSceneReady;
        Stage.PoseChanged += (_, _) => RefreshSection(animate: true);
        Stage.PartClicked += OnPartClicked;
        Dock.Picked += section => Pick(section == _section ? HomeSection.Overview : section);
        Dock.Pointed += Callouts.Light;
        Callouts.Picked += Pick;
        Callouts.Pointed += section => { Callouts.Light(section); Dock.Light(section); };
        Strings.Instance.PropertyChanged += (_, _) => RefreshLater();
        // Esc — из раздела к общему виду
        Loaded += (_, _) => { if (Window.GetWindow(this) is { } window) { window.PreviewKeyDown -= OnWindowKey; window.PreviewKeyDown += OnWindowKey; } };
        // дверь пришла из SolidWorks — видно всё; дальше стрелки — пока мышь в окне. Опрос курсора: события мыши WPF не приходят над заголовком (WindowChrome) и за краем окна
        _hover = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => TrackMouse(), Dispatcher);
        // надпись загрузки: эмблема и каждая буква картинки — своя фигура со своим цветом
        var logo = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/solidworks.png"));
        double scale = Loading.Width / logo.PixelWidth;
        foreach (var unit in LoadingLogo.Units(logo))
            Loading.Children.Add(new System.Windows.Shapes.Rectangle
            {
                Fill = new System.Windows.Media.SolidColorBrush(LetterOff),   // своя кисть: цвет меняется плавно, анимацией
                OpacityMask = new System.Windows.Media.ImageBrush(unit.Mask) { Stretch = System.Windows.Media.Stretch.Fill },
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(unit.Box.X * scale, unit.Box.Y * scale, 0, 0),
                Width = unit.Box.Width * scale, Height = unit.Box.Height * scale,
            });
        _loadingColors = new System.Windows.Media.Color[Loading.Children.Count];
        Array.Fill(_loadingColors, LetterOff);
        _loadingTimer.Tick += (_, _) => StepLoadingLetters();
        _loadingTimer.Start();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) _hover.Start();
            else { _hover.Stop(); ShowControls(false); }
        };
    }

    private readonly DispatcherTimer _hover;

    // надпись загрузки: каждые 110 мс буквы перекрашиваются по ходу загрузки (таймер идёт, только пока надпись видна)
    private readonly DispatcherTimer _loadingTimer = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private int _loadingStep;
    private double _loadingShown, _loadingStage;
    // фигура надписи: ещё не дошли / текущая (мягко «дышит») / пройдена — зелёная, как было у кольца (пользователь, 24.12.2026:
    // «красиво, только нужно плавнее и зелёным цветом»)
    private static readonly System.Windows.Media.Color LetterOff = System.Windows.Media.Color.FromRgb(0xDA, 0xDA, 0xDD),
        LetterNow = System.Windows.Media.Color.FromRgb(0xB4, 0xD8, 0x92), LetterOn = System.Windows.Media.Color.FromRgb(0x86, 0xC4, 0x40);
    private System.Windows.Media.Color[] _loadingColors = Array.Empty<System.Windows.Media.Color>();
    private static readonly System.Windows.Media.Animation.IEasingFunction LetterEase =
        new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };

    private void StepLoadingLetters()
    {
        double stage = (DataContext as ViewModels.MainViewModel)?.LoadProgress ?? 0;
        if (stage < _loadingStage) _loadingShown = stage;   // началась новая загрузка (другой тип, переподключение)
        _loadingStage = stage;
        _loadingShown = LoadingLetters.Advance(_loadingShown, stage);
        _loadingStep++;
        int count = Loading.Children.Count, filled = LoadingLetters.Filled(_loadingShown, count);
        // SolidWorks ещё не найден — по надписи идёт мягкая волна; идёт загрузка — «дышит» фигура, до которой дошли
        int now = stage <= 0 ? _loadingStep / 4 % count : _loadingStep / 7 % 2 == 0 ? filled : -1;
        for (int i = 0; i < count; i++)
        {
            var target = stage > 0 && i < filled ? LetterOn : i == now ? LetterNow : LetterOff;
            if (_loadingColors[i] == target) continue;
            _loadingColors[i] = target;
            // цвет переходит плавно (конечная анимация — пока надпись видна; бесконечная перерисовывала бы и 3D-сцену)
            ((System.Windows.Media.SolidColorBrush)((System.Windows.Shapes.Rectangle)Loading.Children[i]).Fill).BeginAnimation(
                System.Windows.Media.SolidColorBrush.ColorProperty,
                new System.Windows.Media.Animation.ColorAnimation(target, new Duration(TimeSpan.FromMilliseconds(target == LetterOn ? 650 : 750))) { EasingFunction = LetterEase });
        }
    }
    private bool? _arrowsShown;
    // где была мышь, когда дверь появилась: пока она там же — видно всё (после запуска ещё не двигали)
    private CursorPoint? _introCursor;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);

    private record struct CursorPoint(int X, int Y);

    private void ShowControls(bool show)
    {
        // кнопки размера прячутся, пока размер ещё держится: отпустить
        if (!show && _sizeHeld) CommitSize();
        ShowArrows(show);
    }

    private void TrackMouse()
    {
        if (Stage.Visibility != Visibility.Visible || PresentationSource.FromVisual(this) is null || !GetCursorPos(out var cursor)) return;
        if (_introCursor is { } still && still == cursor)
        {
            ShowControls(true);
            return;
        }
        _introCursor = null;
        var p = PointFromScreen(new Point(cursor.X, cursor.Y));
        ShowArrows(p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight);
    }

    // стрелки — с боков к двери; в разделах со сменой деталей на их месте карточки
    private void ShowArrows(bool show)
    {
        show &= !HasPanel;
        if (_arrowsShown == show) return;
        _arrowsShown = show;
        Appear(PrevButton, show, -16, 0, 0);
        Appear(NextButton, show, 16, 0, 0);
    }

    // ── разделы нижнего ряда ─────────────────────────────────────────────────────────────

    private HomeSection _section = HomeSection.Overview;

    /// <summary>Выбранный раздел; Overview — общий вид.</summary>
    public HomeSection Section => _section;

    // справа карточки: дверь сдвигается от них; замки и накладки мелкие — ещё и подъезжает ближе
    private bool HasPanel => ViewModels.MainViewModel.HasSwaps(_section);
    private bool IsZoomed => _section is HomeSection.Locks or HomeSection.Armor;

    public void Pick(HomeSection section)
    {
        if (_section == section) return;
        CommitSize();
        _section = section;
        Dock.Select(section);
        if (DataContext is ViewModels.MainViewModel vm) vm.SwapSection = section;
        if (section != HomeSection.Overview) Stage.TurnFront();   // линии — только к двери, стоящей прямо
        ZoomStage(animate: true);
        TopLight.BeginAnimation(OpacityProperty, new DoubleAnimation(IsZoomed ? 1 : 0, TimeSpan.FromMilliseconds(480)));
        ShowArrows(true);
        RefreshSection(animate: true);
    }

    private const double PanelInset = 500, LabelInset = 230, LockZoom = 1.5;   // px слоя Ui: карточки справа, подписи со стороны замка

    private void ZoomStage(bool animate)
    {
        bool lockLeft = (DataContext as ViewModels.MainViewModel)?.Parts.LockOnLeft != false;
        // дверь — посередине места между подписями и карточками; у лиштвы подписи с обеих сторон
        double shift = (PanelInset + (!IsZoomed ? 0 : lockLeft ? -LabelInset : LabelInset)) / 2 * UiK;
        Stage.ZoomTo(IsZoomed ? LockZoom : 1, HasPanel ? shift : 0, animate ? 480 : 0);
    }

    // щелчок по двери: из общего вида — раздел этой детали; мимо двери и по самому полотну — назад к общему виду
    private void OnPartClicked(string? part)
    {
        var section = HomeCallouts.SectionOf(part);
        if (_section != HomeSection.Overview && (section == _section || section is HomeSection.Mdf or HomeSection.Leaf or HomeSection.Frame)) section = HomeSection.Overview;
        Pick(section);
    }

    private void OnSizeText(object sender, MouseButtonEventArgs e) => Pick(HomeSection.Size);
    private void OnSizeTextEnter(object sender, MouseEventArgs e) => Dock.Light(HomeSection.Size);
    private void OnSizeTextLeave(object sender, MouseEventArgs e) => Dock.Light(null);

    private void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !IsVisible || _section == HomeSection.Overview) return;
        e.Handled = true;
        Pick(HomeSection.Overview);
    }

    // несколько свойств подряд (дверь перечитана) — одна перерисовка
    private bool _refreshQueued;

    private void RefreshLater()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { _refreshQueued = false; RefreshSection(animate: false); });
    }

    // подписи, контуры и кнопки выбранного раздела; дверь повёрнута, открыта или едет — линий нет
    private void RefreshSection(bool animate)
    {
        bool shown = Stage.Visibility == Visibility.Visible, front = shown && Stage.IsFront;
        Callouts.Visibility = front ? Visibility.Visible : Visibility.Hidden;
        if (DataContext is not ViewModels.MainViewModel vm) return;
        if (front)
        {
            var facts = new HomeFacts(vm.ExternalName, vm.OuterMdfMm, vm.InnerMdfMm, vm.HasLeafTotal ? vm.LeafTotalMm : null, vm.Leaf?.MetalMm, vm.LeafWarns,
                                      vm.LeafDetail);
            Callouts.Show(vm.ShownParts, HomeCallouts.For(_section, vm.ShownParts, facts, Strings.Instance), HomeCallouts.OutlinesOf(_section), _section, animate);
        }
        Tool(SizeText, front && _section == HomeSection.Overview, 0, 0);
        Tool(WidthBar, front && _section == HomeSection.Size, 0, 12);
        Tool(HeightBar, front && _section == HomeSection.Size, -12, 0);
        Tool(OuterMdfBar, front && _section == HomeSection.Mdf && vm.Parts[DoorPart.OuterMdf] is not null, 12, 0);
        Tool(InnerMdfBar, front && _section == HomeSection.Mdf && vm.Parts[DoorPart.InnerMdf] is not null, 12, 0);
        Stage.HideComponents(vm.ReplacedKits);
        Tool(Swap, shown && HasPanel, 24, 0);
        PlaceViewSwitch();
    }

    private readonly Dictionary<UIElement, bool> _tools = new();

    private void Tool(UIElement element, bool show, double fromX, double fromY)
    {
        if (_tools.GetValueOrDefault(element) == show) return;
        _tools[element] = show;
        if (!show && _sizeHeld) CommitSize();
        Appear(element, show, fromX, fromY, 60);
    }

    // накладки МДФ: «+ / −» — соседний лист ряда; в SolidWorks уходит так же, как размер двери, — когда мышь ушла с кнопок
    private void OnOuterMdfUp(object sender, RoutedEventArgs e) => Resize(vm => vm.StepMdf(outer: true, 1));

    private void OnOuterMdfDown(object sender, RoutedEventArgs e) => Resize(vm => vm.StepMdf(outer: true, -1));

    private void OnInnerMdfUp(object sender, RoutedEventArgs e) => Resize(vm => vm.StepMdf(outer: false, 1));

    private void OnInnerMdfDown(object sender, RoutedEventArgs e) => Resize(vm => vm.StepMdf(outer: false, -1));

    // «+» / «−» — размер двери шагом 10 мм (в пределах серии: их держит модель вида); модель из SolidWorks растягивается сразу
    private const int SizeStepMm = 10;

    private void OnWidthUp(object sender, RoutedEventArgs e) => Resize(vm => vm.PreviewSize(SizeStepMm, 0));

    private void OnWidthDown(object sender, RoutedEventArgs e) => Resize(vm => vm.PreviewSize(-SizeStepMm, 0));

    private void OnHeightUp(object sender, RoutedEventArgs e) => Resize(vm => vm.PreviewSize(0, SizeStepMm));

    private void OnHeightDown(object sender, RoutedEventArgs e) => Resize(vm => vm.PreviewSize(0, -SizeStepMm));

    // щелчки стихли на 0,35 с — набранный размер двери (одна перестройка сцены вместо перестройки на каждый щелчок)
    private DispatcherTimer? _sizeApply;

    private void ApplySize()
    {
        _sizeApply?.Stop();
        if (DataContext is not ViewModels.MainViewModel vm) return;
        vm.ApplySizePreview();
    }

    // размер — в SolidWorks одной записью, когда мышь (или фокус) ушла с кнопок размера (пользователь, 13.11.2026: «увеличивать
    // размер только когда пропадёт фокус с кнопки»); дверь в окне меняется сразу
    private bool _sizeHeld;

    private void Resize(Action<ViewModels.MainViewModel> change)
    {
        if (DataContext is not ViewModels.MainViewModel vm) return;
        if (!_sizeHeld) { vm.HoldLiveSync(); _sizeHeld = true; }
        change(vm);
        _sizeApply ??= new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_, _) => ApplySize(), Dispatcher);
        _sizeApply.Stop();
        _sizeApply.Start();
    }

    private void OnSizeBarLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is FrameworkElement bar && bar.IsKeyboardFocusWithin) return;   // фокус ещё на кнопке — ждём, пока уйдёт
        CommitSize();
    }

    private void OnSizeBarFocus(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && sender is FrameworkElement { IsMouseOver: false }) CommitSize();
    }

    private void CommitSize()
    {
        ApplySize();   // набранное — двери, если ещё не применено
        if (!_sizeHeld) return;
        _sizeHeld = false;
        (DataContext as ViewModels.MainViewModel)?.ReleaseLiveSync();
    }

    // Все отступы — в пикселях обычного окна (1440×900). На большом экране тот же вид в масштабе: слой Ui увеличен в UiK раз
    // по высоте окна (так же растёт и дверь); координаты двери (Stage, экранные) делим на UiK
    private const double BaseHeight = 900, BaseMinWidth = 1180;
    private double UiK => UiScale.ScaleX;

    private void ScaleUi()
    {
        // только крупнее (мельче — мутнеет текст); по ширине — не уже, чем самое узкое окно
        double k = Math.Max(1, Math.Min(ActualHeight / BaseHeight, ActualWidth / BaseMinWidth));
        if (Math.Abs(k - UiScale.ScaleX) < 0.001) return;
        UiScale.ScaleX = UiScale.ScaleY = k;
        if (HasPanel) ZoomStage(animate: false);
        PlaceViewSwitch();
    }

    private const double DockHeight = 108;

    private static void Appear(UIElement element, bool show, double fromX, double fromY, int delayMs)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(show ? 320 : 180);
        var begin = TimeSpan.FromMilliseconds(show ? delayMs : 0);
        element.IsHitTestVisible = show;
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, duration) { BeginTime = begin, EasingFunction = ease });
        if (element.RenderTransform is not System.Windows.Media.TranslateTransform move) return;
        move.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(show ? 0 : fromX, duration) { BeginTime = begin, EasingFunction = ease });
        move.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(show ? 0 : fromY, duration) { BeginTime = begin, EasingFunction = ease });
    }

    // линии, кнопки размера и стрелки — у двери, по её рамке на экране
    private void PlaceViewSwitch()
    {
        var screen = Stage.DoorBounds;
        if (screen.IsEmpty || ActualWidth <= 0) return;
        // дальше всё в пикселях слоя Ui
        double k = UiK, width = ActualWidth / k, height = ActualHeight / k;
        var door = new Rect(screen.X / k, screen.Y / k, screen.Width / k, screen.Height / k);
        if (Callouts.Visibility == Visibility.Visible)
            Callouts.Place(p => { var at = Stage.FrontPoint(p); return new Point(at.X / k, at.Y / k); }, door,
                           new Rect(12, 104, width - (HasPanel ? PanelInset : 0) - 24, Math.Max(200, Math.Min(height - DockHeight - 60, door.Bottom - 12) - 104)));
        // «Розміри»: ширина — под своей линией, высота — слева от своей, на середине двери
        WidthBar.Margin = new Thickness(door.Left + door.Width / 2 - WidthBar.Width / 2, door.Bottom + CalloutLayer.WidthLineGap + 4, 0, 0);
        HeightBar.Margin = new Thickness(door.Left - CalloutLayer.HeightLineGap - 14 - HeightBar.Width, door.Top + door.Height / 2 - 52, 0, 0);
        SizeText.Margin = new Thickness(door.Left + door.Width / 2 - SizeText.Width / 2, door.Bottom + 12, 0, 0);
        // «МДФ»: «− / +» — справа от подписи своей накладки
        BesideLabel(OuterMdfBar, DoorPart.OuterMdf);
        BesideLabel(InnerMdfBar, DoorPart.InnerMdf);
        // стрелки — у краёв окна, за подписями, на середине высоты двери
        double middle = door.Top + door.Height / 2 - PrevButton.Height / 2, side = Math.Max(12, width * 0.03);
        PrevButton.Margin = new Thickness(side, middle, 0, 0);
        NextButton.Margin = new Thickness(width - side - NextButton.Width, middle, 0, 0);
    }

    private void BesideLabel(FrameworkElement bar, DoorPart part)
    {
        if (Callouts.LabelOf(part) is not { } label) return;
        bar.Margin = new Thickness(DoorParts.IsLockSide(part) == Callouts.LockOnLeft ? label.Left - 88 : label.Right + 8, label.Top + label.Height / 2 - 20, 0, 0);
    }

    // нет модели из SolidWorks — вместо двери индикатор загрузки (процедурную дверь не подставляем); есть — дверь и все кнопки
    private void ShowModelState()
    {
        // дверь — когда есть модель и сцена по ней уже построена; до того — кольцо загрузки
        // при смене типа — кольцо, пока не построена сцена нового типа (иначе под новой подписью стояла прежняя дверь)
        bool has = (DataContext as ViewModels.MainViewModel)?.ExternalModel is not null && Stage.HasScene && !_awaitNewType;
        var shown = has ? Visibility.Visible : Visibility.Hidden;
        Stage.Visibility = Dock.Visibility = Floor.Visibility = Swap.Visibility = shown;
        SizeText.Visibility = WidthBar.Visibility = HeightBar.Visibility = OuterMdfBar.Visibility = InnerMdfBar.Visibility = shown;
        Loading.Visibility = has ? Visibility.Hidden : Visibility.Visible;
        TopBar.Visibility = shown;   // замок, название типа и индикатор связи — только вместе с дверью
        LockButton.Visibility = has && !Stage.HasLeaf ? Visibility.Hidden : Visibility.Visible;   // рама без полотна — открывать нечего
        if (has) _loadingTimer.Stop();
        else _loadingTimer.Start();
        // дверь появилась — видно всё, пока мышь не сдвинули; нет двери — всё спрятано
        if (has && GetCursorPos(out var cursor)) _introCursor = cursor;
        ShowControls(has && IsVisible);
        RefreshSection(animate: false);
    }

    // другой тип стрелкой: «>» — дверь заходит справа, «<» — слева
    private void OnTypeStepped(int direction)
    {
        if (IsVisible) PlayIntro(direction > 0 ? 40 : -40);
    }

    // сцена с дверью построена: кольцо загрузки — прочь, дверь заходит (имя модели сменилось раньше — заход ждал сцену)
    private bool _introPending;

    // читается другой тип: дверь прежнего типа спрятана до сцены нового
    private bool _awaitNewType;

    private void OnSceneReady(object? sender, EventArgs e)
    {
        // перестройка той же двери (цвет, размер) — ничего не трогать; новая модель или дверь ещё не показана — показать
        if (Stage.Visibility == Visibility.Visible && !_introPending) return;
        if (_awaitNewType && (DataContext as ViewModels.MainViewModel)?.IsTypeSwitching == true) return;   // сцена ещё прежнего типа
        _awaitNewType = false;
        _introPending = false;
        ShowModelState();
        if (Stage.Visibility != Visibility.Visible || !IsVisible) return;
        PlayIntro();
    }

    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "ExternalModel") ShowModelState();
        if (e.PropertyName is "ShownParts" or "Config" or "LeafWarns" or "LeafTotalMm" or "HasLeafTotal" or "ExternalName") RefreshLater();
        if (e.PropertyName == "IsTypeSwitching")
        {
            bool switching = (DataContext as ViewModels.MainViewModel)?.IsTypeSwitching == true;
            // начало смены — спрятать дверь; конец без новой модели (тип не загрузился) — вернуть прежнюю
            if (switching) _awaitNewType = true;
            else if (!_introPending) _awaitNewType = false;
            ShowModelState();
        }
        if (e.PropertyName == "ExternalName") _introPending = true;   // заход — когда сцена новой модели построится
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) PlayIntro();
    }

    private void PlayIntro(double fromYaw = -40)
    {
        Stage.Opacity = 0;
        // после разметки — чтобы камера уже знала размер окна
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            Stage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.9)));
            Stage.PlayIntro(fromYaw);
        });
    }

    private void OnClose(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();
}
