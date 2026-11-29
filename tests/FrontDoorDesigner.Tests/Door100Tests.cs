using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Дверь 100 перестраивается из приложения по монтажному размеру (пользователь, 23.11.2026: «накладки и наличник тоже …
/// и погонажный комплект и полотно»). Эталон — модель при 860 × 2050: рама по задним граням стоек 862 × 2053, верх и порог 722,
/// закривашка 500, стойки 2053, полотно 769,5 × 1975,052 (порог 57), накладка наружная 770 × 1975, внутренняя 735 × 1940 (по таблице).</summary>
public class Door100Tests
{
    private static readonly IReadOnlyDictionary<string, string> Configs = new Dictionary<string, string>
    {
        ["Стійка-верхня-2-ПК-100-мм"] = "S100 -> В. О. type 5",
        ["Поріг-2-ПК-100-мм"] = "Гнутий [57 мм]",
        ["Закривашка"] = "2-ПК-100-мм",
        ["Стійка-петльова-права-2-ПК-100-мм"] = "S100 -> В. О. type 5",
        ["Стійка-замкова-права-2-ПК-100-мм"] = "S100 -> В. О. type 5",
        ["Полотно-праве-2-ПК-100-мм"] = "поріг 57 мм",
        ["573.1-Зовнішня"] = "За замовчуванням",
        ["573.1-Внутрішня"] = "Default",
    };

    private static double V(IReadOnlyList<FrameDimension> plan, string component, string dimension) =>
        plan.Single(d => d.Component == component && d.Dimension == dimension).ValueMm;

    // Ловит: фактическая рама считается не так, как монтажный размер читается из модели (S100FromFrame) — туда и обратно не сходится
    [Theory]
    [InlineData(860, 2050, 862, 2053)]
    [InlineData(960, 2050, 962, 2053)]
    [InlineData(1050, 2100, 1050, 2098)]
    [InlineData(740, 1900, 742, 1898)]
    public void Frame_is_the_inverse_of_reading_the_order_size(int w, int h, double fw, double fh)
    {
        Assert.Equal((fw, fh), Door100.Frame(w, h));
        Assert.Equal((w, h), MountingSize.S100FromFrame(fw, fh));
    }

    // Ловит: при размере модели приложение пишет что-то не то, что уже стоит (дверь «съехала» бы на первой синхронизации)
    [Fact]
    public void At_the_model_size_the_plan_matches_the_model()
    {
        var plan = Door100.Plan(100, 860, 2050, Configs);

        Assert.Equal(new[]
        {
            new FrameDimension("Стійка-верхня-2-ПК-100-мм.SLDASM", "Стійка-верхня-2-ПК-100-мм", "D2@Базова кромка", 722, FrameDimension.Shown),
            new FrameDimension("Стійка-нижня-поріг-2-ПК-100-мм.SLDASM", "Поріг-2-ПК-100-мм", "length @Ескіз1", 722, FrameDimension.Shown),
            new FrameDimension("Стійка-нижня-поріг-2-ПК-100-мм.SLDASM", "Закривашка", "D2@Основа", 500, FrameDimension.Shown),
            new FrameDimension("Стійка-петльова-2-ПК-100-мм.SLDASM", "Стійка-петльова-права-2-ПК-100-мм", "D2@Базова кромка", 2053, FrameDimension.Shown),
            new FrameDimension("Стійка-замкова-2-ПК-100-мм.SLDASM", "Стійка-замкова-права-2-ПК-100-мм", "D2@Базова кромка", 2053, FrameDimension.Shown),
            new FrameDimension("Полотно-2-ПК-100-мм.SLDASM", "Полотно-праве-2-ПК-100-мм", "D38@Основа__", 769.5, FrameDimension.Shown),
            new FrameDimension("Полотно-2-ПК-100-мм.SLDASM", "Полотно-праве-2-ПК-100-мм", "D43@Основа__", 1975.052, FrameDimension.Shown),
            new FrameDimension("Накладки.SLDASM", "573.1-Зовнішня", "D1@Sketch 1", 1975, FrameDimension.Shown),
            new FrameDimension("Накладки.SLDASM", "573.1-Зовнішня", "D2@Sketch 1", 770, FrameDimension.Shown),
            new FrameDimension("Накладки.SLDASM", "573.1-Внутрішня", "D1@Sketch1", 735, FrameDimension.Shown),
            new FrameDimension("Накладки.SLDASM", "573.1-Внутрішня", "D2@Sketch1", 1940, FrameDimension.Shown),
        }, plan);
    }

    // Ловит: накладки и полотно не по таблице производства (наружная W − 90 × H − 80, внутренняя W − 125 × H − 115; 2050 — 1975 / 1940)
    [Theory]
    [InlineData(960, 2050, 870, 1975, 835, 1940)]
    [InlineData(860, 2100, 770, 2020, 735, 1985)]
    [InlineData(1000, 1900, 910, 1820, 875, 1785)]
    public void Overlays_follow_the_production_table(int w, int h, double outerW, double outerH, double innerW, double innerH)
    {
        var plan = Door100.Plan(100, w, h, Configs);

        Assert.Equal(outerW, V(plan, "573.1-Зовнішня", "D2@Sketch 1"));
        Assert.Equal(outerH, V(plan, "573.1-Зовнішня", "D1@Sketch 1"));
        Assert.Equal(innerW, V(plan, "573.1-Внутрішня", "D1@Sketch1"));
        Assert.Equal(innerH, V(plan, "573.1-Внутрішня", "D2@Sketch1"));
        Assert.Equal(outerW - 0.5, V(plan, "Полотно-праве-2-ПК-100-мм", "D38@Основа__"));          // полотно — по наружной накладке
        Assert.Equal(outerH + 0.052, V(plan, "Полотно-праве-2-ПК-100-мм", "D43@Основа__"), 3);      // порог 57
    }

    // Ловит: полотно при пороге 20 / 36 не на 20 мм выше, чем при 57 (пользователь, 19.11.2026: 1975 / 1995 / 1995 при 2050)
    [Theory]
    [InlineData("поріг 57 мм", 1975.052)]
    [InlineData("поріг 36 мм", 1995.052)]
    [InlineData("поріг 20 мм", 1995.052)]
    public void Leaf_height_depends_on_the_sill(string leafConfig, double d43)
    {
        var configs = new Dictionary<string, string>(Configs) { ["Полотно-праве-2-ПК-100-мм"] = leafConfig };
        var leaf = Door100.Plan(100, 860, 2050, configs).Single(d => d.Dimension == "D43@Основа__");

        Assert.Equal(d43, leaf.ValueMm, 3);
        Assert.Equal(FrameDimension.Shown, leaf.Configuration);
    }

    // Ловит: рама не идёт за шириной (верх, порог, закривашка — на столько же) или высотой (стойки)
    [Fact]
    public void Frame_parts_follow_the_door()
    {
        var at = Door100.Plan(100, 860, 2050, Configs);
        var wider = Door100.Plan(100, 960, 2050, Configs);
        var taller = Door100.Plan(100, 860, 2150, Configs);

        foreach (var (c, d) in new[] { ("Стійка-верхня-2-ПК-100-мм", "D2@Базова кромка"), ("Поріг-2-ПК-100-мм", "length @Ескіз1"), ("Закривашка", "D2@Основа") })
            Assert.Equal(V(at, c, d) + 100, V(wider, c, d));
        foreach (var c in new[] { "Стійка-петльова-права-2-ПК-100-мм", "Стійка-замкова-права-2-ПК-100-мм" })
        {
            Assert.Equal(2053, V(at, c, "D2@Базова кромка"));       // 2050 → 2053 (выделено в таблице)
            Assert.Equal(2148, V(taller, c, "D2@Базова кромка"));   // остальные — монтажная − 2
        }
    }

    // Ловит: у конфигураций верха и порога одно правило на всех — при двери 930 × 2050 (рама 932) модель стоит так (29.11.2026)
    [Theory]
    [InlineData("катаний [тип 5]", 792)]
    [InlineData("катаний [В. О. тип 5]", 792)]
    [InlineData("катаний [В. О. тип 1]", 762)]
    [InlineData("гнутий [тип 5]", 722)]
    [InlineData("гнутий [В. О. тип 5]", 792)]
    [InlineData("гнутий [В. О. тип 1]", 732)]
    public void Top_post_length_depends_on_its_configuration(string config, double at930)
    {
        var configs = new Dictionary<string, string>(Configs) { ["Стійка-верхня-2-ПК-100-мм"] = config };
        Assert.Equal(at930, V(Door100.Plan(100, 930, 2050, configs), "Стійка-верхня-2-ПК-100-мм", "D2@Базова кромка"));
    }

    [Theory]
    [InlineData("гнутий [57 мм]", 792)]
    [InlineData("гнутий [36 мм]", 742)]
    [InlineData("гнутий [20 мм]", 722)]
    [InlineData("гнутий [20 мм з нахилом 15°]", 722)]
    [InlineData("катаний [57 мм]", 792)]
    [InlineData("катаний [36 мм]", 792)]
    [InlineData("катаний [20 мм]", 742)]
    [InlineData("катаний [20 мм з нахилом 15°]", 722)]
    public void Sill_length_depends_on_its_configuration(string config, double at930)
    {
        var configs = new Dictionary<string, string>(Configs) { ["Поріг-2-ПК-100-мм"] = config };
        Assert.Equal(at930, V(Door100.Plan(100, 930, 2050, configs), "Поріг-2-ПК-100-мм", "length @Ескіз1"));
    }

    // Ловит: при двери 930 × 2050 (как стоит модель) остальные детали не совпадают с моделью
    [Fact]
    public void At_930_the_plan_matches_the_model()
    {
        var plan = Door100.Plan(100, 930, 2050, Configs);
        Assert.Equal(570, V(plan, "Закривашка", "D2@Основа"));
        Assert.Equal(2053, V(plan, "Стійка-петльова-права-2-ПК-100-мм", "D2@Базова кромка"));
        Assert.Equal(839.5, V(plan, "Полотно-праве-2-ПК-100-мм", "D38@Основа__"));
        Assert.Equal(840, V(plan, "573.1-Зовнішня", "D2@Sketch 1"));
        Assert.Equal(805, V(plan, "573.1-Внутрішня", "D1@Sketch1"));
    }

    // Ловит: план двери 100 пишется не в двери 100
    [Fact]
    public void Other_series_are_skipped()
    {
        Assert.Empty(Door100.Plan(63, 860, 2050, Configs));
        Assert.Empty(Door100.Plan(null, 860, 2050, Configs));
    }

    // Ловит: погонажный комплект считается не от той же рамы, что пишется в модель
    [Fact]
    public void Moulding_kit_uses_the_written_frame()
    {
        var kit = MouldingKit.Plan(100, Door100.Frame(960, 2050), true, MouldingBase.Strip);
        Assert.Equal(962 - 34, kit.Single(d => d.Component == "Монтажна-П-подібна-планка-горизонтальна").ValueMm);
    }

    // Ловит: наличник двери 100 не по размерам, подтверждённым пользователем при 960 × 2050 (17.11.2026)
    [Fact]
    public void Architrave_100_matches_the_confirmed_lengths()
    {
        var plan = Architrave.Plan(100, 960, 2050);
        double Len(string part, string style) => plan.Single(d => d.Component == part && d.Dimension == "D1@Основа" && d.Configuration == style).ValueMm;

        Assert.Equal(2000, Len("Лиштва-суцільна-права", "Горизонтально"));
        Assert.Equal(1035, Len("Лиштва-верхня", "Горизонтально"));
        Assert.Equal(2079, Len("Лиштва-суцільна-права", "Сіті"));
        Assert.Equal(877, Len("Лиштва-верхня", "Сіті"));
        Assert.Equal(2079, Len("Лиштва-суцільна-права", "Під 45"));
        Assert.Equal(877, Len("Лиштва-верхня", "Під 45"));
    }
}
