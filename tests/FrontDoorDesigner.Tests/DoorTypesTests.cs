using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Одна таблица типов и один расчёт ширины и высоты (пользователь, 24.11.2026: «Все типы должны уметь изменять ширину и высоту.
/// По сути все типы одинаковы … у стоек, порогов, полотен и накладок есть свои конфигурации … левая-правая дверь»).</summary>
public class DoorTypesTests
{
    private static readonly IReadOnlyDictionary<string, string> Configs100 = new Dictionary<string, string>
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

    private static SizeInput In(int w, int h, int sill = 43, HingeSide side = HingeSide.Right, int hinges = 3) => new(w, h, sill, side, hinges, Configs100);

    // Ловит: тип ищется по одной серии профиля — «3 ПК 100 мм» получил бы план двери «2 ПК 100 мм» и писал бы в чужие детали
    [Theory]
    [InlineData("2 ПК 63 мм", "2-ПК-63-мм")]
    [InlineData("2 ПК 100 мм", "2-ПК-100-мм")]
    [InlineData("2 ПК 90 мм", "2-ПК-90-мм")]
    [InlineData("3 ПК 100 мм", "3-ПК-100-мм")]
    [InlineData("3 ПК 120 мм", "3-ПК-120-мм")]
    public void Type_is_found_by_its_whole_name(string configuration, string door)
    {
        Assert.Equal(door, DoorTypes.Of(configuration)!.Door);
        Assert.Equal(configuration, DoorTypes.Of(configuration)!.Configuration);
    }

    // Ловит: тип без описания (в модели ещё нет деталей) получает чужой план
    [Theory]
    [InlineData("2 ПК 75 мм")]
    [InlineData("За замовчуванням")]
    [InlineData(null)]
    public void Undescribed_type_writes_nothing(string? configuration)
    {
        Assert.Null(DoorTypes.Of(configuration));
        Assert.Empty(DoorTypes.Plan(DoorTypes.Of(configuration), In(860, 2050)));
        Assert.Null(DoorTypes.OrderSize(DoorTypes.Of(configuration), Array.Empty<FrameDimension>()));
    }

    // Ловит: тип описан не так, как остальные — без какой-то детали рамы или (у 2 ПК) без полотна («по сути все типы одинаковы»);
    // у 3 ПК в модели только рама
    [Fact]
    public void Every_type_has_the_same_frame_and_leaf_roles()
    {
        Assert.NotEmpty(DoorTypes.All);
        foreach (var type in DoorTypes.All)
        {
            foreach (var role in new[] { PartRole.Top, PartRole.Sill, PartRole.HingePost, PartRole.LockPost })
                Assert.Contains(type.Sizes, s => s.Role == role);
            if (type.Name.Contours == 2) Assert.Contains(type.Sizes, s => s.Role == PartRole.Leaf);
        }
    }

    // Ловит: размер, прочитанный при загрузке типа, не тот, что приложение пишет — дверь «съехала» бы на первой синхронизации
    [Theory]
    [InlineData("2 ПК 63 мм", 860, 2050)]
    [InlineData("2 ПК 63 мм", 1010, 2100)]
    [InlineData("2 ПК 63 мм", 680, 1900)]
    [InlineData("2 ПК 100 мм", 860, 2050)]
    [InlineData("2 ПК 100 мм", 1050, 2100)]
    [InlineData("2 ПК 100 мм", 740, 1900)]
    [InlineData("3 ПК 100 мм", 960, 2050)]
    [InlineData("3 ПК 120 мм", 1050, 2150)]
    [InlineData("2 ПК 90 мм", 960, 2050)]
    [InlineData("2 ПК 90 мм", 760, 1900)]
    public void Order_size_read_back_is_the_one_written(string configuration, int w, int h)
    {
        var type = DoorTypes.Of(configuration)!;
        var written = DoorTypes.Plan(type, In(w, h));

        Assert.Equal((w, h), DoorTypes.OrderSize(type, written));
        // для чтения размера хватает длин верхней стойки и замковой — они есть в плане чтения типа
        Assert.Equal((w, h), DoorTypes.OrderSize(type, DoorTypes.ReadPlan(type).Select(r => written.First(d => d.Component == r.Component && d.Dimension == r.Dimension))));
    }

    // Ловит: размер детали пишется не в показанную конфигурацию (пользователь, 24.11.2026: при одном размере двери у каждой конфигурации
    // детали своя длина) — во все конфигурации или в прочитанную при загрузке и уже устаревшую (после смены порога)
    [Theory]
    [InlineData("2 ПК 63 мм")]
    [InlineData("2 ПК 100 мм")]
    [InlineData("3 ПК 100 мм")]
    public void Every_part_size_goes_to_the_shown_configuration(string configuration)
    {
        var plan = DoorTypes.Plan(DoorTypes.Of(configuration), In(860, 2050));

        Assert.All(plan.Where(d => d.Component.Length > 0), d => Assert.Equal(FrameDimension.Shown, d.Configuration));
        // размер самой сборки (расстояние в блоке петель) — не размер детали
        Assert.All(plan.Where(d => d.Component.Length == 0), d => Assert.Null(d.Configuration));
        // конфигурации при загрузке не прочитаны — план тот же: конфигурацию определяет служба в момент записи
        Assert.Equal(plan.Count, DoorTypes.Plan(DoorTypes.Of(configuration), In(860, 2050) with { Configs = new Dictionary<string, string>() }).Count);
    }

    // Ловит: общий расчёт разошёлся с планами 63 и 100, проверенными на модели (их тесты — FrameDimensionsTests, Door100Tests)
    [Fact]
    public void Old_plans_come_from_the_table()
    {
        Assert.Equal(FrameDimensions.Plan(63, 960, 2100, 33, HingeSide.Left, 2), DoorTypes.Plan(DoorTypes.Of("2 ПК 63 мм"), In(960, 2100, 33, HingeSide.Left, 2)));
        Assert.Equal(Door100.Plan(100, 960, 2100, Configs100), DoorTypes.Plan(DoorTypes.Of("2 ПК 100 мм"), In(960, 2100)));
    }

    // Ловит: поля ширины и высоты не по таблице производства (63 — расширены заказчиком 27.10.2026; 100 — 740…1115 × 1900…2200)
    [Theory]
    [InlineData("2 ПК 63 мм", 680, 1200, 1900, 2300)]
    [InlineData("2 ПК 100 мм", 740, 1115, 1900, 2200)]
    [InlineData("3 ПК 100 мм", 740, 1115, 1900, 2200)]   // как у 2 ПК 100 (пользователь, 29.11.2026)
    [InlineData("3 ПК 120 мм", 740, 1115, 1900, 2200)]
    [InlineData("2 ПК 90 мм", 740, 1115, 1900, 2200)]    // как у 2 ПК 100 (пользователь, 29.11.2026)
    public void Limits_are_from_the_production_table(string configuration, int minW, int maxW, int minH, int maxH)
    {
        Assert.Equal((minW, maxW, minH, maxH), DoorTypes.Of(configuration)!.Limits);
    }

    // Ловит: детали, чьи конфигурации читаются при загрузке, — не те, в которые пишутся размеры
    [Fact]
    public void Parts_are_the_sized_parts()
    {
        var p100 = DoorTypes.Of("2 ПК 100 мм")!;
        Assert.Equal(Door100.Parts, p100.Parts);
        Assert.Equal(DoorTypes.Sizes(p100, In(860, 2050)).Select(d => (d.Assembly, d.Component)).Distinct(), p100.Parts);
    }
}
