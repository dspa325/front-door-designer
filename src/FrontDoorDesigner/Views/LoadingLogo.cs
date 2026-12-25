using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FrontDoorDesigner.Views;

/// <summary>Надпись экрана загрузки из картинки (тёмная надпись на светлом фоне): раскладывает её на фигуры — эмблему слева и буквы, —
/// чтобы каждая красилась отдельно. Фигура — связная область тёмных точек; буквы — letters самых правых областей, всё, что левее,
/// — эмблема (одна фигура). Возвращает маски, обрезанные по фигуре (с её местом на картинке): непрозрачно там, где фигура, сглаженные
/// края сохранены. Картинка большая (×3 от исходной, чтобы надпись была резкой) — маска во всю картинку на каждую фигуру стоила бы
/// десятки мегабайт.</summary>
public static class LoadingLogo
{
    /// <param name="Mask">маска фигуры</param><param name="Box">её место на картинке, точки</param>
    public sealed record Unit(BitmapSource Mask, System.Windows.Int32Rect Box);

    public static IReadOnlyList<Unit> Units(BitmapSource picture, int letters = 10)
    {
        var bgra = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var pixels = new byte[stride * h];
        bgra.CopyPixels(pixels, stride, 0);

        // яркость: фон — самая частая светлая, надпись — самая тёмная; непрозрачность точки — насколько она темнее фона
        var light = new double[w * h];
        for (int i = 0; i < light.Length; i++) light[i] = (pixels[i * 4] + pixels[i * 4 + 1] + pixels[i * 4 + 2]) / 3.0;
        // фон — медиана яркости (по гистограмме: сортировка миллиона точек заметно тормозила бы запуск)
        var histogram = new int[256];
        double ink = 255;
        foreach (double v in light) { histogram[(int)v]++; if (v < ink) ink = v; }
        double paper = 255;
        for (int level = 0, seen = 0; level < 256; level++)
            if ((seen += histogram[level]) >= light.Length / 2) { paper = level; break; }
        if (paper - ink < 20) return Array.Empty<Unit>();
        var alpha = new double[w * h];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = Math.Clamp((paper - 4 - light[i]) / (paper - 4 - ink), 0, 1);

        // связные области точек надписи (соседство по 8 сторонам)
        var label = new int[w * h];
        var boxes = new List<(int Left, int Count)>();
        var queue = new Queue<int>();
        for (int start = 0; start < alpha.Length; start++)
        {
            if (alpha[start] <= 0.5 || label[start] != 0) continue;
            int id = boxes.Count + 1, left = start % w, count = 0;
            label[start] = id;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int at = queue.Dequeue(), x = at % w, y = at / w;
                count++;
                left = Math.Min(left, x);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy, next = ny * w + nx;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h || label[next] != 0 || alpha[next] <= 0.5) continue;
                        label[next] = id;
                        queue.Enqueue(next);
                    }
            }
            boxes.Add((left, count));
        }
        // мелкий мусор — не фигура; буквы — самые правые, эмблема — всё остальное
        var shapes = Enumerable.Range(1, boxes.Count).Where(id => boxes[id - 1].Count >= Math.Max(30, w * h / 5000)).OrderBy(id => boxes[id - 1].Left).ToList();
        if (shapes.Count == 0) return Array.Empty<Unit>();
        int emblem = Math.Max(0, shapes.Count - letters);
        var unitOf = new int[boxes.Count + 1];   // область → номер фигуры (1…), 0 — мусор
        for (int i = 0; i < shapes.Count; i++) unitOf[shapes[i]] = emblem > 0 ? Math.Max(1, i - emblem + 2) : i + 1;
        int units = emblem > 0 ? letters + 1 : shapes.Count;

        // сглаженные края (полупрозрачные точки вокруг области) — той же фигуре: метка расползается на две точки
        var unit = new int[w * h];
        for (int i = 0; i < unit.Length; i++) unit[i] = unitOf[label[i]];
        for (int pass = 0; pass < 2; pass++)
        {
            var grown = (int[])unit.Clone();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int at = y * w + x;
                    if (unit[at] != 0 || alpha[at] <= 0.02) continue;
                    for (int dy = -1; dy <= 1 && grown[at] == 0; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || unit[ny * w + nx] == 0) continue;
                            grown[at] = unit[ny * w + nx];
                            break;
                        }
                }
            unit = grown;
        }

        var masks = new List<Unit>(units);
        for (int u = 1; u <= units; u++)
        {
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (int i = 0; i < unit.Length; i++)
            {
                if (unit[i] != u) continue;
                int x = i % w, y = i / w;
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                if (y > y1) y1 = y;
            }
            if (x1 < x0) continue;
            int bw = x1 - x0 + 1, bh = y1 - y0 + 1, row = bw * 4;
            var mask = new byte[row * bh];
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * w + x;
                    if (unit[i] != u) continue;
                    byte a = (byte)Math.Round(alpha[i] * 255);
                    int at = (y - y0) * row + (x - x0) * 4;
                    mask[at] = mask[at + 1] = mask[at + 2] = mask[at + 3] = a;   // Pbgra32: цвет уже умножен на непрозрачность
                }
            var image = BitmapSource.Create(bw, bh, 96, 96, PixelFormats.Pbgra32, null, mask, row);
            image.Freeze();
            masks.Add(new Unit(image, new System.Windows.Int32Rect(x0, y0, bw, bh)));
        }
        return masks;
    }
}
