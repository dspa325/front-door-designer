using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Файл переменных двери: приложение пишет ширину и высоту, детали модели считают свои длины уравнениями.</summary>
public class DoorVariablesTests
{
    // Ловит: запятая вместо точки (русские настройки Windows) или другой вид строки — SolidWorks переменную не читает
    [Fact]
    public void File_text_is_what_solidworks_reads() =>
        Assert.Equal("\"Ширина\"= 960\r\n\"Висота\"= 2050.5\r\n", new DoorVariables(960, 2050.5).Format());

    [Fact]
    public void Written_file_reads_back() =>
        Assert.Equal(new DoorVariables(1000, 2150), DoorVariables.Parse(new DoorVariables(1000, 2150).Format()));

    // Ловит: файл поправили руками в блокноте (пробелы, другой порядок строк, перевод строки без \r) — приложение его «не узнаёт»
    [Fact]
    public void Hand_edited_file_is_understood() =>
        Assert.Equal(new DoorVariables(900, 2100), DoorVariables.Parse("\"Висота\" = 2100\n\"Ширина\"=900\n"));

    [Theory]
    [InlineData("")]
    [InlineData("\"Ширина\"= 960\r\n")]
    [InlineData("\"Ширина\"= abc\r\n\"Висота\"= 2050\r\n")]
    public void File_without_both_numbers_is_not_ours(string text) => Assert.Null(DoorVariables.Parse(text));

    // Ловит: файл переписывается при каждой синхронизации, хотя числа те же
    [Fact]
    public void Same_numbers_need_no_rewrite()
    {
        Assert.True(new DoorVariables(960, 2050).Same(new DoorVariables(960.0004, 2050)));
        Assert.False(new DoorVariables(960, 2050).Same(new DoorVariables(961, 2050)));
        Assert.False(new DoorVariables(960, 2050).Same(null));
    }

    // Ловит: размер под уравнением принят за обычный и «записан» — SolidWorks отвечает «успешно», значение не меняется
    [Theory]
    [InlineData("\"D2@Основа\" = \"Висота\"", "D2@Основа")]
    [InlineData("\"D43@Основа__\"= \"Висота\" - 43 - 7 + 0.052", "D43@Основа__")]
    [InlineData("\"D1@Відстань5\" = IIF(\"Висота\" < 2020.5, \"Висота\" - 300, 1750)", "D1@Відстань5")]
    [InlineData("\"Ширина\"= 960", "Ширина")]
    public void Equation_names_what_it_drives(string equation, string left) => Assert.Equal(left, DoorVariables.LeftSide(equation));

    [Theory]
    [InlineData("")]
    [InlineData("просто текст")]
    [InlineData("D2@Основа = 5")]
    public void Not_an_equation_drives_nothing(string text) => Assert.Null(DoorVariables.LeftSide(text));

    // Ловит: серия не пишется в файл или не читается обратно — общая лиштва в модели взяла бы чужое правило
    [Fact]
    public void Series_round_trips_and_counts_for_same()
    {
        var v = new DoorVariables(960, 2050, 100);
        Assert.Equal("\"Ширина\"= 960\r\n\"Висота\"= 2050\r\n\"Серія\"= 100\r\n", v.Format());
        Assert.Equal(v, DoorVariables.Parse(v.Format()));
        Assert.False(v.Same(new DoorVariables(960, 2050, 63)));
        Assert.Null(DoorVariables.Parse("\"Ширина\"= 960\r\n\"Висота\"= 2050\r\n")!.SeriesMm);
    }
}
