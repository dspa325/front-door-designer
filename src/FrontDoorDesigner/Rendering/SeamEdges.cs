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
}
