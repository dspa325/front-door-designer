using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Детали МДФ модели SolidWorks в сцене: накладки — отделка накладок; лиштва, добор, телескопический наличник и фрамуга —
/// отделка наличника. Декор дерева кладётся текстурой: волокна вдоль длинной стороны детали, в масштабе 1 : 1
/// (картинка — <see cref="TileWidth"/> × <see cref="TileLength"/> м).</summary>
public static class MdfLook
{
    public const double TileWidth = WoodTexture.TileWidthM, TileLength = WoodTexture.TileLengthM;

    public static FinishZone? ZoneOf(string meshName)
    {
        var segments = meshName.Split('/');
        if (segments.Any(s => s.StartsWith("Накладки", StringComparison.Ordinal))) return FinishZone.Overlay;
        if (segments.Any(s => s.StartsWith("Лиштва", StringComparison.Ordinal) || s.StartsWith("Добір", StringComparison.Ordinal)
                              || s.StartsWith("Телескоп", StringComparison.Ordinal) || s.StartsWith("Телеск.", StringComparison.Ordinal)
                              || s.StartsWith("Фрамуга", StringComparison.Ordinal)))
            return FinishZone.Architrave;
        return null;
    }

    /// <summary>Развёртка детали: (точка, нормаль грани) → координаты текстуры. Вдоль длинной оси детали — v (волокна),
    /// поперёк — u по той оси грани, что не длинная и не нормаль. Начало — от угла детали, со сдвигом по u от имени
    /// (одинаковые детали берут разные места картинки).</summary>
    public static Func<Point3D, Vector3D, Point> Uv(IReadOnlyList<Point3D> triangles, string meshName)
    {
        var box = Rect3D.Empty;
        foreach (var p in triangles) box.Union(p);
        if (box.IsEmpty) return (_, _) => new Point(0, 0);
        double[] size = [box.SizeX, box.SizeY, box.SizeZ], min = [box.X, box.Y, box.Z];
        // накладки и фрамуга — волокна по высоте всегда (пользователь: «Фрамуга и наружная накладка в одном направлении»;
        // фрамуга шире, чем выше, по длинной стороне волокна у неё легли бы поперёк накладки)
        // верхний телескопический наличник — как внутренняя накладка (пользователь); боковые «Лиштва-телескопічна-ліва/правый» — вдоль детали
        bool upright = meshName.Split('/').Any(s => s.StartsWith("Накладки", StringComparison.Ordinal) || s.StartsWith("Фрамуга", StringComparison.Ordinal)
                                                    || s.StartsWith("Лиштва-телескопічна-верхня-", StringComparison.Ordinal));
        int along = upright || box.SizeY >= Math.Max(box.SizeX, box.SizeZ) ? 1 : box.SizeX >= box.SizeZ ? 0 : 2;
        int hash = 0;
        foreach (char c in meshName) hash = hash * 31 + c;
        double shift = (hash & 0xffff) / 65535.0 * Math.Max(0, TileWidth - Math.Min(TileWidth, size.Where((_, i) => i != along).Max()));
        return (p, n) =>
        {
            double[] q = [p.X, p.Y, p.Z], an = [Math.Abs(n.X), Math.Abs(n.Y), Math.Abs(n.Z)];
            // поперёк: из двух не длинных осей — та, что лежит в плоскости грани (меньшая составляющая нормали)
            int[] others = Enumerable.Range(0, 3).Where(i => i != along).ToArray();
            int across = an[others[0]] <= an[others[1]] ? others[0] : others[1];
            return new Point((q[across] - min[across] + shift) / TileWidth, (q[along] - min[along]) / TileLength);
        };
    }

    /// <summary>Лицевая сторона детали (только на неё — текстура; пользователь: «текстура только с лицевой стороны»).
    /// Деталь тонкая по одной оси: у тонких по глубине (накладка, лиштва, фрамуга, телескопический наличник) лицо — сторона
    /// дальше от середины двери modelCenter; у тонких поперёк проёма (добор) — сторона к проёму. Треугольник лица — смотрит
    /// вдоль тонкой оси (скругления кромки — тоже) и лежит в лицевой половине толщины. Обход треугольников не важен.</summary>
    public static (List<Point3D> Face, List<Point3D> Other) FaceSplit(IReadOnlyList<Point3D> triangles, Point3D modelCenter)
    {
        var face = new List<Point3D>(); var rest = new List<Point3D>();
        var box = Rect3D.Empty;
        foreach (var p in triangles) box.Union(p);
        if (box.IsEmpty) return (face, rest);
        double[] size = [box.SizeX, box.SizeY, box.SizeZ], min = [box.X, box.Y, box.Z], c = [modelCenter.X, modelCenter.Y, modelCenter.Z];
        int thin = size[0] <= size[1] && size[0] <= size[2] ? 0 : size[1] <= size[2] ? 1 : 2;
        double mid = min[thin] + size[thin] / 2;
        // наружу от середины двери (по глубине) или к проёму (поперёк)
        bool faceAtMax = thin == 2 ? mid >= c[thin] : mid < c[thin];
        static double At(Point3D p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            Point3D a = triangles[i], b = triangles[i + 1], d = triangles[i + 2];
            var n = Vector3D.CrossProduct(b - a, d - a);
            bool isFace = false;
            if (n.LengthSquared > 1e-18)
            {
                n.Normalize();
                double along = Math.Abs(thin == 0 ? n.X : thin == 1 ? n.Y : n.Z);
                double centroid = (At(a, thin) + At(b, thin) + At(d, thin)) / 3;
                isFace = along > 0.5 && (faceAtMax ? centroid > mid : centroid < mid);
            }
            var target = isFace ? face : rest;
            target.Add(a); target.Add(b); target.Add(d);
        }
        return (face, rest);
    }
}
