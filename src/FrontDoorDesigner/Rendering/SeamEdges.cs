using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Ребро детали: отрезок и нормали двух граней по обе стороны (у края сетки — одна и та же), смотрят наружу.</summary>
public readonly record struct SeamEdge(Point3D A, Point3D B, Vector3D N1, Vector3D N2)
{
    /// <summary>Видно ли ребро с камеры: хотя бы одна его грань смотрит на камеру (иначе ребро на обратной стороне детали).</summary>
    public bool FacesCamera(Point3D camera)
    {
        var view = camera - new Point3D((A.X + B.X) / 2, (A.Y + B.Y) / 2, (A.Z + B.Z) / 2);
        return Vector3D.DotProduct(N1, view) > 0 || Vector3D.DotProduct(N2, view) > 0;
    }
}

/// <summary>Рёбра детали по её сетке: где грани сходятся под углом (или край сетки), а не диагонали внутри плоской грани.
/// По ним на главном экране рисуются тонкие линии стыков — как кромки в SolidWorks, — чтобы детали одного цвета
/// (лиштва и накладка) не сливались.</summary>
public static class SeamEdges
{
    /// <param name="triangles">тройки вершин треугольников; обход не важен — нормали разворачиваются наружу от центра детали</param>
    /// <param name="minAngleDeg">с какого излома между гранями это ребро</param>
    public static List<SeamEdge> Find(IReadOnlyList<Point3D> triangles, double minAngleDeg)
    {
        var result = new List<SeamEdge>();
        if (triangles.Count < 3) return result;
        var center = new Point3D(triangles.Average(p => p.X), triangles.Average(p => p.Y), triangles.Average(p => p.Z));
        // вершины соседних треугольников совпадают с точностью до 0,01 мм
        static (long, long, long) Key(Point3D p) => ((long)Math.Round(p.X * 1e5), (long)Math.Round(p.Y * 1e5), (long)Math.Round(p.Z * 1e5));

        var edges = new Dictionary<((long, long, long), (long, long, long)), (Point3D A, Point3D B, List<Vector3D> Normals)>();
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            Point3D a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            var n = Vector3D.CrossProduct(b - a, c - a);
            if (n.LengthSquared < 1e-24) continue;
            n.Normalize();
            var middle = new Point3D((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3, (a.Z + b.Z + c.Z) / 3);
            if (Vector3D.DotProduct(n, middle - center) < 0) n = -n;
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
            {
                var kp = Key(p);
                var kq = Key(q);
                var key = kp.CompareTo(kq) <= 0 ? (kp, kq) : (kq, kp);
                if (!edges.TryGetValue(key, out var e)) edges[key] = e = (p, q, new List<Vector3D>());
                e.Normals.Add(n);
            }
        }

        double minCos = Math.Cos(minAngleDeg * Math.PI / 180);
        foreach (var (a, b, normals) in edges.Values)
        {
            if (normals.Count == 1)
            {
                result.Add(new SeamEdge(a, b, normals[0], normals[0]));
                continue;
            }
            // самый сильный излом среди граней ребра (знак нормали не важен: обход у SolidWorks не гарантирован)
            Vector3D n1 = normals[0], n2 = normals[0];
            double worst = 1;
            for (int i = 0; i < normals.Count; i++)
                for (int j = i + 1; j < normals.Count; j++)
                {
                    double cos = Math.Abs(Vector3D.DotProduct(normals[i], normals[j]));
                    if (cos < worst) (worst, n1, n2) = (cos, normals[i], normals[j]);
                }
            if (worst < minCos) result.Add(new SeamEdge(a, b, n1, n2));
        }
        return result;
    }

    /// <summary>Ребро накрыто другой деталью, стоящей поверх: середина ребра лежит в её границах, а сама деталь выступает дальше
    /// ребра в сторону зрителя (outside — наружу, +Z; иначе внутрь). Так прячутся вырезы в МДФ под броненакладкой и ручкой:
    /// линии рисуются поверх картинки и сами не знают, что их закрывает (23.12.2026).</summary>
    public static bool Covered(SeamEdge edge, bool outside, IEnumerable<Rect3D> others, double margin = 0.0005)
    {
        var m = Middle(edge);
        foreach (var b in others)
        {
            if (b.IsEmpty || m.X <= b.X + margin || m.X >= b.X + b.SizeX - margin || m.Y <= b.Y + margin || m.Y >= b.Y + b.SizeY - margin) continue;
            if (outside ? b.Z + b.SizeZ > m.Z + margin : b.Z < m.Z - margin) return true;
        }
        return false;
    }

    /// <summary>Отрезок от глаза до точки проходит сквозь коробку (или точка внутри неё) — точку не видно. Коробка — полотно:
    /// за ним прячутся линии рамы (петлевой наличник с вырезами под петли).</summary>
    public static bool Blocked(Point3D eye, Point3D point, Rect3D box, double margin = 0.0005)
    {
        if (box.IsEmpty) return false;
        double enter = 0, exit = 1;
        foreach (var (from, to, min, size) in new[] { (eye.X, point.X, box.X, box.SizeX), (eye.Y, point.Y, box.Y, box.SizeY), (eye.Z, point.Z, box.Z, box.SizeZ) })
        {
            double lo = min + margin, hi = min + size - margin, d = to - from;
            if (hi <= lo) return false;
            if (Math.Abs(d) < 1e-12)
            {
                if (from <= lo || from >= hi) return false;
                continue;
            }
            double t0 = (lo - from) / d, t1 = (hi - from) / d;
            if (t0 > t1) (t0, t1) = (t1, t0);
            enter = Math.Max(enter, t0);
            exit = Math.Min(exit, t1);
            if (enter >= exit) return false;
        }
        return true;
    }

    /// <summary>Длинное ребро — на отрезки не длиннее maxLength: заслонение проверяется по середине отрезка, и у длинной линии
    /// (верхняя поперечка наличника за открытым полотном) прячется только закрытая часть, а не всё или ничего.</summary>
    public static IEnumerable<SeamEdge> Split(SeamEdge edge, double maxLength)
    {
        var along = edge.B - edge.A;
        int parts = maxLength > 0 ? (int)Math.Ceiling(along.Length / maxLength) : 1;
        if (parts <= 1) { yield return edge; yield break; }
        for (int i = 0; i < parts; i++)
            yield return edge with { A = edge.A + along * ((double)i / parts), B = edge.A + along * ((double)(i + 1) / parts) };
    }

    public static Point3D Middle(SeamEdge edge) => new((edge.A.X + edge.B.X) / 2, (edge.A.Y + edge.B.Y) / 2, (edge.A.Z + edge.B.Z) / 2);
}
