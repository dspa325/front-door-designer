using System.IO;
using System.Windows.Media.Imaging;

namespace FrontDoorDesigner.Services;

/// <summary>Фото типа двери для карточки: файл «&lt;имя конфигурации&gt;.jpg» (или .jpeg/.png)
/// рядом со сборкой SolidWorks или в её подпапке «Фото». Показывается сразу, без загрузки геометрии.</summary>
public static class TypePhotos
{
    public const string Folder = "Фото";
    private const int MaxWidth = 600;   // карточка ~300 px: крупнее — лишняя память
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png"];

    /// <summary>Путь к фото конфигурации или null (сборка не сохранена, фото нет, имя не годится для файла).</summary>
    public static string? Find(string? assemblyPath, string configuration)
    {
        if (string.IsNullOrEmpty(assemblyPath) || configuration.Trim().Length == 0) return null;
        if (configuration.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        string? dir = Path.GetDirectoryName(assemblyPath);
        if (string.IsNullOrEmpty(dir)) return null;

        foreach (string folder in new[] { dir, Path.Combine(dir, Folder) })
            foreach (string ext in Extensions)
            {
                string path = Path.Combine(folder, configuration + ext);
                if (File.Exists(path)) return path;
            }
        return null;
    }

    /// <summary>Читает фото целиком (файл не остаётся открытым), уменьшает до MaxWidth и замораживает —
    /// можно вызывать из фонового потока.</summary>
    public static BitmapSource Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int width = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(bytes);
        if (width > MaxWidth) image.DecodePixelWidth = MaxWidth;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
