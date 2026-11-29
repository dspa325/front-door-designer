using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Договор с моделью: список имён SolidWorks, которые ждёт код, собирается из тех же планов, что идут в запись.</summary>
public class ModelContractTests
{
    private static readonly IReadOnlyList<ContractItem> Items = ModelContract.Collect();

    private static bool Has(ContractKind kind, string assembly, string component, string name) =>
        Items.Any(i => i.Kind == kind && i.Assembly == assembly && i.Component == component && i.Name == name);

    // Ловит: сверка не видит главного — длины верхней стойки, которую приложение пишет при каждой смене ширины
    [Fact]
    public void Door_size_dimensions_are_in_the_contract() =>
        Assert.True(Has(ContractKind.Dimension, "Стійка-верхня-2-ПК-63-мм.SLDASM", "Стійка-верхня-2-ПК-63-мм", "D2@Основа"));

    // Ловит: в таблицу типов добавили строку (или размер), а в сверку она не попала
    [Fact]
    public void Every_dimension_of_every_door_type_is_in_the_contract()
    {
        foreach (var type in DoorTypes.All)
            foreach (var size in type.Sizes)
                Assert.True(Has(ContractKind.Dimension, size.Assembly, size.Component, size.Dimension), $"{type.Configuration}: {size.Component} · {size.Dimension}");
    }

    // Ловит: собрана только одна сторона — детали и сопряжения другой стороны не сверяются
    [Fact]
    public void Both_hinge_sides_are_covered()
    {
        Assert.True(Has(ContractKind.Component, "Стійка-петльова-2-ПК-63-мм.SLDASM", "Стійка-петльова-ліва-2-ПК-63-мм", ""));
        Assert.True(Has(ContractKind.Component, "Стійка-петльова-2-ПК-63-мм.SLDASM", "Стійка-петльова-права-2-ПК-63-мм", ""));
        Assert.True(Has(ContractKind.Mate, "2-ПК-63-мм.SLDASM", "", "Збіг1"));
        Assert.True(Has(ContractKind.Mate, "2-ПК-63-мм.SLDASM", "", "Ліва · Збіг1"));
    }

    // Ловит: проверен только один порог — конфигурации двух других не сверяются
    [Theory]
    [InlineData(43)]
    [InlineData(33)]
    [InlineData(23)]
    public void Every_sill_height_configuration_is_covered(int height) =>
        Assert.True(Has(ContractKind.Configuration, "Стійка-нижня-поріг-2-ПК-63-мм.SLDASM", "Поріг-2-ПК-63-мм", ProfileFlanges.SillConfiguration(height)));

    // Ловит: зеркальную деталь переименовали в модели — приложение перестаёт перестраивать её вслед за оригиналом, а сверка молчит
    [Fact]
    public void Mirror_part_files_are_in_the_contract()
    {
        foreach (var (mirror, original) in FrameSide.Mirrors)
        {
            Assert.True(Has(ContractKind.PartFile, "", mirror, ""), mirror);
            Assert.True(Has(ContractKind.PartFile, "", original, ""), original);
            Assert.True(Has(ContractKind.MirrorLink, "", mirror, original), mirror);   // и привязка конфигураций зеркала
        }
    }

    // Ловит: серия 100 выпала из сверки (в коде она идёт отдельными ветками)
    [Fact]
    public void Series_100_is_covered() =>
        Assert.True(Has(ContractKind.Component, "Стійка-петльова-2-ПК-100-мм.SLDASM", "Стійка-петльова-ліва-2-ПК-100-мм", ""));

    // Ловит: служебная пометка «конфигурация, которую показывает сборка» ушла в отчёт как имя конфигурации
    [Fact]
    public void Shown_marker_is_not_a_configuration_name() =>
        Assert.DoesNotContain(Items, i => i.Configuration == FrameDimension.Shown);

    // Ловит: одно и то же имя проверяется десятки раз (по разу на каждый вариант двери)
    [Fact]
    public void Each_name_is_listed_once() =>
        Assert.Equal(Items.Count, Items.Select(i => i.Key).Distinct().Count());

    // Ловит: в отчёте нет причины или плана, который ждёт это имя, — непонятно, что чинить и зачем
    [Fact]
    public void Report_names_what_is_missing_and_who_expects_it()
    {
        var item = new ContractItem(ContractKind.Dimension, "Рама.SLDASM", "Стійка", "D2@Основа", "поріг [33 мм]", "2 ПК 63 мм: размеры двери");
        var report = new ContractReport(10, [new ContractMiss(item, "размера нет")], [], ["два файла «Закривашка.SLDPRT»"], 2, TimeSpan.FromSeconds(3.21));

        string text = ModelContract.Describe(report);

        Assert.Contains("проверено 10, нет в модели 1, не удалось проверить 0", text);
        Assert.Contains("Рама.SLDASM · Стійка · D2@Основа [поріг [33 мм]] — размера нет (ждёт: 2 ПК 63 мм: размеры двери)", text);
        Assert.Contains("два файла «Закривашка.SLDPRT»", text);
    }
}
