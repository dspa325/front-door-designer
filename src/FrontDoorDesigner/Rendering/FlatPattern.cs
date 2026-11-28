using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Развёртка листового металла для вида «2D» (пользователь, 12.11.2026): плоский рисунок в мм от угла габарита —
/// треугольники лица листа, контур (внешний край и отверстия) и линии сгиба. Из SolidWorks — копия детали с включённой
/// развёрткой (модель не меняется).</summary>
public sealed record FlatPattern(IReadOnlyList<Point> Triangles, IReadOnlyList<(Point A, Point B)> Outline,
                                 IReadOnlyList<(Point A, Point B)> BendLines, double WidthMm, double HeightMm)
{
    /// <summary>Треугольники большой плоской грани развёртки (м, сцена/деталь), её нормаль, линии сгиба (м) — в плоский рисунок, мм.</summary>
    public static FlatPattern From(IReadOnlyList<Point3D> faceTriangles, Vector3D normal, IReadOnlyList<(Point3D A, Point3D B)> bendLines)
    {
        normal.Normalize();
        // оси плоскости: u — проекция X детали (или Y, если X почти по нормали), v = n × u
        var u = new Vector3D(1, 0, 0) - Vector3D.DotProduct(new Vector3D(1, 0, 0), normal) * normal;
        if (u.Length < 0.3) u = new Vector3D(0, 1, 0) - Vector3D.DotProduct(new Vector3D(0, 1, 0), normal) * normal;
        u.Normalize();
        var v = Vector3D.CrossProduct(normal, u);
        // верх рисунка — к верху детали (Y): иначе поворот на 180° (не зеркало)
        if (v.Y < -1e-6) { u = -u; v = -v; }
        Point Flat(Point3D p) => new(Vector3D.DotProduct((Vector3D)p, u) * 1000, Vector3D.DotProduct((Vector3D)p, v) * 1000);
        var tris = faceTriangles.Select(Flat).ToList();
        var bends = bendLines.Select(b => (Flat(b.A), Flat(b.B))).ToList();
        if (tris.Count == 0) return new FlatPattern([], [], [], 0, 0);
        double x0 = tris.Min(p => p.X), y0 = tris.Min(p => p.Y);
        Point Shift(Point p) => new(p.X - x0, p.Y - y0);
        tris = tris.Select(Shift).ToList();
        bends = bends.Select(b => (Shift(b.Item1), Shift(b.Item2))).ToList();
        return new FlatPattern(tris, OutlineOf(tris), bends, tris.Max(p => p.X), tris.Max(p => p.Y));
    }

    /// <summary>Развёртка детали по чертежу (в SolidWorks её ещё нет): заготовка длина × ширина, сгибы — поперёк ширины между
    /// полками профиля (длины полок сжаты до ширины заготовки: сгиб «съедает» металл).</summary>
    public static FlatPattern Blank(double lengthMm, double widthMm, IReadOnlyList<double> flangeLengthsMm)
    {
        Point a = new(0, 0), b = new(lengthMm, 0), c = new(lengthMm, widthMm), d = new(0, widthMm);
        double sum = flangeLengthsMm.Sum(), at = 0;
        var bends = new List<(Point, Point)>();
        if (sum > 0)
            for (int i = 0; i + 1 < flangeLengthsMm.Count; i++)
            {
                at += flangeLengthsMm[i] / sum * widthMm;
                bends.Add((new Point(0, at), new Point(lengthMm, at)));
            }
        return new FlatPattern([a, b, c, a, c, d], [(a, b), (b, c), (c, d), (d, a)], bends, lengthMm, widthMm);
    }

    /// <summary>Длинная сторона — вверх (поворот на 90°, если шире, чем выше).</summary>
    public FlatPattern Upright()
    {
        if (HeightMm >= WidthMm) return this;
        Point R(Point p) => new(p.Y, WidthMm - p.X);
        return new FlatPattern(Triangles.Select(R).ToList(), Outline.Select(e => (R(e.A), R(e.B))).ToList(),
                               BendLines.Select(e => (R(e.A), R(e.B))).ToList(), HeightMm, WidthMm);
    }

    /// <summary>Длинная сторона — по ширине (поворот на 90° против часовой, если выше, чем шире): стойки и пороги лёжа.</summary>
    public FlatPattern Lying()
    {
        if (WidthMm >= HeightMm) return this;
        Point R(Point p) => new(HeightMm - p.Y, p.X);
        return new FlatPattern(Triangles.Select(R).ToList(), Outline.Select(e => (R(e.A), R(e.B))).ToList(),
                               BendLines.Select(e => (R(e.A), R(e.B))).ToList(), HeightMm, WidthMm);
    }

    // контур — рёбра, которые есть только у одного треугольника (внутренние делят два)
    private static List<(Point A, Point B)> OutlineOf(IReadOnlyList<Point> tris)
    {
        static (long, long) Key(Point p) => ((long)Math.Round(p.X * 1000), (long)Math.Round(p.Y * 1000));
        var count = new Dictionary<((long, long), (long, long)), (int N, Point A, Point B)>();
        for (int i = 0; i + 2 < tris.Count; i += 3)
            foreach (var (a, b) in new[] { (tris[i], tris[i + 1]), (tris[i + 1], tris[i + 2]), (tris[i + 2], tris[i]) })
            {
                var ka = Key(a); var kb = Key(b);
                var key = ka.CompareTo(kb) <= 0 ? (ka, kb) : (kb, ka);
                count[key] = count.TryGetValue(key, out var had) ? (had.N + 1, had.A, had.B) : (1, a, b);
            }
        return count.Values.Where(e => e.N == 1).Select(e => (e.A, e.B)).ToList();
    }
}
