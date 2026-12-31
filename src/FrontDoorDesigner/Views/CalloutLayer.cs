using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Views;

/// <summary>Линии от деталей двери к подписям, как на экране Tesla (пользователь, 31.12.2026), и синие контуры деталей выбранного раздела:
/// замки видно сквозь полотно. Общий вид — серые тонкие линии, раздел — синие. Подпись — кнопка своего раздела.</summary>
public sealed class CalloutLayer : Canvas
{
    private static readonly Brush Quiet = Frozen(0x8B, 0x90, 0x98), Blue = Frozen(0x1E, 0x7B, 0xFF), DarkBlue = Frozen(0x0B, 0x4F, 0xDC), BlueText = Frozen(0x14, 0x63, 0xFF),
        Ink = Frozen(0x23, 0x27, 0x2E), Mute = Frozen(0x6B, 0x70, 0x79), Orange = Frozen(0xF5, 0xA6, 0x23), OrangeText = Frozen(0xB8, 0x74, 0x00),
        Halo = Frozen(0x2B, 0x87, 0xFF, 0x3C), XrayFill = Frozen(0x2B, 0x87, 0xFF, 0x30), XrayLine = Frozen(0x14, 0x63, 0xFF);

    private static Brush Frozen(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>Щёлкнули подпись — открыть её раздел.</summary>
    public event Action<HomeSection>? Picked;
    /// <summary>Мышь на подписи раздела; null — ушла.</summary>
    public event Action<HomeSection?>? Pointed;

    private sealed class Row
    {
        public required Callout Callout { get; init; }
        public required Point3D Anchor { get; init; }
        public required bool Left { get; init; }
        public Path Halo { get; } = new() { Stroke = CalloutLayer.Halo, StrokeThickness = 5, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        public Path Line { get; } = new() { StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
        public Ellipse Dot { get; } = new() { Width = 7, Height = 7, Fill = Brushes.White, StrokeThickness = 1.6, IsHitTestVisible = false };
        public StackPanel Label { get; } = new() { Background = Brushes.Transparent };
        public TextBlock Title { get; } = new() { FontSize = 15, FontWeight = FontWeights.SemiBold };
        public TextBlock Value { get; } = new() { FontSize = 13, Margin = new Thickness(0, 1, 0, 0) };
        public Rect Box;
    }

    private readonly List<Row> _rows = new();
    private readonly Outlines _outlines = new();
    private bool _overview = true;
    private HomeSection? _lit;

    public CalloutLayer() => Children.Add(_outlines);

    /// <summary>Размерные линии: высота — левее двери, ширина — ниже, px.</summary>
    public const double HeightLineGap = 40, WidthLineGap = 24;

    public bool LockOnLeft { get; private set; } = true;

    /// <summary>Новый набор подписей; outlines — детали, которые обвести.</summary>
    public void Show(DoorParts parts, IReadOnlyList<Callout> callouts, IReadOnlyList<(DoorPart Part, OutlineKind Kind)> outlines, HomeSection section, bool animate)
    {
        bool overview = _overview = section == HomeSection.Overview;
        LockOnLeft = parts.LockOnLeft;
        _outlines.Size = section == HomeSection.Size;
        _lit = null;
        Children.Clear();
        _rows.Clear();
        _outlines.Set(parts, outlines);
        Children.Add(_outlines);
        foreach (var callout in callouts)
        {
            if (parts.Anchor(callout.At ?? callout.Part) is not { } anchor) continue;
            var row = new Row { Callout = callout, Anchor = anchor, Left = DoorParts.IsLockSide(callout.Part) == parts.LockOnLeft };
            row.Title.Text = callout.Title;
            row.Value.Text = callout.Value;
            if (callout.Value.Length == 0) row.Value.Visibility = Visibility.Collapsed;
            row.Title.TextAlignment = row.Value.TextAlignment = row.Left ? TextAlignment.Right : TextAlignment.Left;
            row.Label.Children.Add(row.Title);
            row.Label.Children.Add(row.Value);
            if (callout.Tip is { } tip)
            {
                row.Label.ToolTip = tip;
                ToolTipService.SetShowDuration(row.Label, 30000);
            }
            if (callout.Hidden) row.Line.StrokeDashArray = new DoubleCollection { 4, 4 };
            if (overview)
            {
                row.Label.Cursor = Cursors.Hand;
                row.Label.MouseEnter += (_, _) => Pointed?.Invoke(callout.Section);
                row.Label.MouseLeave += (_, _) => Pointed?.Invoke(null);
                row.Label.MouseLeftButtonUp += (_, e) => { e.Handled = true; Picked?.Invoke(callout.Section); };
            }
            row.Label.MouseLeftButtonDown += (_, e) => e.Handled = overview;
            _rows.Add(row);
            foreach (UIElement part in new UIElement[] { row.Halo, row.Line, row.Dot, row.Label }) Children.Add(part);
            Paint(row);
        }
        if (!animate) return;
        foreach (UIElement child in Children)
            child.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(120), FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Линии раздела — синим, пока мышь на его значке или подписи (общий вид).</summary>
    public void Light(HomeSection? section)
    {
        if (_lit == section) return;
        _lit = section;
        foreach (var row in _rows) Paint(row);
    }

    private void Paint(Row row)
    {
        bool blue = !_overview || row.Callout.Section == _lit, warns = row.Callout.Warns;
        row.Line.Stroke = row.Dot.Stroke = warns ? Orange : blue ? Blue : Quiet;
        row.Line.StrokeThickness = blue ? 1.7 : 1.3;
        row.Halo.Visibility = blue && !warns ? Visibility.Visible : Visibility.Collapsed;
        row.Title.Foreground = warns && !_overview ? OrangeText : blue ? BlueText : Ink;
        row.Value.Foreground = warns ? OrangeText : Mute;
    }

    /// <summary>Расставить по месту двери на экране.</summary>
    /// <param name="toUi">точка двери → точка слоя</param>
    /// <param name="door">рамка двери в слое</param>
    /// <param name="room">где подписям можно стоять</param>
    public void Place(Func<Point3D, Point> toUi, Rect door, Rect room)
    {
        _outlines.Place(toUi, door);
        foreach (bool left in new[] { true, false })
        {
            var side = _rows.Where(r => r.Left == left).ToList();
            if (side.Count == 0) continue;
            double widest = 0;
            foreach (var row in side)
            {
                row.Label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widest = Math.Max(widest, row.Label.DesiredSize.Width);
            }
            var anchors = side.Select(r => toUi(r.Anchor)).ToList();
            var ys = LabelLayout.Place(anchors.Select(a => a.Y).ToList(), room.Top, room.Bottom, 84);
            double sign = left ? -1 : 1, edge = left ? door.Left : door.Right;
            // линия — до 150 px от двери, но подпись не выходит из своего места
            double reach = Math.Clamp((left ? edge - room.Left : room.Right - edge) - widest - 12, 30, 150);
            double end = edge + sign * reach, elbow = end - sign * Math.Min(40, reach * 0.4);
            for (int i = 0; i < side.Count; i++)
            {
                var row = side[i];
                Point a = anchors[i];
                double y = Math.Round(ys[i]);
                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    g.BeginFigure(a, false, false);
                    g.LineTo(new Point(elbow, y), true, true);
                    g.LineTo(new Point(end, y), true, true);
                }
                line.Freeze();
                row.Line.Data = row.Halo.Data = line;
                SetLeft(row.Dot, a.X - 3.5);
                SetTop(row.Dot, a.Y - 3.5);
                var size = row.Label.DesiredSize;
                row.Box = new Rect(left ? end - 12 - size.Width : end + 12, y - 11, size.Width, size.Height);
                SetLeft(row.Label, row.Box.X);
                SetTop(row.Label, row.Box.Y);
            }
        }
    }

    /// <summary>Где стоит подпись детали; нет подписи — null.</summary>
    public Rect? LabelOf(DoorPart part) => _rows.FirstOrDefault(r => r.Callout.Part == part)?.Box;

    public enum OutlineKind
    {
        /// <summary>деталь внутри полотна: чертёж с заливкой</summary>
        Xray,
        /// <summary>деталь на виду: только края её наружной половины</summary>
        Edges,
        /// <summary>большая деталь: рамка по габариту</summary>
        Frame,
        /// <summary>то же, деталь за полотном: пунктир</summary>
        FrameHidden,
    }

    // контуры деталей: чертёж в миллиметрах, на экран ставится одним преобразованием — при приближении двери не пересчитывается
    private sealed class Outlines : FrameworkElement
    {
        private readonly List<(PartOutline.Drawing? Drawing, PartBox Part, OutlineKind Kind)> _items = new();
        private Func<Point3D, Point>? _toUi;
        private Rect _door;

        /// <summary>Размерные линии двери (раздел «Розміри»).</summary>
        public bool Size { get; set; }

        public Outlines() => IsHitTestVisible = false;

        public void Set(DoorParts parts, IReadOnlyList<(DoorPart Part, OutlineKind Kind)> outlines)
        {
            _items.Clear();
            foreach (var (part, kind) in outlines)
                if (parts[part] is { } box)
                    _items.Add((box.Drawing ?? kind switch
                    {
                        OutlineKind.Xray => PartOutline.Of(box.Meshes, box.Center),
                        OutlineKind.Edges => PartOutline.Of(box.FrontHalf, box.Center),
                        _ => null,
                    }, box, kind));
            InvalidateVisual();
        }

        public void Place(Func<Point3D, Point> toUi, Rect door)
        {
            _toUi = toUi;
            _door = door;
            InvalidateVisual();
        }

        private void DrawSize(DrawingContext dc)
        {
            Pen Line(Brush brush) => new(brush, 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            Pen up = Line(Blue), along = Line(DarkBlue);
            double x = _door.Left - HeightLineGap, y = _door.Bottom + WidthLineGap;
            void Draw(Pen pen, Point a, Point b) => dc.DrawLine(pen, a, b);
            void Arrow(Pen pen, Point tip, Vector back)
            {
                var side = new Vector(-back.Y, back.X) * 0.45;
                Draw(pen, tip, tip + back + side);
                Draw(pen, tip, tip + back - side);
            }
            foreach (double at in new[] { _door.Top, _door.Bottom }) Draw(up, new Point(_door.Left - 6, at), new Point(x - 8, at));
            Draw(up, new Point(x, _door.Top), new Point(x, _door.Bottom));
            Arrow(up, new Point(x, _door.Top), new Vector(0, 9));
            Arrow(up, new Point(x, _door.Bottom), new Vector(0, -9));
            foreach (double at in new[] { _door.Left, _door.Right }) Draw(along, new Point(at, _door.Bottom + 6), new Point(at, y + 8));
            Draw(along, new Point(_door.Left, y), new Point(_door.Right, y));
            Arrow(along, new Point(_door.Left, y), new Vector(9, 0));
            Arrow(along, new Point(_door.Right, y), new Vector(-9, 0));
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_toUi is null) return;
            if (Size) DrawSize(dc);
            foreach (var (drawing, part, kind) in _items)
            {
                var c = part.Center;
                double front = part.Box.Z + part.Box.SizeZ;
                if (drawing is null)
                {
                    var frame = new Rect(_toUi(new Point3D(part.Box.X, part.Box.Y + part.Box.SizeY, front)), _toUi(new Point3D(part.Box.X + part.Box.SizeX, part.Box.Y, front)));
                    var pen = new Pen(XrayLine, 1.6) { DashStyle = kind == OutlineKind.FrameHidden ? new DashStyle(new double[] { 4, 4 }, 0) : DashStyles.Solid };
                    if (kind == OutlineKind.Frame) dc.DrawRectangle(null, new Pen(Halo, 6), frame);
                    dc.DrawRectangle(null, pen, frame);
                    continue;
                }
                Point o = _toUi(c), x = _toUi(new Point3D(c.X + 1, c.Y, c.Z));
                double scale = (x.X - o.X) / 1000;   // px на мм
                if (scale <= 0) continue;
                dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, o.X, o.Y));
                if (drawing.Body is { } body) dc.DrawGeometry(body, null, drawing.Fill);
                if (kind == OutlineKind.Xray) dc.DrawGeometry(XrayFill, null, drawing.Fill);
                dc.DrawGeometry(null, new Pen(Halo, 4 / scale) { LineJoin = PenLineJoin.Round }, drawing.Lines);
                dc.DrawGeometry(null, new Pen(XrayLine, 1.1 / scale) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, drawing.Lines);
                dc.Pop();
            }
        }
    }
}
