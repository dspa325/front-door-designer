using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Views;

/// <summary>Высоты подписей у линий: подпись — напротив своей детали, подписи расходятся от середины двери и не налезают друг на друга.</summary>
public static class LabelLayout
{
    /// <param name="anchors">высоты деталей на экране</param>
    /// <param name="top">выше подпись не ставится</param>
    /// <param name="bottom">ниже подпись не ставится</param>
    /// <param name="gap">между соседними подписями — не меньше</param>
    public static IReadOnlyList<double> Place(IReadOnlyList<double> anchors, double top, double bottom, double gap, double spread = 0.25)
    {
        int n = anchors.Count;
        if (n == 0) return Array.Empty<double>();
        double middle = (top + bottom) / 2;
        if (n > 1) gap = Math.Min(gap, (bottom - top) / (n - 1));
        var order = Enumerable.Range(0, n).OrderBy(i => anchors[i]).ToArray();
        var y = order.Select(i => anchors[i] + (anchors[i] - middle) * spread).ToArray();
        // сверху вниз раздвинуть, снизу вверх вернуть вылезшие
        for (int i = 0; i < n; i++) y[i] = Math.Max(y[i], i == 0 ? top : y[i - 1] + gap);
        for (int i = n - 1; i >= 0; i--) y[i] = Math.Min(y[i], i == n - 1 ? bottom : y[i + 1] - gap);
        var result = new double[n];
        for (int i = 0; i < n; i++) result[order[i]] = y[i];
        return result;
    }
}
