using System;

namespace FrontDoorDesigner.Model;

/// <summary>Шкала диапазона под полем размера: где на шкале значение и какое значение под указателем
/// (шаг 10 мм, в пределах диапазона).</summary>
public static class RangeScale
{
    public const int StepMm = 10;

    public static double Fraction(double value, double min, double max) =>
        max <= min ? 0 : Math.Clamp((value - min) / (max - min), 0, 1);

    public static int ValueAt(double fraction, int min, int max)
    {
        double raw = min + Math.Clamp(fraction, 0, 1) * (max - min);
        return Math.Clamp((int)(Math.Round(raw / StepMm, MidpointRounding.AwayFromZero) * StepMm), min, max);
    }
}
