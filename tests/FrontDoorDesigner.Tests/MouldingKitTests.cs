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

    // ----- длины по размеру двери (пользователь, 23.11.2026: «научи» подгонять комплект; формулы сняты с модели двери 100 860 × 2050,
    // рама по задним граням стоек 862 × 2053, проверены по зазорам в модели) -----

    private static readonly DoorTypeName D100 = new(2, 100);

    // Ловит: брус 63 и 3 ПК не по полке рамы (пользователь, 29.12.2026: «По полке рамы») или рама взята по правилу двери 100
    [Theory]
    [InlineData(2, 63, 962, 2050, 2006)]
    [InlineData(3, 100, 962, 2050, 1992)]
    [InlineData(3, 120, 962, 2050, 1992)]
    [InlineData(2, 100, 962, 2053, 1980)]
    public void Brus_follows_the_rear_shelf_of_the_frame(int contours, int profile, double width, double height, double post)
    {
        var type = new DoorTypeName(contours, profile);
        Assert.Equal((width, height), MouldingKit.Frame(type, 960, 2050));
        var plan = MouldingKit.Plan(type, MouldingKit.Frame(type, 960, 2050), true, MouldingBase.Brus);
        Assert.Equal(post, Value(plan, "Стартовий-брус-вертикальний-лівий", "D1@Основа"));
        Assert.Equal(width - 47, Value(plan, "Стартовий-брус-горизонтальний", "D1@Основа"));
    }

    private static double Value(IReadOnlyList<FrameDimension> plan, string component, string dimension) =>
        plan.Single(d => d.Component == component && d.Dimension == dimension).ValueMm;

    // Ловит: при планке пишутся не те детали, не те размеры или не в ту конфигурацию (у добора и наличника своя — «… -> планка»)
    [Fact]
    public void Strip_kit_lengths_at_the_model_door()
    {
        var plan = MouldingKit.Plan(D100, (862, 2053), on: true, MouldingBase.Strip);

        Assert.Equal(new[]
        {
            new FrameDimension("Монтажна-П-подібна-планка.SLDASM", "Монтажна-П-подібна-планка-горизонтальна", "D2@Базова кромка", 824, "20 мм"),
            new FrameDimension("Монтажна-П-подібна-планка.SLDASM", "Монтажна-П-подібна-планка-ліва", "D2@Базова кромка", 2033, "20 мм"),
            new FrameDimension("Монтажна-П-подібна-планка.SLDASM", "Монтажна-П-подібна-планка-права", "D2@Базова кромка", 2033, "20 мм"),
            new FrameDimension("Добір.SLDASM", "Добір-горизонтальний", "D1@Основа", 833.5, "Добір -> Горизонтальний · планка"),
            new FrameDimension("Добір.SLDASM", "Добір-вертикальний-лівий", "D1@Основа", 2034.75, "Добір -> Горизонтальний · планка"),
            new FrameDimension("Добір.SLDASM", "Добір-вертикальний-правий", "D1@Основа", 2034.75, "Добір -> Горизонтальний · планка"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-верхня", "D1@Основа", 994.5, "Телеск. лиштва -> Горизонтальний · планка"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-ліва", "D1@Основа", 2039.25, "Телеск. лиштва -> Горизонтальний · планка"),
            new FrameDimension("Лиштва-телескопічна.SLDASM", "Лиштва-телескопічна-права", "D1@Основа", 2039.25, "Телеск. лиштва -> Горизонтальний · планка"),
        }, plan);
    }

    // Ловит: при брусе пишутся детали планки или конфигурации добора и наличника «под планку»
    [Fact]
    public void Brus_kit_lengths_at_the_model_door()
    {
        var plan = MouldingKit.Plan(D100, (862, 2053), on: true, MouldingBase.Brus);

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
        var at = MouldingKit.Plan(D100, (862, 2053), true, b);
        var wider = MouldingKit.Plan(D100, (962, 2053), true, b);
        var taller = MouldingKit.Plan(D100, (862, 2153), true, b);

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
        Assert.Empty(MouldingKit.Plan(D100, (862, 2053), on: false, MouldingBase.Strip));
        Assert.Empty(MouldingKit.Plan(new(2, 90), MouldingKit.Frame(new(2, 90), 960, 2050), on: true, MouldingBase.Strip));
        Assert.Empty(MouldingKit.Plan(D100, null, on: true, MouldingBase.Brus));
    }

    [Fact]
    public void Kit_is_off_with_the_strip_by_default()
    {
        var config = new DoorConfiguration();
        Assert.False(config.MouldingKit);
        Assert.Equal(MouldingBase.Strip, config.MouldingBase);
    }
}
