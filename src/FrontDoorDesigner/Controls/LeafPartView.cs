using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Controls;

/// <summary>Деталь полотна, которой ещё нет в SolidWorks: профиль по чертежу (полки листом, длинная полка — с разрывом) и
/// подписи полок, как на чертеже; у коробочки замковой — прямоугольник с длиной и шириной. Рисуется сама, без модели
/// (пользователь, 12.11.2026: «всё остальное сделай профилем, когда я добавлю деталь — добавишь 3D»). Крупно (Editable) —
/// подписи полок становятся полями, как у стоек: Enter — правка.</summary>
public sealed class LeafPartView : Grid
{
    public static readonly DependencyProperty PartProperty = DependencyProperty.Register(nameof(Part), typeof(LeafPart), typeof(LeafPartView),
        new PropertyMetadata(null, (d, _) => ((LeafPartView)d).Refresh()));

    public LeafPart? Part
    {
        get => (LeafPart?)GetValue(PartProperty);
        set => SetValue(PartProperty, value);
    }

    /// <summary>Кегль подписей.</summary>
    public double LabelSize { get; set; } = 12;

    /// <summary>Подписи полок — поля ввода (крупно).</summary>
    public bool Editable { get; set; }

    /// <summary>Введён размер полки: поле («seg0»…), было, введено — мм.</summary>
    public event Action<string, double, double>? FieldCommitted;

    /// <summary>В поле идёт ввод — картинку не перестраивать.</summary>
    public bool IsEditing => _fields.Children.OfType<TextBox>().Any(b => b.IsKeyboardFocusWithin);

    private static readonly Brush Text = Frozen(Color.FromRgb(0x17, 0x1A, 0x20));
    private static readonly Pen Edge = FrozenPen(Color.FromRgb(0x5A, 0x5E, 0x66), 2.4);
    private static readonly Pen BreakPen = FrozenPen(Color.FromRgb(0x8E, 0x8E, 0x93), 1.2);

    private readonly Sketch _sketch;
    private readonly Canvas _fields = new();

    public LeafPartView()
    {
        Background = Brushes.Transparent;   // наведение — по всей картинке
        _sketch = new Sketch(this);
        Children.Add(_sketch);
        Children.Add(_fields);
        SizeChanged += (_, _) => Refresh();
    }

    private void Refresh()
    {
        if (IsEditing) return;
        _sketch.InvalidateVisual();
        _fields.Children.Clear();
        if (!Editable || Part is not { Profile.Count: > 0 } part || ActualWidth < 20) return;
        var layout = Layout(part.Profile);
        for (int i = 0; i < part.Profile.Count; i++)
        {
            var seg = part.Profile[i];
            if (!seg.Shown || layout.Labels[i] is not { } at) continue;
            string field = $"seg{i}";
            double value = seg.ValueMm;
            var box = DimFields.Create(seg.Label, LabelSize, Mm, b =>
            {
                if (DimFields.Parse(b.Text) is double wanted) FieldCommitted?.Invoke(field, value, wanted);
                else b.Text = Mm(value);
            });
            box.Text = Mm(value);
            box.Tag = value;
            box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(box, at.X - Math.Max(box.DesiredSize.Width, 60) / 2);
            Canvas.SetTop(box, at.Y - box.DesiredSize.Height / 2);
            box.MinWidth = 60;
            _fields.Children.Add(box);
            // допуск, звёздочка, «≈» — рядом с полем, не правятся
            if (seg.Suffix.Length > 0)
            {
                var marks = new TextBlock { Text = seg.Suffix, FontSize = LabelSize * 0.75, Foreground = Brushes.Gray };
                Canvas.SetLeft(marks, at.X + Math.Max(box.DesiredSize.Width, 60) / 2);
                Canvas.SetTop(marks, at.Y - box.DesiredSize.Height / 2);
                _fields.Children.Add(marks);
            }
            if (seg.Prefix.Length > 0)
            {
                var mark = new TextBlock { Text = seg.Prefix, FontSize = LabelSize * 0.75, Foreground = Brushes.Gray };
                mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(mark, at.X - Math.Max(box.DesiredSize.Width, 60) / 2 - mark.DesiredSize.Width);
                Canvas.SetTop(mark, at.Y - box.DesiredSize.Height / 2);
                _fields.Children.Add(mark);
            }
        }
    }

    private static string Mm(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("ru-RU"));

    private sealed record ProfileLayout(List<Point> Screen, Point?[] Labels, FormattedText?[] Texts);

