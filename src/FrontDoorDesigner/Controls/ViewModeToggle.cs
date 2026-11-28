using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FrontDoorDesigner.Controls;

/// <summary>Переключатель вида листовой детали «3D ⇄ 2D» справа в крупном виде (пользователь, 12.11.2026: «иконка, которая
/// переключает 3D и 2D — развёртку листового металла; иконка должна анимировать»). Кубик с надписью: в 3D — объёмный, в 2D —
/// складывается в плоский лист (развёртка); при переключении кубик делает оборот внутри круга, надпись «3D» / «2D» — на грани.
/// Щелчок, Пробел или Enter — переключить.</summary>
public sealed class ViewModeToggle : FrameworkElement
{
    public static readonly DependencyProperty FlatProperty = DependencyProperty.Register(nameof(Flat), typeof(bool), typeof(ViewModeToggle),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((ViewModeToggle)d).Animate((bool)e.NewValue)));

    /// <summary>true — показана развёртка (2D).</summary>
    public bool Flat { get => (bool)GetValue(FlatProperty); set => SetValue(FlatProperty, value); }

    // 1 — кубик (3D), 0 — плоский квадрат (2D)
    private static readonly DependencyProperty DepthProperty = DependencyProperty.Register("Depth", typeof(double), typeof(ViewModeToggle),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    // поворот при переключении, градусы (0 — покой)
    private static readonly DependencyProperty SpinProperty = DependencyProperty.Register("Spin", typeof(double), typeof(ViewModeToggle),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    // наведение: кубик доворачивается, градусы
    private static readonly DependencyProperty HoverYawProperty = DependencyProperty.Register("HoverYaw", typeof(double), typeof(ViewModeToggle),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    // наведение: 0..1 — подсветка
    private static readonly DependencyProperty GlowProperty = DependencyProperty.Register("Glow", typeof(double), typeof(ViewModeToggle),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public event EventHandler? Toggled;

    private static readonly Color Green = Color.FromRgb(0x22, 0xC5, 0x5E);
    private static readonly Color Ink = Color.FromRgb(0x17, 0x1A, 0x20);

    public ViewModeToggle()
    {
        Width = 64;
        Height = 64;
        Focusable = true;
        Cursor = Cursors.Hand;
        FocusVisualStyle = null;
        System.Windows.Automation.AutomationProperties.SetName(this, "Вид: 3D / 2D (развёртка)");
    }

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); To(GlowProperty, 1, 160); To(HoverYawProperty, 35, 420); }

    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); To(GlowProperty, 0, 220); To(HoverYawProperty, 0, 420); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;   // щелчок по значку — не «мимо» (крупный вид не закрывается)
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        e.Handled = true;
        Switch();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Space or Key.Enter) { Switch(); e.Handled = true; }
    }

    private void Switch()
    {
        Flat = !Flat;
        Toggled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Сразу в 3D без анимации (крупный вид открыт заново).</summary>
    public void Reset()
    {
        SetCurrentValue(FlatProperty, false);
        BeginAnimation(DepthProperty, null);
        BeginAnimation(SpinProperty, null);
        SetValue(DepthProperty, 1.0);
        SetValue(SpinProperty, 0.0);
    }

    private void Animate(bool flat)
    {
        if (!IsLoaded) { SetValue(DepthProperty, flat ? 0.0 : 1.0); return; }
        // кубик внутри круга делает полный оборот и по пути сплющивается в лист (2D) или вырастает из листа в кубик (3D)
        var ms = TimeSpan.FromMilliseconds(760);
        BeginAnimation(DepthProperty, new DoubleAnimation(flat ? 0 : 1, ms)
            { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } });
        BeginAnimation(SpinProperty, new DoubleAnimation(flat ? 360 : -360, 0, ms)
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
    }

    private void To(DependencyProperty property, double value, int ms) =>
        BeginAnimation(property, new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase() });

    // грани кубика: нормаль и четыре вершины (номера в Corners); Sheet — грань листа (в 2D — сама развёртка)
    private static readonly (Vector3 N, int[] V, bool Sheet)[] Faces =
    [
        (new(0, 0, -1), [0, 1, 2, 3], true), (new(0, 0, 1), [5, 4, 7, 6], true),
        (new(0, 1, 0), [3, 2, 6, 7], false), (new(0, -1, 0), [0, 4, 5, 1], false),
        (new(1, 0, 0), [1, 5, 6, 2], false), (new(-1, 0, 0), [4, 0, 3, 7], false),
    ];

    private static readonly Vector3[] Corners =
    [
        new(-1, -1, -1), new(1, -1, -1), new(1, 1, -1), new(-1, 1, -1),
        new(-1, -1, 1), new(1, -1, 1), new(1, 1, 1), new(-1, 1, 1),
    ];

    private readonly record struct Vector3(double X, double Y, double Z);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, depth = (double)GetValue(DepthProperty), spin = (double)GetValue(SpinProperty),
               glow = (double)GetValue(GlowProperty), hover = (double)GetValue(HoverYawProperty);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var c = new Point(w / 2, w / 2);
        double r = w / 2 - 2;
        // круг (только кайма) стоит, кубик поворачивается внутри; под мышью — кайма зелёная
        var rim = new Pen(new SolidColorBrush(Blend(Color.FromRgb(0xE2, 0xE4, 0xE8), Green, glow)), 1.2 + glow * 0.6);
        dc.DrawEllipse(null, rim, c, r, r);   // без белого фона (пользователь): только кайма
        dc.PushClip(new EllipseGeometry(c, r - 1, r - 1));

        // кубик: в 3D — повёрнут (видны перед, верх и бок), в 2D — лист анфас; глубина листа — depth
        double h = r * 0.5, dz = Math.Max(depth, 0.0);
        double yaw = (32 * Math.Clamp(depth, 0, 1) + spin + hover) * Math.PI / 180, pitch = -22 * Math.Clamp(depth, 0, 1) * Math.PI / 180;
        Vector3 Turn(Vector3 v)
        {
            double x = v.X * Math.Cos(yaw) + v.Z * Math.Sin(yaw), z = -v.X * Math.Sin(yaw) + v.Z * Math.Cos(yaw);
            return new(x, v.Y * Math.Cos(pitch) - z * Math.Sin(pitch), v.Y * Math.Sin(pitch) + z * Math.Cos(pitch));
        }
        var screen = Corners.Select(v => Turn(new Vector3(v.X * h, v.Y * h, v.Z * h * dz))).Select(v => new Point(c.X + v.X, c.Y - v.Y)).ToArray();
        var ink = Blend(Ink, Green, glow);
        var edge = new Pen(new SolidColorBrush(ink), 1.8) { LineJoin = PenLineJoin.Round };
        var font = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        foreach (var (n, idx, sheet) in Faces)
        {
            var tn = Turn(n);
            if (tn.Z >= -1e-3) continue;   // грань от зрителя
            var pts = idx.Select(i => screen[i]).ToArray();
            double area = 0;
            for (int i = 0; i < 4; i++) area += pts[i].X * pts[(i + 1) % 4].Y - pts[(i + 1) % 4].X * pts[i].Y;
            if (Math.Abs(area) < 0.5) continue;   // ребро листа в 2D — без площади
            // лист — белый, остальные грани — зелёным, верх светлее
            Brush fill = sheet ? Brushes.White
                : new SolidColorBrush(Color.FromArgb((byte)(0x30 + 0x30 * Math.Max(0, tn.Y)), Green.R, Green.G, Green.B));
            dc.DrawGeometry(fill, edge, Poly(pts));
            if (sheet)
            {
                // надпись на грани листа: «3D» у кубика, «2D» у развёртки; поворачивается вместе с гранью (грань — параллелограмм,
                // текст переносится той же аффинной заменой; на обратной грани — не зеркально)
                double zf = n.Z * h * dz, flip = -n.Z;
                Point S(double u, double v) { var t = Turn(new Vector3(u, v, zf)); return new(c.X + t.X, c.Y - t.Y); }
                Point o = S(0, 0);
                Vector ex = (S(1, 0) - o) * flip, ey = S(0, 1) - o;
                var label = new FormattedText(depth >= 0.5 ? "3D" : "2D", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font,
                                              h * 0.95, new SolidColorBrush(ink), dpi);
                dc.PushTransform(new MatrixTransform(new Matrix(ex.X, ex.Y, -ey.X, -ey.Y, o.X, o.Y)));
                dc.DrawText(label, new Point(-label.Width / 2, -label.Height / 2));
                dc.Pop();
            }
        }
        dc.Pop();

    }

    private static Geometry Poly(params Point[] p)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(p[0], true, true);
            for (int i = 1; i < p.Length; i++) ctx.LineTo(p[i], true, true);
        }
        g.Freeze();
        return g;
    }

    private static Color Blend(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }
}
