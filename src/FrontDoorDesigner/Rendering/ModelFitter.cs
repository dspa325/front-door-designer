using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Сетка одного компонента: треугольники (по три точки подряд), цвет и непрозрачность. Bare — по треугольнику:
/// на грани в SolidWorks вид «Оцинковка» (детали рамы; у остальных — нет).</summary>
/// Oriented — треугольники лицом наружу (по нормалям SolidWorks): рисуется без обратной стороны.
public sealed record RawMesh(string Name, IReadOnlyList<Point3D> Triangles, Color Color, double Opacity, IReadOnlyList<bool>? Bare = null,
    bool Oriented = false)
{
    /// <summary>Флаги оцинковки нескольких сеток подряд (как SelectMany треугольников); ни у одной нет — null.</summary>
    public static IReadOnlyList<bool>? BareOf(IEnumerable<RawMesh> meshes)
    {
        var list = meshes.ToList();
        if (list.All(m => m.Bare is null)) return null;
        return list.SelectMany(m => m.Bare ?? Enumerable.Repeat(false, m.Triangles.Count / 3)).ToList();
    }
}

/// <summary>Модель, посаженная в проём: координаты сцены (м), габариты в мм.</summary>
public sealed record FittedModel(IReadOnlyList<RawMesh> Meshes, double WidthMm, double HeightMm, double DepthMm);

/// <summary>Положение стены относительно модели: плоскость стены (z) и проём в стене.</summary>
public sealed record MountFit(double WallFront, double HoleX0, double HoleX1, double HoleTop);

/// <summary>Переносит геометрию из SolidWorks в проём сцены.</summary>
public static class ModelFitter
{
    /// <summary>Применяет MathTransform.ArrayData SolidWorks: [0..8] — поворот (строки a b c / d e f / g h i,
    /// точка — вектор-строка), [9..11] — перенос, [12] — масштаб.</summary>
    public static Point3D ApplySwTransform(double[] m, Point3D p)
    {
        double s = m[12];
        return new Point3D(
            s * (p.X * m[0] + p.Y * m[3] + p.Z * m[6]) + m[9],
            s * (p.X * m[1] + p.Y * m[4] + p.Z * m[7]) + m[10],
            s * (p.X * m[2] + p.Y * m[5] + p.Z * m[8]) + m[11]);
    }

    /// <summary>Сложение преобразований SolidWorks: сначала inner (положение в подсборке), затем outer (положение
    /// подсборки в сборке выше). Для вектора-строки: p·R₁s₁ + t₁, затем ·R₂s₂ + t₂.</summary>
    public static double[] ComposeSwTransform(double[] inner, double[] outer)
    {
        var m = new double[13];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                m[r * 3 + c] = inner[r * 3] * outer[c] + inner[r * 3 + 1] * outer[3 + c] + inner[r * 3 + 2] * outer[6 + c];
        for (int c = 0; c < 3; c++)
            m[9 + c] = outer[12] * (inner[9] * outer[c] + inner[10] * outer[3 + c] + inner[11] * outer[6 + c]) + outer[9 + c];
        m[12] = inner[12] * outer[12];
        return m;
    }

    /// <summary>Подгоняет модель под размеры двери так, как меняется реальная рама: сечения профилей сохраняются,
    /// меняются длины — правая половина сдвигается вправо, левая влево на половину прироста ширины,
    /// всё выше середины поднимается на прирост высоты; низ (порог) остаётся на полу.</summary>
    public static FittedModel Stretch(FittedModel model, double widthMm, double heightMm)
    {
        double dw = (widthMm - model.WidthMm) / 1000 / 2, dh = (heightMm - model.HeightMm) / 1000;
        double mid = model.HeightMm / 1000 / 2;
        Point3D Move(Point3D p) => new(p.X + Math.Sign(p.X) * dw, p.Y > mid ? p.Y + dh : p.Y, p.Z);
        var meshes = model.Meshes.Select(m => m with { Triangles = m.Triangles.Select(Move).ToList() }).ToList();
        return model with { Meshes = meshes, WidthMm = widthMm, HeightMm = heightMm };
    }

    /// <summary>Размер рамы «по ушкам» — по части, которая уходит в стену (всё за плоскостью стены): так задаётся
    /// размер двери в полях ширины/высоты. Наличник и передние ушки снаружи стены в размер не входят.
    /// Без сечения стены — габарит модели.</summary>
    public static (double WidthMm, double HeightMm) FrameSize(FittedModel model)
    {
        const double eps = 0.0005;
        if (FitMount(model) is not { } mount) return (model.WidthMm, model.HeightMm);
        double x0 = double.MaxValue, x1 = double.MinValue, top = double.MinValue;
        foreach (var m in model.Meshes)
            foreach (var p in m.Triangles)
                if (p.Z < mount.WallFront - eps)
                {
                    x0 = Math.Min(x0, p.X);
                    x1 = Math.Max(x1, p.X);
                    top = Math.Max(top, p.Y);
                }
        return x0 > x1 ? (model.WidthMm, model.HeightMm) : ((x1 - x0) * 1000, top * 1000);
    }

