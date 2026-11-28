using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Фото типа для карточки: «&lt;имя конфигурации&gt;.jpg» рядом со сборкой или в её подпапке «Фото».</summary>
public sealed class TypePhotosTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fdd-photos-").FullName;
    private string Assembly => Path.Combine(_dir, "Дизайнер.SLDASM");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Jpg(string relative, int width = 40, int height = 60)
    {
        string path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pixels = new byte[width * height * 4];
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    // Ловит: фото рядом со сборкой не находится — карточка остаётся со схемой
    [Fact]
    public void Finds_photo_next_to_assembly()
    {
        string photo = Jpg("2 ПК 63 мм.jpg");

        Assert.Equal(photo, TypePhotos.Find(Assembly, "2 ПК 63 мм"));
    }

    // Ловит: подпапка «Фото» не просматривается
    [Fact]
    public void Finds_photo_in_photo_subfolder()
    {
        string photo = Jpg(Path.Combine("Фото", "3 ПК 120 мм.jpg"));

        Assert.Equal(photo, TypePhotos.Find(Assembly, "3 ПК 120 мм"));
    }

    // Ловит: фото другого типа подставляется чужой карточке
    [Fact]
    public void Photo_of_other_type_is_not_used()
    {
        Jpg("2 ПК 90 мм.jpg");

        Assert.Null(TypePhotos.Find(Assembly, "2 ПК 63 мм"));
    }

    // Ловит: несохранённая сборка (нет пути) или имя с недопустимыми для файла символами роняет загрузку типов
    [Theory]
    [InlineData(null, "2 ПК 63 мм")]
    [InlineData("", "2 ПК 63 мм")]
    [InlineData("C:\\x.SLDASM", "")]
    public void No_path_or_bad_name_gives_null(string? assembly, string configuration)
    {
        Assert.Null(TypePhotos.Find(assembly, configuration));
    }

    // Ловит: имя с недопустимыми символами («2/3 ПК») бросает исключение вместо «фото нет»
    [Fact]
    public void Invalid_file_name_gives_null()
    {
        Assert.Null(TypePhotos.Find(Assembly, "2 ПК 63 мм <тест>|"));
    }

    // Ловит: картинка не заморожена (нельзя отдать из фонового потока в UI) или файл остаётся заблокированным
    [Fact]
    public void Load_gives_frozen_image_and_releases_file()
    {
        string photo = Jpg("2 ПК 63 мм.jpg", 40, 60);

        var image = TypePhotos.Load(photo);

        Assert.True(image.IsFrozen);
        Assert.Equal(40, image.PixelWidth);
        File.Delete(photo);   // не бросает — файл не держится открытым
    }
}
