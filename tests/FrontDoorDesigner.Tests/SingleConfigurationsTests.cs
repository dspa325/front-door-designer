using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>После смены порога приложение делает активной в файле детали ту конфигурацию, которую показывает сборка, — но только у
/// деталей, показанных в одной конфигурации.</summary>
public class SingleConfigurationsTests
{
    private const string Sill = @"X:\M\Поріг.SLDPRT", Plate = @"X:\M\Пластина.SLDPRT";

    [Fact]
    public void Part_shown_in_one_configuration_gets_it() =>
        Assert.Equal("поріг [33 мм]", SolidWorksService.SingleConfigurations([(Sill, "поріг [33 мм]")])[Sill]);

    // Ловит: «Пластина» стоит в сборке в трёх конфигурациях — активная переключается по кругу, и деталь сохраняется при каждой записи
    [Fact]
    public void Part_shown_in_several_configurations_is_left_alone()
    {
        var single = SolidWorksService.SingleConfigurations([(Plate, "58x100"), (Plate, "58x32.5"), (Plate, "58x140"), (Sill, "поріг [33 мм]")]);

        Assert.False(single.ContainsKey(Plate));
        Assert.True(single.ContainsKey(Sill));
    }

    // Ловит: несколько экземпляров в одной и той же конфигурации приняты за «разные» — деталь перестаёт подстраиваться
    [Fact]
    public void Several_instances_in_the_same_configuration_still_count_as_one() =>
        Assert.Equal("58x100", SolidWorksService.SingleConfigurations([(Plate, "58x100"), (Plate.ToUpperInvariant(), "58x100")])[Plate]);

    [Fact]
    public void Component_without_a_configuration_is_ignored() =>
        Assert.Empty(SolidWorksService.SingleConfigurations([(Sill, "")]));
}
