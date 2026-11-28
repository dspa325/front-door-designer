using System;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Положение орбитальной камеры с ограничениями: не ниже пола, точка взгляда над полом,
/// разумное расстояние. Углы — в градусах, расстояния — в метрах.</summary>
public readonly record struct CameraRig(double Yaw, double Pitch, double Distance, Point3D Target, Point3D Position)
{
    public const double MinCameraHeight = 0.25;
    public const double MinTargetHeight = 0.3;
    public const double MinDistance = 1.0;
    public const double MaxDistance = 14;
    public const double MinPitch = -10;
    public const double MaxPitch = 75;

    /// <summary>Ближняя плоскость камеры по её дальности: четверть дальности (0,05…2 м). Была 0,05 всегда — на 6 м глубины не
    /// хватало, грани в миллиметрах друг от друга перемешивались (верх полотна «рвался» за кромкой рамы).</summary>
    public static double NearPlane(double distance) => Math.Clamp(distance * 0.25, 0.05, 2.0);

    public static CameraRig Constrain(double yaw, double pitch, double distance, Point3D target)
    {
        distance = Math.Clamp(distance, MinDistance, MaxDistance);
        if (target.Y < MinTargetHeight) target.Y = MinTargetHeight;
        pitch = Math.Clamp(pitch, MinPitch, MaxPitch);

        // наименьший наклон, при котором камера остаётся над полом
        double ratio = (MinCameraHeight - target.Y) / distance;
        if (ratio > -1 && ratio < 1) pitch = Math.Max(pitch, Math.Asin(ratio) * 180 / Math.PI);

        double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
        var direction = new Vector3D(Math.Sin(y) * Math.Cos(p), Math.Sin(p), Math.Cos(y) * Math.Cos(p));
        return new CameraRig(yaw, pitch, distance, target, target + direction * distance);
    }
}
