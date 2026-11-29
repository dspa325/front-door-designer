using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>2 ПК 90 «ва» (пользователь, 29.11.2026: «теперь 90»). Замеры с модели: при ширине 960 просвет между стойками 840
/// (W − 120 по таблице), верх 896, полотно 889,5 × 1980 (при 2050); стойки по таблице = высота − 1.</summary>
public class Door90Tests
{
    private static double V(int w, int h, string component, string dimension) =>
        DoorTypes.Plan(DoorTypes.Of("2 ПК 90 мм"), new SizeInput(w, h, 59, HingeSide.Right, 3, new Dictionary<string, string>()))
            .Single(d => d.Component == component && d.Dimension == dimension).ValueMm;

    // Ловит: при 960 приложение пишет в ширину не то, что стоит в модели (верх, порог, полотно)
    [Theory]
    [InlineData("Стійка-верхня-2-ПК-90-мм", "D2@Базова кромка1", 896)]
    [InlineData("Поріг-2-ПК-90-мм", "D2@Базова кромка1", 840)]   // = просвет: иначе сопряжения торцов со стойками не решаются
    [InlineData("Полотно-праве-2-ПК-90-мм", "D38@Основа__", 889.5)]
    [InlineData("Полотно-праве-2-ПК-90-мм", "D43@Основа__", 1980)]
    public void At_960_by_2050_widths_and_leaf_match_the_model(string component, string dimension, double mm) =>
        Assert.Equal(mm, V(960, 2050, component, dimension));

    // Ловит: стойки не по таблице производства (S90: фактическая высота на 1 меньше заказанной)
    [Theory]
    [InlineData(2050, 2049)]
    [InlineData(2300, 2299)]
    public void Posts_are_the_height_minus_one(int h, double post)
    {
        Assert.Equal(post, V(960, h, "Стійка-петльова-права-2-ПК-90-мм", "D2@Базова кромка"));
        Assert.Equal(post, V(960, h, "Стійка-замкова-права-2-ПК-90-мм", "D2@Базова кромка1"));
    }

    // Ловит: при загрузке 90 размер не читается (у серии 90 нет прежнего плана чтения) — поля брали бы размер с геометрии
    [Fact]
    public void Load_reads_its_own_parts()
    {
        var plan = DoorTypes.LoadPlan(DoorTypes.Of("2 ПК 90 мм"));
        Assert.NotEmpty(plan);
        Assert.All(plan, d => Assert.Contains("2-ПК-90-мм", d.Component));
    }
}
