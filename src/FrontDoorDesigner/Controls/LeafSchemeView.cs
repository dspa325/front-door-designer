using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Controls;

/// <summary>Полотно по модели из SolidWorks (полотно и петли «мама» с платиками), объёмом: чуть повёрнуто к кромке с петлями,
/// свет со светотенью (пользователь, 12.11.2026: «сделай как на картинке», «полотно выглядит не как 3D», «убери вид сбоку»).
/// Крупно — размеры, как на схеме полотна в чертеже: габарит по ширине и высоте, ширина и высота полотна, глубина, петли от
/// верха до низа платика; размер — вдоль своей кромки. Horizontal — полотно лёжа (крупно, как профиль стойки).</summary>
public sealed class LeafSchemeView : Grid
{
    private readonly Canvas _views = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly Overlay _overlay;
    private IReadOnlyList<RawMesh> _leaf = [], _hinges = [];
    private IReadOnlyList<IReadOnlyList<RawMesh>> _plates = [];
    private double _bodyWidth, _bodyHeight;

    /// <summary>Кегль подписей.</summary>
    public double LabelSize { get; set; } = 13;

    /// <summary>Во сколько раз полотно крупнее подобранного по месту (крупный вид: 1,13 — пользователь, 12.11.2026: «на 40 % больше», «на 15 % меньше», место под цвет внизу).</summary>
    public double Zoom { get; set; } = 1;

    /// <summary>Размеры (крупно); в панели — только полотно (пользователь: «убери размеры»).</summary>
    public bool ShowDims { get; set; } = true;

    /// <summary>Выносные: 0 — по направлению полотна (аксонометрия), 1 — под 90° к размерной, 2 — вертикально; числа — вдоль размерной.</summary>
    public int DimStyle { get; set; } = 2;   // выносные вертикально, числа вдоль размерных (картинка пользователя, 12.11.2026)

    /// <summary>Числа лежат на плоскости полотна, наклонены к зрителю (вдоль размерной).</summary>
    public bool LeanNumbers { get; set; } = true;

    /// <summary>Числа без наклона (как у стоек), а не вдоль размерной.</summary>
    public bool UprightNumbers { get; set; }

    /// <summary>Полотно лёжа: высота — вдоль экрана (крупно).</summary>
    public bool Horizontal { get; set; }

    /// <summary>Лёжа: насколько сверху смотрим (0 — сбоку, 90 — прямо сверху) и насколько сбоку (0 — прямо от кромки с петлями), °.</summary>
    public double ElevationDeg { get; set; } = 20;
    public double AzimuthDeg { get; set; } = 145;   // вариант «Г» (сверху 20°, сбоку 35°), верх полотна — слева; ровно — размеры, а не полотно (пользователь, 12.11.2026)

    public static readonly DependencyProperty ColoredProperty = DependencyProperty.Register(nameof(Colored), typeof(bool), typeof(LeafSchemeView),
        new PropertyMetadata(false, (d, _) => ((LeafSchemeView)d).Recolor()));

    public static readonly DependencyProperty LeafColorProperty = DependencyProperty.Register(nameof(LeafColor), typeof(string), typeof(LeafSchemeView),
        new PropertyMetadata("", (d, _) => ((LeafSchemeView)d).Recolor()));

    public static readonly DependencyProperty HingeColorProperty = DependencyProperty.Register(nameof(HingeColor), typeof(string), typeof(LeafSchemeView),
        new PropertyMetadata("", (d, _) => ((LeafSchemeView)d).Recolor()));

    /// <summary>Цвет включён: полотно — краской полотна, петли — краской петель; выключен — серое, как на схеме чертежа.</summary>
    public bool Colored { get => (bool)GetValue(ColoredProperty); set => SetValue(ColoredProperty, value); }

    /// <summary>Краска полотна, «#RRGGBB».</summary>
    public string LeafColor { get => (string)GetValue(LeafColorProperty); set => SetValue(LeafColorProperty, value); }

