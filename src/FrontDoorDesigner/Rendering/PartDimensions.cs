using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Размер на картинке детали: какой размер детали (номер в её списке), концы и «наружу» — в координатах сцены, значение.
/// Overall — габарит: он и на маленькой картинке в панели. Inside — размер на самой детали (отверстия): линия по детали,
/// без отступа наружу.</summary>
public sealed record PartDimLine(int Dim, Point3D A, Point3D B, Vector3D Out, double Mm, bool Overall, bool Inside = false);

/// <summary>Где на детали её размеры SolidWorks: из геометрии модели (габарит, полка, отверстия; у петли — габариты её деталей)
/// набираются возможные размеры, и каждый размер детали встаёт на тот, что совпал с ним по значению. Не совпал (размер
/// внутри детали, скругление) — на картинке его нет, он правится в списке рядом.</summary>
public static class PartDimensions
{
    private const double Tol = 0.06;

    private sealed record Candidate(string Kind, Point3D A, Point3D B, Vector3D Out, double Mm);

    public static IReadOnlyList<PartDimLine> Plate(PartShape s, IReadOnlyList<PartDim> dims, IReadOnlyList<double> values)
    {
        double L = s.Length, W = s.Width, H = s.Height;
        var c = new List<Candidate>();
        Candidate Local(string kind, double u0, double v0, double n0, double u1, double v1, double n1, Vector3D outward) =>
            new(kind, new Point3D(u0, v0, n0), new Point3D(u1, v1, n1), outward, Math.Round(Math.Sqrt((u1 - u0) * (u1 - u0) + (v1 - v0) * (v1 - v0) + (n1 - n0) * (n1 - n0)), 2));
        // габарит: длина — по нижнему краю, ширина — по левому, высота (полка или толщина) — у правого торца, со стороны полки
        c.Add(Local("overall", 0, 0, 0, L, 0, 0, new(0, -1, 0)));
        c.Add(Local("overall", 0, 0, 0, 0, W, 0, new(-1, 0, 0)));
        double fv = s.FlangeV > W / 2 ? W : 0;
        c.Add(Local("overall", L, fv, 0, L, fv, H, new(1, 0, 0)));
        foreach (var h in s.Holes)
        {
            double x = h.Center.X, y = h.Center.Y, r = h.Diameter / 2;
            c.Add(Local("hole", x - r, y, 0, x + r, y, 0, new(0, 1, 0)));
            var outU = new Vector3D(x < L / 2 ? -1 : 1, 0, 0);   // размеры поперёк — подписи к ближнему торцу
            var outV = new Vector3D(0, y < W / 2 ? -1 : 1, 0);
            // до краёв: от центра и от края отверстия
            c.Add(Local("edge", x, 0, 0, x, y, 0, outU)); c.Add(Local("edge", x, 0, 0, x, y - r, 0, outU));
            c.Add(Local("edge", x, y, 0, x, W, 0, outU)); c.Add(Local("edge", x, y + r, 0, x, W, 0, outU));
            c.Add(Local("end", 0, y, 0, x, y, 0, outV)); c.Add(Local("end", 0, y, 0, x - r, y, 0, outV));
            c.Add(Local("end", x, y, 0, L, y, 0, outV)); c.Add(Local("end", x + r, y, 0, L, y, 0, outV));
        }
        // между отверстиями: соседние в столбце и в ряду
        foreach (var a in s.Holes)
            foreach (var b in s.Holes)
            {
                if (Math.Abs(a.Center.X - b.Center.X) < 0.1 && b.Center.Y > a.Center.Y + 0.1 && !s.Holes.Any(m => Math.Abs(m.Center.X - a.Center.X) < 0.1 && m.Center.Y > a.Center.Y + 0.1 && m.Center.Y < b.Center.Y - 0.1))
                    c.Add(Local("step", a.Center.X, a.Center.Y, 0, b.Center.X, b.Center.Y, 0, new(a.Center.X < L / 2 ? 1 : -1, 0, 0)));
                if (Math.Abs(a.Center.Y - b.Center.Y) < 0.1 && b.Center.X > a.Center.X + 0.1 && !s.Holes.Any(m => Math.Abs(m.Center.Y - a.Center.Y) < 0.1 && m.Center.X > a.Center.X + 0.1 && m.Center.X < b.Center.X - 0.1))
                    c.Add(Local("step", a.Center.X, a.Center.Y, 0, b.Center.X, b.Center.Y, 0, new(0, a.Center.Y < W / 2 ? 1 : -1, 0)));
            }

        string KindOf(string key) => key switch
        {
            "plate.width" or "plate.length" or "plate.flange" or "plate.thickness" => "overall",
            "plate.hole" => "hole",
            "plate.holes.step" => "step",
            "plate.holes.edge" or "plate.holes.end" => "edge|end",
            _ => "",
        };
        var lines = Match(dims, values, (dim, mm) =>
        {
            var kinds = KindOf(dim.Key).Split('|');
            // от края — сначала поперёк пластины, от торца — сначала вдоль
            var order = dim.Key == "plate.holes.end" ? kinds.Reverse().ToArray() : kinds;
            return order.SelectMany(k => c.Where(x => x.Kind == k)).Where(x => Math.Abs(x.Mm - mm) < Tol);
        });
        // подпись — размер из SolidWorks (сетка модели округляет: 10,97 вместо 11)
        return lines.Select(l => new PartDimLine(l.Dim, s.ToScene(l.C.A.X, l.C.A.Y, l.C.A.Z), s.ToScene(l.C.B.X, l.C.B.Y, l.C.B.Z),
            s.ToScene(l.C.Out), values[l.Dim], l.C.Kind == "overall" && Math.Abs(l.C.B.Z - l.C.A.Z) < 1e-9, l.C.Kind != "overall")).ToList();
    }

