using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Отверстие в листе детали: центр в осях детали (U — вдоль, V — поперёк), мм; диаметр, мм.</summary>
public sealed record PartHole(Point Center, double Diameter);

/// <summary>Деталь в своих осях (<see cref="PartMeshes.Frame"/>), мм от угла габарита: длина по U, ширина по V,
/// высота по N (лицо к зрителю), отверстия в листе — для размеров на картинке.</summary>
public sealed record PartShape(Point3D Center, Vector3D U, Vector3D V, Vector3D N, double Length, double Width, double Height,
    IReadOnlyList<PartHole> Holes, double FlangeV = 0)
{
    /// <summary>Точка сцены (м) — в осях детали, мм от угла габарита.</summary>
    public Point3D ToLocal(Point3D p)
    {
        var d = p - Center;
        return new Point3D(Vector3D.DotProduct(d, U) * 1000 + Length / 2, Vector3D.DotProduct(d, V) * 1000 + Width / 2, Vector3D.DotProduct(d, N) * 1000 + Height / 2);
    }

    /// <summary>Направление в осях детали — в сцене.</summary>
    public Vector3D ToScene(Vector3D local) => U * local.X + V * local.Y + N * local.Z;

    /// <summary>Точка детали (мм в её осях от угла габарита) — в координатах сцены (м).</summary>
    public Point3D ToScene(double u, double v, double n) =>
        Center + U * ((u - Length / 2) / 1000) + V * ((v - Width / 2) / 1000) + N * ((n - Height / 2) / 1000);
}

public static class PartGeometry
{
    /// <summary>Форма детали из её сеток — из памяти, пока сетки те же (<see cref="MeshMemo"/>).</summary>
    public static PartShape AnalyzeOf(IReadOnlyList<RawMesh> meshes) =>
        MeshMemo.Of("форма", MeshMemo.Keys(meshes), () => Analyze(meshes.SelectMany(m => m.Triangles).ToList()));

    public static PartShape Analyze(IReadOnlyList<Point3D> triangles)
    {
        var (c, u, v, n) = PartMeshes.Frame(triangles);
        double Lo(Vector3D d) => triangles.Min(p => Vector3D.DotProduct((Vector3D)(p - c), d)) * 1000;
        double Hi(Vector3D d) => triangles.Max(p => Vector3D.DotProduct((Vector3D)(p - c), d)) * 1000;
        double u0 = Lo(u), u1 = Hi(u), v0 = Lo(v), v1 = Hi(v), n0 = Lo(n), n1 = Hi(n);
        Point Local(Point3D p) => new(Vector3D.DotProduct(p - c, u) * 1000 - u0, Vector3D.DotProduct(p - c, v) * 1000 - v0);

        // стенки отверстий: грани поперёк листа (нормаль в плоскости детали), целиком внутри габарита — не края и не полки
        const double edge = 3;
        double length = u1 - u0, width = v1 - v0;
        var walls = new List<Point[]>();
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            var nn = Vector3D.CrossProduct(triangles[i + 1] - triangles[i], triangles[i + 2] - triangles[i]);
            if (nn.Length < 1e-15) continue;
            nn.Normalize();
            if (Math.Abs(Vector3D.DotProduct(nn, n)) > 0.3) continue;
            var pts = new[] { Local(triangles[i]), Local(triangles[i + 1]), Local(triangles[i + 2]) };
            if (pts.All(p => p.X > edge && p.X < length - edge && p.Y > edge && p.Y < width - edge)) walls.Add(pts);
        }
        // стенки одного отверстия — соседние: сливаются по общим вершинам (точки в пределах 0,05 мм)
        var groups = new List<List<Point>>();
        foreach (var w in walls)
        {
            var touching = groups.Where(g => g.Any(p => w.Any(q => (p - q).Length < 0.05))).ToList();
            var merged = new List<Point>(w);
            foreach (var g in touching) { merged.AddRange(g); groups.Remove(g); }
            groups.Add(merged);
        }
        var holes = groups.Where(g => g.Count >= 12)
            .Select(g =>
            {
                var center = new Point(g.Average(p => p.X), g.Average(p => p.Y));
                return new PartHole(new Point(Math.Round(center.X, 2), Math.Round(center.Y, 2)), Math.Round(2 * g.Average(p => (p - center).Length), 2));
            })
            .OrderBy(h => h.Center.X).ThenBy(h => h.Center.Y).ToList();
        var mid = c + u * ((u0 + u1) / 2000) + v * ((v0 + v1) / 2000) + n * ((n0 + n1) / 2000);
        // полка — у какого края по V: точки выше середины высоты (к зрителю)
        var high = triangles.Where(p => Vector3D.DotProduct(p - c, n) * 1000 - n0 > (n1 - n0) * 0.6).Select(p => Local(p).Y).ToList();
        double flangeV = high.Count > 0 ? Math.Round(high.Average(), 2) : 0;
        return new PartShape(mid, u, v, n, Math.Round(length, 2), Math.Round(width, 2), Math.Round(n1 - n0, 2), holes, flangeV);
    }
}
