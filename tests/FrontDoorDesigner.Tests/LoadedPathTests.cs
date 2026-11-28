using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Документ погашенного компонента ищется по пути, который хранит сборка. После переноса папок проекта (пользователь,
/// 24.11.2026: «поменял структуру папок») у погашенных правых деталей двери 63 остался старый путь «Тип 63 мм\…», которого на диске
/// нет, а сами детали загружены по новому пути (как основа левых зеркал).</summary>
public class LoadedPathTests
{
    private static readonly string[] Loaded =
    {
        @"D:\SW\2-ПК\2-ПК-63-мм\Рама\Стійка-петльова-права-2-ПК-63-мм.SLDPRT",
        @"D:\SW\2-ПК\2-ПК-63-мм\Рама\Поріг-2-ПК-63-мм.SLDPRT",
        @"D:\SW\2-ПК\2-ПК-90-мм\Рама\Стойка.SLDPRT",
        @"G:\S90\Стойка верхняя\Стойка.SLDPRT",
    };

    // Ловит: при левой двери размеры правых оригиналов не пишутся («деталь не загружена») — документ не найден по старому пути
    [Theory]
    [InlineData(@"D:\SW\Тип 63 мм\2-ПК-63-мм\Рама\Стійка-петльова-права-2-ПК-63-мм.SLDPRT", @"D:\SW\2-ПК\2-ПК-63-мм\Рама\Стійка-петльова-права-2-ПК-63-мм.SLDPRT")]
    [InlineData(@"d:\sw\2-пк\2-пк-63-мм\рама\поріг-2-пк-63-мм.sldprt", @"D:\SW\2-ПК\2-ПК-63-мм\Рама\Поріг-2-ПК-63-мм.SLDPRT")]
    public void Document_loaded_from_the_new_folder_is_found(string stored, string expected)
    {
        Assert.Equal(expected, SolidWorksService.LoadedPath(stored, Loaded));
    }

    // Ловит: по одному имени файла берётся чужая деталь (одноимённые «Стойка» в разных папках) или несуществующая
    [Theory]
    [InlineData(@"D:\SW\Тип 90 мм\Стойка.SLDPRT")]
    [InlineData(@"D:\SW\Тип 63 мм\Нет-такой.SLDPRT")]
    [InlineData("")]
    public void Ambiguous_or_unknown_file_is_not_guessed(string stored)
    {
        Assert.Null(SolidWorksService.LoadedPath(stored, Loaded));
    }
}
