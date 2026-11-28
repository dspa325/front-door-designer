using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace FrontDoorDesigner.Controls;

/// <summary>Изометрия отрезка детали со срезом (картинка из модели, Assets/Construction/{Part}-{ColorKey}.png) и
/// размеры поверх: выносные линии, размерная линия со стрелками, подпись вдоль линии, выноска «s = …» к срезу.
/// Точки размеров — из dims.json, в координатах картинки 560×420.</summary>
public sealed class IsoPartView : UserControl
{
    public static readonly DependencyProperty PartProperty = DependencyProperty.Register(
        nameof(Part), typeof(string), typeof(IsoPartView), new PropertyMetadata("", (d, _) => ((IsoPartView)d).Render()));

    public static readonly DependencyProperty ColorKeyProperty = DependencyProperty.Register(
        nameof(ColorKey), typeof(string), typeof(IsoPartView), new PropertyMetadata("7016", (d, _) => ((IsoPartView)d).Render()));

    public static readonly DependencyProperty SheetProperty = DependencyProperty.Register(
        nameof(Sheet), typeof(string), typeof(IsoPartView), new PropertyMetadata("", (d, _) => ((IsoPartView)d).Render()));

    /// <summary>Масштаб подписей и стрелок: картинка ужимается в окно, поэтому в маленьком окне подписи крупнее.</summary>
    public static readonly DependencyProperty TextScaleProperty = DependencyProperty.Register(
        nameof(TextScale), typeof(double), typeof(IsoPartView), new PropertyMetadata(1.0, (d, _) => ((IsoPartView)d).Render()));

    /// <summary>Главный экран: подписи без светлых плашек (профиль «парит» на фоне окна) и все горизонтальные — на одинаковом
    /// отступе от своей размерной линии, а не повёрнутые вдоль неё.</summary>
    public static readonly DependencyProperty FlatLabelsProperty = DependencyProperty.Register(
        nameof(FlatLabels), typeof(bool), typeof(IsoPartView), new PropertyMetadata(false, (d, _) => ((IsoPartView)d).Render()));

    public bool FlatLabels { get => (bool)GetValue(FlatLabelsProperty); set => SetValue(FlatLabelsProperty, value); }

    /// <summary>Только картинка детали, без размеров и толщины (карточки в панели).</summary>
    public static readonly DependencyProperty PlainProperty = DependencyProperty.Register(
        nameof(Plain), typeof(bool), typeof(IsoPartView), new PropertyMetadata(false, (d, _) => ((IsoPartView)d).Render()));

    public bool Plain { get => (bool)GetValue(PlainProperty); set => SetValue(PlainProperty, value); }

    private const double W = 560, H = 420;
    private static readonly Brush Ink = Frozen(Color.FromRgb(0x1d, 0x1f, 0x22));
    private static readonly Brush Ext = Frozen(Color.FromRgb(0x6b, 0x6b, 0x6b));
    private static readonly Brush Lead = Frozen(Color.FromRgb(0xc9, 0x5a, 0x1c));
    private static readonly Brush Halo = Frozen(Color.FromArgb(0xE6, 0xF4, 0xF2, 0xEE));
    private static Dictionary<string, PartDims>? _dims;

    public string Part { get => (string)GetValue(PartProperty); set => SetValue(PartProperty, value); }
    public string ColorKey { get => (string)GetValue(ColorKeyProperty); set => SetValue(ColorKeyProperty, value); }
    public string Sheet { get => (string)GetValue(SheetProperty); set => SetValue(SheetProperty, value); }
    public double TextScale { get => (double)GetValue(TextScaleProperty); set => SetValue(TextScaleProperty, value); }

    private sealed record DimLine(double[] A, double[] B, double[] A2, double[] B2, string Label);
    private sealed record PartDims(double W, double H, double[] Wall, DimLine[] Dims);

