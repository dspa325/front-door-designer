using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>План записи «Тип 5» в SolidWorks: толщина листа (металл + краска) во все стойки и в выбранный порог,
/// конфигурация порога, внешние виды рамы, порога (или нержавейки) и полотна.</summary>
public class ConstructionPlanTests
{
    [Fact]
    public void Plan_OtherProfile_IsEmpty() => Assert.Same(ConstructionWrite.Empty, ConstructionPlan.For(100, new(), @"D:\p\Внешний вид"));

    // Ловит: толщина пишется в зеркальные левые стойки (у них нет базовой кромки — они повторяют правые оригиналы)
    // или пропущен правый оригинал погашенной стороны
    [Fact]
    public void Plan_WritesRightOriginalPostsAndTop()
    {
        var w = ConstructionPlan.For(63, new FrameConstruction { PostMetalMm = 1.5, PostPaintMm = 0.3 }, @"D:\p\Внешний вид");
        var posts = w.Sheets.Where(s => s.Part.StartsWith("Стійка")).ToList();
        Assert.Equal(new[] { "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", "Стійка-замкова-права-2-ПК-63-мм.SLDPRT", "Стійка-верхня-2-ПК-63-мм.SLDPRT" }, posts.Select(s => s.Part));
        Assert.All(posts, s => Assert.Equal(1.5, s.ThicknessMm, 3));   // в SolidWorks — металл
    }

    // Ловит: глубина стойки растёт с толщиной (61,1 + 2t) — длина кромки должна уменьшаться (проверено на копиях: 63,1 при 1…2 мм)
    [Fact]
    public void Plan_CompensatesPostDepthAndTopWidth()
    {
        var dims = ConstructionPlan.For(63, new FrameConstruction { PostMetalMm = 1.25, PostPaintMm = 0.25 }, "x").Dimensions;
        foreach (var side in new[] { "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", "Стійка-замкова-права-2-ПК-63-мм.SLDPRT" })
            Assert.Equal(48.4, dims.Single(d => d.Part == side && d.Dimension == "D7@Кромка глибини").ValueMm, 3);   // металл 1,25: 50,9 − 2·1,25
        Assert.Equal(48.4, dims.Single(d => d.Dimension == "D7@Кромка глибини" && d.Part == "Стійка-верхня-2-ПК-63-мм.SLDPRT").ValueMm, 3);
        Assert.Equal(48.25, dims.Single(d => d.Dimension == "D1@Ескіз стінки").ValueMm, 3);   // ширина 78: 49 − (1,25 − 1) − сдвиг под зазор 0,5 (краска стоек и полотна)
        // + ширина и стенка всех стоек (ступенька под зазор); у порога — полка и подъём выбранного; глубина порогов — только
        // прочитанная или правленная (размеры неактивной конфигурации не читаются)
        Assert.Equal(13, dims.Count);   // + глубина полотна 55: две задние полки (D36, D20)
        Assert.Equal(new[] { "D7@Підйом", "D7@Полиця порога" }, dims.Where(d => d.Part == "Поріг-2-ПК-63-мм.SLDPRT").Select(d => d.Dimension).OrderBy(d => d));
    }

    // Ловит: в SolidWorks уходит толщина не того окна (толщина у детали порога одна на все конфигурации)
    [Theory]
    [InlineData(43, 1.0)]   // в SolidWorks — металл
    [InlineData(33, 1.2)]
    [InlineData(23, 1.5)]
    public void Plan_WritesSelectedSillThickness_ToSillAndCover(int height, double sheet)
    {
        var c = new FrameConstruction { SillHeight = height }.WithSill(43, new(1.0, 0.25)).WithSill(33, new(1.2, 0.4)).WithSill(23, new(1.5, 0));
        var sheets = ConstructionPlan.For(63, c, "x").Sheets;
        Assert.Equal(sheet, sheets.Single(s => s.Part == "Поріг-2-ПК-63-мм.SLDPRT").ThicknessMm, 3);
        Assert.Equal(sheet, sheets.Single(s => s.Part == "Закривашка.SLDPRT").ThicknessMm, 3);
    }

