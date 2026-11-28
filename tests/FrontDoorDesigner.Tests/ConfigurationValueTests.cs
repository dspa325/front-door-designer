using FrontDoorDesigner.Model;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Значение размера в неактивной конфигурации детали. Замер на «Пластина.SLDPRT» (25.11.2026, активна «58x100»):
/// у размера без своих значений по конфигурациям SolidWorks отдаёт в системных единицах 0 для любой неактивной конфигурации
/// («D1@Эскиз1» в «58x140»: система 0, в единицах документа 58), а у размера со своими значениями — верно
/// («D2@Базовая кромка1» в «58x140»: 0,14 и 140).</summary>
public class ConfigurationValueTests
{
    // Ловит: ширина пластины 58×140 в окне правки — 0 вместо 58
    [Fact]
    public void Zero_system_value_is_restored_from_the_document_units_value()
    {
        // активная конфигурация: 0,058 м = 58 мм → в неактивной 58 мм = 0,058 м
        Assert.Equal(0.058, ConfigurationValue.Of(system: 0, user: 58, activeSystem: 0.058, activeUser: 58), 9);
        // единицы документа — дюймы: 0,0254 м = 1″ → 2″ = 0,0508 м
        Assert.Equal(0.0508, ConfigurationValue.Of(system: 0, user: 2, activeSystem: 0.0254, activeUser: 1), 9);
    }

    // Ловит: исправление портит размеры, которые SolidWorks отдаёт верно
    [Fact]
    public void Non_zero_system_value_is_taken_as_is() =>
        Assert.Equal(0.14, ConfigurationValue.Of(system: 0.14, user: 140, activeSystem: 0.1, activeUser: 100), 9);

    // Ловит: настоящий ноль (зазор 0) превращается в чужое значение
    [Fact]
    public void True_zero_stays_zero() =>
        Assert.Equal(0, ConfigurationValue.Of(system: 0, user: 0, activeSystem: 0.01, activeUser: 10));

    // Замер 25.11.2026 на «Пластина.SLDPRT», активна «58x32.5» (базовая кромка в ней погашена): для «58x140» SolidWorks отдаёт
    // систему 0 и в единицах документа 100 — значение активной конфигурации, хотя пластина 140 мм. Верное значение — в таблице
    // параметров конфигурации (IConfiguration.GetParameters): «D2@Базова кромка1 = 140.000000».
    private static readonly string?[] Names = ["$DISPLAYSTATE", "D2@Базова кромка1", "$СТАН@Основа 58x32.5"];
    private static readonly string?[] Values = ["<За замовчуванням>_Стан відображення 1", "140.000000", "ПОГАШЕНО"];

    // Ловит: длина пластины 58×140 читается как 100 — значение активной конфигурации детали
    [Fact]
    public void Value_listed_for_the_configuration_wins_over_the_active_one()
    {
        double? listed = ConfigurationValue.Listed(Names, Values, "D2@Базова кромка1");
        Assert.Equal(140, listed);
        Assert.Equal(0.14, ConfigurationValue.InConfiguration(listed, activeSystem: 0.1, activeUser: 100), 9);
    }

    // Ловит: размер без своих значений по конфигурациям (его нет в таблице) читается как 0 или «нет значения» — у него одно
    // значение на все конфигурации, то же, что в активной
    [Fact]
    public void Value_not_listed_is_the_same_as_in_the_active_configuration()
    {
        Assert.Null(ConfigurationValue.Listed(Names, Values, "D1@Ескіз1"));
        Assert.Equal(0.058, ConfigurationValue.InConfiguration(null, activeSystem: 0.058, activeUser: 58), 9);
    }

    // Ловит: нечисловой параметр (состояние отображения, погашение) или пустая таблица принимаются за размер
    [Fact]
    public void Only_a_numeric_value_of_this_very_dimension_counts()
    {
        Assert.Null(ConfigurationValue.Listed(Names, Values, "$DISPLAYSTATE"));
        Assert.Null(ConfigurationValue.Listed(Names, Values, "$СТАН@Основа 58x32.5"));
        Assert.Null(ConfigurationValue.Listed([], [], "D2@Базова кромка1"));
        Assert.Null(ConfigurationValue.Listed(["D2@Базова кромка1"], [], "D2@Базова кромка1"));
        Assert.Equal(12.5, ConfigurationValue.Listed(["d2@базова кромка1"], ["12.5"], "D2@Базова кромка1"));
    }

    // Ловит: при нуле в активной конфигурации пересчитать нечем — нельзя выдавать выдуманное число
    [Fact]
    public void Unknown_scale_gives_no_value()
    {
        Assert.True(double.IsNaN(ConfigurationValue.Of(system: 0, user: 58, activeSystem: 0, activeUser: 0)));
        Assert.True(double.IsNaN(ConfigurationValue.Of(system: double.NaN, user: double.NaN, activeSystem: 0.058, activeUser: 58)));
    }
}