    /// <summary>Габарит пластины для картинки в панели (длина и ширина) — по геометрии, без чтения SolidWorks.</summary>
    public static IReadOnlyList<PartDimLine> PlateOverall(PartShape s) =>
    [
        new(-1, s.ToScene(0, 0, 0), s.ToScene(s.Length, 0, 0), s.ToScene(new Vector3D(0, -1, 0)), s.Length, true),
        new(-1, s.ToScene(0, 0, 0), s.ToScene(0, s.Width, 0), s.ToScene(new Vector3D(-1, 0, 0)), s.Width, true),
    ];

    /// <summary>Петли на полотне — от верха полотна до низа платика каждой петли «мама», мм, по возрастанию (в модели 12.11.2026 —
    /// 110 и 1860, как на схеме чертежа). Высота — по оси полотна, что ближе к вертикали сцены (Y вверх).</summary>
    public static IReadOnlyList<double> LeafHingeMarks(IReadOnlyList<RawMesh> leaf, IReadOnlyList<IReadOnlyList<RawMesh>> plates)
    {
        if (LeafAxes(leaf) is not { } a) return [];
        double top = a.Height / 2;
        return plates.Select(g => g.SelectMany(m => m.Triangles).ToList()).Where(g => g.Count > 0)
            .Select(g => Math.Round((top - g.Min(p => Vector3D.DotProduct(p - a.Center, a.H)) * 1000) , 1))
            .Where(x => x > 0 && x < a.Height).OrderBy(x => x).ToList();
    }

    /// <summary>Оси полотна: H — высота (к верху сцены), W — ширина, D — глубина; Center — середина габарита; габарит, мм.</summary>
    public sealed record LeafFrame(Point3D Center, Vector3D H, Vector3D W, Vector3D D, double Height, double Width, double Depth);

    /// <summary>Оси и габарит полотна — без полного разбора детали (<see cref="PartGeometry.Analyze"/>: отверстия и полки по
    /// 24 тыс. треугольников полотна — 23 с, петля и пластины в панели ждали его): направления — по выборке треугольников
    /// (~3 тыс.), габарит — по всем точкам. Из памяти, пока сетки те же.</summary>
    public static LeafFrame? LeafAxes(IReadOnlyList<RawMesh> leaf)
    {
        if (leaf.Sum(m => m.Triangles.Count) < 3) return null;
        return MeshMemo.Of("оси полотна", MeshMemo.Keys(leaf), () =>
        {
            var all = leaf.SelectMany(m => m.Triangles).ToList();
            int step = Math.Max(1, all.Count / 3 / 3000);
            var sample = new List<Point3D>();
            for (int t = 0; t + 2 < all.Count; t += 3 * step) { sample.Add(all[t]); sample.Add(all[t + 1]); sample.Add(all[t + 2]); }
            var (c, u, v, n) = PartMeshes.Frame(sample);
            double Lo(Vector3D d) => all.Min(p => Vector3D.DotProduct(p - c, d));
            double Hi(Vector3D d) => all.Max(p => Vector3D.DotProduct(p - c, d));
            double u0 = Lo(u), u1 = Hi(u), v0 = Lo(v), v1 = Hi(v), n0 = Lo(n), n1 = Hi(n);
            var center = c + u * ((u0 + u1) / 2) + v * ((v0 + v1) / 2) + n * ((n0 + n1) / 2);
            bool hAlongU = u1 - u0 >= v1 - v0;
            var h = hAlongU ? u : v;
            var w = hAlongU ? v : u;
            double height = (hAlongU ? u1 - u0 : v1 - v0) * 1000, width = (hAlongU ? v1 - v0 : u1 - u0) * 1000;
            if (h.Y < 0) h = -h;
            return new LeafFrame(center, h, w, n, height, width, (n1 - n0) * 1000);
        });
    }

