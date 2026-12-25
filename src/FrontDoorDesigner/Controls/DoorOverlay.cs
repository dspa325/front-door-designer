using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Controls;

/// <summary>2D-слой поверх Viewport3D: каркасные рёбра, сетка триангуляции, размерные линии,
/// сечение, выноска выделенной детали и триада осей. Точки проецируются через текущую камеру.</summary>
public sealed class DoorOverlay : FrameworkElement
{
    private static readonly Typeface MonoFace = new(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface TitleFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private double _dpi = 1;

    public DoorScene? Scene { get; set; }
    public Func<Func<Point3D, Point?>?>? ProjectorFactory { get; set; }
    public RenderMode Mode { get; set; } = RenderMode.Hybrid;
    public bool ShowDimensions { get; set; } = true;
    public bool ShowGrid { get; set; } = true;
    public bool ShowSection { get; set; }
    public bool ShowTriad { get; set; }

    /// <summary>Шоурум: тонкие линии стыков по видимым рёбрам лиштвы и накладок (см. DoorScene.Seams).</summary>
    public bool ShowSeams { get; set; }

    /// <summary>Где камера — чтобы рисовать только рёбра, хотя бы одна грань которых смотрит на неё.</summary>
    public Func<Point3D>? CameraFactory { get; set; }
    public string? SelectedPart { get; set; }

    /// <summary>Время отрисовки слоя (мс, накопительно) — для замера кадров анимации.</summary>
    public double RenderMs { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try { RenderLayers(dc); }
        finally { RenderMs += watch.Elapsed.TotalMilliseconds; }
    }

    private void RenderLayers(DrawingContext dc)
    {
        var scene = Scene;
        var project = ProjectorFactory?.Invoke();
        if (scene is null || project is null || ActualWidth < 1 || ActualHeight < 1) return;
        _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var edge = ColorOf("B.Edge");
        var grid = ColorOf("B.Grid");
        var dim = ColorOf("B.Dim");
        var accent = ColorOf("B.Accent");

        if (ShowGrid) DrawGrid(dc, project, grid);

        double meshOpacity = Mode switch { RenderMode.Wireframe => 0.42, RenderMode.Hybrid => 0.16, _ => 0 };
        double edgeOpacity = Mode switch { RenderMode.Wireframe => 0.95, RenderMode.Hybrid => 0.5, _ => 0 };
        if (meshOpacity > 0) DrawMesh(dc, project, scene, MakePen(edge, meshOpacity, 0.6));
        if (edgeOpacity > 0)
        {
            var segments = new List<(Point3D, Point3D)>();
            foreach (var part in scene.Parts) segments.AddRange(part.Edges);
            DrawSegments(dc, MakePen(edge, edgeOpacity, Mode == RenderMode.Wireframe ? 1.0 : 0.8), project, segments);
        }

        if (ShowSeams && CameraFactory is not null) DrawSeams(dc, project, scene, CameraFactory());
        if (ShowSection) DrawSection(dc, project, scene, accent);
        DrawSelection(dc, project, scene, accent);
        if (ShowDimensions) DrawDimensions(dc, project, scene, dim);
        if (ShowTriad) DrawTriad(dc, project, scene, accent);
    }

    // ---------- слои ----------

    // линии стыков: только видимые с камеры рёбра; рёбра на полотне — в его текущем повороте (дверь может быть открыта)
    private static void DrawSeams(DrawingContext dc, Func<Point3D, Point?> project, DoorScene scene, Point3D camera)
    {
        // рёбра детали видны только с её стороны двери: снаружи — наружные (лиштва, наружная накладка), изнутри — внутренние
        var segments = new List<(Point3D, Point3D)>();
        bool fromOutside = camera.Z > scene.MiddleZ;
        // линии рамы за полотном не видны: глаз и точка — в осях полотна (оно может быть открыто), полотно — коробка
        var intoLeaf = scene.LeafSlab.IsEmpty ? null : scene.LeafTransform is { } turned ? turned.Inverse : Transform3D.Identity;
        Point3D eyeInLeaf = intoLeaf?.Transform(camera) ?? camera;
        foreach (var (e, outside) in scene.Seams)
            if (outside == fromOutside && e.FacesCamera(camera) &&
                (intoLeaf is null || !SeamEdges.Blocked(eyeInLeaf, intoLeaf.Transform(SeamEdges.Middle(e)), scene.LeafSlab)))
                segments.Add((e.A, e.B));
        if (scene.LeafTransform is { } leaf && leaf.Inverse is { } back)
        {
            // для полотна сторона — в его собственных осях: камеру переводим «в полотно», рёбра — из полотна в сцену
            var cameraInLeaf = back.Transform(camera);
            bool leafFromOutside = cameraInLeaf.Z > scene.MiddleZ;
            foreach (var (e, outside) in scene.LeafSeams)
            {
                if (outside != leafFromOutside || !e.FacesCamera(cameraInLeaf)) continue;
                Point3D a = leaf.Transform(e.A), b = leaf.Transform(e.B);
                // линии полотна за стойками, порогом и лиштвой не видны (полотно открыто и стоит за рамой)
                var middle = new Point3D((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);
                bool hidden = false;
                foreach (var block in scene.FrameBlocks)
                    if (SeamEdges.Blocked(camera, middle, block, 0.002)) { hidden = true; break; }
                if (!hidden) segments.Add((a, b));
            }
        }
        DrawSegments(dc, MakePen(Color.FromRgb(0x10, 0x12, 0x16), 0.45, 0.8), project, segments);
    }

    private static void DrawGrid(DrawingContext dc, Func<Point3D, Point?> project, Color color)
    {
        var minor = new List<(Point3D, Point3D)>();
        var major = new List<(Point3D, Point3D)>();
        for (int i = -12; i <= 12; i++)
        {
            double v = i * 0.25;
            var list = i % 4 == 0 ? major : minor;
            list.Add((new Point3D(v, 0, -2.5), new Point3D(v, 0, 2.0)));
        }
        for (int i = -10; i <= 8; i++)
        {
            double v = i * 0.25;
            if (v < -2.5 || v > 2.0) continue;
            (i % 4 == 0 ? major : minor).Add((new Point3D(-3, 0, v), new Point3D(3, 0, v)));
        }
        DrawSegments(dc, MakePen(color, 0.16, 0.6), project, minor);
        DrawSegments(dc, MakePen(color, 0.34, 0.8), project, major);
    }

    private static void DrawMesh(DrawingContext dc, Func<Point3D, Point?> project, DoorScene scene, Pen pen)
    {
        var segments = new List<(Point3D, Point3D)>();
        foreach (var part in scene.Parts)
        {
            foreach (var f in part.MeshFaces)
            {
                int nx = Math.Max(2, (int)Math.Round(f.SizeX / 0.09));
                int ny = Math.Max(2, (int)Math.Round(f.SizeY / 0.09));
                double sx = f.SizeX / nx, sy = f.SizeY / ny, z = f.Z;
                for (int i = 0; i <= nx; i++)
                    segments.Add((new Point3D(f.X + i * sx, f.Y, z), new Point3D(f.X + i * sx, f.Y + f.SizeY, z)));
                for (int j = 0; j <= ny; j++)
                    segments.Add((new Point3D(f.X, f.Y + j * sy, z), new Point3D(f.X + f.SizeX, f.Y + j * sy, z)));
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < ny; j++)
                        segments.Add((new Point3D(f.X + i * sx, f.Y + j * sy, z), new Point3D(f.X + (i + 1) * sx, f.Y + (j + 1) * sy, z)));
            }
        }
        DrawSegments(dc, pen, project, segments);
    }

    private void DrawSection(DrawingContext dc, Func<Point3D, Point?> project, DoorScene scene, Color accent)
    {
        double y = Math.Min(1.0, scene.H * 0.45);
        var corners = new[]
        {
            new Point3D(scene.X0 - 0.25, y, -0.4), new Point3D(scene.X1 + 0.25, y, -0.4),
            new Point3D(scene.X1 + 0.25, y, 0.4), new Point3D(scene.X0 - 0.25, y, 0.4),
        };
        var pts = new List<Point>();
        foreach (var c in corners)
        {
            if (project(c) is not Point q) return;
            pts.Add(q);
        }
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(pts[0], true, true);
            for (int i = 1; i < pts.Count; i++) ctx.LineTo(pts[i], true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(Brush(accent, 0.10), MakePen(accent, 0.8, 1), geometry);

        if (project(new Point3D(scene.X0, y, scene.FrontZ)) is Point a && project(new Point3D(scene.X1, y, scene.FrontZ)) is Point b)
            dc.DrawLine(MakePen(accent, 1, 2), a, b);
        Label(dc, pts[1] + new Vector(10, -10), "СЕЧЕНИЕ A–A", BrushOf("B.DimLabelBg"), BrushOf("B.DimText"), MakePen(accent, 1, 1));
    }

    private void DrawSelection(DrawingContext dc, Func<Point3D, Point?> project, DoorScene scene, Color accent)
    {
        var part = scene.Parts.Find(p => p.Key == SelectedPart);
        if (part is null || part.Bounds.IsEmpty) return;

        DrawSegments(dc, MakePen(accent, 0.95, 1.5), project, part.Edges);

        var b = part.Bounds;
        double zf = b.Z + b.SizeZ;
        var handleFill = BrushOf("B.DimLabelBg");
        var handlePen = MakePen(accent, 1, 1.2);
        foreach (var c in new[] { new Point3D(b.X, b.Y, zf), new Point3D(b.X + b.SizeX, b.Y, zf), new Point3D(b.X + b.SizeX, b.Y + b.SizeY, zf), new Point3D(b.X, b.Y + b.SizeY, zf) })
            if (project(c) is Point q)
                dc.DrawRectangle(handleFill, handlePen, new Rect(q.X - 3.5, q.Y - 3.5, 7, 7));

        if (project(new Point3D(b.X + b.SizeX, b.Y + b.SizeY * 0.88, zf)) is not Point anchor) return;

        var title = Text(part.Title, TitleFace, 12.5, BrushOf("B.Text"));
        var sub = Text(part.Subtitle, MonoFace, 10.5, BrushOf("B.Text2"));
        double w = Math.Max(title.Width, sub.Width) + 24, h = title.Height + sub.Height + 18;

        // выноска ставится сбоку от всего элемента, чтобы не закрывать модель
        double left = double.MaxValue, right = double.MinValue;
        foreach (var c in new[] { new Point3D(scene.X0, 0, scene.FrontZ), new Point3D(scene.X1, 0, scene.FrontZ),
                                  new Point3D(scene.X0, scene.H, scene.FrontZ), new Point3D(scene.X1, scene.H, -scene.Depth / 2) })
        {
            if (project(c) is not Point q) continue;
            left = Math.Min(left, q.X);
            right = Math.Max(right, q.X);
        }
        var box = new Rect(right + 40, anchor.Y - h / 2, w, h);
        if (box.Right > ActualWidth - 70) box.X = left - 40 - w;
        if (box.X < 12) box.X = Math.Clamp(anchor.X + 24, 12, Math.Max(12, ActualWidth - w - 70));
        box.Y = Math.Clamp(box.Y, 16, Math.Max(16, ActualHeight - h - 16));
        var elbow = new Point(box.X < anchor.X ? box.Right : box.X, box.Y + h / 2);

        var leader = MakePen(accent, 0.9, 1);
        dc.DrawLine(leader, anchor, new Point(anchor.X + (elbow.X - anchor.X) * 0.45, elbow.Y));
        dc.DrawLine(leader, new Point(anchor.X + (elbow.X - anchor.X) * 0.45, elbow.Y), elbow);
        dc.DrawEllipse(Brush(accent, 1), null, anchor, 3, 3);
        dc.DrawRoundedRectangle(BrushOf("B.Raised"), MakePen(ColorOf("B.BorderStrong"), 1, 1), box, 6, 6);
        dc.DrawRectangle(Brush(accent, 1), null, new Rect(box.X, box.Y + 8, 2, h - 16));
        dc.DrawText(title, new Point(box.X + 12, box.Y + 8));
        dc.DrawText(sub, new Point(box.X + 12, box.Y + 10 + title.Height));
    }

    private void DrawDimensions(DrawingContext dc, Func<Point3D, Point?> project, DoorScene scene, Color dim)
    {
        var line = MakePen(dim, 1, 1);
        var ext = MakePen(dim, 0.55, 0.8);
        var fill = Brush(dim, 1);
        var bg = BrushOf("B.DimLabelBg");
        var fg = BrushOf("B.DimText");
        var layout = scene.Layout;
        double zf = scene.FrontZ;

        void Dim(Point3D a, Point3D b, Vector3D off, string text) => DrawDim(dc, project, a, b, off, text, line, ext, fill, bg, fg);

        Dim(new Point3D(scene.X0, scene.H, zf), new Point3D(scene.X1, scene.H, zf), new Vector3D(0, 0.17, 0), layout.Width.ToString());
        Dim(new Point3D(scene.X0, 0, zf), new Point3D(scene.X0, scene.H, zf), new Vector3D(-0.18, 0, 0), layout.Height.ToString());
        Dim(new Point3D(scene.X1, scene.LeafY0, zf), new Point3D(scene.X1, scene.LeafY1, zf), new Vector3D(0.16, 0, 0), layout.LeafHeight.ToString());
        foreach (var (a, b, label) in scene.BottomSegments)
            Dim(new Point3D(a, 0, zf), new Point3D(b, 0, zf), new Vector3D(0, -0.13, 0), label);
        Dim(new Point3D(scene.X1, scene.H, -scene.Depth / 2), new Point3D(scene.X1, scene.H, scene.Depth / 2), new Vector3D(0.09, 0.05, 0), DoorLayout.Depth.ToString());
    }

    private void DrawTriad(DrawingContext dc, Func<Point3D, Point?> project, DoorScene scene, Color accent)
    {
        var origin = new Point(44, ActualHeight - 44);
        var t = scene.Target;
        if (project(t) is not Point p0) return;
        var axes = new (Vector3D Axis, Color Color, string Name)[]
        {
            (new Vector3D(1, 0, 0), accent, "X"),
            (new Vector3D(0, 1, 0), ColorOf("B.Text"), "Y"),
            (new Vector3D(0, 0, 1), ColorOf("B.Muted"), "Z"),
        };
        foreach (var (axis, color, name) in axes)
        {
            if (project(t + axis * 0.25) is not Point p1) continue;
            var v = p1 - p0;
            if (v.Length < 0.5) continue;
            v.Normalize();
            var end = origin + v * 26;
            var pen = MakePen(color, 1, 2);
            dc.DrawLine(pen, origin, end);
            var ft = Text(name, MonoFace, 11, Brush(color, 1));
            dc.DrawText(ft, end + v * 9 - new Vector(ft.Width / 2, ft.Height / 2));
        }
        dc.DrawEllipse(BrushOf("B.Text"), null, origin, 2.5, 2.5);
    }

    // ---------- примитивы ----------

    private void DrawDim(DrawingContext dc, Func<Point3D, Point?> project, Point3D a, Point3D b, Vector3D off, string text,
        Pen line, Pen ext, Brush fill, Brush bg, Brush fg)
    {
        if (project(a + off * 0.12) is not Point a1 || project(a + off * 1.12) is not Point a2 ||
            project(b + off * 0.12) is not Point b1 || project(b + off * 1.12) is not Point b2 ||
            project(a + off) is not Point pa || project(b + off) is not Point pb) return;

        dc.DrawLine(ext, a1, a2);
        dc.DrawLine(ext, b1, b2);
        dc.DrawLine(line, pa, pb);
        Arrow(dc, fill, pb, pa);
        Arrow(dc, fill, pa, pb);
        if ((pb - pa).Length > 22)
            Label(dc, new Point((pa.X + pb.X) / 2, (pa.Y + pb.Y) / 2), text, bg, fg, line);
    }

    private static void Arrow(DrawingContext dc, Brush fill, Point from, Point tip)
    {
        var v = tip - from;
        if (v.Length < 14) return;
        v.Normalize();
        var n = new Vector(-v.Y, v.X);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(tip, true, true);
            ctx.LineTo(tip - v * 9 + n * 3.2, true, false);
            ctx.LineTo(tip - v * 9 - n * 3.2, true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(fill, null, geometry);
    }

    private void Label(DrawingContext dc, Point center, string text, Brush bg, Brush fg, Pen border)
    {
        var ft = Text(text, MonoFace, 11.5, fg);
        var r = new Rect(center.X - ft.Width / 2 - 6, center.Y - ft.Height / 2 - 2.5, ft.Width + 12, ft.Height + 5);
        dc.DrawRoundedRectangle(bg, border, r, 3, 3);
        dc.DrawText(ft, new Point(r.X + 6, r.Y + 2.5));
    }

    private static void DrawSegments(DrawingContext dc, Pen pen, Func<Point3D, Point?> project, IEnumerable<(Point3D A, Point3D B)> segments)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            foreach (var (a, b) in segments)
            {
                if (project(a) is not Point p || project(b) is not Point q) continue;
                ctx.BeginFigure(p, false, false);
                ctx.LineTo(q, true, false);
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    private FormattedText Text(string text, Typeface face, double size, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, _dpi);

    private Color ColorOf(string key) => TryFindResource(key) is SolidColorBrush b ? b.Color : Colors.Gray;

    private Brush BrushOf(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

    private static Brush Brush(Color c, double opacity)
    {
        var b = new SolidColorBrush(c) { Opacity = opacity };
        b.Freeze();
        return b;
    }

    private static Pen MakePen(Color c, double opacity, double thickness)
    {
        var pen = new Pen(Brush(c, opacity), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
}