    private static Dictionary<string, PartDims> Dims()
    {
        if (_dims is not null) return _dims;
        var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Construction/dims.json"));
        using var stream = info!.Stream;
        return _dims = JsonSerializer.Deserialize<Dictionary<string, PartDims>>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    private void Render()
    {
        if (string.IsNullOrEmpty(Part) || !Dims().TryGetValue(Part, out var d))
        {
            Content = null;
            return;
        }
        var canvas = new Canvas { Width = W, Height = H };
        var image = new Image { Width = W, Height = H, Stretch = Stretch.Uniform };
        try { image.Source = new BitmapImage(new Uri($"pack://application:,,,/Assets/Construction/{Part}-{ColorKey}.png")); }
        catch (System.IO.IOException) { }
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        canvas.Children.Add(image);

        // карточка в панели — без размеров и «s = …» (пользователь: «убери все размеры с карточек вообще»)
        foreach (var dim in Plain ? [] : d.Dims)
        {
            Point a = P(dim.A), b = P(dim.B), a2 = P(dim.A2), b2 = P(dim.B2);
            double k = TextScale;
            canvas.Children.Add(Line(a, a + (a2 - a) * 1.25, Ext, 0.7 * k));
            canvas.Children.Add(Line(b, b + (b2 - b) * 1.25, Ext, 0.7 * k));
            canvas.Children.Add(Line(a2, b2, Ink, k));
            canvas.Children.Add(Arrowhead(b2, a2, Ink, k));
            canvas.Children.Add(Arrowhead(a2, b2, Ink, k));
            // подпись вдоль линии, снаружи от детали, не вверх ногами
            double angle = Math.Atan2(b2.Y - a2.Y, b2.X - a2.X) * 180 / Math.PI;
            if (angle > 90) angle -= 180;
            if (angle < -90) angle += 180;
            Vector out1 = a2 - a;
            if (out1.Length > 0) out1.Normalize();
            Point mid = new((a2.X + b2.X) / 2, (a2.Y + b2.Y) / 2);
            if (FlatLabels)
            {
                // горизонтальная подпись: отступ от линии — промежуток плюс полугабарит текста в сторону выноса,
                // чтобы любая подпись (узкая «63» и вертикальная «43») стояла на одном расстоянии от своей линии
                var label = Label(dim.Label, mid, 0, Ink, k, halo: false);
                Size size = label.DesiredSize;
                double reach = 5 * k + Math.Abs(out1.X) * size.Width / 2 + Math.Abs(out1.Y) * size.Height / 2;
                Point at = mid + out1 * reach;
                Canvas.SetLeft(label, at.X - size.Width / 2);
                Canvas.SetTop(label, at.Y - size.Height / 2);
                canvas.Children.Add(label);
            }
            else canvas.Children.Add(Label(dim.Label, mid + out1 * 10 * k, angle, Ink, k));
        }

        if (!Plain && !string.IsNullOrEmpty(Sheet))
        {
            Point wall = P(d.Wall);
            double k = TextScale;
            Point text = new(wall.X + (wall.X < W / 2 ? -10 : 40) * k, wall.Y - 46 * Math.Sqrt(k));
            canvas.Children.Add(Line(new Point(text.X, text.Y + 8 * k), wall, Lead, k));
            canvas.Children.Add(Arrowhead(new Point(text.X, text.Y + 8 * k), wall, Lead, k));
            canvas.Children.Add(Label("s = " + Sheet, text, 0, Lead, k, halo: !FlatLabels));
        }
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = canvas };
    }

    private static Point P(double[] xy) => new(xy[0], xy[1]);

    private static Line Line(Point a, Point b, Brush brush, double thickness) =>
        new() { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = brush, StrokeThickness = thickness, SnapsToDevicePixels = true };

    /// <summary>Стрелка в точке tip, направленная от from к tip.</summary>
    private static Polygon Arrowhead(Point from, Point tip, Brush brush, double k)
    {
        Vector dir = tip - from;
        dir.Normalize();
        Vector side = new(-dir.Y, dir.X);
        Point root = tip - dir * 9 * k;
        return new Polygon { Points = [tip, root + side * 3.5 * k, root - side * 3.5 * k], Fill = brush };
    }

    private static Border Label(string text, Point center, double angle, Brush brush, double k, bool halo = true)
    {
        var block = new TextBlock { Text = text, Foreground = brush, FontSize = 13 * k, FontWeight = FontWeights.SemiBold };
        var border = new Border { Child = block, Background = halo ? Halo : null, Padding = new Thickness(3 * k, 0, 3 * k, 0), CornerRadius = new CornerRadius(2 * k) };
        border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(border, center.X - border.DesiredSize.Width / 2);
        Canvas.SetTop(border, center.Y - border.DesiredSize.Height / 2);
        border.RenderTransformOrigin = new Point(0.5, 0.5);
        border.RenderTransform = new RotateTransform(angle);
        return border;
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
