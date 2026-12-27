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

    // Ловит: модель лежит на X:, вид хранит путь «D:\[Solidworks]\Textures\…» — накладка МДФ без декора (27.12.2026)
    [Fact]
    public void Picture_stored_with_the_path_of_another_computer_is_taken_from_the_textures_of_the_open_model()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fdd-looks-" + System.Guid.NewGuid().ToString("N"));
        string here = System.IO.Path.Combine(root, "X", "[Solidworks]"), there = System.IO.Path.Combine(root, "D", "[Solidworks]");
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(here, "Textures", "МДФ"));
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(there, "Textures"));
            string dub = System.IO.Path.Combine(here, "Textures", "Dub_kraft_zolotyi.jpg"), olha = System.IO.Path.Combine(here, "Textures", "МДФ", "Olha.jpg");
            string onlyThere = System.IO.Path.Combine(there, "Textures", "Тільки-там.jpg");
            foreach (string f in new[] { dub, olha, onlyThere }) System.IO.File.WriteAllText(f, "");

            Assert.Equal(dub, ModelLooks.PictureFile(System.IO.Path.Combine(root, "нема такого", "Textures", "Dub_kraft_zolotyi.jpg"), here));
            Assert.Equal(olha, ModelLooks.PictureFile(System.IO.Path.Combine(root, "нема такого", "Textures", "МДФ", "Olha.jpg"), here));   // с подпапкой
            Assert.Equal(olha, ModelLooks.PictureFile(System.IO.Path.Combine(root, "нема такого", "Olha.jpg"), here));                      // только по имени
            Assert.Equal(onlyThere, ModelLooks.PictureFile(onlyThere, here));                    // файл по записанному пути есть — он сам
            Assert.Null(ModelLooks.PictureFile(System.IO.Path.Combine(root, "нема такого", "Textures", "Немає.jpg"), here));
            Assert.Null(ModelLooks.PictureFile(System.IO.Path.Combine(root, "нема такого", "Textures", "Dub_kraft_zolotyi.jpg"), ""));
            Assert.Null(ModelLooks.PictureFile("", here));
        }
        finally { System.IO.Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Decor_colour_is_the_average_of_its_picture()
    {
        var pixels = new byte[] { 0, 0, 200, 255, 0, 100, 0, 255 };   // BGRA: красный 200 и зелёный 100
        var image = System.Windows.Media.Imaging.BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
        Assert.Equal(Color.FromRgb(100, 50, 0), ModelDecor.Average(image));
    }
}
