using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>
/// Как открывается полотно: Center — точка на оси петель (вертикаль Y) для RotateTransform3D,
/// OpenSign — знак угла, при котором свободный край уходит в сторону петель (туда, куда дверь открывается).
/// </summary>
public readonly record struct LeafSwing(Point3D Center, int OpenSign)
{
    /// <summary>На сколько градусов открывается полотно на главном экране.</summary>
    public const double OpenAngle = 75;

    /// <summary>
    /// На сколько градусов полотно повёрнуто вокруг вертикали относительно плоскости рамы (лицо рамы — +Z):
    /// главное направление нормалей граней в плоскости XZ (взвешенных площадью): у плиты это нормаль больших граней —
    /// торцы перпендикулярны им и направление не сдвигают. Результат в (−90°; 90°].
    /// Нужен, когда в модели SolidWorks полотно стоит приоткрытым: «закрыто» на главном экране — довернуть на минус этот угол.
    /// </summary>
    public static double YawOf(IReadOnlyList<Point3D> triangles)
    {
        double sxx = 0, szz = 0, sxz = 0;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            var n = Vector3D.CrossProduct(triangles[i + 1] - triangles[i], triangles[i + 2] - triangles[i]);   // длина = 2 × площадь
            double area = n.Length;
            if (area < 1e-12) continue;
            double x = n.X / area, z = n.Z / area;   // только поворот вокруг вертикали
            sxx += area * x * x;
            szz += area * z * z;
            sxz += area * x * z;
        }
        return 0.5 * Math.Atan2(2 * sxz, szz - sxx) * 180 / Math.PI;
    }

    /// <summary>
    /// Ось — по центрам петель; если петель в модели нет — по ребру полотна со стороны петель (hingeOnLeft),
    /// с лицевой стороны при открывании наружу (outward) или с тыльной — внутрь.
    /// Поворот вокруг +Y на положительный угол уводит точку правее оси в −Z (правило правой руки) — отсюда знак.
    /// </summary>
    public static LeafSwing From(Rect3D leaf, IEnumerable<Rect3D> hinges, bool hingeOnLeft, bool outward)
    {
        var list = hinges.Where(h => !h.IsEmpty).ToList();
        double centerY = leaf.Y + leaf.SizeY / 2, leafZ = leaf.Z + leaf.SizeZ / 2;
        double x, z;
        if (list.Count > 0)
        {
            x = list.Average(h => h.X + h.SizeX / 2);
            z = list.Average(h => h.Z + h.SizeZ / 2);
            hingeOnLeft = x < leaf.X + leaf.SizeX / 2;
        }
        else
        {
            x = hingeOnLeft ? leaf.X : leaf.X + leaf.SizeX;
            z = outward ? leaf.Z + leaf.SizeZ : leaf.Z;
        }
        // куда уходит свободный край: к петлям по Z; петли посередине толщины — по направлению открывания
        int towardZ = Math.Abs(z - leafZ) > 1e-6 ? Math.Sign(z - leafZ) : outward ? 1 : -1;
        int freeSide = hingeOnLeft ? 1 : -1;   // свободный край правее (+1) или левее (−1) оси
        return new LeafSwing(new Point3D(x, centerY, z), -towardZ * freeSide);
    }
}
