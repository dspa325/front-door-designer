using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Сетки одной детали в модели сцены — для картинок в «Рамі». Имена сеток — путь компонентов SolidWorks.</summary>
public static class PartMeshes
{
    /// <summary>Одна пластина своего типа (первая в модели): экземпляры одинаковые — одна деталь.</summary>
    public static IReadOnlyList<RawMesh> Plate(IEnumerable<RawMesh> meshes, PlatePart plate)
    {
        var mine = meshes.Where(m => plate.IsInstance(m.Name)).ToList();
        return mine.Count == 0 ? [] : mine.Where(m => m.Name == mine[0].Name).ToList();
    }

    /// <summary>Оси детали для картинки: N — нормаль её самой большой плоской грани (к зрителю, полки — в его сторону),
    /// U — длинная сторона (вдоль экрана), V — вверх; U × V = N. Деталь без большой плоской грани (петля) — по осям сцены,
    /// длинная — вдоль экрана, тонкая — к зрителю.</summary>
    public static (Point3D Center, Vector3D U, Vector3D V, Vector3D N) Frame(IReadOnlyList<Point3D> triangles)
    {
        // площадь граней по направлениям нормали (обе стороны листа — одно направление)
        var byNormal = new Dictionary<(int, int, int), (Vector3D Normal, double Area, double Level)>();
        double total = 0;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            var n = Vector3D.CrossProduct(triangles[i + 1] - triangles[i], triangles[i + 2] - triangles[i]);
            double area = n.Length / 2;
            if (area < 1e-15) continue;
            n /= n.Length;
            if (n.X < -1e-6 || (Math.Abs(n.X) <= 1e-6 && (n.Y < -1e-6 || (Math.Abs(n.Y) <= 1e-6 && n.Z < 0)))) n = -n;
            var key = ((int)Math.Round(n.X * 20), (int)Math.Round(n.Y * 20), (int)Math.Round(n.Z * 20));
            var level = Vector3D.DotProduct((Vector3D)triangles[i], n) * area;
            byNormal[key] = byNormal.TryGetValue(key, out var had) ? (had.Normal, had.Area + area, had.Level + level) : (n, area, level);
            total += area;
        }
        var pts = triangles;
        Vector3D a, b, normal;
        var face = byNormal.Values.OrderByDescending(f => f.Area).FirstOrDefault();
        if (face.Area >= 0.3 * total)
        {
            normal = face.Normal;
            // полки — к зрителю: большая грань (основа) — у дальнего края детали по нормали
            double baseLevel = face.Level / face.Area, lo = pts.Min(p => Vector3D.DotProduct((Vector3D)p, normal)), hi = pts.Max(p => Vector3D.DotProduct((Vector3D)p, normal));
            if (baseLevel - lo > hi - baseLevel) normal = -normal;
            a = Vector3D.CrossProduct(normal, Math.Abs(normal.Y) < 0.9 ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0));
            a.Normalize();
            b = Vector3D.CrossProduct(normal, a);
        }
        else
        {
            // по осям сцены: тонкая — к зрителю
            Vector3D[] axes = [new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)];
            var ext = axes.Select(ax => pts.Max(p => Vector3D.DotProduct((Vector3D)p, ax)) - pts.Min(p => Vector3D.DotProduct((Vector3D)p, ax))).ToArray();
            int thin = Enumerable.Range(0, 3).MinBy(k => ext[k]);
            normal = axes[thin];
            a = axes[(thin + 1) % 3];
            b = Vector3D.CrossProduct(normal, a);
        }
        // в плоскости — повернуть к наименьшему описанному прямоугольнику: стороны детали вдоль осей экрана
        double Extent(Vector3D d) => pts.Max(p => Vector3D.DotProduct((Vector3D)p, d)) - pts.Min(p => Vector3D.DotProduct((Vector3D)p, d));
        var u = Enumerable.Range(0, 180).Select(deg => Math.Cos(deg * Math.PI / 180) * a + Math.Sin(deg * Math.PI / 180) * b)
            .MinBy(d => Extent(d) * Extent(Vector3D.CrossProduct(normal, d)));
        var v = Vector3D.CrossProduct(normal, u);
        if (Extent(v) > Extent(u)) (u, v) = (v, -u);
        Point3D Mid(Vector3D d) => (Point3D)(d * ((pts.Max(p => Vector3D.DotProduct((Vector3D)p, d)) + pts.Min(p => Vector3D.DotProduct((Vector3D)p, d))) / 2));
        var center = (Point3D)((Vector3D)Mid(u) + (Vector3D)Mid(v) + (Vector3D)Mid(normal));
        return (center, u, v, normal);
    }

    /// <summary>Имя детали над ней крупно: последний компонент пути, без номера экземпляра SolidWorks, дефисы — пробелы.</summary>
    public static string Title(string meshName) =>
        System.Text.RegularExpressions.Regex.Replace(meshName.Split('/')[^1], @"-\d+$", "").Replace('-', ' ').Trim();

    /// <summary>Одна петля «папа» целиком (петля, палец, подшипник) — из блока петель «папа» в раме.</summary>
    /// <summary>Полотно (обшивка) — деталь «Полотно праве/ліве …» сборки полотна, как в SolidWorks.</summary>
    public static IReadOnlyList<RawMesh> Leaf(IEnumerable<RawMesh> meshes)
    {
        // имя детали — с дефисами («Полотно-праве-2-ПК-63-мм») или с пробелами (старые имена)
        static bool IsLeaf(string segment) => IsLeafName(segment.Replace('-', ' '));
        // левое полотно 63 в модели — «Полотно-ліва-…» (сверка, 28.11.2026), у серии 100 — «Полотно-ліве-…»
        static bool IsLeafName(string segment) =>
            segment.StartsWith("Полотно праве", StringComparison.Ordinal) || segment.StartsWith("Полотно ліве", StringComparison.Ordinal) ||
            segment.StartsWith("Полотно ліва", StringComparison.Ordinal);
        var all = meshes.Where(m => m.Name.Split('/').Any(IsLeaf)).ToList();
        return all.Count == 0 ? [] : all.Where(m => m.Name == all[0].Name).ToList();
    }

    /// <summary>Петли «мама» на полотне целиком (петля, платик, палец) — для схемы полотна.</summary>
    public static IReadOnlyList<RawMesh> LeafHinges(IEnumerable<RawMesh> meshes) =>
        meshes.Where(m => m.Name.Split('/').Any(p => p.StartsWith("Блок-петлів", StringComparison.Ordinal) && p.Contains("мама", StringComparison.Ordinal))).ToList();

    /// <summary>Платики петель «мама» на полотне — по одному на петлю (в порядке модели): по ним на картинке полотна — положение петель.</summary>
    public static IReadOnlyList<IReadOnlyList<RawMesh>> LeafHingePlates(IEnumerable<RawMesh> meshes)
    {
        static string? Node(string name)
        {
            var parts = name.Split('/');
            int i = Array.FindIndex(parts, p => p.StartsWith("Платик", StringComparison.Ordinal));
            return i > 0 && parts.Take(i).Any(p => p.Contains("мама", StringComparison.OrdinalIgnoreCase)) ? string.Join("/", parts.Take(i + 1)) : null;
        }
        return meshes.Where(m => Node(m.Name) is not null).GroupBy(m => Node(m.Name)!).Select(g => (IReadOnlyList<RawMesh>)g.ToList()).ToList();
    }

    /// <summary>Тело-сварной шов («Зварний шов праворуч», «Сварной шов1»): в приложении не показывается (пользователь, 12.11.2026),
    /// в модели остаётся.</summary>
    public static bool IsWeldBody(string bodyName) =>
        bodyName.StartsWith("Зварний шов", StringComparison.OrdinalIgnoreCase) || bodyName.StartsWith("Сварной шов", StringComparison.OrdinalIgnoreCase);

    /// <summary>Одна петля «мама» на полотне (корпус и её платик, узел «Петля-мама-N») — во вкладке «Полотно» отдельно,
    /// как петля «папа» в «Рамі».</summary>
    public static IReadOnlyList<RawMesh> FemaleHinge(IEnumerable<RawMesh> meshes)
    {
        static string? Hinge(string name) =>
            name.Split('/') is [var block, var hinge, _, ..] && block.Contains("петл", StringComparison.OrdinalIgnoreCase) &&
            block.Contains("мама", StringComparison.OrdinalIgnoreCase) ? block + "/" + hinge : null;
        var all = meshes.Where(m => Hinge(m.Name) is not null).ToList();
        return all.Count == 0 ? [] : all.Where(m => Hinge(m.Name) == Hinge(all[0].Name)).ToList();
    }

    public static IReadOnlyList<RawMesh> MaleHinge(IEnumerable<RawMesh> meshes)
    {
        static string? Hinge(string name) =>
            name.Split('/') is [var block, var hinge, _, ..] && block.Contains("петл", StringComparison.OrdinalIgnoreCase) &&
            block.Contains("папа", StringComparison.OrdinalIgnoreCase) ? block + "/" + hinge : null;
        var all = meshes.Where(m => Hinge(m.Name) is not null).ToList();
        return all.Count == 0 ? [] : all.Where(m => Hinge(m.Name) == Hinge(all[0].Name)).ToList();
    }
}
