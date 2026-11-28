using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Монтажный размер из заказа ↔ размер рамы по ушкам в модели (таблица производства, серия S63).</summary>
public class MountingSizeTests
{
    // Ловит: в поля попадает размер рамы (862), а не монтажный из заказа (860) — и наоборот при растяжке
    [Theory]
    [InlineData(760, 1900, 762, 1900)]
    [InlineData(860, 2050, 862, 2050)]
    [InlineData(1000, 2200, 1002, 2200)]
    public void S63_order_size_gives_frame_size(double width, double height, double frameWidth, double frameHeight)
    {
        Assert.Equal((frameWidth, frameHeight), MountingSize.ToFrame(63, width, height));
        Assert.Equal((width, height), MountingSize.FromFrame(63, frameWidth, frameHeight));
    }

    // Ловит: поля ограничены старым каталогом (860–1360) вместо таблицы серии; без таблицы — каталог
    [Fact]
    public void S63_limits_from_table()
    {
        Assert.Equal((680, 1200, 1900, 2300), MountingSize.Limits(63, ConstructionType.Single));
        Assert.Equal((DoorLayout.MinWidth(ConstructionType.Single), DoorLayout.MaxWidth(ConstructionType.Single),
                      DoorLayout.MinHeight(ConstructionType.Single), DoorLayout.MaxHeight(ConstructionType.Single)),
                     MountingSize.Limits(null, ConstructionType.Single));
    }

    // Ловит: для серии без таблицы размеры молча искажаются чужим припуском
    [Fact]
    public void Unknown_series_keeps_sizes()
    {
        Assert.False(MountingSize.IsKnown(90));
        Assert.Equal((900.0, 2100.0), MountingSize.ToFrame(90, 900, 2100));
        Assert.Equal((900.0, 2100.0), MountingSize.FromFrame(null, 900, 2100));
    }

    // Ловит: серия не определяется по имени типа или документа; «поріг 43 мм» в конфигурации рамы принят за профиль
    [Theory]
    [InlineData("2 ПК 63 мм", "Дизайнер", 63)]
    [InlineData("12.11+10.01[поіг 43 мм]", "Рама 63 мм", 63)]
    [InlineData("3 ПК 120 мм", "Рама 63 мм", 120)]
    public void Series_from_type_or_document(string configuration, string document, int profile)
    {
        Assert.Equal(profile, MountingSize.ProfileOf(configuration, document));
    }

    [Fact]
    public void Series_unknown_without_profile_in_names()
    {
        Assert.Null(MountingSize.ProfileOf("За замовчуванням", "Дизайнер"));
    }
}
