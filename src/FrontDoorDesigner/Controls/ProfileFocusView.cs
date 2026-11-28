using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Controls;

/// <summary>Профиль стойки или порога крупно (задержать мышь на картинке на главном экране и щёлкнуть): короткий отрезок из сетки
/// модели в изометрии (настоящее 3D, ортогональная камера), сечение — оранжевым контуром, толщина листа — выноской,
/// размеры полок — у своих полок; подпись правимой полки — поле ввода (щелчок — правка, Enter — в модель).
/// Геометрия — та же, что пришла из SolidWorks.</summary>
public sealed class ProfileFocusView : Grid
{
    private readonly ShadowDrawing _shadow = new();
    private readonly Viewport3D _view = new() { IsHitTestVisible = false, ClipToBounds = false };
    private readonly SliceDrawing _drawing;
    private readonly Canvas _labels = new() { IsHitTestVisible = true };
    private readonly Dictionary<int, TextBox> _fields = new();
    private Func<int, int, bool> _editable = (_, _) => false;
    private Func<int, int, double?> _shown = (_, _) => null;

    /// <summary>Введён размер полки: номер полки в срезе, всего полок, было на экране, введено — мм.</summary>
    public event Action<int, int, double, double>? FlangeCommitted;

    public ProfileFocusView()
    {
        Background = Brushes.Transparent;   // 3D и рисунок щелчков не ловят: без фона наведение и щелчок по картинке стойки проходили мимо
        _drawing = new SliceDrawing(_view, _shadow, i => _drawing!.Slot(i) is var (n, c) && _editable(n, c), i => _drawing!.Slot(i) is var (n, c) ? _shown(n, c) : null, PlaceFields, () => Compact);
        Children.Add(_shadow);
        Children.Add(_view);
        Children.Add(_drawing);
        Children.Add(_labels);
    }

    public ProfileKind Kind { get; private set; }

    /// <summary>Картинка детали в панели: тот же срез и ракурс, без полок и полей ввода — только габарит профиля
    /// (ширина и глубина) и толщина листа; без своей тени (она у панели).</summary>
    public bool Compact { get; set; }

    /// <summary>Покраску и сетки картинки по срезу — заранее, в фоновом потоке: окно потом берёт их из памяти.</summary>
    public static void Prepare(SliceResult slice)
    {
        if (slice.Triangles.Count >= 3) SliceDrawing.Prepare(slice);
    }

    /// <param name="editable">правится ли полка (номер, всего полок) — её подпись становится полем ввода</param>
    /// <param name="shown">своё значение подписи полки (номер, всего полок) вместо измеренного по срезу — высота порога
    /// наружная, с краской; null — измеренное</param>
    /// <param name="sheetMm">готовый лист: металл + краска с двух сторон — подпись «s = …» (0,5 + 0,1 + 0,1 = 0,7)</param>
    /// <param name="paintMm">краска с одной стороны: металл = sheetMm − 2·paintMm (геометрия полок, подгиб)</param>
    public void Show(SliceResult slice, Color color, ProfileKind kind, double sheetMm, Func<int, int, bool> editable, Func<int, int, double?>? shown = null,
        double paintMm = 0)
    {
        _shown = shown ?? ((_, _) => null);
        Kind = kind;
        _editable = editable;
        _drawing.Set(slice, color, sheetMm, kind, paintMm);
    }

    private static string Format(double mm) => mm.ToString("0.##", Localization.Strings.Instance.Culture);

