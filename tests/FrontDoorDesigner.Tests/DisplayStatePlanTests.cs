using System.Linq;
using FrontDoorDesigner.Model;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Цвет в SolidWorks — состояниями отображения (пользователь, 25.11.2026: «цель — изменять состояние отображения»;
/// «У каждой сборки свои»): у «Рама», «Полотно» и порога есть состояния с именами красок («RAL 7016», «Оцинковка»,
/// «Нержавейка»). Приложение читает их при загрузке типа.</summary>
public class DisplayStatePlanTests
{
    // Ловит: имя состояния не читается как краска («RAL 7024» → 7024), нержавейка порога не узнаётся, оцинковка считается цветом
    [Theory]
    [InlineData("RAL 7024", "7024")]
    [InlineData("ral 9016", "9016")]
    [InlineData("Нержавійка", ConstructionReading.Stainless)]
    [InlineData("Оцинковка", null)]
    [InlineData("Стан відображення-5", null)]
    [InlineData("Застосунок", null)]
    public void State_name_reads_back_as_a_look(string state, string? look) =>
        Assert.Equal(look, ConstructionReading.LookOf(state));

    // Ловит: порог «без краски» (состояние «Оцинковка») читается по старому виду детали как нержавейка; чужое состояние
    // («Состояние отображения-2») принимается за ответ, и прежнее чтение по видам не срабатывает
    [Theory]
    [InlineData("Нержавійка", true)]
    [InlineData("RAL 8017", false)]
    [InlineData("Оцинковка", false)]
    [InlineData("Стан відображення-2", null)]
    [InlineData("", null)]
    public void Sill_state_tells_whether_the_sill_is_stainless(string state, bool? stainless) =>
        Assert.Equal(stainless, ConstructionReading.SillStainlessOf(state));
}
