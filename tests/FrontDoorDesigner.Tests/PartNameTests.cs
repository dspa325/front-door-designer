using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Детали и сборки в SolidWorks переименовываются (пробелы → дефисы: «Стійка верхня 63 мм» → «Стійка-верхня-63-мм»),
/// приложение не должно от этого сбиваться (пользователь: «мне не нравится, что приложение сбивается»).</summary>
public class PartNameTests
{
    // Ловит: после переименования «пробелы → дефисы» деталь не находится — размер двери читается по геометрии (974 вместо 960)
    [Theory]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-верхня-63-мм-1/Стійка-верхня-63-мм-2", "Стійка верхня 63 мм")]
    [InlineData("Рама-2-ПК-63-мм-1/Стійка верхня 63 мм-1", "Стійка-верхня-63-мм")]
    [InlineData("Стійка-нижня-поріг-63-мм-1/Поріг-63-мм-2", "Поріг 63 мм")]
    [InlineData("Пластина-58x100-5", "Пластина 58x100")]
    [InlineData("Пластина-58x100-5", "Пластина 58x100-5")]
    public void Instance_found_whatever_the_separators(string component, string baseName)
    {
        Assert.True(ComponentSwitch.IsInstanceOf(component, baseName));
    }

    // Ловит: ослабленное сравнение путает разные детали
    [Theory]
    [InlineData("Стійка-верхня-63-мм-2", "Стійка-верхня")]
    [InlineData("Поріг-63-мм-2", "Поріг-2-ПК-100-мм")]
    [InlineData("Пластина-58x100-5", "Пластина-58x100-4")]
    [InlineData("Стійка-верхня-63-мм-2", "Стійка-верхня-63-мм-1")]
    public void Different_parts_stay_different(string component, string baseName)
    {
        Assert.False(ComponentSwitch.IsInstanceOf(component, baseName));
    }

    // Ловит: файл детали ищется по старому имени («Поріг 63 мм.SLDPRT») и не находится после переименования
    [Theory]
    [InlineData("Стійка-верхня-63-мм.SLDPRT", "Стійка верхня 63 мм.SLDPRT", true)]
    [InlineData("Поріг-63-мм.SLDPRT", "поріг 63 мм.sldprt", true)]
    [InlineData("Закривашка_63_мм.SLDPRT", "Закривашка-63-мм.SLDPRT", true)]
    [InlineData("Поріг-63-мм.SLDPRT", "Поріг-2-ПК-100-мм.SLDPRT", false)]
    [InlineData("Поріг-63-мм.SLDPRT", "Поріг-63-мм.SLDASM", false)]
    public void Same_file_ignores_separators_and_case(string a, string b, bool same)
    {
        Assert.Equal(same, PartName.Same(a, b));
        Assert.Equal(same, PartName.Comparer.Equals(a, b));
        if (same) Assert.Equal(PartName.Comparer.GetHashCode(a), PartName.Comparer.GetHashCode(b));
    }
}