    /// <summary>Краска петель, «#RRGGBB».</summary>
    public string HingeColor { get => (string)GetValue(HingeColorProperty); set => SetValue(HingeColorProperty, value); }

    private void Recolor()
    {
        _model = null;
        Layout();
    }

    public LeafSchemeView()
    {
        Background = Brushes.Transparent;   // наведение — по всей картинке
        _overlay = new Overlay(this);
        Children.Add(_views);
        Children.Add(_overlay);
        SizeChanged += (_, _) => Layout();
    }

    /// <summary>Полотно (сетки детали), петли «мама» с платиками (рисуются вместе с ним), платики по петлям (их низ — отметки
    /// петель), полотно без отгибов (ширина, высота — расчёт программы), мм.</summary>
    public void Show(IReadOnlyList<RawMesh> leaf, IReadOnlyList<RawMesh> hinges, IReadOnlyList<IReadOnlyList<RawMesh>> plates,
                     double bodyWidthMm, double bodyHeightMm)
    {
        _leaf = leaf; _hinges = hinges; _plates = plates; _bodyWidth = bodyWidthMm; _bodyHeight = bodyHeightMm;
        _model = null;
        Layout();
    }

    private Model3DGroup? _model;
    private Scheme? _scheme;

    // оси полотна: высота (к верху сцены), ширина, глубина (к петлям); габарит полотна по ним, мм
    private sealed record Axes(Point3D Center, Vector3D H, Vector3D W, Vector3D D, double Height, double Width, double Depth);

    private sealed record ViewRect(Rect Box, Vector3D Look, Vector3D Up, Point3D Center, double K)
    {
        /// <summary>Вид по направлению look; up — к нему перпендикулярно (камера и размеры считают одинаково).</summary>
        public static ViewRect Of(Rect box, Vector3D look, Vector3D up, Point3D center, double k)
        {
            look.Normalize();
            up -= Vector3D.DotProduct(up, look) * look;
            up.Normalize();
            return new ViewRect(box, look, up, center, k);
        }

        public Vector3D Right { get { var r = Vector3D.CrossProduct(Look, Up); r.Normalize(); return r; } }

        public Point Map(Point3D p)
        {
            var d = p - Center;
            return new Point(Box.X + Box.Width / 2 + Vector3D.DotProduct(d, Right) * 1000 * K, Box.Y + Box.Height / 2 - Vector3D.DotProduct(d, Up) * 1000 * K);
        }
    }

    private sealed record Scheme(Axes A, ViewRect Front);


    // «верх» экрана: стоя — верх полотна; лёжа — полотно лежит лицом вверх, как на столе (верх — нормаль лица)
    private Vector3D ScreenUp(Axes a) => Horizontal ? a.D : a.H;

    private Vector3D FrontLook(Axes a)
    {
        if (Horizontal)
        {
            // лёжа: смотрим сверху под углом ElevationDeg; AzimuthDeg 0 — со стороны кромки с петлями, 180 — с другой (верх полотна — слева)
            double e = ElevationDeg * Math.PI / 180, az = AzimuthDeg * Math.PI / 180;
            var forward = -a.W * Math.Cos(az) + a.H * Math.Sin(az);
            return -a.D * Math.Sin(e) + forward * Math.Cos(e);
        }
        var up = ScreenUp(a);
        var right = Vector3D.CrossProduct(-a.D, up);
        right.Normalize();
        double t = 30 * Math.PI / 180, l = 12 * Math.PI / 180;
        // стоя: замковой кромкой к зрителю (пользователь: «разверни замковой ко мне») — поворот на 30°, смотрим чуть сверху — 12°
        return -a.D * Math.Cos(t) + right * Math.Sin(t) - up * Math.Sin(l);
    }

