using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Контур детали, как она видна спереди, — по её сетке из SolidWorks: замок внутри полотна рисуется на главном экране синим
/// чертежом. Координаты — миллиметры от точки origin, Y вниз (как на экране).</summary>
public static class PartOutline
{
    /// <summary>Lines — края граней, обращённых к зрителю (силуэт, отверстия, уступы); Fill — сами эти грани, для прозрачной заливки.</summary>
    public sealed record Drawing(Geometry Lines, Geometry Fill)
    {
        /// <summary>Цвет самой детали: на экране она уже новая, а сетки в сцене ещё нет; null — контур поверх сетки.</summary>
        public Brush? Body { get; init; }
    }

    public static Drawing Of(IEnumerable<RawMesh> meshes, Point3D origin)
    {
        StreamGeometry lines = new(), fill = new() { FillRule = FillRule.Nonzero };
        using (var l = lines.Open())
        using (var f = fill.Open())
            foreach (var mesh in meshes) Add(mesh, origin, l, f);
        lines.Freeze();
        fill.Freeze();
        return new Drawing(lines, fill);
    }

    private readonly record struct Key(long X, long Y, long Z);

    private static void Add(RawMesh mesh, Point3D origin, StreamGeometryContext lines, StreamGeometryContext fill)
    {
        Point Flat(Point3D p) => new((p.X - origin.X) * 1000, (origin.Y - p.Y) * 1000);
        static Key Weld(Point3D p) => new((long)Math.Round(p.X * 5e4), (long)Math.Round(p.Y * 5e4), (long)Math.Round(p.Z * 5e4));
        // край — ребро, у которого грань к зрителю только с одной стороны; высота (Z) в ключе, поэтому уступ тоже край
        var edges = new Dictionary<(Key, Key), (Point3D A, Point3D B, int Count)>();
        var t = mesh.Triangles;
        for (int i = 0; i + 2 < t.Count; i += 3)
        {
            Point3D a = t[i], b = t[i + 1], c = t[i + 2];
            double area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            if (Math.Abs(area) < 1e-10) continue;           // грань вдоль взгляда
            if (mesh.Oriented && area < 0) continue;        // смотрит от зрителя
            if (area < 0) (b, c) = (c, b);
            fill.BeginFigure(Flat(a), true, true);
            fill.LineTo(Flat(b), false, false);
            fill.LineTo(Flat(c), false, false);
            Edge(a, b); Edge(b, c); Edge(c, a);
        }
        void Edge(Point3D p, Point3D q)
        {
            Key k = Weld(p), n = Weld(q);
            if (k == n) return;
            var key = k.X < n.X || k.X == n.X && (k.Y < n.Y || k.Y == n.Y && k.Z <= n.Z) ? (k, n) : (n, k);
            edges[key] = edges.TryGetValue(key, out var e) ? (e.A, e.B, e.Count + 1) : (p, q, 1);
        }

        // отрезки — в цепочки: меньше фигур и ровные углы
        var next = new Dictionary<Key, List<(Key To, Point Point)>>();
        void Link(Key from, Key to, Point point)
        {
            if (!next.TryGetValue(from, out var list)) next[from] = list = new List<(Key, Point)>(2);
            list.Add((to, point));
        }
        var starts = new List<(Key Key, Point Point)>();
        foreach (var ((k, n), (p, q, count)) in edges)
        {
            if (count != 1) continue;
            Key a = Weld(p), b = Weld(q);
            Link(a, b, Flat(q));
            Link(b, a, Flat(p));
            starts.Add((a, Flat(p)));
        }
        foreach (var (start, point) in starts)
        {
            var at = start;
            bool open = false;
            while (next.TryGetValue(at, out var ways) && ways.Count > 0)
            {
                var (to, target) = ways[^1];
                ways.RemoveAt(ways.Count - 1);
                var back = next[to];
                int i = back.FindIndex(w => w.To == at);
                if (i >= 0) back.RemoveAt(i);
                if (!open) { lines.BeginFigure(point, false, false); open = true; }
                lines.LineTo(target, true, true);
                at = to;
            }
        }
    }
}
