using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Процедурная текстура шпона радиального распила: тонкие волнистые годовые кольца,
/// продольные волокна, поры и крупная неравномерность тона. Кэшируется по Id отделки.</summary>
public static class WoodTexture
{
    private const int W = 512;
    private const int H = 1280;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BitmapSource> Cache = new();

    public static BitmapSource Get(Finish finish) =>
        Cache.GetOrAdd(finish.Id, _ => ModelDecor.IsModelDecor(finish) ? ModelDecor.Picture(finish) : Create(finish));   // декор модели — её картинка

    /// <summary>Сколько метров дерева на текстуре: поперёк (ширина картинки) и вдоль волокон (высота) — для развёртки на детали.</summary>
    public const double TileWidthM = 1.0, TileLengthM = 2.5;

    private static BitmapSource Create(Finish finish)
    {
        if (finish.Grain == WoodGrain.Sawn) return CreateSawn(finish);

        int seed = 0;
        foreach (char c in finish.Id) seed = seed * 31 + c;

        var pixels = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
        {
            double v = y / (double)H;
            for (int x = 0; x < W; x++)
            {
                double u = x / (double)W;

                // координата вдоль годовых колец с мягким изгибом
                double g = u + (Fbm(u * 1.4, v * 0.55, 3, seed) - 0.5) * 0.12 + (Fbm(u * 5, v * 1.6, 2, seed + 3) - 0.5) * 0.015;
                // неравномерный шаг колец: где-то плотнее, где-то реже
                double t = g * 26 + Fbm(g * 4, v * 0.7, 3, seed + 5) * 4.5;
                double ring = t - Math.Floor(t);
                double late = Smooth(0.7, 0.98, ring) * (0.45 + 0.55 * Fbm(g * 22, v * 2.0, 2, seed + 7));

                double fiber = Fbm(g * 380, v * 4, 2, seed + 11) - 0.5;
                double tone = Fbm(u * 1.6, v * 0.35, 3, seed + 17) - 0.5;
                double streak = Fbm(g * 9, v * 0.25, 2, seed + 19) - 0.5;
                double pores = Noise(x / 1.3, y / 7.0, seed + 23) > 0.87 ? 0.1 : 0;

                double value = 0.6 + tone * 0.55 + streak * 0.3 - late * 0.38 + fiber * 0.14 - pores;
                value = Math.Clamp(value, 0, 1);

                int i = (y * W + x) * 4;
                pixels[i] = Lerp(finish.Dark.B, finish.Light.B, value);
                pixels[i + 1] = Lerp(finish.Dark.G, finish.Light.G, value);
                pixels[i + 2] = Lerp(finish.Dark.R, finish.Light.R, value);
                pixels[i + 3] = 255;
            }
        }

        var bitmap = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, pixels, W * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Спил (плёнка МДФ «Спил дерева»): сплошное полотно без досок и швов (пользователь: «нужна сплошная и в одном
    /// направлении»); годовые кольца идут вдоль длины плавной волной, шаг колец неравномерный, светлые и тёмные продольные
    /// пряди, редкие сучки с завихрением колец вокруг, волокна и поры. 1 м × 2,5 м на картинку.
    /// Бесшовная (пользователь: «Бесшовная текстура»): шум периодичен по ширине и длине картинки, колец — целое число на
    /// ширину, сучки — с переносом через край.</summary>
    private static BitmapSource CreateSawn(Finish finish) => Sawn(finish, W, H);

    /// <summary>Спил в любом разрешении w × h (тот же рисунок, 1 × 2,5 м) — например, крупнее для внешнего вида SolidWorks.</summary>
    public static BitmapSource Sawn(Finish finish, int W, int H)
    {
        int seed = 0;
        foreach (char c in finish.Id) seed = seed * 31 + c;
        var rnd = new Random(seed);

        int rings = (int)Math.Round(TileWidthM / 0.0055);   // колец на ширину картинки — целое: край в край
        // сучки: (x, y, радиус) в метрах
        var knots = new List<(double X, double Y, double R)>();
        for (int k = 0; k < 3; k++) knots.Add((rnd.NextDouble() * TileWidthM, rnd.NextDouble() * TileLengthM, 0.006 + rnd.NextDouble() * 0.01));

        var pixels = new byte[W * H * 4];
        for (int py = 0; py < H; py++)
        {
            double v = py / (double)H, y = v * TileLengthM;
            for (int px = 0; px < W; px++)
            {
                double u = px / (double)W, x = u * TileWidthM;

                // кольца вдоль длины: номер кольца по ширине + плавная волна (в кольцах) + неравномерный шаг
                double t = rings * u
                           + (PFbm(u, v, 3, 1, 2, seed + 3) - 0.5) * 5     // волна по длине — пологая: кольца не заворачивают поперёк
                           + (PFbm(u, v, 9, 2, 2, seed + 5) - 0.5) * 1.2;
                double knotDark = 0;
                foreach (var kn in knots)
                {
                    double ddx = x - kn.X, ddy = y - kn.Y;
                    ddx -= Math.Round(ddx / TileWidthM) * TileWidthM;   // ближайшая копия через край
                    ddy -= Math.Round(ddy / TileLengthM) * TileLengthM;
                    double dx = ddx / kn.R, dy = ddy / (kn.R * 1.6);
                    double q = dx * dx + dy * dy;
                    t += Math.Sign(ddx) * 1.6 * Math.Exp(-q / 10);   // кольца обтекают сучок
                    if (q < 1) knotDark = Math.Max(knotDark, 0.5 * (1 - q) + 0.2 * Smooth(0.3, 0.5, 0.5 + 0.5 * Math.Sin(Math.Sqrt(q) * 14)));
                    else if (q < 1.4) knotDark = Math.Max(knotDark, 0.3 * (1.4 - q) / 0.4);   // тёмный ободок
                }
                double ring = t - Math.Floor(t);
                double late = Smooth(0.62, 0.95, ring) * (0.5 + 0.5 * PFbm(u, v, 30, 4, 2, seed + 43));

                double fiber = PFbm(u, v, 260, 8, 2, seed + 47) - 0.5;
                double tone = PFbm(u, v, 2, 1, 3, seed + 53) - 0.5;
                double streak = PFbm(u, v, 14, 1, 2, seed + 57) - 0.5;   // продольные пряди
                double cross = (PFbm(u, v, 1, 22, 2, seed + 61) - 0.5) * 0.05;   // едва заметная поперечная неровность спила
                double pores = PNoise(u * 256, v * 256, 256, 256, seed + 67) > 0.9 ? 0.07 : 0;

                double value = 0.62 + tone * 0.4 + streak * 0.25 - late * 0.4 + fiber * 0.08 + cross - pores - knotDark;
                value = Math.Clamp(value, 0, 1);

                int i = (py * W + px) * 4;
                pixels[i] = Lerp(finish.Dark.B, finish.Light.B, value);
                pixels[i + 1] = Lerp(finish.Dark.G, finish.Light.G, value);
                pixels[i + 2] = Lerp(finish.Dark.R, finish.Light.R, value);
                pixels[i + 3] = 255;
            }
        }

        var bitmap = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, pixels, W * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Шум с периодом px × py клеток решётки (px, py — целые): край в край без шва.</summary>
    internal static double PNoise(double x, double y, int px, int py, int s)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
        double xf = x - xi, yf = y - yi;
        double u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
        int x0 = Mod(xi, px), x1 = Mod(xi + 1, px), y0 = Mod(yi, py), y1 = Mod(yi + 1, py);
        double a = Hash(x0, y0, s), b = Hash(x1, y0, s);
        double c = Hash(x0, y1, s), d = Hash(x1, y1, s);
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    /// <summary>Фрактальный шум, периодичный на плитке: u, v — доли картинки (0…1), fu, fv — целое число волн на плитку.</summary>
    internal static double PFbm(double u, double v, int fu, int fv, int octaves, int s)
    {
        double sum = 0, amp = 0.5, norm = 0;
        for (int i = 0; i < octaves; i++)
        {
            int ku = fu << i, kv = fv << i;
            sum += amp * PNoise(u * ku, v * kv, ku, kv, s + i * 17);
            norm += amp;
            amp *= 0.5;
        }
        return sum / norm;
    }

    private static int Mod(int a, int m) => ((a % m) + m) % m;

    internal static byte Lerp(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * Math.Clamp(t, 0, 1));

    internal static double Smooth(double e0, double e1, double x)
    {
        double t = Math.Clamp((x - e0) / (e1 - e0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static double Hash(int x, int y, int s)
    {
        unchecked
        {
            int n = x * 374761393 + y * 668265263 + s * 982451653;
            n = (n ^ (n >> 13)) * 1274126177;
            n ^= n >> 16;
            return (n & 0x7fffffff) / (double)int.MaxValue;
        }
    }

    internal static double Noise(double x, double y, int s)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
        double xf = x - xi, yf = y - yi;
        double u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
        double a = Hash(xi, yi, s), b = Hash(xi + 1, yi, s);
        double c = Hash(xi, yi + 1, s), d = Hash(xi + 1, yi + 1, s);
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    internal static double Fbm(double x, double y, int octaves, int s)
    {
        double sum = 0, amp = 0.5, freq = 1, norm = 0;
        for (int i = 0; i < octaves; i++)
        {
            sum += amp * Noise(x * freq, y * freq, s + i * 17);
            norm += amp;
            amp *= 0.5;
            freq *= 2;
        }
        return sum / norm;
    }
}
