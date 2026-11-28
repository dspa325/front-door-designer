using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace FrontDoorDesigner.Controls;

/// <summary>Белая обводка текста — подложка под число в поле размера: само число рисует поле ввода поверх,
/// обводка повторяет его (тот же шрифт, по центру) и следует за вводом. Читается и на детали, и на линиях.</summary>
public sealed class OutlineText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(OutlineText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FontSizeProperty = TextElementProperty(System.Windows.Documents.TextElement.FontSizeProperty);
    public static readonly DependencyProperty FontFamilyProperty = TextElementProperty(System.Windows.Documents.TextElement.FontFamilyProperty);
    public static readonly DependencyProperty FontWeightProperty = TextElementProperty(System.Windows.Documents.TextElement.FontWeightProperty);

    private static DependencyProperty TextElementProperty(DependencyProperty p) =>
        p.AddOwner(typeof(OutlineText), new FrameworkPropertyMetadata(p.DefaultMetadata.DefaultValue, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    private static readonly Pen Halo = MakeHalo();

    private static Pen MakeHalo()
    {
        var p = new Pen(Brushes.White, 3.5) { LineJoin = PenLineJoin.Round };
        p.Freeze();
        return p;
    }

    public OutlineText() => IsHitTestVisible = false;

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Text)) return;
        var text = new FormattedText(Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal), FontSize, Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        // по центру, как число в поле (TextAlignment Center), сверху — как строка поля
        dc.DrawGeometry(null, Halo, text.BuildGeometry(new Point((ActualWidth - text.Width) / 2, 0)));
    }
}
