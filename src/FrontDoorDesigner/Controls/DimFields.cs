using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FrontDoorDesigner.Controls;

/// <summary>Поле размера прямо на рисунке (профиль и детали крупно): число с белой обводкой, без подложки, рамки,
/// выделения и черты — только курсор. Enter и уход из поля — правка, Esc — как было (значение — в Tag).</summary>
internal static class DimFields
{
    private static readonly Brush Caret = Frozen(Color.FromRgb(0x22, 0xC5, 0x5E));
    private static readonly Brush Ink = Frozen(Color.FromRgb(0x17, 0x1A, 0x20));

    /// <summary>Шаблон без эффектов стандартного (подсветка рамки при наведении): под числом — белая обводка того же текста.</summary>
    public static ControlTemplate Template { get; } = MakeTemplate();

    private static ControlTemplate MakeTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var grid = new FrameworkElementFactory(typeof(Grid));
        var halo = new FrameworkElementFactory(typeof(OutlineText));
        halo.SetBinding(OutlineText.TextProperty, new System.Windows.Data.Binding("Text") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        grid.AppendChild(halo);
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(ScrollViewer.FocusableProperty, false);
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        grid.AppendChild(host);
        border.AppendChild(grid);
        var template = new ControlTemplate(typeof(TextBox)) { VisualTree = border };
        template.Seal();
        return template;
    }

    public static TextBox Create(string name, double fontSize, Func<double, string> format, Action<TextBox> commit)
    {
        var box = new TextBox
        {
            FontSize = fontSize, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI"), TextAlignment = TextAlignment.Center,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), SelectionOpacity = 0,
            Foreground = Ink, Padding = new Thickness(4, 0, 4, 0), CaretBrush = Caret,
            ToolTip = Localization.Strings.Instance["profile.edit"], Template = Template,
            // общий стиль полей приложения (высота 42, число по центру) — не для подписи размера: строка поля = строка подписи
            Style = null, MinHeight = 0, VerticalContentAlignment = VerticalAlignment.Top,
        };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        // правка — только если число в поле поменяли руками: поле, в которое просто зашли и вышли (щелчок, Enter, уход
        // фокуса), ничего не пишет, даже если его значение под ним успело обновиться
        string typedFrom = "";
        void Commit()
        {
            if (box.Text.Trim() == typedFrom.Trim()) return;
            commit(box);
            typedFrom = box.Text;
        }
        box.GotKeyboardFocus += (_, _) => { typedFrom = box.Text; box.CaretIndex = box.Text.Length; };
        box.PreviewMouseLeftButtonDown += (_, e) => { if (!box.IsKeyboardFocusWithin) { box.Focus(); e.Handled = true; } };
        box.LostKeyboardFocus += (_, _) => Commit();
        // щелчок мышью в любом месте окна мимо поля — как Enter: значение записывается (пользователь: «и мышкой тоже
        // по кликнуть по окну значение записывалось»); окно следится, только пока в поле курсор
        MouseButtonEventHandler? outside = null;
        Window? window = null;
        box.GotKeyboardFocus += (_, _) =>
        {
            window = Window.GetWindow(box);
            if (window is null || outside is not null) return;
            outside = (_, e) => { if (!(e.OriginalSource is DependencyObject d && Within(d, box))) Leave(box); };
            window.PreviewMouseDown += outside;
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            if (window is not null && outside is not null) window.PreviewMouseDown -= outside;
            outside = null;
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); Leave(box); e.Handled = true; }
            else if (e.Key == Key.Escape && box.Tag is double was) { box.Text = format(was); Keyboard.ClearFocus(); e.Handled = true; }
        };
        return box;
    }

    // из поля — фокус крупному виду (ближайший фокусируемый предок: слой крупного вида), а не «никуда»: после Enter фокус
    // снимался совсем, и Esc больше не доходил до окна — крупный вид не закрывался
    private static void Leave(TextBox box)
    {
        for (var p = VisualTreeHelper.GetParent(box); p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is UIElement { Focusable: true, IsVisible: true } host && host.Focus()) return;
        Keyboard.ClearFocus();
    }

    private static bool Within(DependencyObject d, DependencyObject box)
    {
        for (DependencyObject? p = d; p is not null; p = p is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
            if (ReferenceEquals(p, box)) return true;
        return false;
    }

    /// <summary>Введённое число (запятая или точка); не число или не больше нуля — null.</summary>
    public static double? Parse(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double mm) && mm > 0
            ? mm : null;

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}