    /// <summary>Габарит петли для картинки в панели: высота корпуса — по геометрии.</summary>
    public static IReadOnlyList<PartDimLine> HingeOverall(IReadOnlyList<RawMesh> meshes, bool female = false)
    {
        // корпус: у «папы» — «Петля», у «мамы» — «Петля-права-мама» / «Петля-ліва-мама» (не платик)
        static bool FemaleBody(string name) => name.Split('/')[^1] is var last && last.StartsWith("Петля", StringComparison.Ordinal) &&
                                               last.Contains("мама", StringComparison.Ordinal);
        var body = meshes.Where(m => female ? FemaleBody(m.Name) : HingeParts.FileOf(m.Name) == HingeParts.Body).ToList();
        if (body.Count == 0) return [];
        var s = PartGeometry.AnalyzeOf(meshes);
        var pts = body.SelectMany(m => m.Triangles).Select(s.ToLocal).ToList();
        double u0 = pts.Min(p => p.X), u1 = pts.Max(p => p.X), v0 = pts.Min(p => p.Y), n1 = pts.Max(p => p.Z);
        return [new(-1, s.ToScene(u0, v0, n1), s.ToScene(u1, v0, n1), s.ToScene(new Vector3D(0, -1, 0)), Math.Round(u1 - u0, 2), true)];
    }

    /// <summary>Петля: габариты её деталей (корпус, палец, подшипник) в осях всей петли; размер детали — на габарит своей детали.</summary>
    public static IReadOnlyList<PartDimLine> Hinge(IReadOnlyList<RawMesh> meshes, IReadOnlyList<PartDim> dims, IReadOnlyList<double> values)
    {
        if (meshes.Count == 0) return [];
        var s = PartGeometry.AnalyzeOf(meshes);
        var byFile = new Dictionary<string, List<Candidate>>(StringComparer.OrdinalIgnoreCase);
        // высоты деталей — снаружи всей петли, у одного её края (дальше — рядами), а не по корпусу: палец и подшипник сидят в нём
        double side = meshes.SelectMany(m => m.Triangles).Min(p => s.ToLocal(p).Y);
        foreach (var group in meshes.GroupBy(m => HingeParts.FileOf(m.Name)).Where(g => g.Key is not null))
        {
            var pts = group.SelectMany(m => m.Triangles).Select(s.ToLocal).ToList();
            double u0 = pts.Min(p => p.X), u1 = pts.Max(p => p.X), v0 = pts.Min(p => p.Y), v1 = pts.Max(p => p.Y), n0 = pts.Min(p => p.Z), n1 = pts.Max(p => p.Z);
            var list = byFile[group.Key!] = [];
            list.Add(new("u", new(u0, side, n1), new(u1, side, n1), new(0, -1, 0), Math.Round(u1 - u0, 2)));
            list.Add(new("v", new(u1, v0, n1), new(u1, v1, n1), new(1, 0, 0), Math.Round(v1 - v0, 2)));
            // глубина — у низа детали
            list.Add(new("n", new(u0, v1, n0), new(u0, v1, n1), new(-1, 0, 0), Math.Round(n1 - n0, 2)));
        }
        var lines = Match(dims, values, (dim, mm) =>
            byFile.TryGetValue(dim.File, out var list) ? list.Where(x => Math.Abs(x.Mm - mm) < Tol) : []);
        return lines.Select(l => new PartDimLine(l.Dim, s.ToScene(l.C.A.X, l.C.A.Y, l.C.A.Z), s.ToScene(l.C.B.X, l.C.B.Y, l.C.B.Z),
            s.ToScene(l.C.Out), values[l.Dim], dims[l.Dim].Key == "hinge.length")).ToList();
    }

    // каждый размер — на первый подошедший и ещё не занятый
    private static List<(int Dim, Candidate C)> Match(IReadOnlyList<PartDim> dims, IReadOnlyList<double> values, Func<PartDim, double, IEnumerable<Candidate>> fits)
    {
        var used = new HashSet<Candidate>();
        var result = new List<(int, Candidate)>();
        for (int i = 0; i < dims.Count && i < values.Count; i++)
        {
            if (double.IsNaN(values[i])) continue;
            if (fits(dims[i], values[i]).FirstOrDefault(x => !used.Contains(x)) is { } hit)
            {
                used.Add(hit);
                result.Add((i, hit));
            }
        }
        return result;
    }
}
