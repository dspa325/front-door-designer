using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Controls;

/// <summary>Развёртка листового металла — вид «2D» (пользователь, 12.11.2026): лист — светлым металлом, контур и отверстия — тёмной
/// линией, линии сгиба — штрихпунктиром, как развёртка в SolidWorks; габарит развёртки — снизу и справа, в стиле стоек.
/// Пока развёртка читается — надпись «Розгортка…».</summary>
public sealed class FlatPatternView : FrameworkElement
{
    public static readonly DependencyProperty PatternProperty = DependencyProperty.Register(nameof(Pattern), typeof(FlatPattern), typeof(FlatPatternView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public FlatPattern? Pattern { get => (FlatPattern?)GetValue(PatternProperty); set => SetValue(PatternProperty, value); }

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(nameof(Message), typeof(string), typeof(FlatPatternView),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Надпись вместо рисунка (читается, нет развёртки).</summary>
    public string Message { get => (string)GetValue(MessageProperty); set => SetValue(MessageProperty, value); }

    public double LabelSize { get; set; } = 15;

    /// <summary>Как лечь развёртке: стойки и пороги — лёжа (длинная сторона по ширине), обшивка полотна — стоя, пластины — как в детали.</summary>
    public FlatLayout Layout { get => _layout; set { _layout = value; InvalidateVisual(); } }

    private FlatLayout _layout = FlatLayout.Upright;

    private static readonly Brush Sheet = Frozen(Color.FromRgb(0xD6, 0xDB, 0xE6));
    private static readonly Pen Edge = FrozenPen(Color.FromRgb(0x2B, 0x2F, 0x36), 1.2, null);
    private static readonly Pen Bend = FrozenPen(Color.FromRgb(0x6B, 0x70, 0x7A), 1, new DashStyle([10, 3, 2, 3], 0));
    private static readonly Pen Dim = FrozenPen(Color.FromArgb(0xC0, 0x17, 0x1A, 0x20), 1.1, null);
    private static readonly Pen Ext = FrozenPen(Color.FromArgb(0x70, 0x17, 0x1A, 0x20), 0.8, null);
    private static readonly Brush Ink = Frozen(Color.FromRgb(0x17, 0x1A, 0x20));
    private static readonly Pen Halo = FrozenPen(Colors.White, 3.5, null);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (Pattern is not { WidthMm: > 0, HeightMm: > 0 } raw)
        {
            if (Message.Length == 0) return;
            var m = new FormattedText(Message, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), LabelSize, Brushes.Gray, dpi);
            dc.DrawText(m, new Point((ActualWidth - m.Width) / 2, (ActualHeight - m.Height) / 2));
            return;
        }
        var f = Layout switch { FlatLayout.Lying => raw.Lying(), FlatLayout.Upright => raw.Upright(), _ => raw };
        double pad = LabelSize * 4;
        double k = Math.Min((ActualWidth - 2 * pad) / f.WidthMm, (ActualHeight - 2 * pad) / f.HeightMm);
        if (k <= 0) return;
        double ox = (ActualWidth - f.WidthMm * k) / 2, oy = (ActualHeight - f.HeightMm * k) / 2;
        Point S(Point p) => new(ox + p.X * k, oy + (f.HeightMm - p.Y) * k);   // Y развёртки — вверх
        // лист — треугольниками одной геометрией
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (int i = 0; i + 2 < f.Triangles.Count; i += 3)
            {
                c.BeginFigure(S(f.Triangles[i]), true, true);
                c.LineTo(S(f.Triangles[i + 1]), false, false);
                c.LineTo(S(f.Triangles[i + 2]), false, false);
            }
        g.Freeze();
        dc.DrawGeometry(Sheet, new Pen(Sheet, 0.6), g);
        foreach (var (a, b) in f.Outline) dc.DrawLine(Edge, S(a), S(b));
        foreach (var (a, b) in f.BendLines) dc.DrawLine(Bend, S(a), S(b));
        // габарит: ширина — снизу, высота — справа
        var bl = S(new Point(0, 0)); var br = S(new Point(f.WidthMm, 0)); var tr = S(new Point(f.WidthMm, f.HeightMm));
        double off = LabelSize * 2;
        DimLine(dc, bl, br, new Vector(0, 1), off, Mm(f.WidthMm), dpi);
        DimLine(dc, br, tr, new Vector(1, 0), off, Mm(f.HeightMm), dpi);
    }

    private void DimLine(DrawingContext dc, Point a, Point b, Vector outward, double off, string label, double dpi)
    {
        Point la = a + outward * off, lb = b + outward * off;
        dc.DrawLine(Ext, a + outward * 3, la + outward * 4);
        dc.DrawLine(Ext, b + outward * 3, lb + outward * 4);
        dc.DrawLine(Dim, la, lb);
        Arrow(dc, lb, la); Arrow(dc, la, lb);
        var t = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), LabelSize, Ink, dpi);
        var mid = new Point((la.X + lb.X) / 2, (la.Y + lb.Y) / 2);
        bool vertical = Math.Abs(outward.X) > 0.5;
        var at = mid + outward * ((vertical ? t.Height : t.Height) / 2 + 3);
        if (vertical) dc.PushTransform(new RotateTransform(-90, at.X, at.Y));
        var geometry = t.BuildGeometry(new Point(at.X - t.Width / 2, at.Y - t.Height / 2));
        dc.DrawGeometry(null, Halo, geometry);
        dc.DrawGeometry(Ink, null, geometry);
        if (vertical) dc.Pop();
    }

    private static void Arrow(DrawingContext dc, Point from, Point tip)
    {
        var v = tip - from;
        if (v.Length < 1) return;
        v.Normalize();
        var n = new Vector(-v.Y, v.X);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(tip, true, true);
            c.LineTo(tip - v * 9 + n * 3.2, true, false);
            c.LineTo(tip - v * 9 - n * 3.2, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(Dim.Brush, null, g);
    }

    private static string Mm(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("ru-RU"));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private static Pen FrozenPen(Color c, double w, DashStyle? dash)
    {
        var p = new Pen(Frozen(c), w) { DashStyle = dash ?? DashStyles.Solid, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        p.Freeze();
        return p;
    }
}

public enum FlatLayout { AsRead, Upright, Lying }
