using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace FrontDoorDesigner.Controls;

/// <summary>Значок нижнего ряда: контур в сетке 24×24 двумя весами — основная линия и тонкие детали (пользователь, 31.12.2026:
/// «простой контур, но что-то не хватает»). Glow — цвет свечения под линией (выбран или мышь на значке); прозрачный — без него.</summary>
public sealed class SectionIcon : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = Register<Geometry?>(nameof(Data), null);
    public static readonly DependencyProperty DetailsProperty = Register<Geometry?>(nameof(Details), null);
    public static readonly DependencyProperty GlowProperty = Register<Brush?>(nameof(Glow), null);
    public static readonly DependencyProperty ThicknessProperty = Register(nameof(Thickness), 2.4);
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(SectionIcon),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private static DependencyProperty Register<T>(string name, T value) =>
        DependencyProperty.Register(name, typeof(T), typeof(SectionIcon), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Geometry? Details { get => (Geometry?)GetValue(DetailsProperty); set => SetValue(DetailsProperty, value); }
    public Brush? Glow { get => (Brush?)GetValue(GlowProperty); set => SetValue(GlowProperty, value); }
    /// <summary>Основная линия на экране, px; детали — 0,62 от неё.</summary>
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0) return;
        double scale = ActualWidth / 24;
        Pen Line(Brush brush, double px) => new(brush, px / scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.PushTransform(new ScaleTransform(scale, scale));
        if (Glow is { } glow && Data is not null)
        {
            // свечение — широкие прозрачные линии: размытие (Effect) на слабой видеокарте перерисовывает весь ряд
            foreach (var (px, opacity) in new[] { (13.0, 0.10), (8.5, 0.16), (5.0, 0.26) })
            {
                dc.PushOpacity(opacity);
                dc.DrawGeometry(null, Line(glow, px), Data);
                dc.Pop();
            }
        }
        if (Details is not null)
        {
            dc.PushOpacity(0.62);
            dc.DrawGeometry(null, Line(Foreground, Thickness * 0.62), Details);
            dc.Pop();
        }
        if (Data is not null) dc.DrawGeometry(null, Line(Foreground, Thickness), Data);
        dc.Pop();
    }
}
