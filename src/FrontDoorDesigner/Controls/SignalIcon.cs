using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using FrontDoorDesigner.ViewModels;

namespace FrontDoorDesigner.Controls;

/// <summary>Значок связи в виде Wi-Fi: точка и три дуги «сигнала» со свечением.
/// Состояние Live Sync задаёт цвет, число горящих дуг и анимацию (сканирование, волна, быстрая передача).</summary>
public sealed class SignalIcon : FrameworkElement
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(SyncState), typeof(SignalIcon),
        new FrameworkPropertyMetadata(SyncState.Disconnected, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((SignalIcon)d).OnStateChanged()));

    // Дуги вокруг точки (12; 19) в сетке 24×24, радиусы 4, 8 и 12, раствор ±45°
    private static readonly Geometry[] Arcs =
    {
        Geometry.Parse("M9.17,16.17 A4,4 0 0 1 14.83,16.17"),
        Geometry.Parse("M6.34,13.34 A8,8 0 0 1 17.66,13.34"),
        Geometry.Parse("M3.51,10.51 A12,12 0 0 1 20.49,10.51"),
    };

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DateTime _start = DateTime.Now;

    public SignalIcon()
    {
        Width = 22;
        Height = 22;
        _timer.Tick += (_, _) => InvalidateVisual();
        IsVisibleChanged += (_, _) => UpdateTimer();
        Loaded += (_, _) => OnStateChanged();
        Unloaded += (_, _) => _timer.Stop();
    }

    public SyncState State
    {
        get => (SyncState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    private bool Animated => State is SyncState.Connecting or SyncState.Live or SyncState.Syncing;

    private void OnStateChanged()
    {
        var color = MainColor();
        // свечение — мягкая тень того же цвета; в выключенных состояниях его нет
        Effect = State is SyncState.Disconnected or SyncState.Paused
            ? null
            : new DropShadowEffect { ShadowDepth = 0, BlurRadius = 9, Opacity = 0.85, Color = color };
        UpdateTimer();
        InvalidateVisual();
    }

    private void UpdateTimer()
    {
        if (Animated && IsVisible) _timer.Start();
        else _timer.Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0) return;
        double s = ActualWidth / 24.0;
        double t = (DateTime.Now - _start).TotalSeconds;
        var main = MainColor();
        var idle = ColorOf("B.Muted", Colors.Gray);

        dc.PushTransform(new ScaleTransform(s, s));
        for (int i = 0; i < Arcs.Length; i++)
        {
            double lit = ArcLevel(i, t);
            var color = Mix(idle, main, lit);
            double alpha = 0.32 + 0.68 * lit;
            var pen = new Pen(new SolidColorBrush(color) { Opacity = alpha }, 2.3)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            dc.DrawGeometry(null, pen, Arcs[i]);
        }
        var dotColor = State == SyncState.Disconnected ? idle : main;
        dc.DrawEllipse(new SolidColorBrush(dotColor), null, new Point(12, 19), 2.1, 2.1);
        dc.Pop();
    }

    /// <summary>Насколько горит дуга i (0 — ближняя к точке) в момент t: 0 — погашена, 1 — горит.</summary>
    private double ArcLevel(int i, double t) => State switch
    {
        SyncState.Disconnected => 0,
        SyncState.Paused => 0,
        SyncState.Error => i == 0 ? 0.6 : 0.15,
        SyncState.NoDocument => i == 0 ? 1 : 0.12,                       // «слабый сигнал»
        SyncState.Connecting => ((int)(t / 0.28) % 4) > i ? 1 : 0.1,     // дуги загораются по очереди
        SyncState.Syncing => Wave(t, i, 0.7),                           // быстрая передача
        _ => 0.62 + 0.38 * Wave(t, i, 2.4),                             // LIVE: всё горит, проходит волна
    };

    // Волна, бегущая от точки наружу с периодом period секунд: короткий синусоидальный всплеск на каждой дуге по очереди
    private static double Wave(double t, int i, double period)
    {
        double phase = (t / period - i * 0.12) % 1.0;
        if (phase < 0) phase += 1;
        return phase < 0.3 ? Math.Sin(phase / 0.3 * Math.PI) : 0;
    }

    private Color MainColor() => State switch
    {
        SyncState.Live or SyncState.Syncing or SyncState.Paused => ColorOf("B.Live", Colors.LimeGreen),
        SyncState.Connecting or SyncState.NoDocument => ColorOf("B.Accent", Colors.Orange),
        SyncState.Error => ColorOf("B.Danger", Colors.Red),
        _ => ColorOf("B.Muted", Colors.Gray),
    };

    private Color ColorOf(string key, Color fallback) => TryFindResource(key) is SolidColorBrush b ? b.Color : fallback;

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
