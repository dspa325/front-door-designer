using System;
using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Декор МДФ из модели SolidWorks: у внешнего вида детали есть картинка (плёнка 1 × 2,5 м, волокна по высоте) — сцена
/// кладёт на деталь её же, а не свой рисунок дерева (пользователь, 23.12.2026: МДФ — «как в модели»).</summary>
public static class ModelDecor
{
    private const string Prefix = "модель|";
    private static readonly ConcurrentDictionary<string, Finish> Finishes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Color> Averages = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Отделка для картинки вида: рисунок — сама картинка, цвет — её средний (кромки и обратная сторона детали).</summary>
    public static Finish FinishOf(string picture) => Finishes.GetOrAdd(picture, p =>
    {
        var c = AverageColor(p);
        return new Finish(Prefix + p, Path.GetFileNameWithoutExtension(p), "декор модели", FinishKind.Wood, $"#{c.R:X2}{c.G:X2}{c.B:X2}");
    });

    public static bool IsModelDecor(Finish finish) => finish.Id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Картинка декора (для текстуры сцены достаточно 512 точек по ширине).</summary>
    public static BitmapSource Picture(Finish finish) => Load(finish.Id[Prefix.Length..], 512);

    /// <summary>Средний цвет картинки: им красится то, что на детали без рисунка.</summary>
    public static Color AverageColor(string picture) => Averages.GetOrAdd(picture, p => Average(Load(p, 64)));

    public static Color Average(BitmapSource image)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        long r = 0, g = 0, b = 0, n = Math.Max(1, pixels.Length / 4);
        for (int i = 0; i + 3 < pixels.Length; i += 4) { b += pixels[i]; g += pixels[i + 1]; r += pixels[i + 2]; }
        return Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }

    private static BitmapSource Load(string path, int width)
    {
        using var file = File.OpenRead(path);   // поток, а не адрес: в пути проекта квадратные скобки
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = file;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
