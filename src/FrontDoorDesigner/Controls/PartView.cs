using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Controls;

/// <summary>Деталь целиком (пластина, петля) по сеткам модели сцены: ортогональная изометрия, деталь повёрнута
/// лицом к зрителю, длинной стороной вдоль экрана (<see cref="PartMeshes.Frame"/>) — любая пластина в любой стойке выглядит одинаково.
/// Цвета — из модели. Поверх — размеры, как у профиля стойки: выносные и размерные линии, подписи мимо линий; крупно
/// подпись правимого размера — поле ввода. Картинка неподвижна: 3D перерисовывается только при новой модели или размере.</summary>
public sealed class PartView : Grid
{
    // взгляд сверху-справа, немного сбоку: видны и лицо детали, и её толщина
    private static readonly Vector3D View = Normalize(new Vector3D(-0.45, -0.6, -1));
    private static readonly Vector3D Right = Normalize(Vector3D.CrossProduct(View, new Vector3D(0, 1, 0)));
    private static readonly Vector3D ScreenUp = Vector3D.CrossProduct(Right, View);

    private readonly Viewport3D _view = new() { IsHitTestVisible = false };
    private readonly OrthographicCamera _camera = new() { LookDirection = View, UpDirection = ScreenUp };
    private readonly DimsDrawing _drawing;
    private readonly Canvas _labels = new();
    private readonly Dictionary<int, TextBox> _fields = new();
    private (double MinX, double MaxX, double MinY, double MaxY)? _span;
    private Func<Point3D, Point3D>? _map;   // точка сцены — в оси картинки (мм)
    private IReadOnlyList<PartDimLine> _dims = [];
    private IReadOnlyList<Point3D> _outline = [];   // точки детали (сцена, выборка) — линии размеров ставятся мимо её контура

    /// <summary>Введён размер: номер размера детали, было, введено — мм.</summary>
    public event Action<int, double, double>? DimCommitted;

    public PartView()
    {
        Background = Brushes.Transparent;   // наведение и щелчок ловятся по всей картинке, не только по детали
        _view.Camera = _camera;
        _drawing = new DimsDrawing(this);
        Children.Add(_view);
        Children.Add(_drawing);
        Children.Add(_labels);
        SizeChanged += (_, _) => Fit();
    }

    /// <summary>Стоя: длинная сторона — вверх (петля), верх — как в модели.</summary>
    public bool Upright { get; set; }

    /// <summary>Доля окна, которую занимает деталь (с размерами — меньше: место подписям).</summary>
    public double Fill { get; set; } = 0.8;

    /// <summary>Размеры правятся на рисунке (крупно); иначе только подписи.</summary>
    public bool Editable { get; set; }

    /// <summary>Кегль подписей размеров.</summary>
    public double LabelSize { get; set; } = 15;

    // оси детали, контур и 3D-сетки картинки — из памяти, пока сетки детали те же (MeshMemo): считать заново — сотни
    // миллисекунд на картинку, а перекраска и толщина краски сетку не меняют; цвет — накладывается каждый раз
    private sealed record Picture(Point3D C, Vector3D U, Vector3D V, Vector3D Face, List<Point3D> Outline, MeshGeometry3D[] Meshes,
        (double MinX, double MaxX, double MinY, double MaxY) Span);

    /// <summary>Картинку детали — заранее, в фоновом потоке (оси, контур, сетки): окно потом только накладывает цвет.</summary>
    public static void Prepare(IReadOnlyList<RawMesh> meshes, bool upright)
    {
        if (meshes.Sum(m => m.Triangles.Count) >= 3) PictureOf(meshes, upright);
    }

    private static Picture PictureOf(IReadOnlyList<RawMesh> meshes, bool upright) =>
        MeshMemo.Of($"картинка детали {upright}", MeshMemo.Keys(meshes), () => Build(meshes, upright));