    /// <summary>Растяжка под размер рамы по ушкам (см. FrameSize): наличник растёт на столько же.</summary>
    public static FittedModel StretchToFrame(FittedModel model, double widthMm, double heightMm)
    {
        var (frameWidth, frameHeight) = FrameSize(model);
        return Stretch(model, model.WidthMm + widthMm - frameWidth, model.HeightMm + heightMm - frameHeight);
    }

    /// <summary>Дверь для открывания внутрь: развёрнута на 180° вокруг вертикали (x → −x, z → −z) — наличник и петли
    /// со стороны квартиры, и из квартиры она выглядит так же, как дверь «наружу» с улицы (правая остаётся правой).
    /// Поворот, не зеркало: геометрия и обход треугольников остаются верными.</summary>
    public static FittedModel TurnAround(FittedModel model)
    {
        static Point3D Turn(Point3D p) => new(-p.X, p.Y, -p.Z);
        return model with { Meshes = model.Meshes.Select(m => m with { Triangles = m.Triangles.Select(Turn).ToList() }).ToList() };
    }

    /// <summary>Перекраска: телам, для которых colorOf(имя) даёт цвет, — этот цвет; остальные без изменений.</summary>
    public static FittedModel Recolor(FittedModel model, Func<string, Color?> colorOf) =>
        model with { Meshes = model.Meshes.Select(m => colorOf(m.Name) is { } c ? m with { Color = c } : m).ToList() };

    /// <summary>Монтаж модели в стену (по виду сверху из SolidWorks): плоскость стены проходит по кончику переднего «ушка»
    /// на краю наличника — рама в него упирается; проём — по сечению рамы сразу за плоскостью стены, поэтому
    /// заднее ушко на тыльной стороне стойки оказывается внутри стены. null — если сечения нет.</summary>
    public static MountFit? FitMount(FittedModel model)
    {
        const double edgeBand = 0.006;   // крайние 6 мм по ширине — там наличник и его ушко
        const double sliceDepth = 0.002; // сечение на 2 мм глубже плоскости стены
        double xMin = double.MaxValue, xMax = double.MinValue;
        foreach (var m in model.Meshes)
            foreach (var p in m.Triangles)
            {
                xMin = Math.Min(xMin, p.X);
                xMax = Math.Max(xMax, p.X);
            }
        if (xMin > xMax) return null;

        double wallFront = double.MaxValue;
        foreach (var m in model.Meshes)
            foreach (var p in m.Triangles)
                if (p.X <= xMin + edgeBand || p.X >= xMax - edgeBand) wallFront = Math.Min(wallFront, p.Z);

        double zs = wallFront - sliceDepth;
        double hx0 = double.MaxValue, hx1 = double.MinValue, top = double.MinValue;
        void Hit(Point3D p)
        {
            hx0 = Math.Min(hx0, p.X);
            hx1 = Math.Max(hx1, p.X);
            top = Math.Max(top, p.Y);
        }
        foreach (var m in model.Meshes)
        {
            var t = m.Triangles;
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                Point3D a = t[i], b = t[i + 1], c = t[i + 2];
                Edge(a, b);
                Edge(b, c);
                Edge(c, a);
            }
        }
        if (hx0 > hx1) return null;
        return new MountFit(wallFront, hx0, hx1, top);

        // точка пересечения ребра с плоскостью сечения z = zs
        void Edge(Point3D p, Point3D q)
        {
            double dp = p.Z - zs, dq = q.Z - zs;
            if (dp == 0) Hit(p);
            if (dp * dq < 0) Hit(p + (q - p) * (dp / (dp - dq)));
        }
    }

    /// <summary>Сажает модель в проём: высота — по оси Y (как в SolidWorks), более длинная горизонталь становится шириной
    /// (дверь, смоделированная вдоль Z, поворачивается лицом к зрителю), низ — на полу, центр — на оси проёма.
    /// Возвращает null, если видимой геометрии нет.</summary>
    public static FittedModel? Fit(IReadOnlyList<RawMesh> meshes)
    {
        var bounds = Rect3D.Empty;
        foreach (var mesh in meshes)
            foreach (var p in mesh.Triangles)
                bounds.Union(p);
        if (bounds.IsEmpty || bounds.SizeY <= 0) return null;

        double cx = bounds.X + bounds.SizeX / 2, cz = bounds.Z + bounds.SizeZ / 2, floor = bounds.Y;
        bool widthAlongZ = bounds.SizeZ > bounds.SizeX;

        Point3D Place(Point3D p) => widthAlongZ
            ? new Point3D(p.Z - cz, p.Y - floor, -(p.X - cx))   // поворот на −90° вокруг Y
            : new Point3D(p.X - cx, p.Y - floor, p.Z - cz);

        var placed = meshes
            .Where(m => m.Triangles.Count > 0)
            .Select(m => m with { Triangles = m.Triangles.Select(Place).ToList() })
            .ToList();

        double width = Math.Max(bounds.SizeX, bounds.SizeZ), depth = Math.Min(bounds.SizeX, bounds.SizeZ);
        return new FittedModel(placed, width * 1000, bounds.SizeY * 1000, depth * 1000);
    }
}
