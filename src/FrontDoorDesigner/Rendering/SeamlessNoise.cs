using System;

namespace FrontDoorDesigner.Rendering;

/// <summary>Периодический value-noise: решётка замкнута с периодом period по обеим осям,
/// поэтому текстура, построенная на нём, повторяется без шва.</summary>
public static class SeamlessNoise
{
    public static double Fbm(double x, double y, int octaves, int period, int seed)
    {
        double sum = 0, amp = 0.5, norm = 0;
        int freq = 1;
        for (int i = 0; i < octaves; i++)
        {
            sum += amp * Noise(x * freq, y * freq, period * freq, seed + i * 17);
            norm += amp;
            amp *= 0.5;
            freq *= 2;
        }
        return sum / norm;
    }

    private static double Noise(double x, double y, int period, int seed)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
        double xf = x - xi, yf = y - yi;
        double u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
        double a = Hash(xi, yi, period, seed), b = Hash(xi + 1, yi, period, seed);
        double c = Hash(xi, yi + 1, period, seed), d = Hash(xi + 1, yi + 1, period, seed);
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    private static double Hash(int x, int y, int period, int seed)
    {
        x = ((x % period) + period) % period;
        y = ((y % period) + period) % period;
        unchecked
        {
            int n = x * 374761393 + y * 668265263 + seed * 982451653;
            n = (n ^ (n >> 13)) * 1274126177;
            n ^= n >> 16;
            return (n & 0x7fffffff) / (double)int.MaxValue;
        }
    }
}
