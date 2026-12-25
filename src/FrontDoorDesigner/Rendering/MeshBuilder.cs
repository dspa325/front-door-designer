using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Сборка MeshGeometry3D из параллелепипедов и цилиндров с нормалями и UV.</summary>
public sealed class MeshBuilder
{
    // обычные списки, а не коллекции WPF: добавление в Point3DCollection по одной точке — уведомления и проверки на каждую
    // (замер 23.12.2026: 162 тыс. треугольников двери — 2,9 с в потоке окна); коллекции WPF создаются разом в ToMesh
    private readonly System.Collections.Generic.List<Point3D> _positions = new();
    private readonly System.Collections.Generic.List<Vector3D> _normals = new();
    private readonly System.Collections.Generic.List<Point> _uv = new();
    private readonly System.Collections.Generic.List<int> _indices = new();

    public int TriangleCount => _indices.Count / 3;

    public void AddBox(Rect3D r)
    {
        double x0 = r.X, x1 = r.X + r.SizeX, y0 = r.Y, y1 = r.Y + r.SizeY, z0 = r.Z, z1 = r.Z + r.SizeZ;
        AddQuad(new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), new(0, 0, 1));   // перед
        AddQuad(new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0), new(0, 0, -1));  // зад
        AddQuad(new(x1, y0, z1), new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), new(1, 0, 0));   // право
        AddQuad(new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0), new(-1, 0, 0));  // лево
        AddQuad(new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), new(x0, y1, z0), new(0, 1, 0));   // верх
        AddQuad(new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1), new(0, -1, 0));  // низ
    }

    /// <summary>Цилиндр вдоль оси Y со сглаженными нормалями.</summary>
    public void AddCylinderY(double cx, double cz, double radius, double y0, double y1, int segments = 24)
    {
        for (int i = 0; i < segments; i++)
        {
            double a0 = 2 * Math.PI * i / segments, a1 = 2 * Math.PI * (i + 1) / segments;
            var n0 = new Vector3D(Math.Cos(a0), 0, Math.Sin(a0));
            var n1 = new Vector3D(Math.Cos(a1), 0, Math.Sin(a1));
            var p00 = new Point3D(cx + radius * n0.X, y0, cz + radius * n0.Z);
            var p01 = new Point3D(cx + radius * n0.X, y1, cz + radius * n0.Z);
            var p10 = new Point3D(cx + radius * n1.X, y0, cz + radius * n1.Z);
            var p11 = new Point3D(cx + radius * n1.X, y1, cz + radius * n1.Z);

            int b = _positions.Count;
            AddVertex(p00, n0, new Point(i / (double)segments, 1));
            AddVertex(p01, n0, new Point(i / (double)segments, 0));
            AddVertex(p10, n1, new Point((i + 1) / (double)segments, 1));
            AddVertex(p11, n1, new Point((i + 1) / (double)segments, 0));
            AddTriangle(b, b + 1, b + 2);
            AddTriangle(b + 1, b + 3, b + 2);

            AddCapTriangle(new Point3D(cx, y1, cz), p11, p01, new Vector3D(0, 1, 0));
            AddCapTriangle(new Point3D(cx, y0, cz), p00, p10, new Vector3D(0, -1, 0));
        }
    }

    /// <summary>Готовые треугольники (по три точки подряд) с плоскими нормалями; вырожденные пропускаются.</summary>
    public void AddTriangles(System.Collections.Generic.IReadOnlyList<Point3D> points)
    {
        for (int i = 0; i + 2 < points.Count; i += 3)
        {
            Point3D a = points[i], b = points[i + 1], c = points[i + 2];
            var n = Vector3D.CrossProduct(b - a, c - a);
            if (n.LengthSquared < 1e-18) continue;
            n.Normalize();
            int start = _positions.Count;
            AddVertex(a, n, new Point(0, 0));
            AddVertex(b, n, new Point(1, 0));
            AddVertex(c, n, new Point(0, 1));
            AddTriangle(start, start + 1, start + 2);
        }
    }

    /// <summary>Готовые треугольники с текстурными координатами uv(точка, нормаль грани) — для текстур в мировых координатах.</summary>
    public void AddTriangles(System.Collections.Generic.IReadOnlyList<Point3D> points, System.Func<Point3D, Vector3D, Point> uv)
    {
        for (int i = 0; i + 2 < points.Count; i += 3)
        {
            Point3D a = points[i], b = points[i + 1], c = points[i + 2];
            var n = Vector3D.CrossProduct(b - a, c - a);
            if (n.LengthSquared < 1e-18) continue;
            n.Normalize();
            int start = _positions.Count;
            AddVertex(a, n, uv(a, n));
            AddVertex(b, n, uv(b, n));
            AddVertex(c, n, uv(c, n));
            AddTriangle(start, start + 1, start + 2);
        }
    }

    /// <summary>Четырёхугольник с заданными текстурными координатами (для текстур в мировых координатах).</summary>
    public void AddQuadUv(Point3D a, Point3D b, Point3D c, Point3D d, Vector3D n, Point ta, Point tb, Point tc, Point td)
    {
        int i = _positions.Count;
        AddVertex(a, n, ta);
        AddVertex(b, n, tb);
        AddVertex(c, n, tc);
        AddVertex(d, n, td);
        AddTriangle(i, i + 1, i + 2);
        AddTriangle(i, i + 2, i + 3);
    }

    /// <summary>Четырёхугольник с UV по умолчанию: (0,1) (1,1) (1,0) (0,0).</summary>
    public void AddQuad(Point3D a, Point3D b, Point3D c, Point3D d, Vector3D n) =>
        AddQuadUv(a, b, c, d, n, new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0));

    /// <summary>Сфера с развёрткой широта/долгота. roughness &gt; 0 искажает радиус шумом —
    /// получается живая крона вместо идеального шара (шум берётся от направления, поэтому без шва).</summary>
    public void AddSphere(Point3D center, double radius, int slices = 32, int stacks = 20, double roughness = 0)
    {
        int start = _positions.Count;
        for (int i = 0; i <= stacks; i++)
        {
            double theta = Math.PI * i / stacks;
            for (int j = 0; j <= slices; j++)
            {
                double phi = 2 * Math.PI * j / slices;
                var n = new Vector3D(Math.Sin(theta) * Math.Cos(phi), Math.Cos(theta), Math.Sin(theta) * Math.Sin(phi));
                double r = radius;
                if (roughness > 0)
                {
                    double bump = WoodTexture.Fbm(n.X * 2.6 + n.Z * 1.7 + 5, n.Y * 2.6 - n.Z * 0.9 + 5, 3, 77) - 0.5;
                    r *= 1 + roughness * bump * 2;
                }
                AddVertex(center + n * r, n, new Point(j / (double)slices, i / (double)stacks));
            }
        }
        int row = slices + 1;
        for (int i = 0; i < stacks; i++)
        {
            for (int j = 0; j < slices; j++)
            {
                int a = start + i * row + j, b = a + row, c = a + 1, d = b + 1;
                AddTriangle(a, c, b);
                AddTriangle(c, d, b);
            }
        }
    }

    public MeshGeometry3D ToMesh()
    {
        var mesh = new MeshGeometry3D
        {
            Positions = new Point3DCollection(_positions),
            Normals = new Vector3DCollection(_normals),
            TextureCoordinates = new PointCollection(_uv),
            TriangleIndices = new Int32Collection(_indices),
        };
        mesh.Freeze();
        return mesh;
    }

    private void AddCapTriangle(Point3D a, Point3D b, Point3D c, Vector3D n)
    {
        int i = _positions.Count;
        AddVertex(a, n, new Point(0.5, 0.5));
        AddVertex(b, n, new Point(1, 0));
        AddVertex(c, n, new Point(0, 0));
        AddTriangle(i, i + 1, i + 2);
    }

    private void AddVertex(Point3D p, Vector3D n, Point uv)
    {
        _positions.Add(p);
        _normals.Add(n);
        _uv.Add(uv);
    }

    private void AddTriangle(int a, int b, int c)
    {
        _indices.Add(a);
        _indices.Add(b);
        _indices.Add(c);
    }
}