    [Theory]
    [InlineData(43, "поріг [43 мм]")]
    [InlineData(23, "поріг [23 мм]")]
    public void Plan_SwitchesSillConfiguration(int h, string config) =>
        // вместе с порогом — сборка полотна: её конфигурации называются как у детали полотна, «поріг [NN мм]» (пользователь,
        // 26.11.2026: «конфигурация в сборке должна быть как у детали»); Ловит: порог сменили, а полотно осталось под прежний
        // порог — конфигурация самой детали в её подсборке, во всех конфигурациях подсборки (у той — виды профиля); Ловит:
        // переключается конфигурация подсборки порога, которой в модели нет, — порог остаётся прежним (сверка, 28.11.2026)
        Assert.Equal(new[]
            {
                new ComponentConfiguration("Стійка-нижня-поріг-2-ПК-63-мм.SLDASM", "Поріг-2-ПК-63-мм", config) { EveryParentConfiguration = true },
                new ComponentConfiguration("2-ПК-63-мм.SLDASM", "Полотно-2-ПК-63-мм", config),
            },
            ConstructionPlan.For(63, new FrameConstruction { SillHeight = h }, "x").Configurations);

    // Ловит: нержавеющему порогу добавлена краска стоек или назначен цвет рамы
    [Fact]
    public void Plan_StainlessSill_IgnoresPaint_UsesStainlessAppearance()
    {
        var w = ConstructionPlan.For(63, new FrameConstruction { SillMaterial = SillMaterial.Stainless, PostPaintMm = 0.4 }, @"D:\p\В");
        Assert.Equal(1.0, w.Sheets.Single(s => s.Part == "Поріг-2-ПК-63-мм.SLDPRT").ThicknessMm, 3);
        // цвет — состояниями отображения: у порога своё («Нержавейка»), у рамы — её краска
        Assert.Contains(w.States, s => s.Component == "Стійка-нижня-поріг-2-ПК-63-мм" && s.State == ConstructionPlan.StainlessState);
        Assert.Contains(w.States, s => s.Component == "Рама-2-ПК-63-мм" && s.State == "RAL 7016");
        Assert.All(w.Sheets.Where(s => s.Part.StartsWith("Стійка")), s => Assert.Equal(1.0, s.ThicknessMm, 3));   // металл
    }

    // Ловит: цвет петель пишется в библиотечные детали, на палец, подшипник, платик или в погашенный блок другой стороны.
    // Красятся «Петля» в узлах «папа» (на полотне) и «Петля-права-мама» в узлах «мама» (на раме) — в проектных блоках
    [Fact]
    public void Plan_HingeColorOnVisibleBlockInstances_Right()
    {
        var hinges = ConstructionPlan.For(63, new FrameConstruction { HingeColor = "9005", FemaleHingeColor = "9005" }, "x", HingeSide.Right).Components
            .Where(a => a.Component.StartsWith("Блок-петлів") && a.Component.Split('/')[^1].StartsWith("Петля")).ToList();
        Assert.Equal(new[]
        {
            ("Дизайнер.SLDASM", "Блок-петлів-права-папа-1/Петля-папа-1/Петля-1"), ("Дизайнер.SLDASM", "Блок-петлів-права-папа-1/Петля-папа-2/Петля-1"),
            ("Дизайнер.SLDASM", "Блок-петлів-права-папа-1/Петля-папа-3/Петля-1"),
            ("Дизайнер.SLDASM", "Блок-петлів-права-мама-1/Петля-мама-1/Петля-права-мама-1"), ("Дизайнер.SLDASM", "Блок-петлів-права-мама-1/Петля-мама-2/Петля-права-мама-1"),
            ("Дизайнер.SLDASM", "Блок-петлів-права-мама-1/Петля-мама-3/Петля-права-мама-1"),
        }, hinges.Select(a => (a.Assembly, a.Component)));
        Assert.All(hinges, a => Assert.Equal(@"x\RAL 9005.p2m", a.AppearanceFile));
    }

