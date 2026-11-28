using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

public enum ProfileKind { Post, Sill }

/// <summary>Короткий отрезок детали с сечением — в своих осях, мм: X — поперёк (ширина стойки / высота порога),
/// Y — глубина рамы, Z — вдоль детали (сечение в плоскости Z = 0, отрезок уходит в −Z). X и Y — от центра сечения.
/// Bare — по треугольнику: на грани в SolidWorks оцинковка (нет — неизвестно, покраска по правилу).</summary>
public sealed record SliceResult(IReadOnlyList<Point3D> Triangles, IReadOnlyList<(Point A, Point B)> Outline, double Across, double Depth,
    IReadOnlyList<bool>? Bare = null);

/// <summary>Размер полки на чертеже: концы полки, концы размерной линии (в плоскости сечения, мм) и сторона наружу.</summary>
public sealed record ProfileDimension(Point A, Point B, Point LineA, Point LineB, Vector Out);

/// <summary>Двойной щелчок по картинке стойки или порога в панели «Конструкція»: какая это деталь модели и её срез из сетки —
/// профиль рисуется по настоящей геометрии из SolidWorks (после правки размеров — по перестроенной).</summary>
/// <summary>Стойка рамы по месту в двери.</summary>
public enum PostRole { Hinge, Top, Lock }

public static class ProfileSlice
{
    /// <summary>Стойка (петлевая, замковая) или порог по имени сетки; щелчок по заглушке в стойке — тоже стойка.
    /// Component — имя компонента детали (все его сетки, без отдельных тел вроде заглушек).</summary>
    public static (ProfileKind Kind, string Component)? PartOf(string meshName)
    {
        var segments = meshName.Split('/');
        for (int i = segments.Length - 1; i >= 0; i--)
        {
            string s = segments[i];
            ProfileKind? kind = IsHingePost(s) || IsLockPost(s) || IsTopPost(s)
                ? ProfileKind.Post
                : s.StartsWith("Поріг", StringComparison.Ordinal) ? ProfileKind.Sill : null;
            // подсборки («Стійка-петльова-2-ПК-63-мм-1») — не деталь: деталь — последний такой сегмент
            if (kind is { } k && (i == segments.Length - 1 || !IsKindSegment(segments[i + 1])))
                return (k, string.Join('/', segments[..(i + 1)]));
        }
        return null;
    }