    private Axes? AxesOf()
    {
        if (PartDimensions.LeafAxes(_leaf) is not { } s) return null;   // без полного разбора детали: он шёл 23 с
        var h = s.H;
        var w = s.W;
        var d = s.D;
        // глубина — к платикам петель (вид — со стороны петель, как на схеме)
        var plate = _plates.SelectMany(g => g).SelectMany(m => m.Triangles).ToList();
        if (plate.Count > 0 && Vector3D.DotProduct(new Point3D(plate.Average(p => p.X), plate.Average(p => p.Y), plate.Average(p => p.Z)) - s.Center, d) < 0) d = -d;
        // ширина — так, чтобы оси были правыми (вид не зеркальный)
        if (Vector3D.DotProduct(Vector3D.CrossProduct(w, h), d) < 0) w = -w;
        return new Axes(s.Center, h, w, d, s.Height, s.Width, s.Depth);
    }

    private void Layout()
    {
        _views.Children.Clear();
        _scheme = null;
        if (AxesOf() is not { } a || ActualWidth < 50 || ActualHeight < 50) { _overlay.InvalidateVisual(); return; }
        // поля — под размеры (рядами): петли и высота полотна — у кромки с петлями
        int marks = PartDimensions.LeafHingeMarks(_leaf, _plates).Count;
        double label = LabelSize, near = label * 4, far = label * (2.2 * (marks + 2) + 2);
        double left, right, top, bottom;
        if (!ShowDims) left = right = top = bottom = label;
        else if (Horizontal) left = right = top = bottom = label * (2.2 * Math.Max(2, marks) + 3);   // по два и больше рядов размеров у каждой кромки
        else { left = near; right = far; top = near; bottom = near; }
        var probe = ViewRect.Of(Rect.Empty, FrontLook(a), ScreenUp(a), a.Center, 1);
        var corners = (from h in new[] { -1, 1 } from w in new[] { -1, 1 } from d in new[] { -1, 1 }
                       select a.Center + a.H * (h * a.Height / 2000) + a.W * (w * a.Width / 2000) + a.D * (d * a.Depth / 2000)).ToList();
        double Extent(Vector3D axis) => (corners.Max(c => Vector3D.DotProduct(c - a.Center, axis)) - corners.Min(c => Vector3D.DotProduct(c - a.Center, axis))) * 1000;
        double frontW = Extent(probe.Right), frontH = Extent(probe.Up);
        // полотно — с запасом (пользователь: «уменьши полотно, чтобы помещалось в основной экран»)
        double k = Math.Min((ActualWidth - left - right) / frontW, (ActualHeight - top - bottom) / frontH) * (ShowDims ? 0.8 : 0.92) * Zoom;
        if (k <= 0) { _overlay.InvalidateVisual(); return; }
        double fw = frontW * k, fh = frontH * k;
        var box = new Rect(left + (ActualWidth - left - right - fw) / 2, top + (ActualHeight - top - bottom - fh) / 2, fw, fh);
        var front = ViewRect.Of(box, FrontLook(a), ScreenUp(a), a.Center, k);
        _scheme = new Scheme(a, front);
        _model ??= Model();
        _views.Children.Add(Shadow(a, front));
        _views.Children.Add(Viewport(front));
        _overlay.InvalidateVisual();
    }

