using System.Windows.Media;
using FrontDoorDesigner.Rendering;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Цвет детали — по внешнему виду состояния отображения SolidWorks (23.12.2026).</summary>
public class ModelLooksTests
{
    [Fact]
    public void Colour_is_the_primary_colour_of_the_look()
    {
        // хром в модели: #A3AAAD; COLORREF хранит байты в порядке B G R
        Assert.Equal(Color.FromRgb(0xA3, 0xAA, 0xAD), ModelLooks.ColorOf(@"D:\[Solidworks]\Внешний вид\Материал\хром.p2m", 0x00ADAAA3));
    }

    [Theory]
    [InlineData("оцинковка.p2m")]
    [InlineData(@"D:\[Solidworks]\Внешний вид\Материал\Оцинковка.p2m")]
    public void Zinc_look_has_a_picture_and_a_white_primary_colour_so_bare_metal_is_used(string file) =>
        Assert.Equal(PaintSides.BareMetal, ModelLooks.ColorOf(file, 0x00FFFFFF));

    [Fact]
    public void Look_on_the_only_body_wins_over_the_look_of_the_part()
    {
        Assert.Equal("хром", ModelLooks.Pick("хром", "жёлтый по умолчанию", bodies: 1));
        Assert.Equal("жёлтый по умолчанию", ModelLooks.Pick("хром", "жёлтый по умолчанию", bodies: 2));   // у многотельной — по телам отдельно
        Assert.Equal("деталь", ModelLooks.Pick(null, "деталь", bodies: 1));
        Assert.Null(ModelLooks.Pick<string>(null, null, bodies: 1));
    }

    // МДФ — как в модели: у плёнки основной цвет белый, цвет даёт картинка; оцинковка и краска — нет
    [Theory]
    [InlineData("дуб крафт золотий.p2m", 0x00FFFFFF, true)]
    [InlineData("оцинковка.p2m", 0x00FFFFFF, false)]
    [InlineData("спил медовый — тон.p2m", 0x003C8BC9, false)]
    public void Look_whose_colour_comes_from_its_picture(string file, int colorRef, bool picture) =>
        Assert.Equal(picture, ModelLooks.IsPictureLook(file, colorRef));

    [Fact]
    public void Decor_colour_is_the_average_of_its_picture()
    {
        var pixels = new byte[] { 0, 0, 200, 255, 0, 100, 0, 255 };   // BGRA: красный 200 и зелёный 100
        var image = System.Windows.Media.Imaging.BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
        Assert.Equal(Color.FromRgb(100, 50, 0), ModelDecor.Average(image));
    }
}
