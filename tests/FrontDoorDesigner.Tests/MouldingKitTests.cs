using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Погонажний-комплект (МДФ → «Погонажний комплект», пользователь 23.11.2026): в верхней сборке — «Погонажний-комплект-1»
/// с конфигурациями «Монтажна П-обр. планка» и «Стартовий брус»; переключатель включает или гасит весь комплект, карточки выбирают основу.</summary>
public class MouldingKitTests
{
    private const string Top = "Дизайнер.SLDASM";

    // Ловит: переключатель гасит не тот компонент или ищет его не в верхней сборке
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Switch_shows_or_hides_the_whole_kit_in_the_top_assembly(bool on) =>
        Assert.Equal(new ComponentSwitch(Top, "Погонажний-комплект", on), MouldingKit.Switch(on));

    // Ловит: имя компонента разошлось с экземпляром в модели
    [Fact]
    public void Kit_name_matches_the_model_instance() =>
        Assert.True(ComponentSwitch.IsInstanceOf("Погонажний-комплект-1", MouldingKit.Component));

    // Ловит: основа уходит в SolidWorks не той конфигурацией комплекта (имена — как в модели, с «Монтажна» по-украински)
    [Theory]
    [InlineData(MouldingBase.Strip, "Монтажна П-подібна планка")]
    [InlineData(MouldingBase.Brus, "Стартовий брус")]
    public void Base_is_the_kit_configuration(MouldingBase b, string configuration)
    {
        Assert.Equal(new ComponentConfiguration(Top, "Погонажний-комплект", configuration), MouldingKit.Configuration(b));
        Assert.Equal(b, MouldingKit.BaseOf(configuration));
    }

