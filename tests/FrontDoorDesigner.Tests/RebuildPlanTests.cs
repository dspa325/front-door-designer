using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Что перестраивать и сохранять после изменения: только изменённые документы и сборки над ними, снизу вверх.</summary>
public class RebuildPlanTests
{
    private const string Top = @"D:\SW\Дизайнер.SLDASM";

    // дерево компонентов верхней сборки: документ, документ-родитель (null — сама верхняя сборка)
    private static readonly RebuildNode[] Tree =
    {
        new(@"D:\SW\2 ПК.SLDASM", null),
        new(@"D:\SW\Рама.SLDASM", @"D:\SW\2 ПК.SLDASM"),
        new(@"D:\SW\Стійка петльова.SLDASM", @"D:\SW\Рама.SLDASM"),
        new(@"D:\SW\Стійка петльова ліва.SLDPRT", @"D:\SW\Стійка петльова.SLDASM"),
        new(@"D:\SW\Блок петлів ліва.SLDASM", @"D:\SW\Стійка петльова.SLDASM"),
        new(@"D:\SW\Петля.SLDASM", @"D:\SW\Блок петлів ліва.SLDASM"),
        new(@"D:\SW\Стійка верхня.SLDASM", @"D:\SW\Рама.SLDASM"),
        new(@"D:\SW\Стійка верхня.SLDPRT", @"D:\SW\Стійка верхня.SLDASM"),
        new(@"D:\SW\Поріг.SLDPRT", @"D:\SW\Рама.SLDASM"),
    };

    // Ловит: перестраивается/сохраняется всё дерево (лишние «изменён» в SolidWorks) или пропущена сборка над деталью
    [Fact]
    public void Changed_part_rebuilds_itself_and_its_assemblies_bottom_up()
    {
        var order = RebuildPlan.Order(Tree, new[] { @"D:\SW\Стійка петльова ліва.SLDPRT" }, Top);

        Assert.Equal(new[]
        {
            @"D:\SW\Стійка петльова ліва.SLDPRT", @"D:\SW\Стійка петльова.SLDASM", @"D:\SW\Рама.SLDASM", @"D:\SW\2 ПК.SLDASM", Top,
        }, order);
    }

    // Ловит: общая сборка перестраивается дважды или раньше вложенной
    [Fact]
    public void Several_changes_share_assemblies_deepest_first()
    {
        var order = RebuildPlan.Order(Tree, new[] { @"D:\SW\Стійка верхня.SLDPRT", @"D:\SW\Блок петлів ліва.SLDASM", @"D:\SW\Поріг.SLDPRT" }, Top);

        Assert.Equal(order.Distinct().Count(), order.Count);
        Assert.Equal(Top, order[^1]);
        Assert.True(order.IndexOf(@"D:\SW\Стійка верхня.SLDPRT") < order.IndexOf(@"D:\SW\Стійка верхня.SLDASM"));
        Assert.True(order.IndexOf(@"D:\SW\Блок петлів ліва.SLDASM") < order.IndexOf(@"D:\SW\Стійка петльова.SLDASM"));
        Assert.True(order.IndexOf(@"D:\SW\Стійка петльова.SLDASM") < order.IndexOf(@"D:\SW\Рама.SLDASM"));
        Assert.True(order.IndexOf(@"D:\SW\Поріг.SLDPRT") < order.IndexOf(@"D:\SW\Рама.SLDASM"));
        Assert.DoesNotContain(@"D:\SW\Петля.SLDASM", order);   // библиотечная петля не тронута
    }

    // Ловит: автосохранение пишет в библиотеки (S100 вне папки проекта, «Фурнітура») или не сохраняет детали проекта
    [Theory]
    [InlineData(@"D:\[Solidworks]\S63\Рама\Стійка-верхня-2-ПК-63-мм.SLDPRT", true)]
    [InlineData(@"D:\[Solidworks]\Дизайнер.SLDASM", true)]
    [InlineData(@"D:\[Solidworks]\Фурнітура\Петля\Петля.SLDASM", false)]
    [InlineData(@"D:\XB\[S100]\Мой диск\S100\Петля.SLDPRT", false)]
    [InlineData(@"D:\[Solidworks]2\Чужое.SLDPRT", false)]
    public void Only_project_documents_are_saved(string path, bool expected)
    {
        Assert.Equal(expected, FrontDoorDesigner.Services.SolidWorksService.IsProjectDocument(path, @"D:\[Solidworks]"));
    }

    // Ловит: правый оригинал изменён (в т. ч. погашенный), а зеркальная левая деталь не перестроена или перестроена
    // раньше оригинала — остаётся старого размера
    [Fact]
    public void Mirrored_part_follows_its_original()
    {
        var tree = Tree.Append(new(@"D:\SW\Стійка петльова права.SLDPRT", @"D:\SW\Стійка петльова.SLDASM")).ToList();
        var mirrors = new Dictionary<string, string> { ["Стійка петльова ліва.SLDPRT"] = "Стійка петльова права.SLDPRT" };

        var order = RebuildPlan.Order(tree, new[] { @"D:\SW\Стійка петльова права.SLDPRT" }, Top, mirrors);

        Assert.Contains(@"D:\SW\Стійка петльова ліва.SLDPRT", order);
        Assert.True(order.IndexOf(@"D:\SW\Стійка петльова права.SLDPRT") < order.IndexOf(@"D:\SW\Стійка петльова ліва.SLDPRT"));
        Assert.True(order.IndexOf(@"D:\SW\Стійка петльова ліва.SLDPRT") < order.IndexOf(@"D:\SW\Стійка петльова.SLDASM"));
    }

    [Fact]
    public void Nothing_changed_nothing_to_rebuild()
    {
        Assert.Empty(RebuildPlan.Order(Tree, Array.Empty<string>(), Top));
    }
}
