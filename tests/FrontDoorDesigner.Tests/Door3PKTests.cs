using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>3 ПК 100 / 120 (пользователь, 29.11.2026: «теперь 3-пк»): в модели только рама; модель нарисована при 960 × 2050 —
/// верх и порог 852 (просвет П-3К по таблице производства W − 108), стойки 2050 во всех конфигурациях.</summary>
public class Door3PKTests
{
    private static IReadOnlyList<FrameDimension> Plan(int profile, int w, int h) =>
        DoorTypes.Plan(DoorTypes.Of($"3 ПК {profile} мм"), new SizeInput(w, h, 0, HingeSide.Right, 3, new Dictionary<string, string>()));

    // Ловит: при размере, под который нарисована модель, приложение пишет не то, что уже стоит
    [Theory]
    [InlineData(100)]
    [InlineData(120)]
    public void At_960_by_2050_the_plan_matches_the_model(int profile)
    {
        string mm = $"3-ПК-{profile}-мм";
        Assert.Equal(new[]
        {
            new FrameDimension($"Стійка-верхня-{mm}.SLDASM", $"Стійка-верхня-{mm}", "Length@Base-Flange", 852, FrameDimension.Shown),
            new FrameDimension($"Стійка-нижня-поріг-{mm}.SLDASM", $"Поріг-{mm}", "Length@Base-Flange", 852, FrameDimension.Shown),
            new FrameDimension($"Стійка-петльова-{mm}.SLDASM", $"Стійка-петльова-права-{mm}", "Length@Base-Flange", 2050, FrameDimension.Shown),
            new FrameDimension($"Стійка-замкова-{mm}.SLDASM", $"Стійка-замкова-права-{mm}", "Length@Base-Flange", 2050, FrameDimension.Shown),
        }, Plan(profile, 960, 2050));
    }

    // Ловит: верх и порог не равны просвету по таблице (W − 108), стойки не равны высоте (у П-3К фактическая высота = из заказа)
    [Theory]
    [InlineData(860, 2100, 752, 2100)]
    [InlineData(1000, 1900, 892, 1900)]
    public void Frame_follows_the_production_table(int w, int h, double rail, double post)
    {
        var plan = Plan(100, w, h);
        Assert.All(plan.Where(d => d.Component.StartsWith("Стійка-верхня") || d.Component.StartsWith("Поріг")), d => Assert.Equal(rail, d.ValueMm));
        Assert.All(plan.Where(d => d.Component.Contains("права")), d => Assert.Equal(post, d.ValueMm));
    }

    // Ловит: при загрузке 3 ПК 100 читались бы детали 2 ПК 100 (план по одной серии профиля) — размер двери взялся бы чужой
    [Fact]
    public void Load_reads_its_own_parts()
    {
        Assert.All(DoorTypes.LoadPlan(DoorTypes.Of("3 ПК 100 мм")), d => Assert.Contains("3-ПК-100-мм", d.Component));
        Assert.Equal(FrameDimensions.ReadPlan(100), DoorTypes.LoadPlan(DoorTypes.Of("2 ПК 100 мм")));
    }
}
