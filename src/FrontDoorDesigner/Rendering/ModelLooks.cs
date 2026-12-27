using System;
using System.Linq;
using System.Windows.Media;

namespace FrontDoorDesigner.Rendering;

/// <summary>Цвет детали по внешнему виду её состояния отображения в SolidWorks (пользователь, 23.12.2026: «сделать их как в состоянии
/// отображения, а не лепить всё что попало»). Вид — файл из «Внешний вид» и его основной цвет; у видов с картинкой основной цвет
/// белый, поэтому оцинковка задаётся цветом некрашеного металла.</summary>
public static class ModelLooks
{
    /// <param name="fileName">файл внешнего вида (путь или имя, «оцинковка.p2m»)</param>
    /// <param name="colorRef">основной цвет вида — COLORREF SolidWorks: 0x00BBGGRR</param>
    public static Color ColorOf(string? fileName, int colorRef)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(fileName ?? "");
        if (name.Equals("оцинковка", StringComparison.OrdinalIgnoreCase)) return PaintSides.BareMetal;
        return Color.FromRgb((byte)(colorRef & 0xFF), (byte)((colorRef >> 8) & 0xFF), (byte)((colorRef >> 16) & 0xFF));
    }

    /// <summary>Цвет вида задаёт его картинка: основной цвет белый (на него картинка умножается). Оцинковка — своим цветом металла.</summary>
    public static bool IsPictureLook(string? fileName, int colorRef) =>
        (colorRef & 0xFFFFFF) == 0xFFFFFF && !System.IO.Path.GetFileNameWithoutExtension(fileName ?? "").Equals("оцинковка", StringComparison.OrdinalIgnoreCase);

    /// <summary>Цвет детали, у вида которой нет картинки на диске: цвет детали по умолчанию в SolidWorks (так её рисует и он).</summary>
    public static Color NoPictureColor { get; } = Color.FromRgb(202, 209, 238);

    /// <summary>Картинка внешнего вида на этом компьютере. Вид хранит полный путь («D:\[Solidworks]\Textures\…»), а модель одна
    /// на двух компьютерах и лежит на разных дисках (D: и X:): картинки нет по записанному пути — берётся файл с тем же именем
    /// из папки «Textures» открытой модели (сначала с теми же подпапками, потом по имени). Нет и там — null
    /// (27.12.2026: на X: накладки МДФ показывались цветом по умолчанию вместо декора).</summary>
    public static string? PictureFile(string storedPath, string projectRoot)
    {
        if (storedPath.Length == 0) return null;
        if (System.IO.File.Exists(storedPath)) return storedPath;
        if (projectRoot.Length == 0) return null;
        string folder = System.IO.Path.Combine(projectRoot, TexturesFolder);
        if (!System.IO.Directory.Exists(folder)) return null;
        string mark = "\\" + TexturesFolder + "\\";
        int at = storedPath.LastIndexOf(mark, StringComparison.OrdinalIgnoreCase);
        if (at >= 0 && System.IO.Path.Combine(folder, storedPath[(at + mark.Length)..]) is var same && System.IO.File.Exists(same)) return same;
        string name = System.IO.Path.GetFileName(storedPath);
        return name.Length == 0 ? null
            : System.IO.Directory.EnumerateFiles(folder, name, System.IO.SearchOption.AllDirectories).OrderBy(p => p.Length).FirstOrDefault();
    }

    /// <summary>Папка картинок декора в папке модели.</summary>
    public const string TexturesFolder = "Textures";

    /// <summary>Какой вид детали показывает её целиком: вид на единственном теле важнее вида самой детали (как в SolidWorks);
    /// виды граней и элементов целую деталь не красят.</summary>
    public static T? Pick<T>(T? onBody, T? onDocument, int bodies) where T : class => bodies == 1 && onBody is not null ? onBody : onDocument;
}