    // Ловит: платик не в цвет полотна, подшипник не золотой (в SolidWorks — как в библиотеке)
    [Theory]
    [InlineData(HingeSide.Right, "Блок-петлів-права-мама.SLDASM", "Петля-мама-{0}/Платик-1", "Блок-петлів-права-папа.SLDASM", "Петля-папа-{0}/Підшипник-1")]
    [InlineData(HingeSide.Left, "Блок-петлів-ліва-мама.SLDASM", "Петля-мама-ліва-{0}/Платик-лівий-1", "Блок-петлів-ліва-папа.SLDASM", "Петля-папа-ліва-{0}/Підшипник-лівий-1")]
    public void Plan_PlatesInLeafColour_BearingsGold(HingeSide side, string mama, string plate, string papa, string bearing)
    {
        var parts = ConstructionPlan.For(63, new FrameConstruction { LeafColor = "8017" }, "x", side).Components;
        const string Top = "Дизайнер.SLDASM";
        Assert.Equal(new[] { 1, 2, 3 }.Select(i => new ComponentAppearance(Top, $"{mama[..^7]}-1/{string.Format(plate, i)}", @"x\RAL 8017.p2m")),
                     parts.Where(a => a.Component.Contains("Платик")));
        Assert.Equal(new[] { 1, 2, 3 }.Select(i => new ComponentAppearance(Top, $"{papa[..^7]}-1/{string.Format(bearing, i)}", @"x\Золото.p2m")),
                     parts.Where(a => a.Component.Contains("Підшипник")));
    }

    // Ловит: в SolidWorks («Состояние отображения» верхней сборки) не видно, какие цвета полотна и петель выбраны
    [Theory]
    [InlineData("9005", "7016", "Полотно RAL 9005 · Петлі RAL 7016")]
    [InlineData("8017", "9005", "Полотно RAL 8017 · Петлі RAL 9005")]
    public void Plan_DisplayStateShowsLeafAndHingeColours(string leaf, string hinge, string expected) =>
        Assert.Equal(expected, ConstructionPlan.For(63, new FrameConstruction { LeafColor = leaf, HingeColor = hinge, FemaleHingeColor = hinge }, "x").DisplayState);

    [Fact]
    public void Plan_OtherProfile_HasNoDisplayState() => Assert.Equal("", ConstructionPlan.For(100, new(), "x").DisplayState);

    // слева — зеркальные детали петель в зеркальных узлах
    [Fact]
    public void Plan_HingeColor_Left()
    {
        var hinges = ConstructionPlan.For(63, new FrameConstruction(), "x", HingeSide.Left).Components.Where(a => a.Component.StartsWith("Блок-петлів") && a.Component.Split('/')[^1].StartsWith("Петля")).ToList();
        Assert.Equal(new[]
        {
            ("Дизайнер.SLDASM", "Блок-петлів-ліва-папа-1/Петля-папа-ліва-1/Петля-ліва-1"), ("Дизайнер.SLDASM", "Блок-петлів-ліва-папа-1/Петля-папа-ліва-2/Петля-ліва-1"),
            ("Дизайнер.SLDASM", "Блок-петлів-ліва-папа-1/Петля-папа-ліва-3/Петля-ліва-1"),
            ("Дизайнер.SLDASM", "Блок-петлів-ліва-мама-1/Петля-мама-ліва-1/Петля-ліва-мама-1"), ("Дизайнер.SLDASM", "Блок-петлів-ліва-мама-1/Петля-мама-ліва-2/Петля-ліва-мама-1"),
            ("Дизайнер.SLDASM", "Блок-петлів-ліва-мама-1/Петля-мама-ліва-3/Петля-ліва-мама-1"),
        }, hinges.Select(a => (a.Assembly, a.Component)));
    }
}
