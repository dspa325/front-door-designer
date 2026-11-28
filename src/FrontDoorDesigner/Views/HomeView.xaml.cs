using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;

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
        Stage.DoorClicked += (_, _) => ToggleDock();
        ShowSection(MenuHome);
        Stage.DoorBoundsChanged += (_, _) => PlaceViewSwitch();
        SizeChanged += (_, _) => ScaleUi();
        // картинка стойки, порога или пластины в «Конструкції»: мышь задержалась — рука, щелчок — деталь крупно (правка размеров)
        SettingsPanel.MouseMove += (_, e) => HoverPicture(e.OriginalSource as DependencyObject);
        SettingsPanel.MouseLeave += (_, _) => HoverPicture(null);
        SettingsPanel.PreviewMouseLeftButtonDown += OnPictureClick;
        _dwell.Tick += (_, _) => ArmPicture();
        ProfileFocus.FlangeCommitted += OnFlangeCommitted;
        Stage.SceneReady += OnSceneReady;
        PartFocus.DimCommitted += (dim, _, mm) => CommitPart(dim, mm);
        LeafFocus.FieldCommitted += OnLeafFieldCommitted;
        // из профиля крупно — только Esc (щелчок рядом больше не выходит); начатый ввод размера при этом отменяется.
        // Ловит окно, а не экран: без фокуса внутри экрана (сразу после входа в крупный вид) клавиша экрану не приходила —
        // Esc срабатывал только после щелчка по цвету
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is not { } window) return;
            window.PreviewKeyDown -= OnWindowKey;
            window.PreviewKeyDown += OnWindowKey;
            // окно снова активно (после SolidWorks, после другой программы) — фокус обратно крупному виду, если он открыт
            window.Activated -= OnWindowActivated;
            window.Activated += OnWindowActivated;
        };
        // дверь пришла из SolidWorks — видно всё; дальше по мыши: стрелки — пока мышь в окне, кнопки двери и меню — пока мышь
        // на двери или на них самих. Опрос курсора: события мыши WPF не приходят над заголовком (WindowChrome) и за краем окна
        _hover = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => TrackMouse(), Dispatcher);
        _loadingTimer.Tick += (_, _) => StepLoadingRing();
        _loadingTimer.Start();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) _hover.Start();
            else { _hover.Stop(); ShowControls(false); }
        };
    }

    private void OnWindowActivated(object? sender, EventArgs e) => FocusBigView();

    private void OnWindowKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        if (_profile is not null) { ProfileFocus.CancelEdit(); ExitProfile(); e.Handled = true; }
        else if (_part is not null) { CancelPartEdit(); ExitPart(); e.Handled = true; }
        else if (_leaf is not null) { System.Windows.Input.Keyboard.ClearFocus(); ExitLeaf(); e.Handled = true; }
    }

    private readonly DispatcherTimer _hover;

    // кольцо загрузки: каждые 110 мс следующее деление зелёное; полный круг — и заново (таймер идёт, только пока кольцо видно)
    private readonly DispatcherTimer _loadingTimer = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private int _loadingStep;
    private static readonly System.Windows.Media.Brush RingOn = Frozen(0x86, 0xC4, 0x40), RingOff = Frozen(0xE3, 0xE3, 0xE6);

    private static System.Windows.Media.Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void StepLoadingRing()
    {
        _loadingStep = (_loadingStep + 1) % 16;   // 12 делений и короткая пауза полным кругом
        int k = 0;
        foreach (System.Windows.Shapes.Path segment in LoadingRing.Children)
            segment.Fill = k++ < _loadingStep ? RingOn : RingOff;
    }
    private bool? _arrowsShown, _iconsShown, _menuShown;
    // где была мышь, когда дверь появилась: пока она там же — видно всё (после запуска ещё не двигали)
    private CursorPoint? _introCursor;
    private DateTime _menuSeen = DateTime.MinValue;
    // меню далеко от двери: после двери держится ещё немного — успеть дойти до него
    private static readonly TimeSpan MenuLinger = TimeSpan.FromSeconds(1.5);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);

    private record struct CursorPoint(int X, int Y);

    private void ShowControls(bool show)
    {
        // деталь крупно — ни кнопок двери, ни размеров двери, ни меню (их показывала и смена модели — перекраска при краске 0 ↔ не 0)
        if (BigOpen) show = false;
        // кнопки размера прячутся, пока размер ещё держится: отпустить (при крупном виде запись и так ждёт его выхода)
        if (!show && _sizeHeld) { if (BigOpen) _sizeHeld = false; else CommitSize(); }
        ShowArrows(show && !_docked);
        ShowDoorTools(show);
        ShowMenu(show);
    }

    private void TrackMouse()
    {
        if (BigOpen) return;   // профиль или деталь крупно — кнопки двери и меню не появляются
        if (Stage.Visibility != Visibility.Visible || PresentationSource.FromVisual(this) is null || !GetCursorPos(out var cursor)) return;
        if (_introCursor is { } still && still == cursor)
        {
            ShowControls(true);
            return;
        }
        _introCursor = null;
        var p = PointFromScreen(new Point(cursor.X, cursor.Y));
        bool inWindow = p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight;
        bool onDoor = inWindow && DoorZone().Contains(p);
        bool onMenu = inWindow && MenuZone().Contains(p);
        if (onDoor || onMenu) _menuSeen = DateTime.Now;
        ShowArrows(inWindow && !_docked);
        ShowDoorTools(onDoor);
        ShowMenu(_docked || onDoor || onMenu || DateTime.Now - _menuSeen < MenuLinger);
    }

    // дверь на экране и кнопки при ней — одна зона, чтобы мышь доходила от двери до кнопок, не гася их
    private Rect DoorZone()
    {
        var door = Stage.DoorBounds;
        if (door.IsEmpty) return Rect.Empty;
        var zone = Rect.Union(door, OnScreen(ViewSwitch));
        zone.Union(OnScreen(WidthBar));
        zone.Union(OnScreen(HeightBar));
        zone.Inflate(16 * UiK, 16 * UiK);
        return zone;
    }

    private Rect MenuZone()
    {
        if (MenuRail.ActualWidth < 1) return Rect.Empty;
        var zone = OnScreen(MenuRail);
        zone.Inflate(24 * UiK, 24 * UiK);
        return zone;
    }

    // где элемент интерфейса на экране (с учётом масштаба слоя Ui)
    private Rect OnScreen(FrameworkElement element) =>
        element.TransformToAncestor(this).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    // значки меню выезжают справа по очереди сверху вниз
    private void ShowMenu(bool show)
    {
        if (_menuShown == show) return;
        _menuShown = show;
        Appear(MenuRail, show, 40, 0, 0);
        Button[] menu = { MenuHome, MenuBuild, MenuFinish, MenuHardware, MenuExport };
        for (int k = 0; k < menu.Length; k++) Appear(menu[k], show, 14, 0, 60 + k * 50);
    }

    // стрелки — с боков к двери
    private void ShowArrows(bool show)
    {
        if (_arrowsShown == show) return;
        _arrowsShown = show;
        Appear(PrevButton, show, -16, 0, 0);
        Appear(NextButton, show, 16, 0, 0);
    }

    // кнопки при двери: «развернуть» съезжает сверху, ширина поднимается снизу, высота выезжает слева
    private void ShowDoorTools(bool show)
    {
        if (_iconsShown == show) return;
        _iconsShown = show;
        Appear(OutsideButton, show, 0, -14, 0);
        Appear(HingeButton, show, 0, -14, 70);
        Appear(SwingButton, show, 0, -14, 140);
        Appear(RefreshButton, show, 0, -14, 210);
        Appear(WidthBar, show, 0, 12, 40);
        Appear(HeightBar, show, -12, 0, 80);
    }

    private bool _docked;
    private bool _dockMoving;
    private DispatcherTimer? _revealTimer;
    private bool _buildWarm;   // раздел «Конструкція» уже разложен (картинки порогов построены)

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
        // у левого края дверь новой ширины должна остаться у края
        if (_docked) Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Slide(DockedShift(), animate: false));
    }

    // размер — в SolidWorks одной записью, когда мышь (или фокус) ушла с кнопок размера (пользователь, 13.11.2026: «увеличивать
    // размер только когда пропадёт фокус с кнопки»); дверь в окне меняется сразу
    private bool _sizeHeld;

    private void Resize(Action<ViewModels.MainViewModel> change)
    {
        if (DataContext is not ViewModels.MainViewModel vm) return;
        if (!_sizeHeld) { HoldSync(vm); _sizeHeld = true; }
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

    // меню справа: «Дом» — панель и меню уезжают, дверь возвращается в центр
    private void OnHomeMenu(object sender, RoutedEventArgs e)
    {
        if (_docked) ToggleDock();
        ShowSection(MenuHome);
    }

    // шестерёнка справа внизу — раздел «Налаштування» (язык, шрифт, расширенный конфигуратор)
    private void OnSettingsMenu(object sender, RoutedEventArgs e)
    {
        if (!_docked) ToggleDock();
        ShowSection(SettingsButton);
    }

    // меню справа: значок раздела — дверь уезжает влево (если ещё в центре), в панели — его раздел
    private void OnSectionMenu(object sender, RoutedEventArgs e)
    {
        if (!_docked) ToggleDock();
        ShowSection((Button)sender);
    }

    // выбранный пункт меню — зелёный (как точка связи с SolidWorks), остальные — обычные серые
    private static readonly System.Windows.Media.Brush MenuSelected = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E));

    private void ShowSection(Button item)
    {
        foreach (var (button, section) in new (Button, FrameworkElement?)[]
                 { (MenuHome, null), (MenuBuild, BuildSection), (MenuFinish, FinishSection), (MenuHardware, HardwareSection), (MenuExport, ExportSection),
                   (SettingsButton, SettingsSection) })
        {
            if (button == item) button.Foreground = MenuSelected;
            else button.ClearValue(ForegroundProperty);
            if (section is not null) section.Visibility = button == item ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // «Конструкция» → стойка: металл шагом 0,1 мм, покраска — 0,05 мм (пределы держит модель вида); сразу уходит в SolidWorks, как и размер
    private void OnPostMetalUp(object sender, RoutedEventArgs e) => Change(vm => vm.PostMetalMm += Model.ThicknessInput.StepMm);

    private void OnPostMetalDown(object sender, RoutedEventArgs e) => Change(vm => vm.PostMetalMm -= Model.ThicknessInput.StepMm);

    private void OnPostPaintUp(object sender, RoutedEventArgs e) => Change(vm => vm.PostPaintMm += Model.ThicknessInput.PaintStepMm);

    private void OnPostPaintDown(object sender, RoutedEventArgs e) => Change(vm => vm.PostPaintMm -= Model.ThicknessInput.PaintStepMm);

    // «Конструкция» → полотно: металл шагом 0,1 мм, краска — 0,05 мм; сразу уходит в SolidWorks
    private void OnLeafMetalUp(object sender, RoutedEventArgs e) => Change(vm => vm.LeafMetalMm += Model.ThicknessInput.StepMm);

    private void OnLeafMetalDown(object sender, RoutedEventArgs e) => Change(vm => vm.LeafMetalMm -= Model.ThicknessInput.StepMm);

    private void OnLeafPaintUp(object sender, RoutedEventArgs e) => Change(vm => vm.LeafPaintMm += Model.ThicknessInput.PaintStepMm);

    private void OnLeafPaintDown(object sender, RoutedEventArgs e) => Change(vm => vm.LeafPaintMm -= Model.ThicknessInput.PaintStepMm);

    // «МДФ → Добори»: металл монтажной планки (шаг 0,5 мм) и ширина добора (шаг 10 мм); уходят в SolidWorks, как и размеры
    private void OnStripMetalUp(object sender, RoutedEventArgs e) => Change(vm => vm.StripMetalMm += Model.Dobor.MetalStepMm);

    private void OnStripMetalDown(object sender, RoutedEventArgs e) => Change(vm => vm.StripMetalMm -= Model.Dobor.MetalStepMm);

    private void OnDoborWidthUp(object sender, RoutedEventArgs e) => Change(vm => vm.DoborWidthMm += Model.Dobor.WidthStepMm);

    private void OnDoborWidthDown(object sender, RoutedEventArgs e) => Change(vm => vm.DoborWidthMm -= Model.Dobor.WidthStepMm);

    // «Погонажний комплект»: карточки основ — срез левой вертикальной детали по модели, как стойка (планка и брус читаются
    // из SolidWorks при загрузке типа, MouldingShapes); пока сетки нет — значок
    private void RefreshMouldingPictures()
    {
        if (DataContext is not ViewModels.MainViewModel vm || vm.MouldingShapes.Count == 0) return;
        foreach (var view in Descendants<Controls.ProfileFocusView>(MouldingList))
        {
            if (view.Tag is not Model.MouldingBase b || !vm.MouldingShapes.TryGetValue(b, out var shape)) continue;
            var slice = Rendering.ProfileSlice.CutOf(shape.Triangles, Rendering.ProfileKind.Post, Rendering.ProfileSlice.CardLengthMm);
            if (slice.Triangles.Count == 0) continue;
            view.Show(slice, shape.Color, Rendering.ProfileKind.Post, 0, (_, _) => false);   // лист не подписывается: брус — не лист
            view.Visibility = Visibility.Visible;
            if (System.Windows.Media.VisualTreeHelper.GetParent(view) is Panel host)
                foreach (var icon in host.Children.OfType<Controls.StrokeIcon>()) icon.Visibility = Visibility.Collapsed;
        }
    }

    // карточки появляются, когда вкладка открыта: сетки могли прийти раньше — рисуем при появлении (обе — одной перестройкой)
    private bool _mouldingPicturesQueued;

    private void OnMouldingPictureLoaded(object sender, RoutedEventArgs e)
    {
        if (_mouldingPicturesQueued) return;
        _mouldingPicturesQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _mouldingPicturesQueued = false; RefreshMouldingPictures(); });
    }

    // «Настройки» → зазор полотна до рамы, шаг 0,1 мм; уходит в SolidWorks, как и размеры
    private void OnLeafGapUp(object sender, RoutedEventArgs e) => Change(vm => vm.LeafGapMm += Model.ThicknessInput.GapStepMm);

    private void OnLeafGapDown(object sender, RoutedEventArgs e) => Change(vm => vm.LeafGapMm -= Model.ThicknessInput.GapStepMm);

    // «Конструкция» → порог: металл и покраска — у каждого профиля порога свои (кнопки в его карточке)
    private void OnCardMetalUp(object sender, RoutedEventArgs e) => ChangeCard(sender, c => c.MetalMm += Model.ThicknessInput.StepMm);

    private void OnCardMetalDown(object sender, RoutedEventArgs e) => ChangeCard(sender, c => c.MetalMm -= Model.ThicknessInput.StepMm);

    private void OnCardPaintUp(object sender, RoutedEventArgs e) => ChangeCard(sender, c => c.PaintMm += Model.ThicknessInput.PaintStepMm);

    private void OnCardPaintDown(object sender, RoutedEventArgs e) => ChangeCard(sender, c => c.PaintMm -= Model.ThicknessInput.PaintStepMm);

    private static void ChangeCard(object sender, Action<ViewModels.SillCard> change)
    {
        if ((sender as FrameworkElement)?.DataContext is ViewModels.SillCard card) change(card);
    }

    private void Change(Action<ViewModels.MainViewModel> change)
    {
        if (DataContext is ViewModels.MainViewModel vm) change(vm);
    }

    // щелчок по двери: дверь плавно уезжает к левому краю окна, повторный — обратно в центр
    private void ToggleDock()
    {
        _docked = !_docked;
        // у края дверь крупнее (там больше места по высоте) — сдвиг сразу под её будущую ширину
        double scale = _docked ? DockedScale : 1;
        Slide(_docked ? DockedShift(scale / Stage.ShowroomScale) : 0, animate: true);
        // пока дверь едет и растёт — без кэш-картинки (иначе каждый кадр дверь рисуется дважды, и кадров — единицы)
        // (щелчок посреди движения заменяет анимацию — прежняя не завершится: движение начато один раз и кончается один раз)
        if (!_dockMoving) { _dockMoving = true; Stage.BeginMotion(); }
        var grow = new DoubleAnimation(scale, TimeSpan.FromMilliseconds(800)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        grow.Completed += (_, _) =>
        {
            if (_dockMoving) { _dockMoving = false; Stage.EndMotion(); }
            _dockFrames.Stop();
            PlaceViewSwitch();
        };
        // панель — сверху вниз, когда дверь доезжает: готовится (первый, долгий кадр её 3D-картинок) за 0,1 с до конца, когда
        // двери на торможении осталось ~1 % пути (3 px), — проявление начинается, как только дверь встала
        _revealTimer?.Stop();
        if (_docked)
        {
            _revealTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(690), DispatcherPriority.Render, (t, _) =>
            {
                ((DispatcherTimer)t!).Stop();
                if (_docked) RevealPanel();
            }, Dispatcher);
            _revealTimer.Start();
        }
        // у края — панель сразу на своём конечном месте (дверь вырастет в scale / ShowroomScale раз)
        if (_docked && !Stage.DoorBounds.IsEmpty) SettingsPanel.Margin = PanelMargin(Stage.DoorBounds.Width / UiK * scale / Stage.ShowroomScale);
        _dockFrames.Start(_docked ? "Дверь к краю" : "Дверь в центр");
        Stage.BeginAnimation(Controls.DoorViewport.ShowroomScaleProperty, grow);
        // панель: пока дверь едет — скрыта (её 3D-картинки поверх едущей двери роняли кадры вдвое); к центру — прячется сразу
        HidePanel();
        ShowSection(_docked ? MenuBuild : MenuHome);
        // у левого края стрелок нет — место под панель настроек, меню видно всё время; кнопки двери — по мыши, как в центре
        if (_docked)
        {
            ShowArrows(false);
            ShowMenu(true);
        }
    }

    // кадры перехода «Дом ↔ раздел» и проявления панели — в журнал
    private readonly Controls.FrameLog _dockFrames = new(), _revealFrames = new();

    // Все отступы — в пикселях обычного окна (1440×900). На большом экране тот же вид в масштабе: слой Ui увеличен в UiK раз
    // по высоте окна (так же растёт и дверь); координаты двери (Stage, экранные) делим на UiK, отступ к краю для сдвига двери — умножаем
    private const double BaseHeight = 900, BaseMinWidth = 1180;
    private double UiK => UiScale.ScaleX;

    private void ScaleUi()
    {
        // только крупнее (мельче — мутнеет текст); по ширине — не уже, чем самое узкое окно
        double k = Math.Max(1, Math.Min(ActualHeight / BaseHeight, ActualWidth / BaseMinWidth));
        if (Math.Abs(k - UiScale.ScaleX) < 0.001) return;
        UiScale.ScaleX = UiScale.ScaleY = k;
        PlaceViewSwitch();
    }

    // от двери до стрелки
    private const double ArrowGap = 190;
    // у левого края стрелок нет; слева от двери — высота («+ 2050 мм −») и над ней значки «180° / петли / открывание», справа — панель
    private const double HeightGap = 40;   // зазор между кнопками высоты и дверью
    private const double DockMargin = 8 + 80 + HeightGap;   // 8 — от края окна до поля высоты (цифры в нём по центру)
    private const double DockedPanelGap = 70 + 46 + 28;

    // насколько дверь у левого края крупнее, чем в центре
    private const double DockedScale = 1.25;

    private double DockedShift(double growth = 1) =>
        Rendering.ViewAngles.DockShift(Stage.DoorBounds.Left, Stage.DoorBounds.Width, Stage.ShowroomShift, DockMargin * UiK, growth);

    private bool _sliding;

    private void Slide(double shift, bool animate, int ms = 800)
    {
        if (!animate)
        {
            Stage.BeginAnimation(Controls.DoorViewport.ShowroomShiftProperty, null);
            Stage.ShowroomShift = shift;
            return;
        }
        var move = new DoubleAnimation(shift, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        move.Completed += (_, _) => _sliding = false;
        _sliding = true;
        Stage.BeginAnimation(Controls.DoorViewport.ShowroomShiftProperty, move);
    }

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

    // «Снаружи / Внутри» — справа сверху от двери, с отступом, верх кнопок на уровне верха двери
    private void HidePanel()
    {
        if (SettingsPanel.IsKeyboardFocusWithin) System.Windows.Input.Keyboard.ClearFocus();   // рамка фокуса — не над скрытой панелью
        SettingsPanel.IsHitTestVisible = false;
        SettingsPanel.BeginAnimation(OpacityProperty, null);
        SettingsPanel.Opacity = 0;
        SettingsPanel.OpacityMask = null;
        SettingsPanel.CacheMode = null;
    }

    // панель проявляется сверху вниз: маска прозрачности — граница «видно / не видно» с мягким краем едет от верха к низу
    private void RevealPanel()
    {
        const double edge = 0.35;   // ширина мягкой границы — доля высоты панели
        var visible = new System.Windows.Media.GradientStop(System.Windows.Media.Colors.Black, -edge);
        var hidden = new System.Windows.Media.GradientStop(System.Windows.Media.Colors.Transparent, 0);
        var mask = new System.Windows.Media.LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(visible);
        mask.GradientStops.Add(hidden);
        SettingsPanel.OpacityMask = mask;
        if (SettingsPanel.RenderTransform is System.Windows.Media.TranslateTransform move)
        {
            move.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            move.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            move.X = move.Y = 0;
        }
        SettingsPanel.BeginAnimation(OpacityProperty, null);
        SettingsPanel.Opacity = 1;
        SettingsPanel.IsHitTestVisible = true;
        // на время проявления — одной картинкой: кадр рисует только маску, а не пять 3D-картинок панели
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        SettingsPanel.CacheMode = new System.Windows.Media.BitmapCache(UiK * Math.Max(dpi.DpiScaleX, dpi.DpiScaleY));
        // первые кадры панели (её 3D-картинки) рисуются долго — под закрытой маской; проявление — с третьего кадра, иначе оно
        // успевало пройти, пока рисовался первый, и панель появлялась разом
        int frames = 0;
        void Start(object? sender, EventArgs e)
        {
            if (++frames < 3) return;
            System.Windows.Media.CompositionTarget.Rendering -= Start;
            if (!ReferenceEquals(SettingsPanel.OpacityMask, mask)) return;   // пока ждали — панель спрятали или показали заново
            var time = TimeSpan.FromMilliseconds(900);
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };   // мягкий разгон и торможение
            var down = new DoubleAnimation(-edge, 1, time) { EasingFunction = ease };
            down.Completed += (_, _) =>
            {
                _revealFrames.Stop();
                if (!ReferenceEquals(SettingsPanel.OpacityMask, mask)) return;
                SettingsPanel.OpacityMask = null;
                SettingsPanel.CacheMode = null;   // дальше панель живая (и чёткая на любом масштабе)
            };
            _revealFrames.Start("Панель сверху вниз");
            visible.BeginAnimation(System.Windows.Media.GradientStop.OffsetProperty, down);
            hidden.BeginAnimation(System.Windows.Media.GradientStop.OffsetProperty, new DoubleAnimation(0, 1 + edge, time) { EasingFunction = ease });
        }
        System.Windows.Media.CompositionTarget.Rendering += Start;
    }

    // низ панели — над подсказкой «Потягніть, щоб повернути…» (8 px до неё), а не в 80 px от низа: места под пороги больше
    private Thickness PanelMargin(double doorWidth) =>
        new(DockMargin + doorWidth + DockedPanelGap, 90, MenuHome.Width + 16 + 18 + 20, Hint.Margin.Bottom + Math.Max(18, Hint.ActualHeight) + 8);

    private void PlaceViewSwitch()
    {
        var screen = Stage.DoorBounds;
        if (screen.IsEmpty) return;
        // дверь у края, а рамка ушла от отступа (окно развернули, сменился размер): сразу вернуть её к краю — в том же проходе,
        // до показа кадра, без перескока; пока дверь едет к краю или обратно (щелчок), не вмешиваться
        if (_docked && !_sliding && Math.Abs(screen.Left - DockMargin * UiK) > 0.5)
        {
            Slide(DockedShift(), animate: false);
            return;
        }
        // дальше всё в пикселях слоя Ui
        double k = UiK;
        var door = new Rect(screen.X / k, screen.Y / k, screen.Width / k, screen.Height / k);
        // ширина — по центру под дверью, высота — слева от двери на середине её высоты
        WidthBar.Margin = new Thickness(door.Left + door.Width / 2 - WidthBar.Width / 2, door.Bottom + 34, 0, 0);
        HeightBar.Margin = new Thickness(door.Left - HeightGap - HeightBar.Width, door.Top + door.Height / 2 - HeightBar.ActualHeight / 2, 0, 0);
        // значки «180° / петли / открывание / обновить»: в центре — справа от двери; у левого края — слева, над высотой
        // (справа место под панель), верх — на уровне верха двери; едут вместе с дверью
        ViewSwitch.Margin = _docked
            ? new Thickness(HeightBar.Margin.Left + HeightBar.Width / 2 - ViewSwitch.ActualWidth / 2, door.Top, 0, 0)
            : new Thickness(door.Right + 70, door.Top, 0, 0);
        // невысокое окно: высота не наезжает на значки — встаёт под ними
        if (_docked && HeightBar.Margin.Top < door.Top + ViewSwitch.ActualHeight + 16)
            HeightBar.Margin = new Thickness(HeightBar.Margin.Left, door.Top + ViewSwitch.ActualHeight + 16, 0, 0);
        // панель настроек — справа от двери, стоящей у левого края, за правой стрелкой; пока дверь едет и растёт — не трогать:
        // отступ ставится сразу конечный (ToggleDock), иначе панель каждый кадр раскладывалась и перерисовывала свои 3D-картинки
        if (!_dockMoving) SettingsPanel.Margin = PanelMargin(door.Width);
        // стрелки — по бокам двери, на середине её высоты
        double middle = door.Top + door.Height / 2 - PrevButton.Height / 2;
        PrevButton.Margin = new Thickness(door.Left - ArrowGap - PrevButton.Width, middle, 0, 0);
        NextButton.Margin = new Thickness(door.Right + ArrowGap, middle, 0, 0);
    }

    // нет модели из SolidWorks — вместо двери индикатор загрузки (процедурную дверь не подставляем); есть — дверь и все кнопки
    private void ShowModelState()
    {
        // дверь — когда есть модель и сцена по ней уже построена; до того — кольцо загрузки
        bool has = (DataContext as ViewModels.MainViewModel)?.ExternalModel is not null && Stage.HasScene;
        var shown = has ? Visibility.Visible : Visibility.Hidden;
        Stage.Visibility = ViewSwitch.Visibility = WidthBar.Visibility = HeightBar.Visibility = Hint.Visibility = shown;
        Loading.Visibility = has ? Visibility.Hidden : Visibility.Visible;
        if (has) _loadingTimer.Stop();
        else _loadingTimer.Start();
        // дверь появилась — видно всё, пока мышь не сдвинули; нет двери — всё спрятано
        if (has && GetCursorPos(out var cursor)) _introCursor = cursor;
        ShowControls(has && IsVisible);
    }

    // другой тип стрелкой: «>» — дверь заходит справа, «<» — слева
    private void OnTypeStepped(int direction)
    {
        if (IsVisible) PlayIntro(direction > 0 ? 40 : -40);
    }

    // цвет стойки: щелчок — в модель (RAL — стойки, нержавейка — порог вкл./выкл.); свой выбор списка не меняется,
    // отметки (до двух) — по модели
    private void OnPostColorPick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DataContext is not ViewModels.MainViewModel vm ||
            ItemsControl.ContainerFromElement(PostColors, (DependencyObject)e.OriginalSource) is not ListBoxItem { DataContext: ViewModels.PowderSwatch swatch }) return;
        e.Handled = true;
        vm.PickFrameSwatch(swatch);
        SyncPostColors();
    }

    private void OnPostColorsLoaded(object sender, RoutedEventArgs e) => SyncPostColors();

    private void SyncPostColors()
    {
        if (DataContext is not ViewModels.MainViewModel vm) return;
        PostColors.SelectedItems.Clear();
        foreach (var s in vm.SelectedFrameSwatches) PostColors.SelectedItems.Add(s);
    }

    // картинки панели по новой модели (срезы, покраска — секунды) — после захода двери: построенные сразу, они замораживали
    // окно, пока дверь появляется
    private DispatcherTimer? _picturesLater;

    private void RefreshPicturesLater()
    {
        _picturesLater ??= new DispatcherTimer(TimeSpan.FromSeconds(1.6), DispatcherPriority.Background, async (_, _) =>
        {
            _picturesLater!.Stop();
            // срезы, покраска, оси деталей, сетки — считаются в фоне с прихода модели (StartWarm); окну остаётся собрать из памяти
            var warm = System.Diagnostics.Stopwatch.StartNew();
            try { await _warmCards; }
            catch (Exception ex) { Services.Journal.Append("Warn", "Картинки панели в фоне: " + ex.Message); }   // построятся в окне, как раньше
            if (warm.ElapsedMilliseconds > 300) Services.Journal.Append("Info", $"Карточки стоек и порогов досчитывались после захода ещё {warm.ElapsedMilliseconds} мс");
            // раздел «Конструкція» — один раз разложить заранее, пока панель скрыта (и свернуть обратно): при первом показе
            // его разметка и картинки порогов занимали окно секунды, и дверь не ехала к краю
            if (!_docked && !_buildWarm && BuildSection.Visibility != Visibility.Visible)
            {
                _buildWarm = true;
                _sillPicturesQueued = true;   // картинки порогов — первым шагом ниже, одной перестройкой
                BuildSection.Visibility = Visibility.Visible;
                UpdateLayout();
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    _sillPicturesQueued = false;
                    if (!_docked) BuildSection.Visibility = Visibility.Collapsed;
                });
            }
            // по шагам, между ними окно отвечает (одним куском — ~3 с без ответа, Windows подменяла окно «призраком»)
            // карточки — сразу (стойки первыми); крупно, петля и пластины — когда досчитается остальное
            var steps = new (string What, Action Do)[] { ("стойки", RefreshPostPicture), ("пороги", RefreshSillPictures),
                ("крупно", () => RefreshProfile()), ("детали", RefreshPartPictures) };
            var took = new List<string>();
            async void Next(int i)
            {
                if (i == steps.Length) { Services.Journal.Append("Info", "Картинки панели: " + string.Join(", ", took)); return; }
                if (i == 2) { try { await _warmRest; } catch (Exception) { } }   // не досчиталось в фоне — построится в окне, как раньше
                var clock = System.Diagnostics.Stopwatch.StartNew();
                steps[i].Do();
                took.Add($"{steps[i].What} {clock.ElapsedMilliseconds} мс");
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Next(i + 1));
            }
            Next(0);
        }, Dispatcher);
        _picturesLater.Stop();
        _picturesLater.Start();
    }

    // дверь на экране и новая не ожидается (заход по новой модели ещё впереди — картинки подождут его)
    private bool DoorShown => Stage.Visibility == Visibility.Visible && !_introPending;

    // всё тяжёлое для картинок панели — в фоновом потоке (низкий приоритет), по тем же сеткам, что возьмут картинки, с прихода
    // модели: сначала карточки (стойки, пороги) — они показываются, как только готовы; потом крупные виды, петля и пластины.
    // Одним куском, после захода двери, стойки появлялись через ~12 с (при занятом SolidWorks)
    private System.Threading.Tasks.Task _warmCards = System.Threading.Tasks.Task.CompletedTask, _warmRest = System.Threading.Tasks.Task.CompletedTask;

    private void StartWarm()
    {
        var cards = CardsWork();
        var rest = RestWork();
        _warmCards = System.Threading.Tasks.Task.Run(cards);   // карточки видны — обычный приоритет; остальное — низкий
        _warmRest = After(_warmCards, rest);
        var gate = _cardsGate;
        _warmCards.ContinueWith(_ => gate.TrySetResult());   // запись в SolidWorks (ждала с прихода модели) — теперь можно
    }

    // запись в SolidWorks после загрузки модели ждёт карточек стоек и порогов (ворота ставятся с приходом модели, снимаются,
    // когда карточки досчитаны; не дольше 15 с — MainViewModel)
    private System.Threading.Tasks.TaskCompletionSource _cardsGate = new();

    private void GateSyncUntilCards()
    {
        _cardsGate.TrySetResult();
        _cardsGate = new();
        (DataContext as ViewModels.MainViewModel)?.SyncAfter(_cardsGate.Task);
    }

    private static async System.Threading.Tasks.Task After(System.Threading.Tasks.Task first, Action then)
    {
        try { await first; } catch (Exception) { }   // карточки не досчитались — остальное всё равно считать
        await Services.LowPriority.Run(then);
    }

    // карточки: три стойки и три порога (данные — здесь, в окне; расчёт — в фоне)
    private Action CardsWork()
    {
        if (DataContext is not ViewModels.MainViewModel { ExternalModel: { } model } vm) return () => { };
        var posts = Posts(model);
        var sills = vm.SillShapes.Values.ToList();
        return () =>
        {
            // три стойки — параллельно (два ядра): петлевая и замковая — по ~0,3–0,7 с покраски граней
            System.Threading.Tasks.Parallel.ForEach(posts, post =>
                Controls.ProfileFocusView.Prepare(Rendering.ProfileSlice.CutOf(post.Meshes, Rendering.ProfileKind.Post, Rendering.ProfileSlice.CardLengthMm, post.Mirror)));
            foreach (var sill in sills)
                Controls.ProfileFocusView.Prepare(Rendering.ProfileSlice.CutOf(sill, Rendering.ProfileKind.Sill, Rendering.ProfileSlice.CardLengthMm));
        };
    }

    // остальное: крупные виды стоек и порогов (свой, короче, срез: иначе при открытии считался в окне), петля, пластины
    private Action RestWork()
    {
        if (DataContext is not ViewModels.MainViewModel { ExternalModel: { } model } vm) return () => { };
        var posts = Posts(model);
        var sills = vm.SillShapes.Values.ToList();
        var parts = vm.PartsModel is { } pm ? pm.Meshes : model.Meshes;
        var hinge = Rendering.PartMeshes.MaleHinge(parts);
        var female = Rendering.PartMeshes.FemaleHinge(parts);
        var plates = vm.Plates.Select(p => Rendering.PartMeshes.Plate(parts, p)).ToList();
        bool hingeUpright = HingePicture.Upright;
        var plateUpright = new[] { PlatePicture0, PlatePicture1, PlatePicture2 }.Select(x => x.Upright).ToList();
        return () =>
        {
            foreach (var post in posts)
                Controls.ProfileFocusView.Prepare(Rendering.ProfileSlice.CutOf(post.Meshes, Rendering.ProfileKind.Post, mirrorX: post.Mirror));
            foreach (var sill in sills) Controls.ProfileFocusView.Prepare(Rendering.ProfileSlice.CutOf(sill, Rendering.ProfileKind.Sill));
            Controls.PartView.Prepare(hinge, hingeUpright);
            Controls.PartView.Prepare(female, hingeUpright);
            if (hinge.Count > 0) Rendering.PartDimensions.HingeOverall(hinge);
            for (int i = 0; i < plates.Count && i < plateUpright.Count; i++)
            {
                Controls.PartView.Prepare(plates[i], plateUpright[i]);
                if (plates[i].Count > 0) Rendering.PartGeometry.AnalyzeOf(plates[i]);
            }
        };
    }

    private List<(List<Rendering.RawMesh> Meshes, bool Mirror)> Posts(Rendering.FittedModel model) =>
        new[] { Rendering.PostRole.Hinge, Rendering.PostRole.Top, Rendering.PostRole.Lock }
            .Select(r => Rendering.ProfileSlice.PostComponent(r, model.Meshes.Select(m => m.Name))).OfType<string>()
            .Select(c => (model.Meshes.Where(m => m.Name == c).ToList(), MirroredPost(model, c))).ToList();

    // сцена с дверью построена: кольцо загрузки — прочь, дверь заходит (имя модели сменилось раньше — заход ждал сцену)
    private bool _introPending;

    private void OnSceneReady(object? sender, EventArgs e)
    {
        // перестройка той же двери (цвет, размер) — ничего не трогать; новая модель или дверь ещё не показана — показать
        if (Stage.Visibility == Visibility.Visible && !_introPending) return;
        _introPending = false;
        ShowModelState();
        if (Stage.Visibility != Visibility.Visible || !IsVisible) return;
        PlayIntro();
        StartWarm();              // дверь построена — теперь карточки (в фоне, пока она заходит)
        RefreshPicturesLater();   // отсчёт — от начала захода (1,3 с): картинки, построенные раньше, съедали заход
    }

    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "") RefreshSillPictures();
        if (e.PropertyName == "SillShapes" && DoorShown) { StartWarm(); RefreshPicturesLater(); }   // приходят из SolidWorks во время захода двери
        if (e.PropertyName == "MouldingShapes") RefreshMouldingPictures();
        if (e.PropertyName is "" or "Config") SyncPostColors();
        // картинки панели — после захода двери (OnSceneReady); дверь уже на экране (перекраска, размер) — сразу по таймеру
        // фоновый расчёт картинок — когда дверь уже на экране (сначала её покраска), а новая дверь — с OnSceneReady
        if (e.PropertyName == "ExternalModel")
        {
            if (!DoorShown) GateSyncUntilCards();   // новая дверь: запись в SolidWorks — после её карточек
            ShowModelState();
            if (DoorShown) { StartWarm(); RefreshPicturesLater(); }
        }
        else if (e.PropertyName == "")   // толщина или цвет — «s = …» и цвет профиля
        {
            RefreshPostPicture();
            if (_profile is not null) RefreshProfile();
        }
        if (e.PropertyName is "IsTypeLoading" or "" && sender is ViewModels.MainViewModel vm) SpinRefresh(vm.IsTypeLoading);
        if (e.PropertyName == "ExternalName") _introPending = true;   // заход — когда сцена новой модели построится
    }

    // значок «Обновить» вращается, пока дверь перечитывается из SolidWorks; потом доходит до целого оборота и стоит
    private bool _spinning;

    private void SpinRefresh(bool spin)
    {
        if (spin == _spinning || RefreshIcon.RenderTransform is not System.Windows.Media.RotateTransform turn) return;
        _spinning = spin;
        if (spin)
        {
            turn.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
            return;
        }
        double at = turn.Angle % 360;
        var finish = new DoubleAnimation(at, 360, TimeSpan.FromMilliseconds(Math.Max(120, (360 - at) / 360 * 1000)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        finish.Completed += (_, _) => turn.Angle = 0;
        turn.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, finish);
    }

    // ===== Профиль стойки или порога крупно (задержать мышь на картинке и щёлкнуть) =====

    // показанная деталь: вид профиля и компонент (его сетки в модели сцены); null — профиль закрыт
    private (Rendering.ProfileKind Kind, string Component)? _profile;

    // картинка, которая открывает деталь крупно: под мышью (или её предок) — и как её открыть
    private (FrameworkElement Picture, Action Open)? OpenablePicture(DependencyObject? source)
    {
        for (var d = source; d is not null; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            // пластина или петля «папа» — крупно, с размерами детали
            if (d is Controls.PartView { Tag: string tag } partView && DataContext is ViewModels.MainViewModel partVm)
            {
                if (tag == "hinge") return (partView, () => EnterPart(HingeEdit(partVm.HingeDims), partView));
                if (tag == "hinge.female") return (partView, () => EnterPart(FemaleHingeEdit(), partView));
                if (int.TryParse(tag, out int plate) && plate < partVm.Plates.Count) return (partView, () => EnterPart(PlateEdit(partVm.Plates[plate]), partView));
            }
            // деталь полотна по чертежу — крупно, с полями полок
            if (d is Controls.LeafPartView { Editable: false, Part: { } leafPart } leafView) return (leafView, () => EnterLeaf(leafPart.Key, leafView));
            if (ReferenceEquals(d, LeafSkinPicture)) return (LeafSkinPicture, () => EnterLeaf("skin", LeafSkinPicture));
            // стойка — срез по модели (компактный профиль), пороги — картинки
            Rendering.ProfileKind? pictured = d switch
            {
                Controls.ProfileFocusView { Compact: true } view when view.Tag is not Model.MouldingBase => view.Kind,   // планка и брус — только выбор
                Controls.IsoPartView iso => Rendering.ProfileSlice.KindOfPicture(iso.Part),
                _ => null,
            };
            if (d is FrameworkElement picture && pictured is { } kind)
                return (picture, () =>
                {
                    if (DataContext is not ViewModels.MainViewModel { ExternalModel: { } model }) return;
                    var names = model.Meshes.Select(m => m.Name);
                    // стойка в панели — своей ролью (петлевая, верхняя, замковая); порог — тот, что в модели
                    var component = picture.Tag is Rendering.PostRole role ? Rendering.ProfileSlice.PostComponent(role, names)
                        : Rendering.ProfileSlice.ComponentFor(kind, names);
                    if (component is not null) EnterProfile(kind, component, picture);
                });
        }
        return null;
    }

    // наведение: мышь задержалась на картинке — рука; ушла — снова стрелка, задержка заново
    private static readonly TimeSpan DwellTime = TimeSpan.FromMilliseconds(600);
    private readonly DispatcherTimer _dwell = new() { Interval = DwellTime };
    private FrameworkElement? _hovered, _armed;
    private object? _armedCursor;   // курсор картинки до руки (у карточки порога — своя стрелка)

    private void HoverPicture(DependencyObject? source)
    {
        var picture = !BigOpen ? OpenablePicture(source)?.Picture : null;
        if (ReferenceEquals(picture, _hovered)) return;
        DisarmPicture();
        _hovered = picture;
        _dwell.Stop();
        if (picture is not null) _dwell.Start();
    }

    private void ArmPicture()
    {
        _dwell.Stop();
        if (_hovered is not { IsMouseOver: true } picture) return;
        _armed = picture;
        _armedCursor = picture.ReadLocalValue(CursorProperty);
        picture.Cursor = System.Windows.Input.Cursors.Hand;
        System.Windows.Input.Mouse.UpdateCursor();
    }

    private void DisarmPicture()
    {
        if (_armed is not { } picture) return;
        if (_armedCursor is System.Windows.Input.Cursor was) picture.Cursor = was;
        else picture.ClearValue(CursorProperty);
        _armed = null;
        System.Windows.Input.Mouse.UpdateCursor();
    }

    // щелчок по картинке с рукой — деталь крупно; до руки щелчок — обычный (у порога — выбор порога).
    // Открывается после самого щелчка: щелчок по порогу сначала выбирает его, и крупно — уже выбранный
    private void OnPictureClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_armed is not { } armed || BigOpen ||
            OpenablePicture(e.OriginalSource as DependencyObject) is not { } hit || !ReferenceEquals(hit.Picture, armed)) return;
        DisarmPicture();
        _hovered = null;
        Dispatcher.BeginInvoke(hit.Open, DispatcherPriority.Input);
    }

    private void EnterProfile(Rendering.ProfileKind kind, string component, FrameworkElement? from = null)
    {
        if (DataContext is not ViewModels.MainViewModel vm || vm.ExternalModel is null) return;
        bool wasOpen = _profile is not null;
        _profile = (kind, component);
        _bigFrom = from;
        if (!RefreshProfile()) { _profile = null; return; }
        ResetViewMode(true);
        if (!wasOpen) HoldSync(vm);   // правки — в SolidWorks после выхода (Esc), а не после каждой
        BringToFront();
        if (SettingsPanel.IsKeyboardFocusWithin) System.Windows.Input.Keyboard.ClearFocus();   // рамка фокуса панели — не над деталью
        // сверху — имя открытой детали: стойка — по её детали в модели, порог — выбранной высоты
        ProfileName.Text = kind == Rendering.ProfileKind.Sill
            ? string.Format(Localization.Strings.Instance["fmt.sill"], vm.Config.FrameSpec.SillHeight)
            : Rendering.PartMeshes.Title(component);
        vm.FocusTitle = ProfileName.Text;
        ProfilePostTools.Visibility = kind == Rendering.ProfileKind.Post ? Visibility.Visible : Visibility.Collapsed;
        ProfileSillTools.Visibility = kind == Rendering.ProfileKind.Sill ? Visibility.Visible : Visibility.Collapsed;
        // дверь тает, кнопки и меню уходят; профиль вырастает из центра
        ShowControls(false);
        if (_docked) Appear(SettingsPanel, false, 0, 0, 0);
        Appear(Hint, false, 0, 0, 0);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        Stage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(600)) { EasingFunction = ease });   // совсем: иначе слева тёмное пятно двери
        ProfileLayer.Visibility = Visibility.Visible;
        CenterBigView();
        ProfileLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)));
        // вырастает из картинки в панели: из её места и размера — в центр, крупно
        ProfileLayer.UpdateLayout();
        double fromScale = 0.55;
        Vector fromShift = default;
        if (from is not null && from.IsVisible && ProfileFocus.ActualWidth > 0)
        {
            var box = from.TransformToVisual(ProfileLayer).TransformBounds(new Rect(0, 0, from.ActualWidth, from.ActualHeight));
            var center = ProfileFocus.TransformToVisual(ProfileLayer).Transform(new Point(ProfileFocus.ActualWidth / 2, ProfileFocus.ActualHeight / 2));
            fromScale = Math.Clamp(box.Width / ProfileFocus.ActualWidth, 0.2, 1);
            fromShift = new Point(box.X + box.Width / 2, box.Y + box.Height / 2) - center;
        }
        var growEase = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var grow = new System.Windows.Media.ScaleTransform();
        var move = new System.Windows.Media.TranslateTransform();
        ProfileFocus.RenderTransform = new System.Windows.Media.TransformGroup { Children = { grow, move } };
        var scale = new DoubleAnimation(fromScale, 1, TimeSpan.FromMilliseconds(700)) { EasingFunction = growEase };
        grow.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, scale);
        grow.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, scale);
        move.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(fromShift.X, 0, TimeSpan.FromMilliseconds(700)) { EasingFunction = growEase });
        move.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(fromShift.Y, 0, TimeSpan.FromMilliseconds(700)) { EasingFunction = growEase });
    }

    // петли справа — показывается правая стойка, зеркальная левой: срез отражается, профиль на экране тот же
    private static bool MirroredPost(Rendering.FittedModel model, string component)
    {
        var others = Rendering.ProfileSlice.OtherPost(component, model.Meshes.Select(m => m.Name)).ToHashSet();
        return Rendering.ProfileSlice.MirroredPost(model.Meshes.Where(m => m.Name == component).SelectMany(m => m.Triangles).ToList(),
            model.Meshes.Where(m => others.Contains(m.Name)).SelectMany(m => m.Triangles).ToList());
    }

    // срез — заново из текущей модели сцены (после правки размера SolidWorks перестраивает раму, сцена перечитывается)
    // стойка в панели «Конструкції» — тот же срез, что крупно, по текущей модели
    private void RefreshPostPicture()
    {
        if (DataContext is not ViewModels.MainViewModel { ExternalModel: { } model } vm) return;
        var pictures = new[] { PostPicture0, PostPicture1, PostPicture2 };
        var captions = new[] { PostCaption0, PostCaption1, PostCaption2 };
        var order = Rendering.ProfileSlice.PostOrder(vm.Config.Hinge);
        for (int i = 0; i < pictures.Length; i++)
        {
            var role = order[i];
            pictures[i].Tag = role;   // щелчок — эта стойка крупно (OpenablePicture)
            captions[i].Text = Localization.Strings.Instance[RoleKey(role)];
            if (Rendering.ProfileSlice.PostComponent(role, model.Meshes.Select(m => m.Name)) is not { } component) continue;
            var meshes = model.Meshes.Where(m => m.Name == component).ToList();
            var slice = Rendering.ProfileSlice.CutOf(meshes, Rendering.ProfileKind.Post, Rendering.ProfileSlice.CardLengthMm, MirroredPost(model, component));
            if (slice.Triangles.Count == 0) continue;
            pictures[i].Show(slice, meshes[0].Color, Rendering.ProfileKind.Post, vm.Config.FrameSpec.PostSheetMm, (_, _) => false);
        }
    }

    private static string RoleKey(Rendering.PostRole role) => role switch
    {
        Rendering.PostRole.Hinge => "post.hinge",
        Rendering.PostRole.Lock => "post.lock",
        _ => "post.top",
    };

    // пороги в панели — по модели (все высоты), как стойка: снаружи цвет порога, внутри металл; готовые рисунки — пока
    // сеток нет (нет SolidWorks)
    private void RefreshSillPictures()
    {
        if (DataContext is not ViewModels.MainViewModel { ExternalModel: { } model } vm || vm.SillShapes.Count == 0) return;
        var color = model.Meshes.FirstOrDefault(m => Rendering.ProfileSlice.PartOf(m.Name) is { Kind: Rendering.ProfileKind.Sill })?.Color;
        if (color is null) return;
        foreach (var view in Descendants<Controls.ProfileFocusView>(SillList))
        {
            if (view.Tag is not int height || !vm.SillShapes.TryGetValue(height, out var mesh) || view.DataContext is not ViewModels.SillCard card) continue;
            var slice = Rendering.ProfileSlice.CutOf(mesh, Rendering.ProfileKind.Sill, Rendering.ProfileSlice.CardLengthMm);
            if (slice.Triangles.Count == 0) continue;
            // цвет — по краске этого порога (краска 0 — металл), а не выбранного
            var own = Rendering.ConstructionLook.ColorOf("Поріг", vm.Config.FrameSpec with { SillHeight = height }) ?? color.Value;
            view.Show(slice, own, Rendering.ProfileKind.Sill, card.SheetMm, (_, _) => false);
            view.Visibility = Visibility.Visible;
            if (System.Windows.Media.VisualTreeHelper.GetParent(view) is Panel host)
                foreach (var iso in host.Children.OfType<Controls.IsoPartView>()) iso.Visibility = Visibility.Collapsed;
        }
    }

    // карточки порогов появляются, когда панель открыта: сетки могли прийти раньше — рисуем при появлении
    // три карточки порогов загружаются разом — одна перестройка на всех (было по одной на каждую: втрое дольше)
    private bool _sillPicturesQueued;

    private void OnSillPictureLoaded(object sender, RoutedEventArgs e)
    {
        if (_sillPicturesQueued) return;
        _sillPicturesQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _sillPicturesQueued = false; RefreshSillPictures(); });
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T hit) yield return hit;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private bool RefreshProfile()
    {
        if (_profile is not { } shown || DataContext is not ViewModels.MainViewModel vm || vm.ExternalModel is not { } model) return false;
        var meshes = model.Meshes.Where(m => m.Name == shown.Component).ToList();
        if (meshes.Count == 0)   // деталь сменилась (порог другой высоты) — та же роль по имени
            meshes = model.Meshes.Where(m => Rendering.ProfileSlice.PartOf(m.Name) is { } p && p.Kind == shown.Kind && p.Component == m.Name).Take(1).ToList();
        if (meshes.Count == 0) return false;
        _profile = (shown.Kind, meshes[0].Name);
        var spec = vm.Config.FrameSpec;
        bool sill = shown.Kind == Rendering.ProfileKind.Sill;
        // порог — по сетке выбранной высоты (как его карточка), а не по тому, что сейчас в сцене: в крупном виде запись в
        // SolidWorks ждёт выхода, сцена переключается на выбранный порог только после — поля 43 / 33 не правились
        var sillShape = sill ? vm.SillShapes.GetValueOrDefault(spec.SillHeight) : null;
        bool ownSill = sillShape is not null;
        var slice = sillShape is not null ? Rendering.ProfileSlice.CutOf(sillShape, Rendering.ProfileKind.Sill)
            : Rendering.ProfileSlice.CutOf(meshes, shown.Kind, mirrorX: shown.Kind == Rendering.ProfileKind.Post && MirroredPost(model, meshes[0].Name));
        if (slice.Triangles.Count == 0) return false;
        var color = ownSill ? Rendering.ConstructionLook.ColorOf("Поріг", spec) ?? meshes[0].Color : meshes[0].Color;
        // у каждой стойки и порога свои размеры: в полях и в правке — эта деталь (стойка — по роли, порог — выбранной высоты)
        var part = ProfilePartOf(model, shown.Kind, meshes[0].Name, spec.SillHeight);
        ProfileFocus.Show(slice, color, shown.Kind, sill ? spec.SillFinishedMm(spec.SillHeight) : spec.PostFinishedMm,
            (index, count) => part is { } p && Model.ProfileFlanges.Editable(p, index, count) && vm.FlangesRead(p) &&
                              (!sill || ownSill || vm.SceneShowsSelectedSill),
            // в полях — готовые размеры с краской (размеры SolidWorks по металлу + краска), а не длины полок по картинке
            (index, count) => part is { } p ? Model.ProfileFlanges.Shown(spec, p, index, count) : null,
            sill ? spec.SillPaintMm(spec.SillHeight) : spec.PostPaintMm);
        return true;
    }

    // деталь профиля в крупном виде: стойка — по роли (петлевая / верхняя / замковая, левая — зеркало правой и правится
    // вместе с ней), порог — выбранной высоты
    private static Model.ProfilePart? ProfilePartOf(Rendering.FittedModel model, Rendering.ProfileKind kind, string component, int sillHeight)
    {
        if (kind == Rendering.ProfileKind.Sill) return Model.ProfileFlanges.SillPart(sillHeight);
        var names = model.Meshes.Select(m => m.Name).ToList();
        foreach (var (role, part) in new[] { (Rendering.PostRole.Hinge, Model.ProfilePart.HingePost), (Rendering.PostRole.Top, Model.ProfilePart.TopPost),
                                             (Rendering.PostRole.Lock, Model.ProfilePart.LockPost) })
            if (Rendering.ProfileSlice.PostComponent(role, names) == component) return part;
        return null;
    }

    private void ExitProfile()
    {
        if (DataContext is ViewModels.MainViewModel focusVm) focusVm.FocusTitle = null;   // сверху — снова название двери
        if (_profile is null) return;
        ShrinkBack();
        _profile = null;
        ReleaseSyncLater();
        System.Windows.Input.Keyboard.ClearFocus();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) => { if (_profile is null) ProfileLayer.Visibility = Visibility.Collapsed; };
        ProfileLayer.BeginAnimation(OpacityProperty, fade);
        BackFromFocus();
    }

    // Выход из крупного вида (Esc): сначала окно — дверь, кнопки и панель возвращаются, — потом запись в SolidWorks (перестройка
    // и сохранение там — секунды и весь процессор): отправка — через 1,2 с, когда выход доиграл. Снова открыли крупный вид
    // за это время — правки копятся дальше.
    private DispatcherTimer? _releaseLater;
    private readonly Controls.FrameLog _exitFrames = new();

    // крупный вид открыт — окно приложения активно и фокус клавиатуры — на крупном виде: клавиши (Esc) — ему, а не SolidWorks
    // (забирал активность при записи) и не панели позади
    private void BringToFront()
    {
        if (Window.GetWindow(this) is { IsActive: false } window) window.Activate();
        FocusBigView();
    }

    // фокус — крупному виду (после того как он стал видимым); в поле размера идёт ввод — не трогать
    private void FocusBigView() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        var layer = _profile is not null ? ProfileLayer : _part is not null ? PlateLayer : _leaf is not null ? LeafLayer : null;
        if (layer is null || layer.IsKeyboardFocusWithin) return;
        layer.Focus();
    });

    private void HoldSync(ViewModels.MainViewModel vm)
    {
        if (_releaseLater is { IsEnabled: true }) { _releaseLater.Stop(); return; }   // ещё держим с прошлого крупного вида
        vm.HoldLiveSync();
    }

    private void ReleaseSyncLater()
    {
        _releaseLater ??= new DispatcherTimer(TimeSpan.FromSeconds(1.2), DispatcherPriority.Background, (_, _) =>
        {
            _releaseLater!.Stop();
            (DataContext as ViewModels.MainViewModel)?.ReleaseLiveSync();
        }, Dispatcher);
        _releaseLater.Stop();
        _releaseLater.Start();
    }

    // дверь, кнопки и панель — обратно; панель — одной картинкой (её 3D-картинки не перерисовываются каждый кадр)
    private void BackFromFocus()
    {
        _exitFrames.Start("Выход из крупного вида");
        var back = new DoubleAnimation(1, TimeSpan.FromMilliseconds(500)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        back.Completed += (_, _) => _exitFrames.Stop();
        Stage.BeginAnimation(OpacityProperty, back);
        ShowControls(true);
        if (_docked)
        {
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
            SettingsPanel.CacheMode = new System.Windows.Media.BitmapCache(UiK * Math.Max(dpi.DpiScaleX, dpi.DpiScaleY));
            Appear(SettingsPanel, true, 0, 0, 0);
            var uncache = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, (t, _) =>
            {
                ((DispatcherTimer)t!).Stop();
                if (SettingsPanel.OpacityMask is null) SettingsPanel.CacheMode = null;   // проявление сверху вниз — снимет само
            }, Dispatcher);
            uncache.Start();
        }
        Appear(Hint, true, 0, 0, 0);
    }

    // ===== Петля «папа» и пластины в «Рамі»: детали по модели сцены =====

    private Rendering.FittedModel? _partsShown;   // модель, по которой нарисованы картинки деталей

    private void RefreshPartPictures()
    {
        if (DataContext is not ViewModels.MainViewModel { PartsModel: { } model } vm || ReferenceEquals(model, _partsShown)) return;
        _partsShown = model;
        // в панели — деталь и её габарит (как у стойки); размеры — крупно
        var hinge = Rendering.PartMeshes.MaleHinge(model.Meshes);
        HingePicture.Show(hinge);
        HingePicture.ShowDims(Rendering.PartDimensions.HingeOverall(hinge));
        var female = Rendering.PartMeshes.FemaleHinge(model.Meshes);
        LeafHingePicture.Show(female);
        LeafHingePicture.ShowDims(Rendering.PartDimensions.HingeOverall(female, female: true));
        // полотно — деталь из SolidWorks, схемой, как в чертеже
        ShowLeafScheme(LeafSkinPicture, vm, model);
        var pictures = new[] { PlatePicture0, PlatePicture1, PlatePicture2 };
        for (int i = 0; i < pictures.Length && i < vm.Plates.Count; i++)
        {
            var plate = Rendering.PartMeshes.Plate(model.Meshes, vm.Plates[i]);
            pictures[i].Show(plate);
            pictures[i].ShowDims(plate.Count == 0 ? [] : Rendering.PartDimensions.PlateOverall(Rendering.PartGeometry.AnalyzeOf(plate)));
        }
        if (_part is { } shown)   // SolidWorks перестроил деталь после правки — крупно тоже новая, размеры — из модели
        {
            _partMeshes = shown.Meshes(model);
            PartFocus.Show(_partMeshes);
            _ = ReadPartFields(vm, shown);
        }
    }

    // ===== Деталь крупно (пластина или петля «папа»: задержать мышь на картинке в «Рамі» и щёлкнуть) =====

    /// <summary>Что открыто крупно: имя, размеры детали, файл с толщиной листа, стоя ли, сетки по модели, раскладка размеров.</summary>
    private sealed record PartEdit(string Name, IReadOnlyList<Model.PartDim> Dims, string? SheetFile, bool Upright,
        Func<Rendering.FittedModel, IReadOnlyList<Rendering.RawMesh>> Meshes,
        Func<IReadOnlyList<Rendering.RawMesh>, IReadOnlyList<double>, IReadOnlyList<Rendering.PartDimLine>> Layout);

    private static PartEdit PlateEdit(Model.PlatePart p) => new(
        string.Format(Localization.Strings.Instance["plate.name"], p.Title), p.Dims, p.SheetMetal ? p.File : null, false,
        m => Rendering.PartMeshes.Plate(m.Meshes, p),
        (meshes, values) => meshes.Count == 0 ? [] : Rendering.PartDimensions.Plate(Rendering.PartGeometry.AnalyzeOf(meshes), p.Dims, values));

    private static PartEdit HingeEdit(IReadOnlyList<Model.PartDim> dims) => new(
        Localization.Strings.Instance["hinge.name"], dims, null, true,
        m => Rendering.PartMeshes.MaleHinge(m.Meshes),
        (meshes, values) => Rendering.PartDimensions.Hinge(meshes, dims, values));

    // петля «мама»: крупно — деталь и её габарит (размеров SolidWorks у неё в программе пока нет)
    private static PartEdit FemaleHingeEdit() => new(
        Localization.Strings.Instance["hinge.female.name"], [], null, true,
        m => Rendering.PartMeshes.FemaleHinge(m.Meshes),
        (meshes, _) => Rendering.PartDimensions.HingeOverall(meshes, female: true));

    private PartEdit? _part;
    private IReadOnlyList<Rendering.RawMesh> _partMeshes = [];
    private readonly List<(TextBox Box, int Dim)> _partFields = [];   // список справа: размеры не на картинке; Dim −1 — толщина листа

    private void EnterPart(PartEdit edit, FrameworkElement? from = null)
    {
        if (DataContext is not ViewModels.MainViewModel { PartsModel: { } model } vm) return;
        if (_part is null) HoldSync(vm);   // правки — в SolidWorks после выхода (Esc), а не после каждой
        BringToFront();
        if (SettingsPanel.IsKeyboardFocusWithin) System.Windows.Input.Keyboard.ClearFocus();   // рамка фокуса панели — не над деталью
        _part = edit;
        _bigFrom = from;
        ResetViewMode(edit.SheetFile is not null);   // петля — не лист: без «2D»
        PlateName.Text = edit.Name;
        vm.FocusTitle = edit.Name;
        PartFocus.Upright = edit.Upright;
        _partMeshes = edit.Meshes(model);
        PartFocus.Show(_partMeshes);
        PartFocus.ShowDims([]);
        PlateFields.Children.Clear();
        PlateSheet.Children.Clear();
        _partFields.Clear();
        PlateNote.Text = "";
        _ = ReadPartFields(vm, edit);
        // дверь тает, кнопки и меню уходят — как у профиля крупно
        ShowControls(false);
        if (_docked) Appear(SettingsPanel, false, 0, 0, 0);
        Appear(Hint, false, 0, 0, 0);
        Stage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(600)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        PlateLayer.Visibility = Visibility.Visible;
        CenterBigView();
        PlateLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)));
        GrowFrom(PartFocus, PlateLayer, from);   // как полотно и стойка: вырастает из картинки
    }

    private void ExitPart()
    {
        if (DataContext is ViewModels.MainViewModel focusVm) focusVm.FocusTitle = null;   // сверху — снова название двери
        if (_part is null) return;
        ShrinkBack();
        _part = null;
        ReleaseSyncLater();
        System.Windows.Input.Keyboard.ClearFocus();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) => { if (_part is null) PlateLayer.Visibility = Visibility.Collapsed; };
        PlateLayer.BeginAnimation(OpacityProperty, fade);
        BackFromFocus();
    }

    // ===== Вкладки «Метал / МДФ / Фурнітура» и «Рама / Полотно»: плавный переход (пользователь, 12.11.2026: «между Рама и
    // Полотно нет плавного перехода») — новая страница сначала строится невидимой (у «Полотна» — 3D), потом опускается сверху
    // вниз и проявляется =====

    private int _catIndex, _tabIndex;

    private void OnPageTabChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;   // первая отметка — при загрузке разметки
        int cat = sender == CatMetal ? 0 : sender == CatMdf ? 1 : sender == CatHardware ? 2 : -1;
        int tab = sender == TabFrame ? 0 : sender == TabLeaf ? 1 : -1;
        FrameworkElement[] pages;
        double dir;
        if (cat >= 0) { pages = cat == 0 ? [MetalTabs, MetalPage, TabFrame.IsChecked == true ? FramePage : LeafPage] : cat == 1 ? [MdfPage] : [HardwarePage]; dir = cat >= _catIndex ? 1 : -1; _catIndex = cat; }
        else if (tab >= 0) { pages = [tab == 0 ? FramePage : LeafPage]; dir = tab >= _tabIndex ? 1 : -1; _tabIndex = tab; }
        else return;
        foreach (var page in pages)
        {
            page.BeginAnimation(OpacityProperty, null);
            page.Opacity = 0;
            var move = new System.Windows.Media.TranslateTransform(0, -36);   // сверху вниз (пользователь: «надо сверху вниз»)
            page.RenderTransform = move;
        }
        // после разметки и первой отрисовки страницы — иначе переход проходит, пока она строится, и выглядит скачком
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var span = TimeSpan.FromMilliseconds(420);
            foreach (var page in pages)
            {
                page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, span) { EasingFunction = ease });
                if (page.RenderTransform is System.Windows.Media.TranslateTransform move)
                    move.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(-36, 0, span) { EasingFunction = ease });
            }
        });
    }

    private FrameworkElement? _bigFrom;   // картинка в панели, из которой открыта деталь крупно

    // выход из крупного вида: деталь (или развёртка) уменьшается обратно в свою картинку, пока слой гаснет
    private void ShrinkBack()
    {
        if (OpenViews() is not { } v || v.Mode.Parent is not FrameworkElement layer) return;
        var target = v.Mode.Flat ? (FrameworkElement)v.Flat : v.Solid;
        if (target.ActualWidth <= 0 || target.ActualHeight <= 0) return;
        double toScale = 0.85;
        Vector toShift = default;
        if (_bigFrom is { IsVisible: true } from)
        {
            var box = from.TransformToVisual(layer).TransformBounds(new Rect(0, 0, from.ActualWidth, from.ActualHeight));
            var center = target.TransformToVisual(layer).Transform(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
            // центр — без текущего сдвига: TransformToVisual учитывает RenderTransform
            if (target.RenderTransform is System.Windows.Media.TransformGroup g && g.Children.OfType<System.Windows.Media.TranslateTransform>().FirstOrDefault() is { } t)
                center -= new Vector(t.X, t.Y);
            toScale = Math.Clamp(Math.Min(box.Width / target.ActualWidth, box.Height / target.ActualHeight), 0.2, 1);
            toShift = new Point(box.X + box.Width / 2, box.Y + box.Height / 2) - center;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var grow = new System.Windows.Media.ScaleTransform();
        var move = new System.Windows.Media.TranslateTransform();
        target.RenderTransformOrigin = new Point(0.5, 0.5);
        target.RenderTransform = new System.Windows.Media.TransformGroup { Children = { grow, move } };
        var span = TimeSpan.FromMilliseconds(300);
        var scale = new DoubleAnimation(1, toScale, span) { EasingFunction = ease };
        grow.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, scale);
        grow.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, scale);
        move.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(0, toShift.X, span) { EasingFunction = ease });
        move.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(0, toShift.Y, span) { EasingFunction = ease });
    }

    // плавно погасить и убрать (если за это время не переключили обратно)
    private static void FadeOut(FrameworkElement e, Func<bool> stillWanted)
    {
        if (e.Visibility != Visibility.Visible) return;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) =>
        {
            if (!stillWanted()) return;
            e.Visibility = Visibility.Collapsed;
            e.BeginAnimation(OpacityProperty, null);
            e.Opacity = 1;
        };
        e.BeginAnimation(OpacityProperty, fade);
    }

    // деталь крупно вырастает из картинки в панели: из её места и размера — на своё место (0,7 с, плавно)
    private static void GrowFrom(FrameworkElement target, FrameworkElement layer, FrameworkElement? from)
    {
        layer.UpdateLayout();
        double fromScale = 0.55;
        Vector fromShift = default;
        if (from is not null && from.IsVisible && target.ActualWidth > 0 && target.ActualHeight > 0)
        {
            var box = from.TransformToVisual(layer).TransformBounds(new Rect(0, 0, from.ActualWidth, from.ActualHeight));
            var center = target.TransformToVisual(layer).Transform(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
            fromScale = Math.Clamp(Math.Min(box.Width / target.ActualWidth, box.Height / target.ActualHeight), 0.2, 1);
            fromShift = new Point(box.X + box.Width / 2, box.Y + box.Height / 2) - center;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var grow = new System.Windows.Media.ScaleTransform();
        var move = new System.Windows.Media.TranslateTransform();
        target.RenderTransformOrigin = new Point(0.5, 0.5);
        target.RenderTransform = new System.Windows.Media.TransformGroup { Children = { grow, move } };
        var scale = new DoubleAnimation(fromScale, 1, TimeSpan.FromMilliseconds(700)) { EasingFunction = ease };
        grow.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, scale);
        grow.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, scale);
        move.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(fromShift.X, 0, TimeSpan.FromMilliseconds(700)) { EasingFunction = ease });
        move.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(fromShift.Y, 0, TimeSpan.FromMilliseconds(700)) { EasingFunction = ease });
    }

    // ===== 3D ⇄ 2D: развёртка листовой детали в крупном виде (значок справа; пользователь, 12.11.2026) =====

    private int _flatShown;   // номер переключения: развёртка, что пришла для прежнего показа, не рисуется

    private (FrameworkElement Solid, Controls.FlatPatternView Flat, Controls.ViewModeToggle Mode)? OpenViews() =>
        _profile is not null ? (ProfileFocus, ProfileFlat, ProfileMode)
        : _part is not null ? (PartFocus, PlateFlat, PlateMode)
        : _leaf is not null ? (_leaf == "skin" ? LeafSkinFocus : LeafFocus, LeafFlat, LeafMode)
        : null;

    // деталь (3D и развёртка) — ровно посередине между значком 3D/2D слева и панелью толщины металла справа (пользователь,
    // 12.11.2026); окно поменяло размер — заново
    private void CenterBigView()
    {
        if (OpenViews() is not { } v || v.Mode.Parent is not FrameworkElement layer) return;
        FrameworkElement panel = _profile is not null
            ? (ProfileSillTools.Visibility == Visibility.Visible ? ProfileSillTools : ProfilePostTools)
            : _part is not null ? PlatePanel : LeafPanel;
        layer.UpdateLayout();
        double w = layer.ActualWidth;
        if (w <= 0 || panel.ActualWidth <= 0) return;
        double left = v.Mode.Margin.Left + v.Mode.Width;                    // правый край значка
        double right = panel.TranslatePoint(new Point(0, 0), layer).X;      // левый край «Метал»
        if (right <= left) return;
        double c = (left + right) / 2;
        var views = _leaf is not null ? new FrameworkElement[] { LeafFocus, LeafSkinFocus, LeafFlat } : [v.Solid, v.Flat];
        foreach (var e in views)
        {
            var m = e.Margin;
            if (e.HorizontalAlignment == HorizontalAlignment.Stretch)
            {
                double half = (right - left) / 2 - 16;   // во всё место между ними, с полем
                e.Margin = new Thickness(c - half, m.Top, w - c - half, m.Bottom);
            }
            else   // своя ширина — середина на c
                e.Margin = c >= w / 2 ? new Thickness(2 * c - w, m.Top, 0, m.Bottom) : new Thickness(0, m.Top, w - 2 * c, m.Bottom);
        }
    }

    private void OnBigLayerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (BigOpen) CenterBigView();
    }

    // открыта деталь — снова 3D; значок — только у листовых деталей
    private void ResetViewMode(bool sheetMetal)
    {
        _flatShown++;
        foreach (var (solid, flat, mode) in new (FrameworkElement, Controls.FlatPatternView, Controls.ViewModeToggle)[]
                     { (ProfileFocus, ProfileFlat, ProfileMode), (PartFocus, PlateFlat, PlateMode), (LeafFocus, LeafFlat, LeafMode) })
        {
            mode.Reset();
            mode.Visibility = sheetMetal ? Visibility.Visible : Visibility.Collapsed;
            flat.Visibility = Visibility.Collapsed;
            flat.Pattern = null;
            if (solid != LeafFocus) solid.Visibility = Visibility.Visible;   // у полотна — RefreshLeaf (обшивка или профиль)
            solid.BeginAnimation(OpacityProperty, null);
            solid.Opacity = 1;
        }
        LeafSkinFocus.BeginAnimation(OpacityProperty, null);
        LeafSkinFocus.Opacity = 1;
    }

    private async void OnViewModeToggled(object? sender, EventArgs e)
    {
        if (OpenViews() is not { } v || DataContext is not ViewModels.MainViewModel vm) return;
        int shown = ++_flatShown;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (!v.Mode.Flat)
        {
            // назад в 3D: развёртка гаснет, деталь проявляется
            FadeOut(v.Flat, () => shown == _flatShown);
            v.Solid.Visibility = Visibility.Visible;
            v.Solid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
            return;
        }
        if (v.Solid.IsKeyboardFocusWithin) v.Mode.Focus();   // поле размера на детали — завершить ввод; Esc — по-прежнему выход
        // развёртка — на месте детали и того же размера; деталь прячется, развёртка вырастает
        // стойка, порог и детали полотна — длинные полосы: лёжа; обшивка — стоя, как полотно; пластина — как в детали
        v.Flat.Layout = _profile is not null || (_leaf is { } strip && strip != "skin") ? Controls.FlatLayout.Lying
            : _leaf is not null ? Controls.FlatLayout.Lying : Controls.FlatLayout.AsRead;   // обшивка — тоже лёжа (пользователь)
        v.Flat.Width = v.Solid.Width;
        v.Flat.Height = v.Solid.Height;
        v.Flat.Margin = v.Solid.Margin;   // деталь уже посередине между значком и панелью (CenterBigView)
        v.Flat.HorizontalAlignment = v.Solid.HorizontalAlignment;
        v.Flat.VerticalAlignment = v.Solid.VerticalAlignment;
        FadeOut(v.Solid, () => shown == _flatShown);
        v.Flat.Visibility = Visibility.Visible;
        var grow = new System.Windows.Media.ScaleTransform();
        v.Flat.RenderTransformOrigin = new Point(0.5, 0.5);
        v.Flat.RenderTransform = grow;
        var scale = new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease };
        grow.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, scale);
        grow.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, scale);
        v.Flat.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
        var strings = Localization.Strings.Instance;
        // деталь полотна, которой нет в SolidWorks, — развёртка по чертежу (сразу)
        if (_leaf is { } key && key != "skin")
        {
            v.Flat.Pattern = vm.LeafPartOf(key) is { } part ? DrawnFlat(part) : null;
            v.Flat.Message = v.Flat.Pattern is null ? strings["flat.none"] : "";
            return;
        }
        if (FlatSourceOfOpen(vm) is not { } source) { v.Flat.Pattern = null; v.Flat.Message = strings["flat.none"]; return; }
        v.Flat.Pattern = null;
        v.Flat.Message = strings["flat.reading"];
        var pattern = await vm.ReadFlatPatternAsync(source.File, source.Configuration);
        if (shown != _flatShown || !v.Mode.Flat) return;   // переключили обратно или открыли другую деталь
        v.Flat.Pattern = pattern;
        v.Flat.Message = pattern is null ? strings["flat.none"] : "";
    }

    // какая деталь SolidWorks открыта крупно: стойка — её файл (левая — зеркало правой), порог — конфигурация выбранной
    // высоты, пластина — её файл, обшивка — деталь полотна
    private (string File, string? Configuration)? FlatSourceOfOpen(ViewModels.MainViewModel vm)
    {
        if (_profile is { } shown && vm.ExternalModel is { } model)
        {
            int height = vm.Config.FrameSpec.SillHeight;
            if (ProfilePartOf(model, shown.Kind, shown.Component, height) is not { } p) return null;
            return (Model.ProfileFlanges.FileOf(p), Model.ProfileFlanges.IsSill(p) ? Model.ProfileFlanges.SillConfiguration(height) : null);
        }
        if (_part is { SheetFile: { } file }) return (file, null);
        if (_leaf == "skin") return (Model.ConstructionPlan.LeafPart, null);
        return null;
    }

    private static Rendering.FlatPattern DrawnFlat(Model.LeafPart part) =>
        Rendering.FlatPattern.Blank(part.LengthMm, part.WidthMm, part.Profile.Select(x => x.LengthMm).ToList());

    private static string FormatMm(double mm) => mm.ToString("0.##", Localization.Strings.Instance.Culture);

    // ===== Деталь полотна крупно: профиль по чертежу (полки — поля на рисунке), развёртка справа; обшивка — из SolidWorks =====

    private string? _leaf;

    private bool BigOpen => _profile is not null || _part is not null || _leaf is not null;

    private void EnterLeaf(string key, FrameworkElement? from = null)
    {
        if (DataContext is not ViewModels.MainViewModel vm || vm.LeafPartOf(key) is null) return;
        if (_leaf is null) HoldSync(vm);   // правки — в SolidWorks (свойство сборки) после выхода (Esc)
        BringToFront();
        if (SettingsPanel.IsKeyboardFocusWithin) System.Windows.Input.Keyboard.ClearFocus();
        _leaf = key;
        _bigFrom = from;
        ResetViewMode(true);
        RefreshLeaf();
        ShowControls(false);
        if (_docked) Appear(SettingsPanel, false, 0, 0, 0);
        Appear(Hint, false, 0, 0, 0);
        Stage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(600)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        LeafLayer.Visibility = Visibility.Visible;
        CenterBigView();
        LeafLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)));
        // плавный переход (пользователь, 12.11.2026): полотно вырастает из своей картинки во вкладке — как профиль стойки
        GrowFrom(key == "skin" ? LeafSkinFocus : LeafFocus, LeafLayer, from);
    }

    private void RefreshLeaf()
    {
        if (_leaf is not { } key || DataContext is not ViewModels.MainViewModel vm || vm.LeafPartOf(key) is not { } part) return;
        if (LeafFocus.IsEditing || LeafBlankFields.IsKeyboardFocusWithin) return;
        LeafName.Text = Localization.Strings.Instance[part.TitleKey];
        vm.FocusTitle = LeafName.Text;
        bool skin = key == "skin", flat = LeafMode.Flat;   // в «2D» деталь спрятана — на её месте развёртка
        LeafFocus.Visibility = skin || flat ? Visibility.Collapsed : Visibility.Visible;
        LeafSkinFocus.Visibility = skin && !flat ? Visibility.Visible : Visibility.Collapsed;
        if (flat && !skin) LeafFlat.Pattern = DrawnFlat(part);   // правка длины или ширины — развёртка заново
        if (skin && vm.PartsModel is { } model) ShowLeafScheme(LeafSkinFocus, vm, model);
        else LeafFocus.Part = part;
        LeafBlankFields.Children.Clear();
        LeafBlankTitle.Visibility = skin ? Visibility.Collapsed : Visibility.Visible;
        if (!skin)
        {
            AddLeafField(Localization.Strings.Instance["leaf.length"], "length", part.LengthMm, true);
            if (part.WidthText != "") AddLeafField(Localization.Strings.Instance["leaf.width"], "width", part.WidthMm, true);
        }
    }

    // строка развёртки: подпись, поле (обшивка — только показ: она в SolidWorks), «мм»; «45÷54» — подсказкой рядом
    private void AddLeafField(string label, string field, double mm, bool editable)
    {
        var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // развёртка — крупнее, чем поля пластин: главный размер детали полотна
        row.Children.Add(new TextBlock { Text = label, FontSize = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("H.Ink") });
        var box = new TextBox { Style = (Style)FindResource("H.PartField"), Text = FormatMm(mm), Tag = mm, IsReadOnly = !editable, FontSize = 20, MinWidth = 90 };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        var unit = new TextBlock { Text = "мм", FontSize = 15, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("H.Mute") };
        Grid.SetColumn(unit, 2);
        row.Children.Add(unit);
        if (editable)
        {
            void Commit()
            {
                if (box.Tag is not double was || _leaf is not { } key || DataContext is not ViewModels.MainViewModel vm) return;
                if (Controls.DimFields.Parse(box.Text) is not { } wanted) { box.Text = FormatMm(was); return; }
                if (Math.Abs(wanted - was) < 0.001) return;
                box.Tag = wanted;
                vm.EditLeafPart(key, field, was, wanted);
                Dispatcher.BeginInvoke(RefreshLeaf, DispatcherPriority.Background);
            }
            box.GotKeyboardFocus += (_, _) => box.CaretIndex = box.Text.Length;
            box.PreviewMouseLeftButtonDown += (_, e) => { if (!box.IsKeyboardFocusWithin) { box.Focus(); e.Handled = true; } };
            box.LostKeyboardFocus += (_, _) => Commit();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter) { Commit(); LeafLayer.Focus(); e.Handled = true; }
                else if (e.Key == System.Windows.Input.Key.Escape && box.Tag is double was) { box.Text = FormatMm(was); LeafLayer.Focus(); e.Handled = true; }
            };
        }
        LeafBlankFields.Children.Add(row);
    }

    private void OnLeafFieldCommitted(string field, double shownMm, double wantedMm)
    {
        if (_leaf is not { } key || DataContext is not ViewModels.MainViewModel vm) return;
        vm.EditLeafPart(key, field, shownMm, wantedMm);
        Dispatcher.BeginInvoke(RefreshLeaf, DispatcherPriority.Background);
    }

    private static void ShowLeafScheme(Controls.LeafSchemeView view, ViewModels.MainViewModel vm, Rendering.FittedModel model)
    {
        var (w, h) = Model.LeafParts.Body(vm.Config.WidthMm, vm.Config.HeightMm, vm.Config.FrameSpec.SillHeight);
        view.Show(Rendering.PartMeshes.Leaf(model.Meshes), [],   // петли — не на полотне, отдельно (пользователь, 12.11.2026)
                  Rendering.PartMeshes.LeafHingePlates(model.Meshes), w, h);
    }

    private void ExitLeaf()
    {
        if (_leaf is null) return;
        ShrinkBack();
        _leaf = null;
        if (DataContext is ViewModels.MainViewModel vm) vm.FocusTitle = null;
        ReleaseSyncLater();
        System.Windows.Input.Keyboard.ClearFocus();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) => { if (_leaf is null) LeafLayer.Visibility = Visibility.Collapsed; };
        LeafLayer.BeginAnimation(OpacityProperty, fade);
        BackFromFocus();
    }

    // размеры детали — из SolidWorks: те, что нашлись на детали, — на картинке (поля на размерных линиях), остальные и
    // толщина листа — списком справа; в поле с курсором не трогаем текст
    private async System.Threading.Tasks.Task ReadPartFields(ViewModels.MainViewModel vm, PartEdit edit)
    {
        var (values, sheet) = await vm.ReadPartDimsAsync(edit.Dims, edit.SheetFile);
        if (!ReferenceEquals(_part, edit) || PartFocus.IsEditing || _partFields.Any(f => f.Box.IsKeyboardFocusWithin)) return;
        var lines = edit.Layout(_partMeshes, values);
        PartFocus.ShowDims(lines);
        PlateFields.Children.Clear();
        PlateSheet.Children.Clear();
        _partFields.Clear();
        var onPicture = lines.Select(l => l.Dim).ToHashSet();
        for (int i = 0; i < edit.Dims.Count; i++)
            if (!onPicture.Contains(i) && !double.IsNaN(values[i])) AddPartField(Localization.Strings.Instance[edit.Dims[i].Key], i, values[i]);
        if (sheet is { } mm) AddPartField(Localization.Strings.Instance["thick.metal"], -1, mm);   // на месте «Метал» у стоек
        bool any = values.Any(v => !double.IsNaN(v));
        PlateNote.Text = Localization.Strings.Instance[!any ? "plate.offline" : edit.Upright ? "hinge.shared" : "plate.shared"];
    }

    private void AddPartField(string label, int dim, double mm)
    {
        var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("H.Ink") });
        var box = new TextBox { Style = (Style)FindResource("H.PartField"), Text = FormatMm(mm), Tag = mm };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        var unit = new TextBlock { Text = "мм", FontSize = 13, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("H.Mute") };
        Grid.SetColumn(unit, 2);
        row.Children.Add(unit);
        // без выделения: курсор в конце числа; Enter — в модель, уход из поля — тоже
        box.GotKeyboardFocus += (_, _) => box.CaretIndex = box.Text.Length;
        box.PreviewMouseLeftButtonDown += (_, e) => { if (!box.IsKeyboardFocusWithin) { box.Focus(); e.Handled = true; } };
        box.LostKeyboardFocus += (_, _) => CommitPartField(box, dim);
        box.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            CommitPartField(box, dim);
            System.Windows.Input.Keyboard.ClearFocus();
            e.Handled = true;
        };
        _partFields.Add((box, dim));
        (dim < 0 ? PlateSheet : PlateFields).Children.Add(row);
    }

    private void CommitPartField(TextBox box, int dim)
    {
        if (box.Tag is not double was) return;
        if (Controls.DimFields.Parse(box.Text) is not { } mm) { box.Text = FormatMm(was); return; }
        if (Math.Abs(mm - was) < 0.001) return;
        box.Tag = mm;
        box.Text = FormatMm(mm);
        CommitPart(dim, mm);
    }

    // размер детали (на картинке или в списке): в спецификацию рамы и в SolidWorks; −1 — толщина листа
    private void CommitPart(int dim, double mm)
    {
        if (_part is not { } edit || DataContext is not ViewModels.MainViewModel vm) return;
        if (dim < 0) { if (edit.SheetFile is { } file) vm.SetPartSheet(file, mm); }
        else if (dim < edit.Dims.Count) vm.SetPartDimension(edit.Dims[dim], mm);
    }

    // Esc: введённое, но не подтверждённое Enter, не уходит в модель
    private void CancelPartEdit()
    {
        PartFocus.CancelEdit();
        foreach (var (box, _) in _partFields.Where(f => f.Box.IsKeyboardFocusWithin))
        {
            if (box.Tag is double was) box.Text = FormatMm(was);
            System.Windows.Input.Keyboard.ClearFocus();
        }
    }

    // щелчок по размеру полки в профиле крупно: в спецификацию рамы (глубина, ширина или своя кромка) и сразу в SolidWorks
    private void OnFlangeCommitted(int index, int count, double shownMm, double wantedMm)
    {
        if (DataContext is ViewModels.MainViewModel { ExternalModel: { } model } vm && _profile is { } shown &&
            ProfilePartOf(model, shown.Kind, shown.Component, vm.Config.FrameSpec.SillHeight) is { } part)
            vm.SetProfileFlange(part, index, count, shownMm, wantedMm);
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