    // поля — на местах подписей, после каждой отрисовки (подписи двигаются вместе с профилем); в поле с курсором не трогаем текст
    private void PlaceFields(IReadOnlyList<(int Index, Rect Box, double Mm)> labels)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var seen = new HashSet<int>();
            foreach (var (index, box, mm) in labels)
            {
                seen.Add(index);
                if (!_fields.TryGetValue(index, out var field))
                {
                    _fields[index] = field = Field(index);
                    _labels.Children.Add(field);
                }
                field.Visibility = Visibility.Visible;
                field.Tag = mm;
                if (!field.IsKeyboardFocusWithin) field.Text = Format(mm);
                field.Width = Math.Max(30, box.Width + 18);   // подложка — по числу (с полями 4 + 4), не шире
                Canvas.SetLeft(field, box.X + box.Width / 2 - field.Width / 2);
                Canvas.SetTop(field, box.Y);   // строка поля — там же, где была бы подпись
            }
            foreach (var (index, field) in _fields)
                if (!seen.Contains(index)) field.Visibility = Visibility.Collapsed;
        });
    }

    private TextBox Field(int index) => DimFields.Create($"Размер полки {index + 1}", 15, Format, box => Commit(box, index));

    /// <summary>Выход по Esc: введённое, но не подтверждённое Enter, не уходит в модель.</summary>
    public void CancelEdit()
    {
        foreach (var field in _fields.Values.Where(f => f.IsKeyboardFocusWithin))
        {
            if (field.Tag is double was) field.Text = Format(was);
            Keyboard.ClearFocus();
        }
    }

    private void Commit(TextBox box, int index)
    {
        if (box.Tag is not double was) return;
        string text = box.Text.Trim().Replace(',', '.');
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double mm) || mm <= 0)
        {
            box.Text = Format(was);   // не число — вернуть как было
            return;
        }
        if (Math.Abs(was - mm) < 0.05) return;
        box.Tag = mm;   // повторный Commit (Enter, затем уход фокуса) не пишет второй раз
        var (slot, count) = _drawing.Slot(index);
        FlangeCommitted?.Invoke(slot, count, was, mm);
    }

    /// <summary>Рисунок среза поверх 3D: сечение, размерные линии, толщина листа; камеру 3D ставит в тот же масштаб,
    /// что и свои линии (ортогональная проекция — линии и модель совпадают точно). Тень под профилем — свой слой снизу.</summary>
    /// <summary>Тень под профилем — под 3D, чтобы не ложилась на модель.</summary>
    private sealed class ShadowDrawing : FrameworkElement
    {
        private Point _center;
        private double _radius;
        private static readonly Brush Shade = MakeShade();

        public ShadowDrawing() => IsHitTestVisible = false;

        private static Brush MakeShade()
        {
            var b = new RadialGradientBrush(Color.FromArgb(0x55, 0, 0, 0), Color.FromArgb(0, 0, 0, 0));
            b.Freeze();
            return b;
        }

        public void Place(Point center, double radius)
        {
            if (center == _center && Math.Abs(radius - _radius) < 0.5) return;
            (_center, _radius) = (center, radius);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_radius > 0) dc.DrawEllipse(Shade, null, _center, _radius, _radius * 0.11);
        }
    }

    private sealed class SliceDrawing : FrameworkElement
    {
        private SliceResult? _slice;
        private double _sheet;     // готовый лист (с краской с двух сторон) — «s = …»
        private double _paint;     // краска с одной стороны
        private double Metal => Math.Max(0.3, _sheet - 2 * _paint);
        private readonly Viewport3D _view;
        private readonly OrthographicCamera _camera = new();
        private IReadOnlyList<(Point A, Point B)> _flanges = Array.Empty<(Point, Point)>();
        private IReadOnlyList<IReadOnlyList<Point>> _loops = Array.Empty<IReadOnlyList<Point>>();
        private readonly ShadowDrawing _shadow;
        private readonly Func<int, bool> _editable;
        private readonly Action<IReadOnlyList<(int Index, Rect Box, double Mm)>> _placed;
        // вид: сверху-справа-спереди (со стороны сечения); «вверх» — поперёк профиля (X среза)
        // ракурс: порог — как картинка в панели, «вверх» поперёк профиля (X среза); стойка — см. PostCamera
        // порог — тем же углом, что стойка (пользователь: «выровняй все детали под одним углом»): в своих осях сечения
        // (вправо, вверх, вдоль) — те же доли, что у PostCamera; было (-0.42, -0.62, -1) — почти с торца
        private static readonly (Vector3D View, Vector3D Up) SillCamera = (Normalize(new Vector3D(-0.45, -1, -0.6)), new Vector3D(1, 0, 0));
        // стойка — как вид в SolidWorks, который показал пользователь: дно внизу, полость открыта вверх (−X среза), стенка с
        // анкерными отверстиями сзади, стенка 41 спереди (−Y), срез справа; смотрим сверху-спереди в полость
        private static readonly (Vector3D View, Vector3D Up) PostCamera = (Normalize(new Vector3D(0.45, 1, -0.6)), new Vector3D(-1, 0, 0));
        // карточки в панели — повёрнуты к срезу (пользователь: «повернуть к срезу»): ~45° от боковой стороны вместо ~31°,
        // взгляд сверху — как в крупном виде (~21°); поднимать взгляд выше (было ~38°) — «не тот угол»
        private static readonly (Vector3D View, Vector3D Up) SillCardCamera = (Normalize(new Vector3D(-0.55, -1, -1)), new Vector3D(1, 0, 0));
        private static readonly (Vector3D View, Vector3D Up) PostCardCamera = (Normalize(new Vector3D(0.55, 1, -1)), new Vector3D(-1, 0, 0));
        private Vector3D View = SillCamera.View, Right, ScreenUp;
        private static readonly Brush Cut = Frozen(Color.FromRgb(0xF0, 0x8A, 0x24));
        private static readonly Brush SheetText = Frozen(Color.FromRgb(0xE0, 0x6A, 0x10));
        private static readonly Pen CutPen = FrozenPen(Cut, 2.4);
        private static readonly Pen SheetPen = FrozenPen(SheetText, 1.1);
        private static readonly Pen DimPen = FrozenPen(Frozen(Color.FromArgb(0xC0, 0x17, 0x1A, 0x20)), 1.1);
        private static readonly Pen ExtPen = FrozenPen(Frozen(Color.FromArgb(0x70, 0x17, 0x1A, 0x20)), 0.8);


        private readonly Func<bool> _compact;

        private readonly Func<int, double?> _shownMm;

        public SliceDrawing(Viewport3D view, ShadowDrawing shadow, Func<int, bool> editable, Func<int, double?> shownMm, Action<IReadOnlyList<(int Index, Rect Box, double Mm)>> placed, Func<bool> compact)
        {
            _shownMm = shownMm;
            _compact = compact;
            IsHitTestVisible = false;
            _view = view;
            _shadow = shadow;
            _editable = editable;
            _placed = placed;
            _view.Camera = _camera;
        }

        public int FlangeCount => _flanges.Count;

        // полка на рисунке → (номер, всего) для ролей ProfileFlanges: у стойки — по месту на сечении (ProfileSlice.PostSlots),
        // у порога — по порядку в цепочке
        private int[] _slots = Array.Empty<int>();
        public (int Index, int Count) Slot(int i) =>
            _kind == ProfileKind.Post ? (i < _slots.Length ? _slots[i] : -1, 8) : (i, _flanges.Count);

        public void Set(SliceResult slice, Color color, double sheetMm, ProfileKind kind, double paintMm = 0)
        {
            _paint = Math.Max(0, paintMm);
            _kind = kind;
            var (view, up) = (kind == ProfileKind.Post, _compact()) switch
            {
                (true, true) => PostCardCamera, (true, false) => PostCamera,
                (false, true) => SillCardCamera, _ => SillCamera,
            };
            View = view;
            Right = Normalize(Vector3D.CrossProduct(view, up));
            ScreenUp = Vector3D.CrossProduct(Right, View);
            _slice = slice;
            _sheet = sheetMm;
            _flanges = ProfileSlice.Flanges(slice, Metal);
            _slots = ProfileSlice.PostSlots(slice, _flanges);
            _loops = ProfileSlice.SectionLoops(slice.Outline);
            // настоящее 3D (буфер глубины, сглаживание) — Part
            // профиль — как в SolidWorks: грани с оцинковкой — некрашеный металл, остальные — краска (PaintSides.Painted)
            var (outerMesh, innerMesh) = Geometry(slice);
            var scene = new Model3DGroup();
            scene.Children.Add(new AmbientLight(Color.FromRgb(0x78, 0x78, 0x78)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(0xB0, 0xB0, 0xB0), View - 0.6 * ScreenUp + 0.3 * Right));   // от зрителя, сверху-слева
            scene.Children.Add(new DirectionalLight(Color.FromRgb(0x40, 0x40, 0x40), -View + 0.4 * ScreenUp));                // мягкий контровой
            scene.Children.Add(Part(outerMesh, Lift(color)));
            // некрашеный металл светлый и в тени (пользователь: «сделай внутри светлым как металл»): свечение + меньше рассеянного
            if (innerMesh.TriangleIndices.Count > 0) scene.Children.Add(Part(innerMesh, PaintSides.InnerColor(color), glow: true));
            _view.Children.Clear();
            _view.Children.Add(new ModelVisual3D { Content = scene });
            InvalidateVisual();
        }

        // покраска граней и сетки по срезу — из памяти, пока срез тот же (толщина и цвет меняют только подписи и материал;
        // считать заново — сотни миллисекунд на картинку, окно стояло на каждое нажатие толщины краски)
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<Point3D>, Tuple<MeshGeometry3D, MeshGeometry3D>> Geometries = new();

        public static void Prepare(SliceResult slice) => Geometry(slice);

        private static (MeshGeometry3D Outer, MeshGeometry3D Inner) Geometry(SliceResult slice)
        {
            var known = Geometries.GetValue(slice.Triangles, _ =>
            {
                // профиль — как в SolidWorks: грани с оцинковкой — некрашеный металл, остальные — краска; срез — от 0 до −длины
                var (outer, inner) = PaintSides.Painted(slice.Triangles, slice.Bare, axis: 2, mmPerUnit: 1, window: (slice.Triangles.Min(p => p.Z), 0));
                return Tuple.Create(Mesh(outer), Mesh(inner));
            });
            return (known.Item1, known.Item2);
        }

        // грани плоские — нормаль на треугольник
        private static MeshGeometry3D Mesh(IReadOnlyList<Point3D> triangles)
        {
            var mesh = new MeshGeometry3D();
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                var p0 = triangles[i]; var p1 = triangles[i + 1]; var p2 = triangles[i + 2];
                var n = Vector3D.CrossProduct(p1 - p0, p2 - p0);
                if (n.LengthSquared < 1e-12) continue;
                n.Normalize();
                int k = mesh.Positions.Count;
                mesh.Positions.Add(p0); mesh.Positions.Add(p1); mesh.Positions.Add(p2);
                mesh.Normals.Add(n); mesh.Normals.Add(n); mesh.Normals.Add(n);
                mesh.TriangleIndices.Add(k); mesh.TriangleIndices.Add(k + 1); mesh.TriangleIndices.Add(k + 2);
            }
            mesh.Freeze();
            return mesh;
        }

        // настоящее 3D (буфер глубины, сглаживание)
        private static GeometryModel3D Part(MeshGeometry3D mesh, Color color, bool glow = false)
        {
            var glowColor = Color.FromRgb((byte)(color.R * 0.44), (byte)(color.G * 0.44), (byte)(color.B * 0.44));
            if (glow) color = Color.FromRgb((byte)(color.R * 0.75), (byte)(color.G * 0.75), (byte)(color.B * 0.75));
            var material = new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            if (glow) material.Children.Add(new EmissiveMaterial(new SolidColorBrush(glowColor)));
            material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), 40));
            material.Freeze();
            return new GeometryModel3D(mesh, material);   // грани лицом наружу (PaintSides) — обратная сторона не рисуется
        }

        // тёмные RAL в 3D почти чёрные — чуть светлее, как на картинках в панели
        private static Color Lift(Color c) => Color.FromRgb((byte)Math.Min(255, c.R + 26), (byte)Math.Min(255, c.G + 26), (byte)Math.Min(255, c.B + 28));

        private static Vector3D Normalize(Vector3D v) { v.Normalize(); return v; }
        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static Pen FrozenPen(Brush b, double w) { var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

        private Point Project(Point3D p) => new(Vector3D.DotProduct((Vector3D)p, Right), -Vector3D.DotProduct((Vector3D)p, ScreenUp));

        protected override void OnRender(DrawingContext dc)
        {
            if (_slice is not { Triangles.Count: >= 3 } s || ActualWidth < 10 || ActualHeight < 10) return;
            // размеры полок — у своих полок снаружи сечения, соседние цепочкой, перекрывающиеся рядами
            bool compact = _compact();
            // карточка в панели — без размеров и «s = …» (пользователь: «убери все размеры с карточек вообще и за счёт этого
            // увеличь их»): деталь — почти во всё окно; размеры — только в крупном виде
            var dims = compact ? Array.Empty<ProfileDimension>() : ProfileSlice.LayoutDimensions(s.Outline, _flanges);

            // масштаб и сдвиг: срез и размеры — в 82 % окна (карточка — в 96 %), по центру
            var all = s.Triangles.Select(Project)
                .Concat(dims.SelectMany(d => new[] { d.LineA, d.LineB }).Select(p => Project(new Point3D(p.X, p.Y, 0)))).ToList();
            double minX = all.Min(p => p.X), maxX = all.Max(p => p.X), minY = all.Min(p => p.Y), maxY = all.Max(p => p.Y);
            double fill = compact ? 0.96 : 0.82;
            double k = Math.Min(ActualWidth * fill / Math.Max(1, maxX - minX), ActualHeight * fill / Math.Max(1, maxY - minY));
            double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
            double ox = ActualWidth / 2 - cx * k, oy = ActualHeight / 2 - cy * k;
            Point S(Point3D p) { var q = Project(p); return new Point(ox + q.X * k, oy + q.Y * k); }

            // камера 3D — в той же проекции: центр окна — точка (cx, cy), ширина окна — ActualWidth / k мм
            var center = (Point3D)(Right * cx - ScreenUp * cy);
            _camera.Position = center - View * 2000;
            _camera.LookDirection = View;
            _camera.UpDirection = ScreenUp;
            _camera.Width = ActualWidth / k;
            _camera.NearPlaneDistance = 1;
            _camera.FarPlaneDistance = 5000;

            // тень под профилем — «парит», как профили в панели
            double sw = (maxX - minX) * k * 0.62;
            _shadow.Place(new Point(ActualWidth / 2, oy + maxY * k + 26), compact ? 0 : sw);

            // сечение — залито оранжевым (срез листа), по краю — та же обводка
            foreach (var loop in _loops)
            {
                var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(S(new Point3D(loop[0].X, loop[0].Y, 0)), true, true);
                    ctx.PolyLineTo(loop.Skip(1).Select(q => S(new Point3D(q.X, q.Y, 0))).ToList(), true, true);
                }
                g.Freeze();
                dc.DrawGeometry(Cut, null, g);
            }
            foreach (var (pa, pb) in s.Outline)
                dc.DrawLine(CutPen, S(new Point3D(pa.X, pa.Y, 0)), S(new Point3D(pb.X, pb.Y, 0)));
            if (!compact) FlangeDimensions(dc, S, dims, s);
        }

        private static readonly Brush DimText = Frozen(Color.FromRgb(0x17, 0x1A, 0x20));

        // размеры полок — у каждой полки снаружи сечения (от центра сечения), как в SolidWorks; только показ, правятся 78 и 63
        private static readonly Pen HaloPen = MakeHalo();

        private static Pen MakeHalo()
        {
            var p = new Pen(Brushes.White, 3.5) { LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        // подпись с белой обводкой — читается и поверх детали, и поверх линий
        private static void Halo(DrawingContext dc, FormattedText text, Point at)
        {
            var g = text.BuildGeometry(at);
            dc.DrawGeometry(null, HaloPen, g);
            dc.DrawGeometry(DimText, null, g);
        }

        // места подписей, уже занятые на этом рисунке
        private readonly List<Rect> _taken = new();

        private ProfileKind _kind;

        private void FlangeDimensions(DrawingContext dc, Func<Point3D, Point> S, IReadOnlyList<ProfileDimension> dims, SliceResult slice)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            _taken.Clear();
            var fields = new List<(int Index, Rect Box, double Mm)>();
            Point P(Point p) => S(new Point3D(p.X, p.Y, 0));
            // все линии рисунка — сначала: подписи потом ставятся мимо любой из них
            var lines = new List<(Point A, Point B)>();
            foreach (var d in dims)
            {
                var over = d.Out * 2.5;
                lines.Add((P(d.A), P(d.LineA + over)));
                lines.Add((P(d.B), P(d.LineB + over)));
                lines.Add((P(d.LineA), P(d.LineB)));
            }
            for (int i = 0; i < dims.Count; i++)
            {
                var d = dims[i];
                // выносные линии — от концов полки чуть за размерную линию
                var over = d.Out * 2.5;
                dc.DrawLine(ExtPen, P(d.A), P(d.LineA + over));
                dc.DrawLine(ExtPen, P(d.B), P(d.LineB + over));
                Point la = P(d.LineA), lb = P(d.LineB);
                dc.DrawLine(DimPen, la, lb);
                Arrow(dc, lb, la);
                Arrow(dc, la, lb);
            }
            // подписи размеров — первыми, на своих местах у своих линий; «s = …» — потом, мимо линий и этих подписей
            var obstacles = lines;
            for (int i = 0; i < dims.Count; i++)
            {
                var d = dims[i];
                // подпись — измеренная по срезу, если для полки нет своего значения (высота порога — наружная, с краской)
                double mm = (_compact() ? null : _shownMm(i)) ?? Math.Round((d.B - d.A).Length, 1);
                var text = new FormattedText(mm.ToString("0.##", Localization.Strings.Instance.Culture), Localization.Strings.Instance.Culture,
                    FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 15, DimText, dpi);
                // подпись — снаружи размерной линии, целиком по одну её сторону, мимо всех линий и других подписей
                var mid = new Point((d.LineA.X + d.LineB.X) / 2, (d.LineA.Y + d.LineB.Y) / 2);
                var outward = P(mid + d.Out) - P(mid);
                var place = LabelPlacement.Place(P(d.LineA), P(d.LineB), outward, new Size(text.Width + 4, text.Height), obstacles, _taken);
                _taken.Add(place);
                var box = place;
                if (!_compact() && _editable(i)) fields.Add((i, box, mm));   // правимая — полем ввода поверх рисунка
                else Halo(dc, text, new Point(box.X + 2, box.Y));
            }
            if (HemLabel(dc, P, slice, dpi) is { } hem) { _taken.Add(hem.Box); lines.Add(hem.Line); }
            if (SheetLabel(dc, S, slice, lines) is { } sheet) _taken.Add(sheet.Box);
            _placed(fields);
        }

        // толщина подгиба стойки (пользователь: «лист + 0,1 + лист»): две стрелки снаружи поперёк подгиба у его середины,
        // подпись — со стороны, дальней от сечения
        private (Rect Box, (Point A, Point B) Line)? HemLabel(DrawingContext dc, Func<Point, Point> P, SliceResult slice, double dpi)
        {
            if (_kind != ProfileKind.Post || _sheet <= 0) return null;
            int hemIndex = Array.IndexOf(_slots, 5);   // подгиб — шестая полка стойки (ProfileFlanges.PostRoles)
            if (hemIndex < 0 || hemIndex >= _flanges.Count) return null;
            if (ProfileSlice.HemAcross(slice.Outline, _flanges[hemIndex], Metal) is not { } across) return null;
            Point a = P(across.A), b = P(across.B);
            var u = b - a;
            if (u.Length < 1e-6) return null;
            u.Normalize();
            const double Tail = 22;
            Point ta = a - u * Tail, tb = b + u * Tail;
            dc.DrawLine(DimPen, ta, a); Arrow(dc, ta, a);
            dc.DrawLine(DimPen, tb, b); Arrow(dc, tb, b);
            // подпись — у хвоста стрелки ближе к сечению (внутрь профиля; пользователь: «поставь размер с другой стороны»)
            var pts = slice.Outline.SelectMany(o => new[] { o.A, o.B }).Select(P).ToList();
            var centre = new Point(pts.Average(p => p.X), pts.Average(p => p.Y));
            bool atA = (ta - centre).Length < (tb - centre).Length;
            Point tail = atA ? ta : tb;
            var dir = atA ? -u : u;
            var text = new FormattedText(ProfileSlice.HemMm(Metal, _paint).ToString("0.0#", Localization.Strings.Instance.Culture), Localization.Strings.Instance.Culture,
                FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 15, DimText, dpi);
            var at = tail + dir * 4;
            var box = new Rect(dir.X < 0 ? at.X - text.Width - 4 : at.X, at.Y - text.Height / 2, text.Width + 4, text.Height);
            Halo(dc, text, new Point(box.X + 2, box.Y));
            return (box, (ta, tb));
        }

        // толщина листа «s = 0,65» — выноска к верхнему дальнему углу сечения, как на картинке в панели; подпись — там,
        // где не задевает ни размерных, ни выносных линий (сначала вверх-вправо, как раньше)
        private ((Point A, Point B) Leader, Rect Box)? SheetLabel(DrawingContext dc, Func<Point3D, Point> S, SliceResult s, IReadOnlyList<(Point A, Point B)> lines)
        {
            if (_sheet <= 0 || s.Outline.Count == 0) return null;
            var corner = s.Outline.SelectMany(o => new[] { o.A, o.B }).OrderByDescending(p => p.X + p.Y).First();
            Point at = S(new Point3D(corner.X, corner.Y, 0));
            var text = new FormattedText($"s = {_sheet.ToString("0.0#", Localization.Strings.Instance.Culture)}",
                Localization.Strings.Instance.Culture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, SheetText,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            // место — на светлом (некрашеном) металле детали (пользователь: «перемести на белый фон металла стойки»), мимо
            // размерных и выносных линий и их подписей (LabelPlacement.PlaceLeader)
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var light = new Lazy<Func<Point, bool?>>(() => VisibleFaces(s, S));   // строится, только если есть что проверять
            bool OnMetal(Rect r)
            {
                var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                Point[] probes = [c, new(r.Left + 2, r.Top + 2), new(r.Right - 2, r.Top + 2), new(r.Left + 2, r.Bottom - 2), new(r.Right - 2, r.Bottom - 2)];
                return probes.All(q => light.Value(q) == true);
            }
            var (start, box) = LabelPlacement.PlaceLeader(at, new Size(text.Width, text.Height), lines, _taken, OnMetal, new Rect(0, 0, ActualWidth, ActualHeight));
            if (clock.ElapsedMilliseconds > 50) Services.Journal.Append("Warn", $"Место «s = …» искалось {clock.ElapsedMilliseconds} мс");
            dc.DrawLine(SheetPen, start, at);
            Arrow(dc, start, at, SheetText);
            // с белой обводкой — читается и поверх тёмного металла
            var g = text.BuildGeometry(new Point(box.X + 2, box.Y + 1));
            dc.DrawGeometry(null, HaloPen, g);
            dc.DrawGeometry(SheetText, null, g);
            return ((start, at), box);
        }

        // какая грань детали видна в точке экрана: true — светлый некрашеный металл, false — краска, null — фон (детали нет).
        // Ближняя к зрителю грань — по глубине в самой точке (лист тонкий: внутренняя и наружная стороны рядом)
        private Func<Point, bool?> VisibleFaces(SliceResult slice, Func<Point3D, Point> S)
        {
            var (outer, inner) = Geometry(slice);
            var tris = new List<(Point A, Point B, Point C, double Da, double Db, double Dc, bool Light)>();
            // треугольники — по ячейкам экрана (Cell px): точка проверяет только треугольники своей ячейки, а не все тысячи
            // (перебор всех на каждую проверку — секунды, окно стояло)
            const double Cell = 8;
            var grid = new Dictionary<(int, int), List<int>>();
            void Add(MeshGeometry3D m, bool light)
            {
                var p = m.Positions; var idx = m.TriangleIndices;
                for (int i = 0; i + 2 < idx.Count; i += 3)
                {
                    Point3D a = p[idx[i]], b = p[idx[i + 1]], c = p[idx[i + 2]];
                    Point sa = S(a), sb = S(b), sc = S(c);
                    int n = tris.Count;
                    tris.Add((sa, sb, sc, Vector3D.DotProduct((Vector3D)a, View), Vector3D.DotProduct((Vector3D)b, View),
                        Vector3D.DotProduct((Vector3D)c, View), light));
                    int x0 = (int)Math.Floor(Math.Min(sa.X, Math.Min(sb.X, sc.X)) / Cell), x1 = (int)Math.Floor(Math.Max(sa.X, Math.Max(sb.X, sc.X)) / Cell);
                    int y0 = (int)Math.Floor(Math.Min(sa.Y, Math.Min(sb.Y, sc.Y)) / Cell), y1 = (int)Math.Floor(Math.Max(sa.Y, Math.Max(sb.Y, sc.Y)) / Cell);
                    if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 4096) continue;   // вырожденный — в стороне
                    for (int gx = x0; gx <= x1; gx++)
                        for (int gy = y0; gy <= y1; gy++)
                        {
                            if (!grid.TryGetValue((gx, gy), out var list)) grid[(gx, gy)] = list = new();
                            list.Add(n);
                        }
                }
            }
            Add(outer, false);
            Add(inner, true);
            return q =>
            {
                if (!grid.TryGetValue(((int)Math.Floor(q.X / Cell), (int)Math.Floor(q.Y / Cell)), out var near)) return null;
                bool? seen = null;
                double nearest = double.MaxValue;
                foreach (int i in near)
                {
                    var t = tris[i];
                    // барицентрические координаты: внутри ли и какая там глубина
                    double d = (t.B.Y - t.C.Y) * (t.A.X - t.C.X) + (t.C.X - t.B.X) * (t.A.Y - t.C.Y);
                    if (Math.Abs(d) < 1e-9) continue;
                    double u = ((t.B.Y - t.C.Y) * (q.X - t.C.X) + (t.C.X - t.B.X) * (q.Y - t.C.Y)) / d;
                    double v = ((t.C.Y - t.A.Y) * (q.X - t.C.X) + (t.A.X - t.C.X) * (q.Y - t.C.Y)) / d;
                    double w = 1 - u - v;
                    if (u < 0 || v < 0 || w < 0) continue;
                    double depth = u * t.Da + v * t.Db + w * t.Dc;   // меньше — ближе к зрителю (камера смотрит вдоль View)
                    if (depth < nearest) { nearest = depth; seen = t.Light; }
                }
                return seen;
            };
        }

        // размер: выносные линии, размерная со стрелками; возвращает место подписи (дальше от детали)
        private static Point Dimension(DrawingContext dc, Func<Point3D, Point> s, Point3D from, Point3D to, Vector3D outward)
        {
            Point a = s(from), b = s(to), a2 = s(from + outward), b2 = s(to + outward);
            Point a3 = s(from + outward * 1.12), b3 = s(to + outward * 1.12);
            dc.DrawLine(ExtPen, a, a3);
            dc.DrawLine(ExtPen, b, b3);
            dc.DrawLine(DimPen, a2, b2);
            Arrow(dc, b2, a2);
            Arrow(dc, a2, b2);
            var mid = new Point((a2.X + b2.X) / 2, (a2.Y + b2.Y) / 2);
            var shift = s(from + outward * 1.55) - s(from + outward);
            return mid + shift;
        }

        private static void Arrow(DrawingContext dc, Point from, Point tip, Brush? fill = null)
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
            dc.DrawGeometry(fill ?? DimPen.Brush, null, g);
        }
    }
}