    // тень (пользователь: «добавь тени»): силуэт полотна на плоскости под ним (лёжа — на «столе», стоя — на стене за ним), размыт,
    // сдвинут от света (свет — сверху-слева)
    private UIElement Shadow(Axes a, ViewRect v)
    {
        double h = a.Height / 2000, w = a.Width / 2000, below = a.Depth / 1000 + 0.02;
        var back = a.Center - a.D * (a.Depth / 2000 + below);
        var corners = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }
            .Select(c => v.Map(back + a.H * (c.Item1 * h) + a.W * (c.Item2 * w))).ToList();
        double dx = LabelSize * 0.9, dy = LabelSize * 1.2;
        var poly = new System.Windows.Shapes.Polygon
        {
            Points = new PointCollection(corners.Select(p => new Point(p.X + dx, p.Y + dy))),
            Fill = new SolidColorBrush(Color.FromArgb(0x55, 0x10, 0x12, 0x16)),
            Effect = new System.Windows.Media.Effects.BlurEffect { Radius = LabelSize * 1.6, KernelType = System.Windows.Media.Effects.KernelType.Gaussian },
            IsHitTestVisible = false,
        };
        return poly;
    }

    // полотно и петли — одна модель
    private Model3DGroup Model()
    {
        var group = new Model3DGroup();
        // полотно — серое, петли — тёмные (или краской); объём — от света вида
        group.Children.Add(new AmbientLight(Color.FromRgb(0x58, 0x58, 0x58)));
        static Color? Hex(string hex) { try { return (Color)ColorConverter.ConvertFromString(hex); } catch (FormatException) { return null; } }
        var leafColor = Colored && LeafColor.Length > 0 && Hex(LeafColor) is { } lc ? lc : Color.FromRgb(0xA4, 0xA6, 0xA9);
        var hingeColor = Colored && HingeColor.Length > 0 && Hex(HingeColor) is { } hc ? hc : Color.FromRgb(0x3C, 0x3F, 0x44);
        void Add(IReadOnlyList<Point3D> triangles, Color color)
        {
            if (triangles.Count < 3) return;
            var mesh = new MeshGeometry3D { Positions = new Point3DCollection(triangles) };
            for (int i = 0; i < triangles.Count; i++) mesh.TriangleIndices.Add(i);
            mesh.Freeze();
            var material = new DiffuseMaterial(new SolidColorBrush(color));
            material.Freeze();
            group.Children.Add(new GeometryModel3D(mesh, material) { BackMaterial = material });
        }
        // полотно: снаружи — краска, внутри — металл, как у стоек (пользователь: «внутри цвет метал»)
        var center = PartDimensions.LeafAxes(_leaf)?.Center;
        foreach (var m in _leaf)
        {
            if (!Colored || center is not { } c) { Add(m.Triangles, leafColor); continue; }
            var inner = PaintSides.LeafInner(m.Triangles, c);
            var painted = new List<Point3D>(); var bare = new List<Point3D>();
            for (int t = 0; t < inner.Length; t++)
                (inner[t] ? bare : painted).AddRange([m.Triangles[3 * t], m.Triangles[3 * t + 1], m.Triangles[3 * t + 2]]);
            Add(painted, leafColor);
            Add(bare, PaintSides.BareMetal);
        }
        foreach (var m in _hinges) Add(m.Triangles, hingeColor);
        group.Freeze();
        return group;
    }

    // вид: Viewport3D с ортогональной камерой; поле в 12 px вокруг — петли выступают за полотно
    private Viewport3D Viewport(ViewRect v)
    {
        const double pad = 12;
        var box = new Rect(v.Box.X - pad, v.Box.Y - pad, v.Box.Width + 2 * pad, v.Box.Height + 2 * pad);
        var light = new Model3DGroup();
        light.Children.Add(_model!);
        // ключевой — точечный сверху-слева перед полотном: по лицу — переход света (объём); заполняющий — направленный сбоку
        // стоя полотно повёрнуто лицом вправо (замковой кромкой к зрителю) — свет справа, иначе лицо в тени
        light.Children.Add(new PointLight(Color.FromRgb(0xC8, 0xC8, 0xC8), v.Center - v.Look * 1.6 + v.Right * (Horizontal ? -0.9 : 0.9) + v.Up * 1.4) { Range = 50 });
        light.Children.Add(new DirectionalLight(Color.FromRgb(0x30, 0x30, 0x30), v.Look - 0.8 * v.Right + 0.2 * v.Up));
        var camera = new OrthographicCamera(v.Center - v.Look * 10, v.Look, v.Up, box.Width / v.K / 1000);
        var view = new Viewport3D { Camera = camera, Width = box.Width, Height = box.Height, ClipToBounds = true };
        view.Children.Add(new ModelVisual3D { Content = light });
        Canvas.SetLeft(view, box.X);
        Canvas.SetTop(view, box.Y);
        return view;
    }

    private static string Mm(double v) => v.ToString("0.#", CultureInfo.GetCultureInfo("ru-RU"));

    /// <summary>Размеры: выносные, размерная со стрелками вдоль своей кромки, подпись над ней (по направлению линии).</summary>
    private sealed class Overlay(LeafSchemeView owner) : FrameworkElement
    {
        // как у стоек крупно (ProfileFocusView): размерная — тёмная полупрозрачная, выносные — светлее, стрелки 9 × 3,2, числа —
        // Segoe UI полужирный, с белой обводкой (пользователь: «всё сделать в стиле стоек»)
        private static readonly Pen Line = FrozenPen(Color.FromArgb(0xC0, 0x17, 0x1A, 0x20), 1.1);
        private static readonly Pen Ext = FrozenPen(Color.FromArgb(0x70, 0x17, 0x1A, 0x20), 0.8);
        private static readonly Brush Ink = Frozen(Color.FromRgb(0x17, 0x1A, 0x20));
        private static readonly Pen HaloPen = MakeHalo();
        private static readonly Typeface Font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        private static Pen MakeHalo()
        {
            var p = new Pen(Brushes.White, 3.5) { LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        // число с белой обводкой — читается и поверх полотна, и поверх линий
        private static void Halo(DrawingContext dc, FormattedText text, Point at)
        {
            var g = text.BuildGeometry(at);
            dc.DrawGeometry(null, HaloPen, g);
            dc.DrawGeometry(Ink, null, g);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (owner._scheme is not { } s || !owner.ShowDims) return;
            var a = s.A;
            var f = s.Front;
            Point3D At(double h, double w, double d) => a.Center + a.H * (h / 1000) + a.W * (w / 1000) + a.D * (d / 1000);
            double H2 = a.Height / 2, W2 = a.Width / 2, D2 = a.Depth / 2;
            var L = owner.LabelSize;
            double row = L * 2.1;   // размеры — рядом с кромками, ряды — чтобы подпись не упиралась в следующую линию
            // размеры не пересекаются: у каждой кромки — короткий ближе, длинный дальше (выносные длинного — снаружи короткого)
            // только числа (пользователь: «оставь только цифры»): габарит по высоте — у ближней кромки, по ширине — у торца
            Dim(dc, f, At(-H2, -W2, D2), At(H2, -W2, D2), -a.W, row + L * 2.4, Mm(a.Height), textOver: true);   // число — между линией и кромкой: место под него
            Dim(dc, f, At(H2, -W2, D2), At(H2, W2, D2), a.H, row, Mm(a.Width));
            // кромка с петлями: от верха полотна до низа платика каждой петли, рядами (ближняя петля — ближе)
            double off = row;
            foreach (var x in PartDimensions.LeafHingeMarks(owner._leaf, owner._plates))
            {
                Dim(dc, f, At(H2, W2, D2), At(H2 - x, W2, D2), a.W, off, Mm(x));
                off += row;
            }
            // толщина полотна — не размером, а надписью «S = 55» (пользователь, 12.11.2026: «вместо размера 55 просто S =»): над
            // углом без петель, выше размера ширины (внизу число попадало на подсказку «Esc — назад»)
            var thick = new FormattedText($"S = {Mm(a.Depth)}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Font, L, Ink,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var corner = f.Map(At(H2, -W2, 0));
            Halo(dc, thick, new Point(corner.X - thick.Width / 2, corner.Y - row * 2 - thick.Height / 2));
        }

        // размер от p1 до p2: линия — параллельно им, отнесена наружу (out — направление в модели) на off px
        private void Dim(DrawingContext dc, ViewRect v, Point3D p1, Point3D p2, Vector3D outward, double off, string label, bool flatText = false, bool textOver = false)
        {
            Point a = v.Map(p1), b = v.Map(p2);
            var n = v.Map(p1 + outward * 0.01) - a;
            if (n.Length < 1e-6) return;
            n.Normalize();
            var along = b - a;
            if (along.Length < 2) return;
            // вдоль своей кромки, рядом с ней (пользователь: «как красные линии — просто подставь размер»): размерная — параллельно
            // кромке, выносные — перпендикулярно; значение — настоящее (из модели)
            // выносные — по направлению самого полотна (outward в модели, на экране — n), как в аксонометрии: не вкось к полотну
            var unit = along; unit.Normalize();
            var normal = new Vector(-unit.Y, unit.X);
            if (Vector.Multiply(normal, n) < 0) normal = -normal;
            // направление выносных: по полотну / под 90° к размерной / вертикально (размерная почти вертикальна — горизонтально)
            var perp = owner.DimStyle switch
            {
                1 => normal,
                2 => Math.Abs(unit.Y) > 0.8 ? new Vector(Math.Sign(normal.X == 0 ? 1 : normal.X), 0) : new Vector(0, Math.Sign(normal.Y == 0 ? 1 : normal.Y)),
                _ => n,
            };
            // отнести на off по нормали к размерной: вдоль выносных — на off / sin(угла между ними и кромкой)
            double sin = Math.Abs(unit.X * perp.Y - unit.Y * perp.X);
            double reach = off / Math.Max(sin, 0.35);
            Point la = a + perp * reach, lb = b + perp * reach;
            // подпись — от размерной наружу по нормали к ней (над линией, а не вдоль выносных)
            var side = new Vector(-unit.Y, unit.X);
            if (Vector.Multiply(side, n) < 0) side = -side;
            if (owner.DimStyle == 3)
            {
                // по экрану: размерная — горизонтально или вертикально (вдоль чего кромка больше), выносные — под 90° к ней
                if (Math.Abs(unit.X) >= Math.Abs(unit.Y))
                {
                    double dir = n.Y >= 0 ? 1 : -1, y = (dir > 0 ? Math.Max(a.Y, b.Y) : Math.Min(a.Y, b.Y)) + dir * off;
                    la = new Point(a.X, y); lb = new Point(b.X, y); perp = new Vector(0, dir); side = perp;
                }
                else
                {
                    double dir = n.X >= 0 ? 1 : -1, x = (dir > 0 ? Math.Max(a.X, b.X) : Math.Min(a.X, b.X)) + dir * off;
                    la = new Point(x, a.Y); lb = new Point(x, b.Y); perp = new Vector(dir, 0); side = perp;
                }
                dc.DrawLine(Ext, a + perp * 3, la + perp * 4);
                dc.DrawLine(Ext, b + perp * 3, lb + perp * 4);
                Arrowed(dc, la, lb);
                if (flatText)
                {
                    // глубина — число горизонтально, справа от размерной (пользователь: «55 разверни гориз.»)
                    var t = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Font, owner.LabelSize, Ink,
                        VisualTreeHelper.GetDpi(this).PixelsPerDip);
                    var mid = new Point((la.X + lb.X) / 2, (la.Y + lb.Y) / 2);
                    Halo(dc, t, new Point(side.X >= 0 ? mid.X + 6 : mid.X - 6 - t.Width, mid.Y - t.Height / 2));
                }
                else Text(dc, label, new Point((la.X + lb.X) / 2, (la.Y + lb.Y) / 2), side);
                return;
            }
            dc.DrawLine(Ext, a + perp * 3, la + perp * 4);
            dc.DrawLine(Ext, b + perp * 3, lb + perp * 4);
            Arrowed(dc, la, lb);
            if (flatText)
            {
                // короткий размер (глубина) — подпись горизонтально, снаружи (пользователь: «55 разверни гориз.»)
                var t = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Font, owner.LabelSize, Ink,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                var mid = new Point((la.X + lb.X) / 2, (la.Y + lb.Y) / 2) + side * (t.Width / 2 + 6);
                Halo(dc, t, new Point(mid.X - t.Width / 2, mid.Y - t.Height / 2));
                return;
            }
            // textOver — число над линией (между ней и полотном), как у размеров с другой стороны (пользователь: «да, над линией»)
            if (owner.LeanNumbers && owner.Horizontal && !owner.UprightNumbers)   // «на зрителя» — у лежачего полотна; стоя — вдоль линии
            {
                // число стоит на размерной, как на ребре (пользователь: «наклони на меня цифры», «подыми на 90»): строка — вдоль
                // размерной, высота — по нормали к лицу полотна (вертикаль, когда полотно лежит)
                var e3 = p2 - p1; e3.Normalize();
                // вниз по высоте числа: лёжа — против нормали лица (число стоит на ребре), стоя — вниз по полотну
                var o3 = owner.Horizontal ? -owner._scheme!.A.D : -owner._scheme!.A.H;
                Vector sa = v.Map(p1 + e3 * 0.01) - a, sp = v.Map(p1 + o3 * 0.01) - a;
                if (sa.X < 0 || (Math.Abs(sa.X) < 1e-9 && sa.Y > 0)) sa = -sa;
                if (sp.Y < 0) sp = -sp;
                Lean(dc, label, new Point((la.X + lb.X) / 2, (la.Y + lb.Y) / 2), textOver ? -side : side, sa, sp);
            }
            else Text(dc, label, new Point((la.X + lb.X) / 2, (la.Y + lb.Y) / 2), textOver ? -side : side);
        }

        private static void Arrowed(DrawingContext dc, Point a, Point b)
        {
            dc.DrawLine(Line, a, b);
            var d = b - a;
            if (d.Length < 1) return;
            d.Normalize();
            var n = new Vector(-d.Y, d.X);
            foreach (var (p, dir) in new[] { (a, d), (b, -d) })
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(p, true, true);
                    c.LineTo(p + dir * 9 + n * 3.2, true, false);
                    c.LineTo(p + dir * 9 - n * 3.2, true, false);
                }
                g.Freeze();
                dc.DrawGeometry(Line.Brush, null, g);
            }
        }

        // подпись по центру в точке, вдоль линии (читается слева направо или снизу вверх)
        // число — параллельно размерной (пользователь: «размеры параллельно линиям»), читается слева направо или снизу вверх; от
        // середины линии — наружу (side) на полвысоты числа и зазор
        private void Text(DrawingContext dc, string s, Point mid, Vector side)
        {
            var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Font, owner.LabelSize, Ink,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (owner.UprightNumbers)
            {
                // без наклона: прямоугольник числа — целиком снаружи линии
                var up = mid + side * (Math.Abs(side.X) * t.Width / 2 + Math.Abs(side.Y) * t.Height / 2 + 4);
                Halo(dc, t, new Point(up.X - t.Width / 2, up.Y - t.Height / 2));
                return;
            }
            var at = mid + side * (t.Height / 2 + 3);
            double angle = Math.Atan2(side.X, -side.Y) * 180 / Math.PI;   // линия ⟂ side
            if (angle > 89) angle -= 180;
            if (angle <= -91) angle += 180;
            dc.PushTransform(new RotateTransform(angle, at.X, at.Y));
            Halo(dc, t, new Point(at.X - t.Width / 2, at.Y - t.Height / 2));
            dc.Pop();
        }

        // число на плоскости: локальные оси текста — along (строка) и toward (вниз по строке, к зрителю), в масштабе строки
        private void Lean(DrawingContext dc, string s, Point mid, Vector side, Vector along, Vector toward)
        {
            var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Font, owner.LabelSize, Ink,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double len = along.Length;
            if (len < 1e-9) return;
            var x = along / len;
            var y = toward / len;   // сжатие высоты — как у полотна по этому направлению
            // читаемость: высота — не меньше 60% и не больше полной; наклон (направление к зрителю) — как у полотна
            if (y.Length < 1e-9) y = new Vector(-x.Y, x.X);
            y = y / y.Length * Math.Clamp(y.Length, 0.6, 1.0);
            // от линии — наружу на высоту числа на экране
            double h = Math.Abs(Vector.Multiply(y * t.Height, side)) / 2 + 3;
            var at = mid + side * h;
            var m = new Matrix(x.X, x.Y, y.X, y.Y, at.X, at.Y);
            dc.PushTransform(new MatrixTransform(m));
            Halo(dc, t, new Point(-t.Width / 2, -t.Height / 2));
            dc.Pop();
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static Pen FrozenPen(Color c, double w) { var p = new Pen(Frozen(c), w); p.Freeze(); return p; }
    }
}
