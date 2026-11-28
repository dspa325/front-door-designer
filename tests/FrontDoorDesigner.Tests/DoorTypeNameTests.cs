using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Схема профиля для карточки типа строится по названию конфигурации («2 ПК 63 мм»).</summary>
public class DoorTypeNameTests
{
    // Ловит: неверно прочитаны число контуров уплотнения и глубина профиля — схема врёт
    [Theory]
    [InlineData("2 ПК 63 мм", 2, 63)]
    [InlineData("3 ПК 120 мм", 3, 120)]
    [InlineData("2 пк 100мм", 2, 100)]
    public void Name_gives_contours_and_profile(string name, int contours, int profile)
    {
        var info = DoorTypeName.Parse(name)!;

        Assert.Equal(contours, info.Contours);
        Assert.Equal(profile, info.ProfileMm);
    }

    // Ловит: произвольное имя конфигурации («По умолчанию») ломает карточку вместо простой иконки
    [Theory]
    [InlineData("За замовчуванням")]
    [InlineData("")]
    public void Unrecognised_name_gives_null(string name)
    {
        Assert.Null(DoorTypeName.Parse(name));
    }
    // Ловит: стрелки главного экрана показывают типы, которых в SolidWorks ещё нет (конфигурация есть, двери в ней нет)
    [Fact]
    public void Only_types_with_their_door_in_assembly_are_shown()
    {
        string[] configs = { "2 ПК 63 мм", "2 ПК 90 мм", "2 ПК 100 мм", "3 ПК 120 мм", "3 ПК 100 мм" };
        string[] components = { "2-ПК-63-мм-1", "2-ПК-100-мм-1", "Лиштва-1", "Комплект-ручок-SAP-527-1" };

        Assert.Equal(new[] { "2 ПК 63 мм", "2 ПК 100 мм" }, DoorTypeName.BuiltTypes(configs, components));
    }

    // Ловит: «3 ПК 100 мм» показан из-за двери «2-ПК-100-мм» — число контуров тоже должно совпасть
    [Fact]
    public void Contours_must_match_too()
    {
        Assert.Equal(new[] { "2 ПК 100 мм" }, DoorTypeName.BuiltTypes(new[] { "2 ПК 100 мм", "3 ПК 100 мм" }, new[] { "2-ПК-100-мм-1" }));
    }

    // Ловит: в SolidWorks включена конфигурация без двери («3 ПК 120 мм») — её нет в списке, и приложение при запуске
    // переключает SolidWorks на другую; активная показывается всегда, на своём месте в порядке конфигураций
    [Fact]
    public void Active_configuration_is_shown_even_without_door()
    {
        string[] configs = { "2 ПК 63 мм", "2 ПК 90 мм", "2 ПК 100 мм", "3 ПК 120 мм" };
        string[] components = { "2-ПК-63-мм-1", "2-ПК-100-мм-1" };

        Assert.Equal(new[] { "2 ПК 63 мм", "2 ПК 100 мм", "3 ПК 120 мм" }, DoorTypeName.ShownTypes(configs, components, "3 ПК 120 мм"));
        Assert.Equal(new[] { "2 ПК 63 мм", "2 ПК 100 мм" }, DoorTypeName.ShownTypes(configs, components, "2 ПК 100 мм"));
        Assert.Equal(new[] { "2 ПК 63 мм", "2 ПК 100 мм" }, DoorTypeName.ShownTypes(configs, components, ""));
    }

    // Ловит: сборка без компонентов дверей (другой проект) — пустой список, приложению нечего показать; тогда — все конфигурации
    [Fact]
    public void Without_door_components_all_configurations_stay()
    {
        string[] configs = { "За замовчуванням", "Вариант 2" };

        Assert.Equal(configs, DoorTypeName.BuiltTypes(configs, new[] { "Деталь-1" }));
    }
}
