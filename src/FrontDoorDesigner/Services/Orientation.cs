namespace FrontDoorDesigner.Services;

/// <summary>Обход треугольников тесселяции SolidWorks по её нормалям (наружу из тела): треугольник, обход которого против
/// нормали, переворачивается — сетка рисуется без обратной стороны. Тесселяция — по 9 чисел на треугольник (три вершины),
/// нормали — столько же (по вершине).</summary>
public static class Orientation
{
    /// <summary>Нормали есть и соответствуют треугольникам.</summary>
    public static bool Applies(float[] triangles, float[]? normals) =>
        normals is not null && normals.Length == triangles.Length && triangles.Length >= 9;

    /// <summary>Обход треугольника с началом i против нормалей его вершин.</summary>
    public static bool Against(float[] t, float[] n, int i)
    {
        double ux = t[i + 3] - t[i], uy = t[i + 4] - t[i + 1], uz = t[i + 5] - t[i + 2];
        double vx = t[i + 6] - t[i], vy = t[i + 7] - t[i + 1], vz = t[i + 8] - t[i + 2];
        double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
        double nx = n[i] + n[i + 3] + n[i + 6], ny = n[i + 1] + n[i + 4] + n[i + 7], nz = n[i + 2] + n[i + 5] + n[i + 8];
        return cx * nx + cy * ny + cz * nz < 0;
    }

    /// <summary>Преобразование SolidWorks (поворот · масштаб) зеркальное — обход меняется на обратный.</summary>
    public static bool Mirrors(double[]? m)
    {
        if (m is not { Length: >= 13 }) return false;
        double det = m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
        return det * m[12] < 0;
    }
}
