using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Стойки и порог красятся только снаружи: грани профиля делятся на наружные (цвет RAL) и внутренние (некрашеный
/// металл). По сечению профиля (поперёк его длины): у грани известно, где металл листа — с другой стороны «наружу»;
/// внутренняя — если наружу она смотрит на другую часть профиля или внутрь него (в выпуклую оболочку сечения дальше 15 мм:
/// дно П-профиля смотрит в его открытую сторону). Наружные — смотрят из профиля сразу; торцы листа — тоже наружные.</summary>
public static class PaintSides
{
    /// <summary>Некрашеный (оцинкованный) металл внутренних сторон.</summary>
    public static Color BareMetal { get; } = Color.FromRgb(0xA4, 0xA8, 0xAD);   // = PowderColors.BareHex

    private const double Sheet = 3, Deep = 15, Far = 1000;   // мм


    /// <summary>Крашеные и некрашеные треугольники детали рамы — как в SolidWorks: bare — на грани вид «Оцинковка» (по
    /// треугольнику, из модели); нет — по правилу <see cref="Split"/> (им же назначена оцинковка в SolidWorks). Треугольники
    /// развёрнуты лицом наружу (<see cref="Split"/>).</summary>
    public static (List<Point3D> Painted, List<Point3D> Bare) Painted(IReadOnlyList<Point3D> triangles, IReadOnlyList<bool>? bare, int? axis = null,
        double mmPerUnit = 1000, (double From, double To)? window = null)
    {
        var sides = Classify(triangles, axis, mmPerUnit, window);
        var painted = new List<Point3D>();
        var metal = new List<Point3D>();
        bool fromModel = bare is not null && bare.Count == sides.Count && bare.Any(b => b);
        for (int i = 0; i < sides.Count; i++)
            ((fromModel ? bare![i] : sides[i].Inner) ? metal : painted).AddRange(sides[i].Tri);
        return (painted, metal);
    }

    /// <summary>Какие грани детали внутренние (большинство их треугольников): грани — треугольники каждой (м, оси детали).
    /// Для вида граней в SolidWorks — то же правило, что на картинках.</summary>
    public static bool[] InnerFaces(IReadOnlyList<IReadOnlyList<Point3D>> faces)
    {
        var (_, inner) = Split(faces.SelectMany(f => f).ToList());
        static (long, long, long) Key(Point3D a, Point3D b, Point3D c) =>
            ((long)Math.Round((a.X + b.X + c.X) * 1e5), (long)Math.Round((a.Y + b.Y + c.Y) * 1e5), (long)Math.Round((a.Z + b.Z + c.Z) * 1e5));
        var innerKeys = new HashSet<(long, long, long)>();
        for (int k = 0; k + 2 < inner.Count; k += 3) innerKeys.Add(Key(inner[k], inner[k + 1], inner[k + 2]));
        return faces.Select(f =>
        {
            int n = 0, hit = 0;
            for (int k = 0; k + 2 < f.Count; k += 3) { n++; if (innerKeys.Contains(Key(f[k], f[k + 1], f[k + 2]))) hit++; }
            return n > 0 && hit * 2 > n;
        }).ToArray();
    }

    /// <summary>Внутренние стороны полотна (по треугольнику): лист — две параллельные стороны на толщину листа (самое частое расстояние); ближняя к
    /// середине полотна — внутренняя (металл), дальняя — наружная (краска); грань без пары (торец, сгиб) — наружная
    /// (пользователь: «внутри цвет метал»). center — середина полотна; координаты — метры.</summary>
    public static bool[] LeafInner(IReadOnlyList<Point3D> triangles, Point3D center)
    {
        int n = triangles.Count / 3;
        var keys = new (int Nx, int Ny, int Nz, double D)[n];
        var planes = new Dictionary<(int, int, int), List<double>>();
        for (int i = 0; i < n; i++)
        {
            Point3D a = triangles[3 * i], b = triangles[3 * i + 1], c = triangles[3 * i + 2];
            var normal = Vector3D.CrossProduct(b - a, c - a);
            if (normal.Length < 1e-15) { keys[i] = (0, 0, 0, double.NaN); continue; }
            normal.Normalize();
            // направление без знака: наибольшая составляющая — положительная
            double big = Math.Abs(normal.X) >= Math.Abs(normal.Y) && Math.Abs(normal.X) >= Math.Abs(normal.Z) ? normal.X
                       : Math.Abs(normal.Y) >= Math.Abs(normal.Z) ? normal.Y : normal.Z;
            if (big < 0) normal = -normal;
            var centroid = new Point3D((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3, (a.Z + b.Z + c.Z) / 3);
            double d = Vector3D.DotProduct(centroid - center, normal) * 1000;   // мм от середины по нормали, со знаком
            var dir = ((int)Math.Round(normal.X * 40), (int)Math.Round(normal.Y * 40), (int)Math.Round(normal.Z * 40));
            keys[i] = (dir.Item1, dir.Item2, dir.Item3, Math.Round(d, 2));
            if (!planes.TryGetValue(dir, out var list)) planes[dir] = list = [];
            list.Add(Math.Round(d, 2));
        }
        var levels = planes.ToDictionary(p => p.Key, p => p.Value.Distinct().OrderBy(v => v).ToArray());
        // толщина листа — самое частое расстояние между соседними параллельными сторонами (0,2–3 мм, по числу треугольников):
        // иначе «парой» становилась стенка соседней ступеньки (видимая стенка полотна красилась как внутренняя)
        var gaps = new Dictionary<double, int>();
        foreach (var (key, list) in planes)
        {
            var all = levels[key];
            foreach (var group in list.GroupBy(v => v))
            {
                int k = Array.IndexOf(all, group.Key);
                foreach (int j in new[] { k - 1, k + 1 })
                {
                    if (j < 0 || j >= all.Length || Math.Sign(all[j]) != Math.Sign(group.Key)) continue;
                    double gap = Math.Round(Math.Abs(Math.Abs(all[j]) - Math.Abs(group.Key)), 2);
                    if (gap is >= 0.2 and <= 3) gaps[gap] = gaps.GetValueOrDefault(gap) + group.Count();
                }
            }
        }
        double sheet = gaps.Count == 0 ? double.NaN : gaps.MaxBy(g => g.Value).Key;
        var inner = new bool[n];
        if (double.IsNaN(sheet)) return inner;
        for (int i = 0; i < n; i++)
        {
            var (nx, ny, nz, d) = keys[i];
            if (double.IsNaN(d) || !levels.TryGetValue((nx, ny, nz), out var all)) continue;
            // пара ровно на толщину листа — дальше от середины (та же сторона от неё): тогда эта — внутренняя
            double far = Math.Abs(d);
            inner[i] = all.Any(o => Math.Sign(o) == Math.Sign(d) && Math.Abs(Math.Abs(o) - far - sheet) <= 0.08);
        }
        return inner;
    }

    /// <summary>Цвет внутренних сторон: некрашеный металл; нержавеющий порог — нержавейка и внутри.</summary>
    public static Color InnerColor(Color outer) =>
        outer == Color.FromRgb(0xB8, 0xBD, 0xC2) ? outer : BareMetal;   // PowderColors.StainlessHex

    /// <summary>Стойка (петлевая, замковая, верхняя) или порог — деталь рамы, крашеная только снаружи.</summary>
    public static bool IsFramePart(string meshName)
    {
        string last = meshName.Split('/')[^1];
        return last.StartsWith("Стійка", StringComparison.Ordinal) || last.StartsWith("Поріг", StringComparison.Ordinal);
    }

    /// <summary>Треугольники профиля — наружные и внутренние, каждый лицом наружу из металла (рисовать без обратной стороны). axis — ось длины профиля (0 X, 1 Y, 2 Z); не задана — самая
    /// длинная сторона габарита. mmPerUnit — сколько мм в единице координат (сцена — метры, срез профиля — мм). window — где
    /// по длине профиль полный (срез для картинки: окно среза; длинные треугольники выходят за него, мелкие — нет): сечение
    /// берётся внутри; не задано — вся длина.</summary>
    public static (List<Point3D> Outer, List<Point3D> Inner) Split(IReadOnlyList<Point3D> triangles, int? axis = null, double mmPerUnit = 1000,
        (double From, double To)? window = null)
    {
        var outer = new List<Point3D>();
        var inner = new List<Point3D>();
        foreach (var (tri, isInner) in Classify(triangles, axis, mmPerUnit, window)) (isInner ? inner : outer).AddRange(tri);
        return (outer, inner);
    }

    // по треугольнику, в порядке входа: развёрнутый лицом наружу и внутренний ли
    private static List<(Point3D[] Tri, bool Inner)> Classify(IReadOnlyList<Point3D> triangles, int? axis, double mmPerUnit,
        (double From, double To)? window)
    {
        var result = new List<(Point3D[] Tri, bool Inner)>(triangles.Count / 3);
        if (triangles.Count < 3) return result;
        double Coord(Point3D p, int k) => k == 0 ? p.X : k == 1 ? p.Y : p.Z;
        int a = axis ?? Enumerable.Range(0, 3).MaxBy(k => triangles.Max(p => Coord(p, k)) - triangles.Min(p => Coord(p, k)));
        int u = (a + 1) % 3, v = (a + 2) % 3;
        Point Flat(Point3D p) => new(Coord(p, u) * mmPerUnit, Coord(p, v) * mmPerUnit);

        // сечение: срезы поперёк длины в нескольких местах (отверстие попадёт не во все), вместе
        double lo = triangles.Min(p => Coord(p, a)), hi = triangles.Max(p => Coord(p, a));
        var (cutLo, cutHi) = window ?? (lo, hi);
        var segments = new List<(Point A, Point B)>();
        foreach (double f in new[] { 0.3, 0.5, 0.7 })
        {
            double cut = cutLo + (cutHi - cutLo) * f;
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                var hits = new List<Point>();
                for (int e = 0; e < 3; e++)
                {
                    var p = triangles[i + e]; var q = triangles[i + (e + 1) % 3];
                    double dp = Coord(p, a) - cut, dq = Coord(q, a) - cut;
                    if (dp * dq >= 0 || dp == dq) continue;
                    double t = dp / (dp - dq);
                    hits.Add(Flat(p + (q - p) * t));
                }
                if (hits.Count == 2) segments.Add((hits[0], hits[1]));
            }
        }
        if (segments.Count == 0)
        {
            for (int i = 0; i + 2 < triangles.Count; i += 3) result.Add(([triangles[i], triangles[i + 1], triangles[i + 2]], false));
            return result;
        }
        var hull = Hull(segments.SelectMany(s => new[] { s.A, s.B }).ToList());
        var seen = new Dictionary<(long, long, long, long, long, long), (bool Inner, Vector Out)>();

        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            var p0 = triangles[i]; var p1 = triangles[i + 1]; var p2 = triangles[i + 2];
            var n = Vector3D.CrossProduct(p1 - p0, p2 - p0);
            var flatN = new Vector(Coord((Point3D)n, u), Coord((Point3D)n, v));
            bool side = n.Length > 1e-18 && flatN.Length > 0.3 * n.Length;   // торцы и поперечные грани — наружные
            if (!side)
            {
                // торец — лицом от середины профиля по длине
                double mid = (lo + hi) / 2, along = Coord(new Point3D((p0.X + p1.X + p2.X) / 3, (p0.Y + p1.Y + p2.Y) / 3, (p0.Z + p1.Z + p2.Z) / 3), a) - mid;
                bool flipCap = Coord((Point3D)n, a) * along < 0;
                result.Add((flipCap ? [p0, p2, p1] : [p0, p1, p2], false));
                continue;
            }
            flatN.Normalize();
            // грань в сечении — отрезок: голосуют точки вдоль него (по одному центру половинки большой грани у подгиба
            // получали разную сторону — косой треугольник другого цвета)
            var flat = new[] { Flat(p0), Flat(p1), Flat(p2) };
            var dir = new Vector(-flatN.Y, flatN.X);
            var ends = flat.OrderBy(q => (Vector)q * dir).ToArray();
            // треугольники одной грани вдоль профиля дают в сечении одну и ту же проекцию — лучи считаются раз на проекцию
            // (сторона и «наружу» от знака нормали не зависят; порядок концов и знак нормали — приведены)
            var key = ProjectionKey(ends[0], ends[2], flatN);
            if (!seen.TryGetValue(key, out var known))
            {
                known = Vote(ends, flatN, dir);
                seen[key] = known;
            }
            // лицом наружу (от металла листа): обратные стороны не рисуются — две стороны листа в 0,5 мм друг от друга
            // не просвечивают одна сквозь другую
            bool flip = flatN * known.Out < 0;
            result.Add((flip ? [p0, p2, p1] : [p0, p1, p2], known.Inner));
        }
        return result;

        (bool Inner, Vector Out) Vote(Point[] ends, Vector flatN, Vector dir)
        {
            int innerVotes = 0, votes = 0;
            Vector d = flatN;
            double bestSpan = -1;
            foreach (double f in new[] { 0.1, 0.3, 0.5, 0.7, 0.9 })
            {
                var c = ends[0] + (ends[2] - ends[0]) * f;
                // наружу — туда, где металла рядом нет (в другую сторону — вторая сторона листа на толщине)
                double plus = Hit(segments, c, flatN), minus = Hit(segments, c, -flatN);
                var out1 = plus >= minus ? flatN : -flatN;
                double ahead = Math.Max(plus, minus);
                // ни с одной стороны нет второй стороны листа — это кромка (стенка отверстия, торец): красится
                bool edge = Math.Min(plus, minus) > Sheet;
                // смотрит в оболочку глубоко — внутри, если над гранью металл с обеих сторон (дно «корыта»); с одной —
                // открытый угол (выступ двойного загиба за стенку) — снаружи
                var above = c + out1 * 2 * Sheet;
                bool walled = Hit(segments, above, dir) < Far && Hit(segments, above, -dir) < Far;
                bool voteInner = !edge && (ahead < Far || walled && Inside(hull, c + out1 * 0.05, out1) > Deep);
                if (voteInner) innerVotes++;
                votes++;
                double span = Math.Abs(plus - minus);
                if (span > bestSpan) { bestSpan = span; d = out1; }   // направление «наружу» — по самой однозначной точке
            }
            return (innerVotes * 2 > votes, d);
        }
    }

    // проекция треугольника в сечении: концы (по порядку) и нормаль (по знаку), с точностью 0,1 мкм
    private static (long, long, long, long, long, long) ProjectionKey(Point a, Point b, Vector n)
    {
        if (a.X > b.X || a.X == b.X && a.Y > b.Y) (a, b) = (b, a);
        if (n.X < 0 || n.X == 0 && n.Y < 0) n = -n;
        static long R(double x) => (long)Math.Round(x * 1e4);
        return (R(a.X), R(a.Y), R(b.X), R(b.Y), R(n.X * 1e3), R(n.Y * 1e3));
    }

    // расстояние по лучу до ближайшего отрезка сечения (Far — не задевает)
    private static double Hit(List<(Point A, Point B)> segments, Point from, Vector dir)
    {
        var o = from + dir * 0.05;
        double best = Far;
        foreach (var (a, b) in segments)
        {
            var e = b - a;
            double den = Vector.CrossProduct(dir, e);
            if (Math.Abs(den) < 1e-12) continue;
            var w = a - o;
            double t = Vector.CrossProduct(w, e) / den, s = Vector.CrossProduct(w, dir) / den;
            if (t > 1e-6 && s >= -1e-9 && s <= 1 + 1e-9 && t < best) best = t;
        }
        return best;
    }

    // сколько луч идёт внутри выпуклой оболочки (0 — начало снаружи)
    private static double Inside(IReadOnlyList<Point> hull, Point from, Vector dir)
    {
        if (hull.Count < 3) return 0;
        double exit = double.MaxValue;
        for (int i = 0; i < hull.Count; i++)
        {
            var a = hull[i]; var b = hull[(i + 1) % hull.Count];
            var edge = b - a;
            var outward = new Vector(edge.Y, -edge.X);   // оболочка против часовой стрелки — наружная нормаль справа
            double dist = (from - a) * outward;
            if (dist > 1e-9) return 0;   // точка снаружи
            double rate = dir * outward;
            if (rate > 1e-12) exit = Math.Min(exit, -dist / rate);
        }
        return exit == double.MaxValue ? Far : exit;
    }

    // выпуклая оболочка (Эндрю), против часовой стрелки
    private static List<Point> Hull(List<Point> pts)
    {
        var p = pts.Distinct().OrderBy(x => x.X).ThenBy(x => x.Y).ToList();
        if (p.Count < 3) return p;
        static double Cross(Point o, Point a, Point b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var h = new List<Point>();
        foreach (var x in p) { while (h.Count >= 2 && Cross(h[^2], h[^1], x) <= 0) h.RemoveAt(h.Count - 1); h.Add(x); }
        int lower = h.Count + 1;
        for (int i = p.Count - 2; i >= 0; i--) { var x = p[i]; while (h.Count >= lower && Cross(h[^2], h[^1], x) <= 0) h.RemoveAt(h.Count - 1); h.Add(x); }
        h.RemoveAt(h.Count - 1);
        return h;
    }
}
