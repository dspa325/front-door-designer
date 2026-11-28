using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Media;

namespace FrontDoorDesigner.Controls;

/// <summary>Кадры анимации — в журнал (как «Поворот камеры»): плавность видна числом, а не на глаз.</summary>
public sealed class FrameLog
{
    private readonly List<double> _frames = new();
    private TimeSpan _last;
    private string _what = "";
    private Stopwatch? _clock;

    public void Start(string what)
    {
        if (_clock is null) CompositionTarget.Rendering += OnFrame;
        _frames.Clear();
        _last = TimeSpan.Zero;
        _what = what;
        _clock = Stopwatch.StartNew();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs re || re.RenderingTime == _last) return;
        if (_last != TimeSpan.Zero) _frames.Add((re.RenderingTime - _last).TotalMilliseconds);
        _last = re.RenderingTime;
    }

    public void Stop()
    {
        if (_clock is null) return;
        CompositionTarget.Rendering -= OnFrame;
        long ms = _clock.ElapsedMilliseconds;
        _clock = null;
        if (_frames.Count < 2) return;
        var sorted = _frames.OrderBy(x => x).ToList();
        Services.Journal.Append("Info", $"{_what} {ms} мс: кадров {_frames.Count + 1}, в среднем {_frames.Average():0.0} мс " +
            $"({1000 / _frames.Average():0} к/с), 95% кадров до {sorted[(int)(sorted.Count * 0.95)]:0.0} мс, худший {sorted[^1]:0.0} мс, " +
            $"первый {_frames[0]:0.0} мс");
    }
}
