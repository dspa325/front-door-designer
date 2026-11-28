using System;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Ракурсы камеры: поворот вокруг вертикали (yaw) и наклон (pitch), градусы.</summary>
public static class ViewAngles
{
    /// <summary>Главный экран: дверь прямо, анфас, камера без наклона — верх и низ горизонтальны, вертикали вертикальны.
    /// HomeYaw ≠ 0 повернёт дверь на 3/4 (камера тогда встаёт со стороны, противоположной петлям).</summary>
    public const double HomeYaw = 0, HomePitch = 0;

    /// <summary>
    /// Ракурс. На главном экране камера стоит со стороны, противоположной петлям (hingeOnRight — петли справа, если смотреть снаружи):
    /// открытое полотно уходит к петлям и не заслоняет проём — видно, что внутри двери.
    /// </summary>
    public static (double Yaw, double Pitch) For(ViewPreset preset, bool hingeOnRight = false)
    {
        double home = hingeOnRight ? -HomeYaw : HomeYaw;
        return preset switch
        {
            ViewPreset.Front => (0, 3),
            ViewPreset.Inside => (180, 3),
            ViewPreset.HomeOutside => (home, HomePitch),
            ViewPreset.HomeInside => (home + 180, HomePitch),
            _ => (28, 10),
        };
    }

    /// <summary>Рамка двери на экране при взгляде в лоб без наклона (главный экран): дверь width×height м стоит на полу (y = 0)
    /// по центру, камера в distance м от её плоскости смотрит на высоту targetY; fovH — горизонтальный угол обзора, градусы.</summary>
    public static System.Windows.Rect DoorRect(double width, double height, double distance, double targetY, double fovH,
                                               double viewWidth, double viewHeight)
    {
        double k = viewWidth / 2 / (distance * Math.Tan(fovH / 2 * Math.PI / 180));   // пикселей на метр
        double cx = viewWidth / 2, cy = viewHeight / 2;
        return new System.Windows.Rect(cx - width / 2 * k, cy - (height - targetY) * k, width * k, height * k);
    }

    /// <summary>Эталонная дверь главного экрана, м: по ней ставится камера.</summary>
    private const double ShowroomRefWidth = 1.0, ShowroomRefHeight = 2.1;

    /// <summary>Камера главного экрана: расстояние и высота взгляда — по эталонной двери, а не по показанной.
    /// Поэтому «+» / «−» видны: дверь больше — на экране выше и шире, низ стоит на полу на том же месте.
    /// fovH — горизонтальный угол обзора, aspect — ширина / высота окна, depth — толщина двери, м.</summary>
    public static (double Distance, double TargetY) ShowroomCamera(double fovH, double aspect, double depth)
    {
        double tanH = Math.Tan(fovH / 2 * Math.PI / 180), tanV = tanH / aspect;
        double halfH = ShowroomRefHeight * 0.85, halfW = ShowroomRefWidth / 2 + 0.7;
        return (Math.Max(halfH / tanV, halfW / tanH) + depth, ShowroomRefHeight * 0.56);
    }

    /// <summary>Сдвиг кадра (px), при котором левый край двери встаёт на отступ margin от левого края окна;
    /// doorLeft — где левый край сейчас, при текущем сдвиге shift.</summary>
    public static double DockShift(double doorLeft, double shift, double margin) => shift + doorLeft - margin;

    /// <summary>То же, когда дверь у края станет крупнее в growth раз: центр двери на экране = ширина окна / 2 − сдвиг,
    /// левый край будущей двери (шириной doorWidth·growth) — на отступ margin.</summary>
    public static double DockShift(double doorLeft, double doorWidth, double shift, double margin, double growth) =>
        doorLeft + doorWidth / 2 + shift - doorWidth * growth / 2 - margin;

    /// <summary>Куда крутить камеру из угла from, чтобы прийти в угол to не дальше чем на пол-оборота:
    /// «Снаружи» ↔ «Внутри» — ровно 180° туда и обратно, без лишнего оборота.</summary>
    public static double TurnTarget(double from, double to)
    {
        double diff = to - from;
        while (diff > 180) diff -= 360;
        while (diff < -180) diff += 360;
        return from + diff;
    }

    /// <summary>Разворот «Снаружи» ↔ «Внутри» при открытой двери: полотно закрывается, дверь поворачивается, полотно снова открывается.
    /// Когда начинать поворот и когда открывать (мс от нажатия); закрытая дверь поворачивается сразу и не открывается.</summary>
    public static (double TurnAt, double? ReopenAt) TurnSteps(bool leafOpen, double swingMs, double turnMs) =>
        leafOpen ? (swingMs, swingMs + turnMs) : (0, null);
}