    // Ловит: при загрузке чужая конфигурация принята за основу
    [Theory]
    [InlineData("За замовчуванням")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_configurations_are_not_a_base(string? configuration) =>
        Assert.Null(MouldingKit.BaseOf(configuration));

    // Ловит: выключенному комплекту пишется конфигурация (SolidWorks не меняет конфигурацию погашенного компонента)
    [Fact]
    public void Off_kit_gets_no_configuration()
    {
        Assert.Empty(MouldingKit.Configurations(on: false, MouldingBase.Brus));
        Assert.Equal(new[] { MouldingKit.Configuration(MouldingBase.Brus) }, MouldingKit.Configurations(on: true, MouldingBase.Brus));
    }

    // Ловит: картинка карточки берётся не с той детали (вертикальная левая — как стойка)
    [Fact]
    public void Card_pictures_are_the_left_vertical_parts()
    {
        Assert.Equal(("Монтажна-П-подібна-планка.SLDASM", "Монтажна-П-подібна-планка-ліва"), MouldingKit.PicturePart(MouldingBase.Strip));
        Assert.Equal(("Стартовий-брус.SLDASM", "Стартовий-брус-вертикальний-лівий"), MouldingKit.PicturePart(MouldingBase.Brus));
    }

    // Ловит: запись в SolidWorks не идёт, когда комплект включили / выключили или сменили основу; или идёт без изменений
    [Theory]
    [InlineData(true, MouldingBase.Strip, true, MouldingBase.Strip, false)]
    [InlineData(true, MouldingBase.Strip, false, MouldingBase.Strip, true)]
    [InlineData(false, MouldingBase.Strip, true, MouldingBase.Strip, true)]
    [InlineData(true, MouldingBase.Strip, true, MouldingBase.Brus, true)]
    [InlineData(false, MouldingBase.Strip, false, MouldingBase.Brus, false)]   // выключен — основа запомнится, пишется при включении
    public void Kit_differs_from_the_model(bool shownOn, MouldingBase shownBase, bool on, MouldingBase b, bool differs) =>
        Assert.Equal(differs, MouldingKit.Differs((shownOn, shownBase), on, b));

    // Ловит: комплекта нет в сборке (тип без него) — приложение всё равно пытается писать
    [Fact]
    public void Missing_kit_never_differs() =>
        Assert.False(MouldingKit.Differs(null, true, MouldingBase.Brus));

    // ----- длины по размеру двери (пользователь, 23.11.2026: «научи» подгонять комплект; формулы сняты с модели двери 100 860 × 2050,
    // рама по задним граням стоек 862 × 2053, проверены по зазорам в модели) -----

    private static double Value(IReadOnlyList<FrameDimension> plan, string component, string dimension) =>
        plan.Single(d => d.Component == component && d.Dimension == dimension).ValueMm;

    // Ловит: при планке пишутся не те детали, не те размеры или не в ту конфигурацию (у добора и наличника своя — «… -> планка»)
    [Fact]
    public void Strip_kit_lengths_at_the_model_door()
    {
        var plan = MouldingKit.Plan(100, (862, 2053), on: true, MouldingBase.Strip);

        Assert.Equal(new[]
        {
            new FrameDimension("Монтажна-П-подібна-планка.SLDASM", "Монтажна-П-подібна-планка-горизонтальна", "D2@Базова кромка", 828, "20 мм"),
            new FrameDimension("Монтажна-П-подібна-планка.SLDASM", "Монтажна-П-подібна-планка-ліва", "D2@Базова кромка", 2035, "20 мм"),
            new FrameDimension("Монтажна-П-подібна-планка.SLDASM", "Монтажна-П-подібна-планка-права", "D2@Базова кромка", 2035, "20 мм"),
            new FrameDimension("Добір.SLDASM", "Добір-горизонтальний", "D1@Основа", 835.5, "Добір -> планка"),
            new FrameDimension("Добір.SLDASM", "Добір-вертикальний-лівий", "D1@Основа", 2036.75, "Добір -> планка"),
            new FrameDimension("Добір.SLDASM", "Добір-вертикальний-правий", "D1@Основа", 2036.75, "Добір -> планка"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-верхня", "D1@Основа", 996.5, "Телеск. лиштва -> планка"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-ліва", "D1@Основа", 2040.25, "Телеск. лиштва -> планка"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-права", "D1@Основа", 2040.25, "Телеск. лиштва -> планка"),
        }, plan);
    }

    // Ловит: при брусе пишутся детали планки или конфигурации добора и наличника «под планку»
    [Fact]
    public void Brus_kit_lengths_at_the_model_door()
    {
        var plan = MouldingKit.Plan(100, (862, 2053), on: true, MouldingBase.Brus);

        Assert.Equal(new[]
        {
            new FrameDimension("Стартовий-брус.SLDASM", "Стартовий-брус-горизонтальний", "D1@Основа", 815, "Горизонтальний"),
            new FrameDimension("Стартовий-брус.SLDASM", "Стартовий-брус-вертикальний-лівий", "D1@Основа", 1980, "Горизонтальний"),
            new FrameDimension("Стартовий-брус.SLDASM", "Стартовий-брус-вертикальний-правий", "D1@Основа", 1980, "Горизонтальний"),
            new FrameDimension("Добір.SLDASM", "Добір-горизонтальний", "D1@Основа", 824.5, "Добір -> Горизонтальний"),
            new FrameDimension("Добір.SLDASM", "Добір-вертикальний-лівий", "D1@Основа", 2030.25, "Добір -> Горизонтальний"),
            new FrameDimension("Добір.SLDASM", "Добір-вертикальний-правий", "D1@Основа", 2030.25, "Добір -> Горизонтальний"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-верхня", "D1@Основа", 985.5, "Телеск. лиштва -> Горизонтальний"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-ліва", "D1@Основа", 2034.75, "Телеск. лиштва -> Горизонтальний"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-права", "D1@Основа", 2034.75, "Телеск. лиштва -> Горизонтальний"),
        }, plan);
    }

    // Ловит: комплект не идёт за шириной (горизонтальные) или высотой (вертикальные), или идёт не на столько же
    [Theory]
    [InlineData(MouldingBase.Strip, "Монтажна-П-подібна-планка-горизонтальна", "Монтажна-П-подібна-планка-ліва")]
    [InlineData(MouldingBase.Brus, "Стартовий-брус-горизонтальний", "Стартовий-брус-вертикальний-лівий")]
    public void Kit_follows_the_door_size(MouldingBase b, string horizontal, string vertical)
    {
        var at = MouldingKit.Plan(100, (862, 2053), true, b);
        var wider = MouldingKit.Plan(100, (962, 2053), true, b);
        var taller = MouldingKit.Plan(100, (862, 2153), true, b);

        foreach (var (component, dim) in new[] { (horizontal, b == MouldingBase.Strip ? "D2@Базова кромка" : "D1@Основа"), ("Добір-горизонтальний", "D1@Основа"), ("Лиштва-телескопічна-верхня", "D1@Основа") })
        {
            Assert.Equal(Value(at, component, dim) + 100, Value(wider, component, dim), 3);
            Assert.Equal(Value(at, component, dim), Value(taller, component, dim), 3);
        }
        foreach (var (component, dim) in new[] { (vertical, b == MouldingBase.Strip ? "D2@Базова кромка" : "D1@Основа"), ("Добір-вертикальний-лівий", "D1@Основа"), ("Лиштва-телескопічна-ліва", "D1@Основа") })
        {
            Assert.Equal(Value(at, component, dim) + 100, Value(taller, component, dim), 3);
            Assert.Equal(Value(at, component, dim), Value(wider, component, dim), 3);
        }
    }

    // Ловит: пишется выключенному комплекту, в тип без формул (63) или без прочитанной рамы
    [Fact]
    public void No_lengths_without_an_enabled_kit_on_a_known_frame()
    {
        Assert.Empty(MouldingKit.Plan(100, (862, 2053), on: false, MouldingBase.Strip));
        Assert.Empty(MouldingKit.Plan(63, (862, 2053), on: true, MouldingBase.Strip));
        Assert.Empty(MouldingKit.Plan(100, null, on: true, MouldingBase.Brus));
    }

    [Fact]
    public void Kit_is_off_with_the_strip_by_default()
    {
        var config = new DoorConfiguration();
        Assert.False(config.MouldingKit);
        Assert.Equal(MouldingBase.Strip, config.MouldingBase);
    }
}
