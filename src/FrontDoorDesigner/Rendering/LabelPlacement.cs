using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace FrontDoorDesigner.Rendering;

/// <summary>Место подписи размера на экране: снаружи размерной линии, целиком по одну её сторону, не на линиях
/// (размерных и выносных) и не на других подписях. Занято — сдвиг вдоль линии, потом дальше от неё.</summary>
public static class LabelPlacement
{
    private const double Gap = 4;   // от линии до края подписи, px

    /// <param name="a">начало размерной линии на экране</param>
    /// <param name="b">конец размерной линии на экране</param>
    /// <param name="outward">куда «наружу» от детали (на экране)</param>
    public static Rect Place(Point a, Point b, Vector outward, Size size, IReadOnlyList<(Point A, Point B)> lines, IReadOnlyList<Rect> taken)
    {
        var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var along = b - a;
        if (along.Length > 1e-9) along.Normalize(); else along = new Vector(1, 0);
        // наружу — на сторону outward, но по оси экрана, а не поперёк линии: подпись по центру середины линии — у пологой
        // (наклонной в изометрии) строго под/над ней, у крутой — строго сбоку (поперёк линии подпись уезжала вбок, наискось)
        var perp = new Vector(-along.Y, along.X);
        if (perp * outward < 0) perp = -perp;
        bool flat = Math.Abs(along.X) >= Math.Abs(along.Y);
        var n = flat ? new Vector(0, Math.Sign(perp.Y)) : new Vector(Math.Sign(perp.X), 0);
        // от середины линии до центра подписи: полподписи плюс подъём линии на полширины подписи — подпись целиком за линией
        double reach = flat ? size.Height / 2 + Math.Abs(along.Y / along.X) * size.Width / 2
                            : size.Width / 2 + Math.Abs(along.X / along.Y) * size.Height / 2;
        double step = flat ? size.Height : size.Width;
        double slide = Math.Abs(along.X) * size.Width + Math.Abs(along.Y) * size.Height;
        Rect? first = null;
        // у своей линии: с обычным отступом, потом — тесно (соседняя размерная линия рядом) вплотную, без запаса на обводку;
        // и только потом — следующий ряд, за чужую линию («16» у стойки уезжала за «41»)
        foreach (var (row, gap, halo) in new[] { (0, Gap, 1.5), (0, TightGap, 0.0), (1, Gap, 1.5), (2, Gap, 1.5) })
            foreach (double s in new[] { 0, 0.75, -0.75, 1.5, -1.5 })
            {
                var c = mid + n * (gap + reach + row * (step + Gap)) + along * (s * (slide + Gap));
                var r = new Rect(c.X - size.Width / 2, c.Y - size.Height / 2, size.Width, size.Height);
                first ??= r;
                if (!Collides(r, lines, taken, halo)) return r;
            }
        return first!.Value;
    }