    // профиль на экране: длинные полки (разрыв) — короче, чтобы короткие были видны; подписи — снаружи профиля у середины полки
    private ProfileLayout Layout(IReadOnlyList<ProfileSegment> segments)
    {
        double shortest = segments.Where(s => !s.Break).Select(s => Math.Max(Math.Abs(s.Dx), Math.Abs(s.Dy))).DefaultIfEmpty(10).Max();
        double breakLength = shortest * 2.2;
        var pts = new List<Point> { new(0, 0) };
        foreach (var s in segments)
        {
            double len = Math.Sqrt(s.Dx * s.Dx + s.Dy * s.Dy);
            double k = s.Break && len > breakLength ? breakLength / len : 1;
            var last = pts[^1];
            pts.Add(new Point(last.X + s.Dx * k, last.Y - s.Dy * k));   // экран: Y вниз
        }
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        double pad = LabelSize * 3.2;
        double scale = Math.Min((ActualWidth - 2 * pad) / Math.Max(maxX - minX, 1), (ActualHeight - 2 * pad) / Math.Max(maxY - minY, 1));
        var center = new Point((minX + maxX) / 2, (minY + maxY) / 2);
        var screen = pts.Select(p => new Point(ActualWidth / 2 + (p.X - center.X) * scale, ActualHeight / 2 + (p.Y - center.Y) * scale)).ToList();
        var shapeCenter = new Point(screen.Average(p => p.X), screen.Average(p => p.Y));
        var labels = new Point?[segments.Count];
        var texts = new FormattedText?[segments.Count];
        for (int i = 0; i < segments.Count; i++)
        {
            if (segments[i].Label.Length == 0) continue;
            Point a = screen[i], b = screen[i + 1];
            var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            var along = b - a; along.Normalize();
            var normal = new Vector(-along.Y, along.X);
            if (Vector.Multiply(normal, mid - shapeCenter) < 0) normal = -normal;
            var text = Label(Mm(segments[i].ValueMm));
            bool vertical = Math.Abs(along.Y) > Math.Abs(along.X);
            // поле крупно — не уже 60: отступ от вертикальной полки по полю, а не по тексту
            double half = Editable ? Math.Max(text.Width, 60) / 2 : text.Width / 2;
            labels[i] = mid + normal * (vertical ? half + 8 : text.Height / 2 + 4);
            texts[i] = text;
        }
        return new ProfileLayout(screen, labels, texts);
    }

    private static readonly Brush MarkText = Frozen(Color.FromRgb(0x8E, 0x8E, 0x93));

    private FormattedText Mark(string s) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), LabelSize * 0.75, MarkText,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private FormattedText Label(string s) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), LabelSize, Text,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Рисунок: профиль или коробочка; подписи — только когда не поля.</summary>
    private sealed class Sketch(LeafPartView owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            if (owner.Part is not { } part || owner.ActualWidth < 20 || owner.ActualHeight < 20) return;
            if (part.Profile.Count == 0) { DrawBox(dc, part); return; }
            var layout = owner.Layout(part.Profile);
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(layout.Screen[0], false, false);
                g.PolyLineTo(layout.Screen.Skip(1).ToList(), true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, Edge, geometry);
            for (int i = 0; i < part.Profile.Count; i++)
            {
                Point a = layout.Screen[i], b = layout.Screen[i + 1];
                if (part.Profile[i].Break)
                {
                    // разрыв — «молния» посередине полки
                    var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                    var dir = b - a; dir.Normalize();
                    var n = new Vector(-dir.Y, dir.X) * 6;
                    var z = dir * 4;
                    dc.DrawLine(BreakPen, mid - z * 1.5 + n, mid - z * 0.5 - n);
                    dc.DrawLine(BreakPen, mid - z * 0.5 - n, mid + z * 0.5 + n);
                    dc.DrawLine(BreakPen, mid + z * 0.5 + n, mid + z * 1.5 - n);
                }
                if (owner.Editable || layout.Labels[i] is not { } at || layout.Texts[i] is not { } text) continue;
                var seg = part.Profile[i];
                dc.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
                if (seg.Suffix.Length > 0) dc.DrawText(owner.Mark(seg.Suffix), new Point(at.X + text.Width / 2 + 2, at.Y - text.Height / 2));
                if (seg.Prefix.Length > 0)
                {
                    var mark = owner.Mark(seg.Prefix);
                    dc.DrawText(mark, new Point(at.X - text.Width / 2 - mark.Width - 2, at.Y - text.Height / 2));
                }
            }
        }

        // коробочка: прямоугольник в пропорции, длина — сбоку, ширина — снизу
        private void DrawBox(DrawingContext dc, LeafPart part)
        {
            double pad = owner.LabelSize * 3.2;
            double scale = Math.Min((owner.ActualWidth - 2 * pad) / part.WidthMm, (owner.ActualHeight - 2 * pad) / part.LengthMm);
            double w = part.WidthMm * scale, h = part.LengthMm * scale;
            var rect = new Rect((owner.ActualWidth - w) / 2, (owner.ActualHeight - h) / 2, w, h);
            dc.DrawRectangle(null, Edge, rect);
            var len = owner.Label(Mm(part.LengthMm));
            dc.DrawText(len, new Point(rect.Right + 8, rect.Top + (h - len.Height) / 2));
            var wid = owner.Label(Mm(part.WidthMm));
            dc.DrawText(wid, new Point(rect.Left + (w - wid.Width) / 2, rect.Bottom + 4));
        }
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Color c, double width)
    {
        var p = new Pen(Frozen(c), width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        p.Freeze();
        return p;
    }
}