    private static Picture Build(IReadOnlyList<RawMesh> meshes, bool upright)
    {
        var all = meshes.SelectMany(m => m.Triangles).ToList();
        // оси самой детали: лицо — к зрителю, длинная сторона — вдоль экрана (в сцене пластина может стоять под углом)
        var (c, u, v, face) = PartMeshes.Frame(all);
        if (upright)
        {
            (u, v) = (-v, u);                                   // поворот в плоскости экрана: длинная — вверх
            if (v.Y < 0) (u, v) = (-u, -v);                     // верх — как в модели сцены
        }
        Point3D Map(Point3D p)
        {
            var d = p - c;
            return new Point3D(Vector3D.DotProduct(d, u) * 1000, Vector3D.DotProduct(d, v) * 1000, Vector3D.DotProduct(d, face) * 1000);
        }
        int step = Math.Max(1, all.Count / 4000);
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        var geometries = new MeshGeometry3D[meshes.Count];
        for (int j = 0; j < meshes.Count; j++)
        {
            var m = meshes[j];
            // грани плоские — нормаль на треугольник, обе стороны окрашены
            var mesh = new MeshGeometry3D();
            for (int i = 0; i + 2 < m.Triangles.Count; i += 3)
            {
                var p0 = Map(m.Triangles[i]); var p1 = Map(m.Triangles[i + 1]); var p2 = Map(m.Triangles[i + 2]);
                var n = Vector3D.CrossProduct(p1 - p0, p2 - p0);
                if (n.LengthSquared < 1e-12) continue;
                // обход граней в сетках SolidWorks разный: грань — лицом к зрителю (обратную WPF освещает перевёрнутой нормалью)
                if (Vector3D.DotProduct(n, View) > 0) { (p1, p2) = (p2, p1); n = -n; }
                n.Normalize();
                int k = mesh.Positions.Count;
                mesh.Positions.Add(p0); mesh.Positions.Add(p1); mesh.Positions.Add(p2);
                mesh.Normals.Add(n); mesh.Normals.Add(n); mesh.Normals.Add(n);
                mesh.TriangleIndices.Add(k); mesh.TriangleIndices.Add(k + 1); mesh.TriangleIndices.Add(k + 2);
                foreach (var p in new[] { p0, p1, p2 })
                {
                    double x = Vector3D.DotProduct((Vector3D)p, Right), y = Vector3D.DotProduct((Vector3D)p, ScreenUp);
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
            }
            mesh.Freeze();
            geometries[j] = mesh;
        }
        return new Picture(c, u, v, face, all.Where((_, i) => i % step == 0).ToList(), geometries, (minX, maxX, minY, maxY));
    }

    public void Show(IReadOnlyList<RawMesh> meshes)
    {
        _view.Children.Clear();
        _span = null;
        _map = null;
        if (meshes.Sum(m => m.Triangles.Count) < 3) { _drawing.InvalidateVisual(); return; }
        var pic = PictureOf(meshes, Upright);
        _map = p =>
        {
            var d = p - pic.C;
            return new Point3D(Vector3D.DotProduct(d, pic.U) * 1000, Vector3D.DotProduct(d, pic.V) * 1000, Vector3D.DotProduct(d, pic.Face) * 1000);
        };
        _outline = pic.Outline;

        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(0x5C, 0x5C, 0x5C)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(0x90, 0x90, 0x90), View - 0.25 * ScreenUp + 0.15 * Right));   // почти от зрителя: лицо детали светлое, полки не пересвечены
        scene.Children.Add(new DirectionalLight(Color.FromRgb(0x40, 0x40, 0x40), -View + 0.4 * ScreenUp));                // мягкий контровой
        for (int j = 0; j < meshes.Count; j++)
        {
            if (pic.Meshes[j].TriangleIndices.Count == 0) continue;
            var color = meshes[j].Color;
            var material = new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(new SolidColorBrush(Lift(color))));
            material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 30));
            material.Freeze();
            var back = new DiffuseMaterial(new SolidColorBrush(Lift(color)));
            back.Freeze();
            scene.Children.Add(new GeometryModel3D(pic.Meshes[j], material) { BackMaterial = back });
        }
        scene.Freeze();
        _view.Children.Add(new ModelVisual3D { Content = scene });
        _span = pic.Span;
        Fit();
    }

    /// <summary>Размеры поверх детали (концы — в координатах сцены, той же модели, что в <see cref="Show"/>).</summary>
    public void ShowDims(IReadOnlyList<PartDimLine> dims)
    {
        _dims = dims;
        _drawing.InvalidateVisual();
    }

    // камера — по габариту детали на экране: деталь по центру, в Fill окна
    private void Fit()
    {
        if (_span is not { } s || ActualWidth < 2 || ActualHeight < 2) return;
        double w = Math.Max(1, s.MaxX - s.MinX), h = Math.Max(1, s.MaxY - s.MinY);
        _camera.Width = Math.Max(w, h * ActualWidth / ActualHeight) / Fill;
        var center = Right * ((s.MinX + s.MaxX) / 2) + ScreenUp * ((s.MinY + s.MaxY) / 2);
        _camera.Position = (Point3D)(center - View * 2000);
        _drawing.InvalidateVisual();
    }

    // точка сцены — на экране, в той же проекции, что и камера 3D
    private Point? Screen(Point3D scenePoint)
    {
        if (_map is null || _span is not { } s || ActualWidth < 2) return null;
        var q = (Vector3D)_map(scenePoint);
        double k = ActualWidth / _camera.Width;
        double cx = (s.MinX + s.MaxX) / 2, cy = (s.MinY + s.MaxY) / 2;
        return new Point(ActualWidth / 2 + (Vector3D.DotProduct(q, Right) - cx) * k, ActualHeight / 2 - (Vector3D.DotProduct(q, ScreenUp) - cy) * k);
    }

    private static string Format(double mm) => mm.ToString("0.##", Localization.Strings.Instance.Culture);

    // поля — на местах подписей правимых размеров; в поле с курсором не трогаем текст
    private void PlaceFields(IReadOnlyList<(int Dim, Rect Box, double Mm)> labels)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var seen = new HashSet<int>();
            foreach (var (dim, box, mm) in labels)
            {
                seen.Add(dim);
                if (!_fields.TryGetValue(dim, out var field))
                {
                    int index = dim;
                    _fields[dim] = field = DimFields.Create($"Размер детали {dim + 1}", LabelSize, Format, b => Commit(b, index));
                    _labels.Children.Add(field);
                }
                field.Visibility = Visibility.Visible;
                field.Tag = mm;
                if (!field.IsKeyboardFocusWithin) field.Text = Format(mm);
                field.Width = Math.Max(30, box.Width + 18);
                Canvas.SetLeft(field, box.X + box.Width / 2 - field.Width / 2);
                Canvas.SetTop(field, box.Y);
            }
            foreach (var (dim, field) in _fields)
                if (!seen.Contains(dim)) field.Visibility = Visibility.Collapsed;
        });
    }

    private void Commit(TextBox box, int dim)
    {
        if (box.Tag is not double was) return;
        if (DimFields.Parse(box.Text) is not { } mm) { box.Text = Format(was); return; }
        if (Math.Abs(was - mm) < 0.001) return;
        box.Tag = mm;   // повторный Commit (Enter, затем уход фокуса) не пишет второй раз
        DimCommitted?.Invoke(dim, was, mm);
    }

    /// <summary>Выход по Esc: введённое, но не подтверждённое Enter, не уходит в модель.</summary>
    public void CancelEdit()
    {
        foreach (var field in _fields.Values.Where(f => f.IsKeyboardFocusWithin))
        {
            if (field.Tag is double was) field.Text = Format(was);
            System.Windows.Input.Keyboard.ClearFocus();
        }
    }

    /// <summary>Есть ли поле с курсором (правка ещё не закончена).</summary>
    public bool IsEditing => _fields.Values.Any(f => f.IsKeyboardFocusWithin);

    // тёмные RAL в 3D почти чёрные — чуть светлее, как у профиля
    private static Color Lift(Color c) => Color.FromRgb((byte)Math.Min(255, c.R + 26), (byte)Math.Min(255, c.G + 26), (byte)Math.Min(255, c.B + 28));

    private static Vector3D Normalize(Vector3D v) { v.Normalize(); return v; }

    /// <summary>Размеры поверх 3D: выносные и размерные линии со стрелками, подписи — мимо всех линий (<see cref="LabelPlacement"/>).</summary>
    private sealed class DimsDrawing : FrameworkElement
    {
        private static readonly Brush Ink = Frozen(Color.FromRgb(0x17, 0x1A, 0x20));
        private static readonly Pen DimPen = FrozenPen(Frozen(Color.FromArgb(0xC0, 0x17, 0x1A, 0x20)), 1.1);
        private static readonly Pen ExtPen = FrozenPen(Frozen(Color.FromArgb(0x70, 0x17, 0x1A, 0x20)), 0.8);
        private readonly PartView _owner;

        public DimsDrawing(PartView owner)
        {
            _owner = owner;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var o = _owner;
            var dims = o.Editable ? o._dims : o._dims.Where(d => d.Overall).ToList();
            var fields = new List<(int, Rect, double)>();
            var placed = new List<(Point A, Point B, Vector N)>();
            var lines = new List<(Point A, Point B)>();
            var drawn = new List<(PartDimLine Dim, Point A, Point B, Vector N, (Point, Point)[] Ext)>();
            // линии: снаружи детали — с отступом наружу, на детали (отверстия) — по месту; параллельные рядом — рядами
            foreach (var d in dims.OrderBy(d => (d.B - d.A).Length))
            {
                if (o.Screen(d.A) is not { } a || o.Screen(d.B) is not { } b || o.Screen(d.A + d.Out * 0.001) is not { } ao) continue;
                var n = ao - a;
                if (n.Length < 1e-6) n = new Vector(0, 1); else n.Normalize();
                double off = d.Inside ? 0 : Math.Max(22, Clearance(o, a, b, n) + 14);
                while (!d.Inside && placed.Any(p => Near(p, a + n * off, b + n * off))) off += 20;
                Point la = a + n * off, lb = b + n * off;
                placed.Add((la, lb, n));
                (Point, Point)[] ext = off > 0 ? [(a + n * 3, la + n * 5), (b + n * 3, lb + n * 5)] : [];
                lines.AddRange(ext);
                lines.Add((la, lb));
                drawn.Add((d, la, lb, n, ext));
            }
            // выносные — тоньше, размерные — со стрелками
            foreach (var (_, la, lb, _, ext) in drawn)
            {
                foreach (var (e0, e1) in ext) dc.DrawLine(ExtPen, e0, e1);
                dc.DrawLine(DimPen, la, lb);
                Arrow(dc, lb, la);
                Arrow(dc, la, lb);
            }
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var taken = new List<Rect>();
            foreach (var (d, la, lb, n, _) in drawn)
            {
                var text = new FormattedText(Format(d.Mm), Localization.Strings.Instance.Culture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), o.LabelSize, Ink, dpi);
                var box = LabelPlacement.Place(la, lb, n, new Size(text.Width + 4, text.Height), lines, taken);
                taken.Add(box);
                if (o.Editable) fields.Add((d.Dim, box, d.Mm));
                // число — просто тёмным по панели, без белой обводки (пользователь: «размер стоит на белом фоне, убери»)
                else dc.DrawText(text, new Point(box.X + 2, box.Y));
            }
            o.PlaceFields(fields);
        }

        // насколько деталь на экране выходит наружу (по n) за отрезок a–b в его пределах: размерная линия — дальше
        private static double Clearance(PartView o, Point a, Point b, Vector n)
        {
            var along = b - a;
            double len = along.Length;
            if (len < 1) return 0;
            along /= len;
            double reach = 0;
            foreach (var p in o._outline)
            {
                if (o.Screen(p) is not { } q) continue;
                double t = (q - a) * along;
                if (t < -2 || t > len + 2) continue;
                reach = Math.Max(reach, (q - a) * n);
            }
            return reach;
        }

        // размерная линия легла на уже поставленную (параллельно и внахлёст, ближе 8 px)
        private static bool Near((Point A, Point B, Vector N) p, Point a, Point b)
        {
            var d1 = p.B - p.A; var d2 = b - a;
            if (d1.Length < 1 || d2.Length < 1) return false;
            d1.Normalize(); d2.Normalize();
            if (Math.Abs(Vector.CrossProduct(d1, d2)) > 0.1) return false;
            double dist = Math.Abs(Vector.CrossProduct(d1, a - p.A));
            if (dist > 8) return false;
            double t0 = (a - p.A) * d1, t1 = (b - p.A) * d1, len = (p.B - p.A).Length;
            return Math.Max(t0, t1) > 0 && Math.Min(t0, t1) < len;
        }

        private static void Arrow(DrawingContext dc, Point from, Point tip)
        {
            var v = tip - from;
            if (v.Length < 1) return;
            v.Normalize();
            var n = new Vector(-v.Y, v.X);
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(tip, true, true);
                ctx.LineTo(tip - v * 9 + n * 3.2, true, false);
                ctx.LineTo(tip - v * 9 - n * 3.2, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(DimPen.Brush, null, g);
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static Pen FrozenPen(Brush b, double w) { var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
    }
}