    /// <summary>Подпись с выноской к точке at (толщина листа «s = …» — к углу сечения): место подписи и начало выноски.</summary>
    /// <param name="taken">уже поставленные подписи (размеров): «s = …» — мимо них, и выноска — не через них</param>
    /// <param name="preferred">желанное место (на светлом металле детали): сначала ищется среди таких</param>
    /// <param name="within">картинка: надпись — целиком в ней (у порога 23 уходила за край и обрезалась)</param>
    public static (Point Start, Rect Box) PlaceLeader(Point at, Size text, IReadOnlyList<(Point A, Point B)> lines, IReadOnlyList<Rect>? taken = null,
        Func<Rect, bool>? preferred = null, Rect? within = null)
    {
        taken ??= [];
        (Point Label, Rect Box) Spot(Vector v)
        {
            var label = at + v;
            var origin = v.X >= 0 ? new Point(label.X - 6, label.Y - text.Height + 4) : new Point(label.X - text.Width + 6, label.Y - text.Height + 4);
            return (label, new Rect(origin.X - 2, origin.Y - 1, text.Width + 4, text.Height + 2));
        }
        // места вокруг угла: сначала вверх-вправо, как раньше, потом по кругу, дальше от угла; шести мест не хватало — подпись
        // ложилась на соседние размерные линии
        var tries = new List<Vector>();
        foreach (double r in new[] { 60, 80, 40, 105, 135 })   // 40 — в маленьких карточках светлый металл рядом с углом
            foreach (double deg in new[] { -40, -25, -55, -10, -70, 10, -90, -115, -140, 25, -160, 160, 45, 135, 70, 110, 150, 120, 180, 95 })
                tries.Add(new Vector(Math.Cos(deg * Math.PI / 180), Math.Sin(deg * Math.PI / 180)) * r);
        (Point Label, Rect Box) Clear(Func<(Point Label, Rect Box), bool> ok) => tries.Select(Spot).FirstOrDefault(ok);
        bool BoxClear((Point Label, Rect Box) c)
        {
            var halo = c.Box;
            halo.Inflate(1.5, 1.5);   // с обводкой
            return (within is not { } w || w.Contains(c.Box)) && !lines.Any(l => Crosses(halo, l.A, l.B)) && !taken.Any(t => t.IntersectsWith(halo));
        }
        Point StartOf(Point label) => label + (label.X >= at.X ? new Vector(-4, 10) : new Vector(4, 10));
        // и подпись, и выноска — мимо линий; нет такого места — хотя бы подпись (выноска пересечёт линию, текст — нет)
        bool LeaderClear((Point Label, Rect Box) c) =>
            !lines.Any(l => Intersect(StartOf(c.Label), at, l.A, l.B)) && !taken.Any(t => Crosses(t, StartOf(c.Label), at));
        // на светлом металле (если задано) — и мимо линий, потом хотя бы надпись мимо линий; не вышло — где угодно мимо линий
        bool Wanted((Point Label, Rect Box) c) => preferred?.Invoke(c.Box) == true;
        // дешёвые проверки (линии) — первыми: «на металле» дорогая, только для свободных мест
        var pick = Clear(c => BoxClear(c) && LeaderClear(c) && Wanted(c));
        if (pick == default) pick = Clear(c => BoxClear(c) && Wanted(c));
        if (pick == default) pick = Clear(c => BoxClear(c) && LeaderClear(c));
        if (pick == default) pick = Clear(BoxClear);
        if (pick == default) pick = Spot(tries[0]);
        return (StartOf(pick.Label), pick.Box);
    }

    /// <summary>Два отрезка пересекаются (не касаясь концов).</summary>
    public static bool Intersect(Point a, Point b, Point c, Point d)
    {
        static double Cross(Vector u, Vector v) => u.X * v.Y - u.Y * v.X;
        double d1 = Cross(b - a, c - a), d2 = Cross(b - a, d - a), d3 = Cross(d - c, a - c), d4 = Cross(d - c, b - c);
        return d1 * d2 < -1e-9 && d3 * d4 < -1e-9;
    }

    private const double TightGap = 1;   // тесно — от линии до края подписи, px

    private static bool Collides(Rect r, IReadOnlyList<(Point A, Point B)> lines, IReadOnlyList<Rect> taken, double haloPx)
    {
        var halo = r;
        halo.Inflate(haloPx, haloPx);   // с обводкой
        return taken.Any(t => t.IntersectsWith(halo)) || lines.Any(l => Crosses(halo, l.A, l.B));
    }

    /// <summary>Отрезок задевает прямоугольник (Лианг — Барски).</summary>
    public static bool Crosses(Rect r, Point a, Point b)
    {
        double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
        bool Clip(double p, double q)
        {
            if (Math.Abs(p) < 1e-12) return q >= 0;
            double t = q / p;
            if (p < 0) { if (t > t1) return false; if (t > t0) t0 = t; }
            else { if (t < t0) return false; if (t < t1) t1 = t; }
            return true;
        }
        return Clip(-dx, a.X - r.Left) && Clip(dx, r.Right - a.X) && Clip(-dy, a.Y - r.Top) && Clip(dy, r.Bottom - a.Y);
    }
}