    /// <summary>Отрезки контура среза (каждый — от своего треугольника, порядок и направление любые) — замкнутые фигуры
    /// сечения листа, для заливки. Концы сцепляются с допуском 0,01 мм; незамкнутая цепочка — тоже фигура (от 3 точек).</summary>
    public static IReadOnlyList<IReadOnlyList<Point>> SectionLoops(IReadOnlyList<(Point A, Point B)> outline)
    {
        // 1. концы отрезков ближе Tol·1,5 — один узел (центр — первая точка узла). Склеенные узлы дают настоящий граф: в закрытом
        //    загибе листы касаются, в узлах сходятся 4–8 крошечных отрезков с концами вразброс на сотые миллиметра; обход по
        //    точкам (а не узлам) сворачивал не в ту ветку и упирался в тупик — сечение оставалось без заливки
        const double Tol = 0.01;
        (long, long) Key(Point p) => ((long)Math.Round(p.X / Tol), (long)Math.Round(p.Y / Tol));
        var centers = new List<Point>();
        var cells = new Dictionary<(long, long), List<int>>();
        int Node(Point p)
        {
            var (kx, ky) = Key(p);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((kx + dx, ky + dy), out var list))
                        foreach (int n in list)
                            if ((centers[n] - p).Length < Tol * 1.5) return n;
            centers.Add(p);
            if (!cells.TryGetValue((kx, ky), out var own)) cells[(kx, ky)] = own = new();
            own.Add(centers.Count - 1);
            return centers.Count - 1;
        }
        var ends = outline.Select(o => (A: Node(o.A), B: Node(o.B))).ToList();
        var at = new List<int>[centers.Count];
        for (int i = 0; i < at.Length; i++) at[i] = new();
        for (int i = 0; i < ends.Count; i++)
        {
            if (ends[i].A == ends[i].B) continue;   // крошечный — внутри узла
            at[ends[i].A].Add(i);
            at[ends[i].B].Add(i);
        }
        // 2. обход по узлам: в узле — любой неиспользованный отрезок; у каждого узла чётное число отрезков — обход
        //    возвращается к началу, какую бы ветку ни выбрал
        var used = new bool[outline.Count];
        var loops = new List<IReadOnlyList<Point>>();
        for (int s = 0; s < ends.Count; s++)
        {
            if (used[s] || ends[s].A == ends[s].B) continue;
            used[s] = true;
            int start = ends[s].A, cur = ends[s].B;
            var loop = new List<Point> { centers[start] };
            while (cur != start)
            {
                loop.Add(centers[cur]);
                int n = at[cur].FirstOrDefault(i => !used[i], -1);
                if (n < 0) break;
                used[n] = true;
                cur = ends[n].A == cur ? ends[n].B : ends[n].A;
            }
            // только замкнутые: открытый кусок контура, залитый как фигура, ложился треугольником через всю деталь. Зазор меньше
            // миллиметра — замкнута
            if (loop.Count >= 3 && (cur == start || (centers[cur] - centers[start]).Length < 1.0)) loops.Add(loop);
        }
        return loops;
    }

    /// <summary>Раскладка размеров полок как на чертеже: полка вдоль X сечения — размер сбоку по Y (со стороны, к которой
    /// полка ближе), вдоль Y — сбоку по X; косые — у самой полки. Размер стоит снаружи профиля у своей полки: на отступе от
    /// самой выступающей точки профиля в её пролёте (под полкой, где пусто, — сразу под ней, а не в общем ряду у края).
    /// Соседние полки одной стороны, стыкующиеся концами, — цепочкой на одной линии; перекрывающиеся — рядами, короткие
    /// ближе. Порядок — как у полок.</summary>
    // сторона полки «пустая», если дальше полки по эту сторону — не больше толщины листа с краской
    private const double FreeSideMm = 3;

    public static IReadOnlyList<ProfileDimension> LayoutDimensions(IReadOnlyList<(Point A, Point B)> outline, IReadOnlyList<(Point A, Point B)> flanges)
    {
        var dims = new ProfileDimension?[flanges.Count];
        if (outline.Count == 0) return Array.Empty<ProfileDimension>();
        var pts = outline.SelectMany(o => new[] { o.A, o.B }).ToList();
        double u0 = pts.Min(p => p.X), u1 = pts.Max(p => p.X), v0 = pts.Min(p => p.Y), v1 = pts.Max(p => p.Y);
        double uc = (u0 + u1) / 2, vc = (v0 + v1) / 2;
        double size = Math.Max(u1 - u0, v1 - v0);
        double gap = Math.Max(7, size * 0.11), row = Math.Max(7, size * 0.12);

        // самая выступающая наружу точка профиля в пролёте [from, to]: по Y над/под пролётом по X (alongU) или по X
        double Extreme(bool alongU, int side, double from, double to)
        {
            double best = side < 0 ? double.MaxValue : double.MinValue;
            foreach (var (a, b) in outline)
            {
                double pa = alongU ? a.X : a.Y, pb = alongU ? b.X : b.Y;
                double qa = alongU ? a.Y : a.X, qb = alongU ? b.Y : b.X;
                double lo = Math.Max(Math.Min(pa, pb), from - 0.01), hi = Math.Min(Math.Max(pa, pb), to + 0.01);
                if (lo > hi) continue;
                foreach (double t in new[] { lo, hi })
                {
                    double q = Math.Abs(pb - pa) < 1e-9 ? (side < 0 ? Math.Min(qa, qb) : Math.Max(qa, qb)) : qa + (qb - qa) * (t - pa) / (pb - pa);
                    best = side < 0 ? Math.Min(best, q) : Math.Max(best, q);
                }
            }
            return best;
        }

        var groups = new Dictionary<(bool AlongU, int Side), List<(int Index, double From, double To, double Base)>>();
        for (int i = 0; i < flanges.Count; i++)
        {
            var (a, b) = flanges[i];
            var d = b - a;
            double len = d.Length;
            bool alongU = Math.Abs(d.Y) < 0.03 * len, alongV = Math.Abs(d.X) < 0.03 * len;
            if (!alongU && !alongV)
            {
                var n = new Vector(-d.Y, d.X);
                n.Normalize();
                var mid = new Vector((a.X + b.X) / 2 - uc, (a.Y + b.Y) / 2 - vc);
                if (Vector.Multiply(mid, n) < 0) n = -n;
                dims[i] = new ProfileDimension(a, b, a + n * gap, b + n * gap, n);
                continue;
            }
            double across = alongU ? (a.Y + b.Y) / 2 : (a.X + b.X) / 2;
            int side = across < (alongU ? vc : uc) ? -1 : 1;
            double from = alongU ? Math.Min(a.X, b.X) : Math.Min(a.Y, b.Y), to = alongU ? Math.Max(a.X, b.X) : Math.Max(a.Y, b.Y);
            // полка почти посередине сечения (средняя полка «12» порога 23 — на 0,5 мм ниже середины) уходила размером на
            // дальнюю сторону, за другие полки. Если с одной стороны над полкой пусто (только сам лист), а с другой — деталь,
            // размер — на пустую сторону, у самой полки
            // концы пролёта — без гибов к соседним полкам (стенка у конца полки — не «деталь над полкой»)
            double inset = Math.Min(FreeSideMm, (to - from) / 4);
            bool Free(int s) => Math.Abs(Extreme(alongU, s, from + inset, to - inset) - across) < FreeSideMm;
            if (!Free(side) && Free(-side)) side = -side;
            var key = (alongU, side);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new();
            list.Add((i, from, to, Extreme(alongU, side, from, to)));
        }

        foreach (var ((alongU, side), items) in groups)
        {
            // цепочки: полки, стыкующиеся концами (без перекрытия), — одна линия на уровне самой выступающей из них
            var chains = new List<List<(int Index, double From, double To, double Base)>>();
            foreach (var it in items.OrderBy(x => x.From))
            {
                var chain = chains.FirstOrDefault(c => Math.Abs(c[^1].To - it.From) < 0.6);
                if (chain is null) chains.Add(new() { it });
                else chain.Add(it);
            }
            var placed = new List<(double From, double To, double Line)>();
            foreach (var chain in chains.OrderBy(c => c[^1].To - c[0].From))   // короткие — ближе к детали
            {
                double from = chain[0].From, to = chain[^1].To;
                double baseLine = side < 0 ? chain.Min(x => x.Base) : chain.Max(x => x.Base);
                // цепочка из нескольких полок — на ряд дальше (как на макете: короткая встала на линию длинной)
                double line = baseLine + side * (gap + (chain.Count > 1 ? row : 0));
                foreach (var other in placed.Where(o => to + 1.5 > o.From && from - 1.5 < o.To))
                    line = side < 0 ? Math.Min(line, other.Line - row) : Math.Max(line, other.Line + row);
                placed.Add((from, to, line));
                foreach (var it in chain)
                {
                    var (a, b) = flanges[it.Index];
                    dims[it.Index] = alongU
                        ? new ProfileDimension(a, b, new Point(a.X, line), new Point(b.X, line), new Vector(0, side))
                        : new ProfileDimension(a, b, new Point(line, a.Y), new Point(line, b.Y), new Vector(side, 0));
                }
            }
        }
        return dims.Select(x => x!).ToList();
    }

    /// <summary>Размеры полок для показа: от гиба до гиба (<see cref="BendToBend"/>), все полки (общих размеров нет),
    /// без мелочи короче 3 мм.</summary>
    /// <summary>Толщина подгиба стойки: краска + металл + зазор 0,1 + металл + краска — внутри подгиба краски нет (пользователь:
    /// «0,1 + 0,5 + зазор + 0,5 + 0,1»).</summary>
    public static double HemMm(double metalMm, double paintMm = 0) => Math.Round(2 * metalMm + 0.1 + 2 * paintMm, 3);

    /// <summary>Поперёк подгиба у его середины: от наружной кромки hem (полка подгиба) до наружной стенки второго листа —
    /// самая дальняя параллельная линия сечения, перекрывающая середину, в пределах двойного листа с зазором. Нет — null.</summary>
    public static (Point A, Point B)? HemAcross(IReadOnlyList<(Point A, Point B)> outline, (Point A, Point B) hem, double sheetMm)
    {
        var along = hem.B - hem.A;
        double len = along.Length;
        if (len < 1e-6) return null;
        var u = along / len;
        var n = new Vector(-u.Y, u.X);
        var mid = hem.A + u * (len / 2);
        double window = 3 * Math.Max(0.3, sheetMm) + 1;
        double best = 0;
        foreach (var (a, b) in outline)
        {
            var d = b - a;
            if (d.Length < 1e-6 || Math.Abs(Vector.CrossProduct(d / d.Length, u)) > 0.02) continue;   // не параллельна
            double ta = (a - hem.A) * u, tb = (b - hem.A) * u;
            if (len / 2 < Math.Min(ta, tb) - 1e-6 || len / 2 > Math.Max(ta, tb) + 1e-6) continue;   // не у середины
            double off = (a - hem.A) * n;
            if (Math.Abs(off) <= window && Math.Abs(off) > Math.Abs(best)) best = off;
        }
        return Math.Abs(best) < 1e-6 ? null : (mid, mid + n * best);
    }

    public static IReadOnlyList<(Point A, Point B)> Flanges(SliceResult slice, double sheetMm) =>
        BendToBend(slice, sheetMm).Where(f => (f.B - f.A).Length >= 3).ToList();

    /// <summary>Толщина листа по самой сетке: чаще всего (по длине перекрытия) встречающееся расстояние между параллельными
    /// линиями сечения от 0,2 до 3 мм — у каждой полки это её две стороны; зазор подгиба 0,1 и сам подгиб (2s + 0,1) реже.
    /// Не нашлась — null.</summary>
    public static double? SheetOf(SliceResult slice)
    {
        var segs = slice.Outline.Select(o => (o.A, D: o.B - o.A)).Where(x => x.D.Length > 1e-6)
            .Select(x => { var u = x.D / x.D.Length; return (x.A, B: x.A + x.D, U: u, L: x.D.Length); }).ToList();
        var weight = new Dictionary<int, double>();
        for (int i = 0; i < segs.Count; i++)
            for (int j = i + 1; j < segs.Count; j++)
            {
                var (a, b) = (segs[i], segs[j]);
                if (Math.Abs(Vector.CrossProduct(a.U, b.U)) > 0.01) continue;
                double d = Math.Abs(Vector.CrossProduct(a.U, b.A - a.A));
                if (d < 0.2 || d > 3) continue;
                double tb0 = (b.A - a.A) * a.U, tb1 = (b.B - a.A) * a.U;
                double overlap = Math.Min(a.L, Math.Max(tb0, tb1)) - Math.Max(0, Math.Min(tb0, tb1));
                if (overlap < 2) continue;
                int key = (int)Math.Round(d / 0.05);
                weight[key] = weight.GetValueOrDefault(key) + overlap;
            }
        return weight.Count == 0 ? null : Math.Round(weight.MaxBy(w => w.Value).Key * 0.05, 3);
    }

    /// <summary>Полки сечения от гиба до гиба, как размеры полок в SolidWorks: прямые участки наружной стороны листа идут
    /// цепочкой вдоль профиля, каждая полка — до условного угла, где сходятся прямые её и соседней полки (закругление гиба
    /// не в счёт); у свободного края — до самого края.</summary>
    public static IReadOnlyList<(Point A, Point B)> BendToBend(SliceResult slice, double sheetMm)
    {
        // толщина — меньшая из сетки и поля: в поле её уже поменяли, а сетка на картинке ещё прежняя — с толщиной из поля
        // (больше настоящей) подгиб принимался за вторую сторону стенки и пропадал (10.11.2026, пользователь: «размер 1,1
        // пропадает» при 0,5 → 0,7). Меньшая — и когда поле тоньше сетки: две стороны листа всё равно в пределах 1,6·s + 0,1
        double sheet = Math.Max(0.3, Math.Min(sheetMm, SheetOf(slice) ?? sheetMm));
        var edges = OuterEdges(slice, sheet);
        var result = new List<(Point A, Point B)>();
        var left = new List<(Point A, Point B)>(edges);
        double reach = 4 * sheet + 8;   // от конца полки до начала соседней: дуга гиба
        while (left.Count > 0)
        {
            // начало цепочки — край, у которого нет соседа (свободный край листа); замкнутый профиль — с любой полки
            int start = 0; bool startAtB = false; double best = -1;
            for (int k = 0; k < left.Count; k++)
                foreach (bool atB in new[] { false, true })
                {
                    var p = atB ? left[k].B : left[k].A;
                    double nearest = left.Where((_, m) => m != k).SelectMany(e => new[] { e.A, e.B }).Select(q => (q - p).Length).DefaultIfEmpty(double.MaxValue).Min();
                    if (nearest > best) (best, start, startAtB) = (nearest, k, atB);
                }
            var chain = new List<(Point From, Point To)>();
            var first = left[start];
            left.RemoveAt(start);
            chain.Add(startAtB ? (first.B, first.A) : (first.A, first.B));
            while (true)
            {
                var exit = chain[^1].To;
                int next = -1; bool nextAtB = false; double near = reach;
                for (int k = 0; k < left.Count; k++)
                {
                    if ((left[k].A - exit).Length < near) (near, next, nextAtB) = ((left[k].A - exit).Length, k, false);
                    if ((left[k].B - exit).Length < near) (near, next, nextAtB) = ((left[k].B - exit).Length, k, true);
                }
                if (next < 0) break;
                var e = left[next];
                left.RemoveAt(next);
                chain.Add(nextAtB ? (e.B, e.A) : (e.A, e.B));
            }
            // условные углы между соседними полками; у параллельных соседей (подгиб, загиб на 180°) угла нет — каждая полка
            // до наружного края загиба; края цепочки — как есть
            var starts = chain.Select(c => c.From).ToArray();
            var ends = chain.Select(c => c.To).ToArray();
            for (int k = 0; k + 1 < chain.Count; k++)
            {
                if (Intersect(chain[k].From, chain[k].To, chain[k + 1].From, chain[k + 1].To) is { } corner)
                    (ends[k], starts[k + 1]) = (corner, corner);
                else
                    (ends[k], starts[k + 1]) = (ToFold(chain[k].From, chain[k].To), ToFold(chain[k + 1].To, chain[k + 1].From));
            }
            for (int k = 0; k < chain.Count; k++) result.Add((starts[k], ends[k]));
        }
        return result;

        // конец полки from→to — продлить до самой дальней точки загиба за ним (контур рядом с концом)
        Point ToFold(Point from, Point to)
        {
            var dir = to - from;
            dir.Normalize();
            double far = slice.Outline.SelectMany(o => new[] { o.A, o.B })
                .Where(p => (p - to).Length <= reach)
                .Select(p => Vector.Multiply(p - to, dir))
                .DefaultIfEmpty(0).Max();
            return to + dir * Math.Max(0, far);
        }
    }

    // пересечение прямых p1p2 и q1q2; null — почти параллельны
    private static Point? Intersect(Point p1, Point p2, Point q1, Point q2)
    {
        var r = p2 - p1; var s = q2 - q1;
        double den = Vector.CrossProduct(r, s);
        if (Math.Abs(den) < 1e-6 * r.Length * s.Length) return null;
        double t = Vector.CrossProduct(q1 - p1, s) / den;
        return p1 + r * t;
    }

    /// <summary>Прямые участки наружной стороны листа: куски контура на одной прямой сливаются, из двух сторон листа
    /// (на расстоянии толщины) остаётся длинная, торцы листа и дуги гибов (короткие) отбрасываются.</summary>
    private static List<(Point A, Point B)> OuterEdges(SliceResult slice, double sheet)
    {
        // 1. прямые: направление (0…180°) и смещение от начала — куски на одной прямой сливаются в отрезок
        var lines = new List<(double Angle, double Offset, Vector Dir, double T0, double T1)>();
        foreach (var (a, b) in slice.Outline)
        {
            var d = b - a;
            if (d.Length < 1e-6) continue;
            d.Normalize();
            if (d.X < -1e-9 || (Math.Abs(d.X) < 1e-9 && d.Y < 0)) d = -d;
            double angle = Math.Atan2(d.Y, d.X) * 180 / Math.PI, offset = d.X * a.Y - d.Y * a.X;
            double ta = d.X * a.X + d.Y * a.Y, tb = d.X * b.X + d.Y * b.Y;
            lines.Add((angle, offset, d, Math.Min(ta, tb), Math.Max(ta, tb)));
        }
        var edges = new List<(Vector Dir, double Offset, double T0, double T1)>();
        foreach (var group in lines.GroupBy(l => (Math.Round(l.Angle / 0.5), Math.Round(l.Offset / 0.05))))
        {
            var dir = group.First().Dir;
            double offset = group.Average(l => l.Offset);
            double t0 = double.NaN, t1 = double.NaN;
            foreach (var l in group.OrderBy(l => l.T0))
            {
                if (double.IsNaN(t0)) { (t0, t1) = (l.T0, l.T1); continue; }
                if (l.T0 <= t1 + 0.2) { t1 = Math.Max(t1, l.T1); continue; }
                edges.Add((dir, offset, t0, t1));
                (t0, t1) = (l.T0, l.T1);
            }
            if (!double.IsNaN(t0)) edges.Add((dir, offset, t0, t1));
        }
        // 2. торцы листа и гибы — короткие
        double min = Math.Max(2.5, 2 * sheet + 0.5);
        // 3. две стороны одной полки — параллельны на расстоянии толщины и перекрываются: остаётся наружная (дальняя от середины
        //    сечения). Не «длинная»: у замковой стойки к внутренней стороне дна в сетке прилипли куски закругления, она вышла
        //    длиннее — оставалась она, и закрытый загиб «16» (в толщине листа от неё) выбрасывался как её вторая сторона
        var pts = slice.Outline.SelectMany(o => new[] { o.A, o.B }).ToList();
        var middle = pts.Count == 0 ? new Point() : new Point(pts.Average(p => p.X), pts.Average(p => p.Y));
        double Outward((Vector Dir, double Offset, double T0, double T1) e)
        {
            var n = new Vector(-e.Dir.Y, e.Dir.X);
            return Math.Abs(e.Offset - (n.X * middle.X + n.Y * middle.Y));   // расстояние от середины сечения до прямой
        }
        var keep = new List<(Vector Dir, double Offset, double T0, double T1)>();
        foreach (var e in edges.Where(e => e.T1 - e.T0 >= min).OrderByDescending(e => e.T1 - e.T0))
        {
            // направления приведены к одной стороне — у параллельных прямых разница смещений и есть расстояние между ними
            int twin = keep.FindIndex(k => Math.Abs(Vector.CrossProduct(k.Dir, e.Dir)) < 0.01 &&
                                           Math.Abs(k.Offset - e.Offset) <= 1.6 * sheet + 0.1 &&
                                           Math.Min(k.T1, e.T1) - Math.Max(k.T0, e.T0) >= 0.5 * (e.T1 - e.T0));
            if (twin < 0) keep.Add(e);
            else if (Outward(e) > Outward(keep[twin]) + 1e-6 && e.T1 - e.T0 >= 0.9 * (keep[twin].T1 - keep[twin].T0)) keep[twin] = e;   // наружная — она
        }
        return keep.Select(e =>
        {
            var n = new Vector(-e.Dir.Y, e.Dir.X);
            return ((Point)(e.Dir * e.T0 + n * e.Offset), (Point)(e.Dir * e.T1 + n * e.Offset));
        }).ToList();
    }

    /// <summary>Картинка профиля в панели «Конструкція» (Part у IsoPartView: «post», «sill43»…) → вид профиля.</summary>
    public static ProfileKind? KindOfPicture(string? part) =>
        part is null ? null : part.StartsWith("post", StringComparison.Ordinal) ? ProfileKind.Post
            : part.StartsWith("sill", StringComparison.Ordinal) ? ProfileKind.Sill : null;

    /// <summary>Какую деталь модели показать по картинке в панели: стойка — верхняя (одна при петлях слева и справа; боковые
    /// зеркальны друг другу — картинка переворачивалась), нет её — петлевая; порог — тот, что сейчас в модели.
    /// Только сама деталь — не отдельные тела в ней (заглушки).</summary>
    public static string? ComponentFor(ProfileKind kind, IEnumerable<string> meshNames)
    {
        var parts = meshNames.Where(n => PartOf(n) is { } p && p.Kind == kind && p.Component == n).ToList();
        return parts.FirstOrDefault(n => IsTopPost(n.Split('/')[^1])) ??
               parts.FirstOrDefault(n => IsHingePost(n.Split('/')[^1])) ?? parts.FirstOrDefault();
    }

    /// <summary>Стойка рамы своей ролью: деталь (без отдельных тел вроде заглушек) — петлевая, замковая или верхняя.</summary>
    public static string? PostComponent(PostRole role, IEnumerable<string> meshNames) =>
        meshNames.FirstOrDefault(n => PartOf(n) is { Kind: ProfileKind.Post } p && p.Component == n && n.Split('/')[^1] is var last && role switch
        {
            PostRole.Hinge => IsHingePost(last),
            PostRole.Lock => IsLockPost(last),
            _ => IsTopPost(last),
        });

    /// <summary>Стойки в панели — как стоят в двери для смотрящего: дверь левая (петли слева) — петлевая, верхняя, замковая;
    /// правая — замковая, верхняя, петлевая.</summary>
    public static PostRole[] PostOrder(FrontDoorDesigner.Model.HingeSide hinge) =>
        hinge == FrontDoorDesigner.Model.HingeSide.Left ? [PostRole.Hinge, PostRole.Top, PostRole.Lock] : [PostRole.Lock, PostRole.Top, PostRole.Hinge];

    // стойки по имени — по-украински (63: «Стійка-верхня-2-ПК-63-мм») и по-русски (100: «Стійка-верхня-2-ПК-100-мм»), с пробелами или дефисами
    private static bool StartsAny(string s, params string[] prefixes)
    {
        string n = FrontDoorDesigner.Model.PartName.Normalize(s);
        return prefixes.Any(p => n.StartsWith(p, StringComparison.Ordinal));
    }

    private static bool IsHingePost(string s) => StartsAny(s, "стійка-петльова-", "стойка-петлевая-");
    private static bool IsLockPost(string s) => StartsAny(s, "стійка-замкова-", "стойка-замковая-");
    private static bool IsTopPost(string s) => StartsAny(s, "стійка-верхня", "стойка-верхняя");

    private static bool IsKindSegment(string s) =>
        IsHingePost(s) || IsLockPost(s) || IsTopPost(s) || s.StartsWith("Поріг", StringComparison.Ordinal);

    // верхняя стойка лежит поперёк двери (длиннее по X, чем по высоте)
    private static bool Horizontal(IReadOnlyList<Point3D> t) => t.Max(p => p.X) - t.Min(p => p.X) > t.Max(p => p.Y) - t.Min(p => p.Y);

    /// <summary>Срез длиной lengthMm. Стойка — у верхней четверти высоты (между анкерными отверстиями и петлями),
    /// порог — от середины. Треугольники сцены — в метрах.</summary>
    /// <summary>Длина среза по профилю, мм: срез — от 0 до −SliceLengthMm по Z.</summary>
    public const double SliceLengthMm = 85;

    // высота среза стойки: длина контура сечения на обоих краях окна среза (меньшая) — наибольшая; из равных — ближе к четверти
    private static double PostCut(IReadOnlyList<Point3D> t, double minY, double maxY, double lengthMm)
    {
        double Perimeter(double y)
        {
            double sum = 0;
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                var hits = new List<Point>();
                for (int e = 0; e < 3; e++)
                {
                    var p = t[i + e]; var q = t[i + (e + 1) % 3];
                    double dp = p.Y - y, dq = q.Y - y;
                    if (dp * dq >= 0 || dp == dq) continue;
                    double f = dp / (dp - dq);
                    hits.Add(new Point(p.X + (q.X - p.X) * f, p.Z + (q.Z - p.Z) * f));
                }
                if (hits.Count == 2) sum += (hits[0] - hits[1]).Length;
            }
            return sum;
        }
        double span = maxY - minY, window = lengthMm / 1000;
        var best = (Y: maxY - span * 0.25, Score: -1.0);
        foreach (double f in new[] { 0.25, 0.35, 0.15, 0.45, 0.55, 0.65, 0.75 })
        {
            double y = maxY - span * f;
            if (y - window < minY) continue;
            double score = Math.Min(Perimeter(y - 1e-4), Perimeter(y - window + 1e-4));
            if (score > best.Score * 1.02) best = (y, score);
        }
        return best.Y;
    }

    // места полок стойки на сечении (доли ширины и глубины, вид левой стойки) в порядке ProfileFlanges: концевая, стенка,
    // ступенька, ширина, глубина, подгиб, задняя стенка, хвост — по петлевой стойке S63; true — полка поперёк (вдоль X)
    private static readonly (double U, double V, bool Across)[] PostPlaces =
    [
        (0.000, 0.936, false), (0.318, 1.000, true), (0.636, 0.904, false), (0.712, 0.809, true),
        (0.789, 0.415, false), (0.894, 0.021, true), (0.739, 0.000, true), (0.478, 0.063, false),
    ];

    /// <summary>Номер каждой полки стойки в порядке ProfileFlanges — по месту на сечении, а не по порядку в цепочке (у верхней
    /// и у отражённой правой стойки цепочка начинается с другого края; подгиб у них сливается с задней стенкой). Нет места
    /// рядом — −1 (размер не правится).</summary>
    public static int[] PostSlots(SliceResult slice, IReadOnlyList<(Point A, Point B)> flanges)
    {
        const double Near = 0.08;   // доли сечения (~6 мм)
        var slots = Enumerable.Repeat(-1, flanges.Count).ToArray();
        if (slice.Across <= 0 || slice.Depth <= 0) return slots;
        var pairs = new List<(double Distance, int Flange, int Place)>();
        for (int i = 0; i < flanges.Count; i++)
        {
            var (a, b) = flanges[i];
            double u = (a.X + b.X) / 2 / slice.Across + 0.5, v = (a.Y + b.Y) / 2 / slice.Depth + 0.5;
            bool across = Math.Abs(b.X - a.X) > Math.Abs(b.Y - a.Y);
            for (int k = 0; k < PostPlaces.Length; k++)
            {
                var p = PostPlaces[k];
                double d = Math.Sqrt((u - p.U) * (u - p.U) + (v - p.V) * (v - p.V));
                if (p.Across == across && d < Near) pairs.Add((d, i, k));
            }
        }
        var taken = new HashSet<int>();
        foreach (var (_, i, k) in pairs.OrderBy(x => x.Distance))
            if (slots[i] < 0 && taken.Add(k)) slots[i] = k;
        return slots;
    }

    /// <summary>Стойка показывается как левая: правая — зеркальная ей деталь (петли справа), её срез отражается (Cut mirrorX).
    /// Правая — та, что правее другой стойки рамы; другой нет — как есть.</summary>
    public static bool MirroredPost(IReadOnlyList<Point3D> post, IReadOnlyList<Point3D>? other) =>
        post.Count > 0 && !Horizontal(post) && other is { Count: > 0 } && post.Average(p => p.X) > other.Average(p => p.X);

    /// <summary>Другая стойка рамы (замковая к петлевой и наоборот) — все её сетки.</summary>
    public static IEnumerable<string> OtherPost(string component, IEnumerable<string> meshNames) =>
        meshNames.Where(n => PartOf(n) is { Kind: ProfileKind.Post } p && p.Component != component);

    /// <summary>Срез детали из её сеток — из памяти, пока сетки те же (перекраска и толщина краски сетку не меняют; SolidWorks
    /// перестроил деталь — сетка новая, срез новый). Резать заново — сотни миллисекунд на картинку.</summary>
    public static SliceResult CutOf(IReadOnlyList<RawMesh> meshes, ProfileKind kind, double lengthMm = SliceLengthMm, bool mirrorX = false) =>
        MeshMemo.Of($"срез {kind} {lengthMm} {mirrorX}", MeshMemo.Keys(meshes),
            () => Cut(meshes.SelectMany(m => m.Triangles).ToList(), kind, lengthMm, RawMesh.BareOf(meshes), mirrorX));

    /// <summary>То же для сетки без деталей (порог по высоте).</summary>
    public static SliceResult CutOf(IReadOnlyList<Point3D> triangles, ProfileKind kind, double lengthMm = SliceLengthMm) =>
        MeshMemo.Of($"срез {kind} {lengthMm}", [triangles], () => Cut(triangles, kind, lengthMm));

    /// <summary>Длина отрезка в карточках панели (стойки, пороги), мм: вдвое длиннее, чем крупно — деталь читается как профиль.</summary>
    public const double CardLengthMm = 2 * SliceLengthMm;

    public static SliceResult Cut(IReadOnlyList<Point3D> sceneTriangles, ProfileKind kind, double lengthMm = SliceLengthMm,
        IReadOnlyList<bool>? bare = null, bool mirrorX = false)
    {
        var empty = new SliceResult(Array.Empty<Point3D>(), Array.Empty<(Point, Point)>(), 0, 0);
        if (sceneTriangles.Count < 3) return empty;
        // верхняя стойка — поворот на 90° вокруг глубины: стоит как левая (полка к проёму — вправо), без зеркала
        if (kind == ProfileKind.Post && Horizontal(sceneTriangles))
            sceneTriangles = sceneTriangles.Select(p => new Point3D(-p.Y, p.X, p.Z)).ToList();
        double minX = sceneTriangles.Min(p => p.X), maxX = sceneTriangles.Max(p => p.X);
        double minY = sceneTriangles.Min(p => p.Y), maxY = sceneTriangles.Max(p => p.Y);
        // в оси среза, мм (поворот без зеркала — грани не выворачиваются). Стойка — на четверти высоты от верха, а если там
        // вырез (под петлю: от профиля остаётся одна стенка) — ниже/выше, где профиль полный по всей длине среза
        double cutY = PostCut(sceneTriangles, minY, maxY, lengthMm), cutX = (minX + maxX) / 2;
        // mirrorX — правая стойка как левая: x → −x, обход треугольников обратный (грани остаются лицом наружу)
        double sx = mirrorX ? -1 : 1;
        Func<Point3D, Point3D> local = kind == ProfileKind.Post
            ? p => new Point3D(sx * p.X * 1000, p.Z * 1000, -(p.Y - cutY) * 1000)
            : p => new Point3D(p.Y * 1000, -p.Z * 1000, -(p.X - cutX) * 1000);

        var tris = new List<Point3D>();
        var outline = new List<(Point, Point)>();
        bool flags = bare is not null && bare.Count == sceneTriangles.Count / 3;
        var bareOut = new List<bool>();
        for (int i = 0; i + 2 < sceneTriangles.Count; i += 3)
        {
            var a = local(sceneTriangles[i]); var b = local(sceneTriangles[i + 1]); var c = local(sceneTriangles[i + 2]);
            if (mirrorX) (b, c) = (c, b);
            if (Math.Max(a.Z, Math.Max(b.Z, c.Z)) < -lengthMm || Math.Min(a.Z, Math.Min(b.Z, c.Z)) > 0) continue;
            if (Section(a, b, c) is { } seg) outline.Add(seg);
            var poly = Clip(Clip(new List<Point3D> { a, b, c }, z => -z), z => z + lengthMm);   // Z ≤ 0 и Z ≥ −L
            for (int k = 1; k + 1 < poly.Count; k++) { tris.Add(poly[0]); tris.Add(poly[k]); tris.Add(poly[k + 1]); if (flags) bareOut.Add(bare![i / 3]); }
        }
        if (tris.Count == 0) return empty;
        double x0 = tris.Min(p => p.X), x1 = tris.Max(p => p.X), y0 = tris.Min(p => p.Y), y1 = tris.Max(p => p.Y);
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
        return new SliceResult(
            tris.Select(p => new Point3D(p.X - cx, p.Y - cy, p.Z)).ToList(),
            outline.Select(s => (new Point(s.Item1.X - cx, s.Item1.Y - cy), new Point(s.Item2.X - cx, s.Item2.Y - cy))).ToList(),
            x1 - x0, y1 - y0, flags ? bareOut : null);
    }

    // отрезок пересечения треугольника с плоскостью Z = 0
    private static (Point, Point)? Section(Point3D a, Point3D b, Point3D c)
    {
        var points = new List<Point>(2);
        void Edge(Point3D p, Point3D q)
        {
            if ((p.Z > 0) == (q.Z > 0) || p.Z == q.Z) return;
            double t = p.Z / (p.Z - q.Z);
            points.Add(new Point(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t));
        }
        Edge(a, b); Edge(b, c); Edge(c, a);
        return points.Count == 2 ? (points[0], points[1]) : null;
    }

    // Сазерленд — Ходжмен по одной плоскости: остаются точки с inside(z) ≥ 0
    private static List<Point3D> Clip(List<Point3D> poly, Func<double, double> inside)
    {
        var result = new List<Point3D>(poly.Count + 2);
        for (int i = 0; i < poly.Count; i++)
        {
            var p = poly[i]; var q = poly[(i + 1) % poly.Count];
            double dp = inside(p.Z), dq = inside(q.Z);
            if (dp >= 0) result.Add(p);
            if ((dp >= 0) != (dq >= 0))
            {
                double t = dp / (dp - dq);
                result.Add(new Point3D(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t, p.Z + (q.Z - p.Z) * t));
            }
        }
        return result;
    }
}
