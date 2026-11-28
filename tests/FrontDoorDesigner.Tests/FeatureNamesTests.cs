using FrontDoorDesigner.Model;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Имена элементов и эскизов деталей в SolidWorks переведены на украинский (пользователь, 25.11.2026: «Пройдись по дереву
/// solidworks и переименуй на украинский все», «Да, продолжай»). Приложение ищет размеры по этим именам, а сохранённые правки
/// дверей хранят прежние — их надо переводить теми же правилами, что и модель.</summary>
public class FeatureNamesTests
{
    // Ловит: размер из сохранённой правки ищется в модели по прежнему имени — «нет размера» при записи
    [Theory]
    [InlineData("D1@Эскиз1", "D1@Ескіз1")]
    [InlineData("D2@Базовая кромка1", "D2@Базова кромка1")]
    [InlineData("D1@Бобышка-Вытянуть1", "D1@Бобишка-Витягнути1")]
    [InlineData("D1@Вырез-Вытянуть1", "D1@Виріз-Витягнути1")]
    [InlineData("D7@Кромка глубины", "D7@Кромка глибини")]
    [InlineData("D7@Концевая полка", "D7@Кінцева полиця")]
    [InlineData("D2@Эскиз ступеньки", "D2@Ескіз сходинки")]
    [InlineData("Front@Стенка", "Front@Стінка")]
    [InlineData("Back@Профиль основы", "Back@Профіль основи")]
    [InlineData("D38@Основание__", "D38@Основа__")]
    [InlineData("D7@Листовой металл2", "D7@Листовий метал2")]
    [InlineData("D7@Подъём", "D7@Підйом")]
    public void Old_dimension_names_are_translated_like_the_model(string old, string now) =>
        Assert.Equal(now, FeatureNames.Dimension(old));

    // Ловит: перевод портит уже украинские имена и имена, которых правила не касаются (повторный перевод при каждой загрузке)
    [Theory]
    [InlineData("D1@Ескіз1")]
    [InlineData("D2@Основа")]
    [InlineData("D1@Основа 58x32.5")]
    [InlineData("D1@Петлі__")]
    [InlineData("D1@Sketch1")]
    [InlineData("D7@Кінцева полиця")]
    [InlineData("D1@Відстань5")]
    [InlineData("D43@Основа__")]
    public void Current_names_stay_as_they_are(string name)
    {
        Assert.Equal(name, FeatureNames.Dimension(name));
        Assert.Equal(FeatureNames.Dimension(name), FeatureNames.Dimension(FeatureNames.Dimension(name)));
    }

    // Ловит: переводится не имя элемента, а имя самого размера до «@» («Эскиз@…» — имя размера, заданное пользователем)
    [Fact]
    public void Only_the_feature_after_the_at_sign_is_translated()
    {
        Assert.Equal("Эскиз@Ескіз2", FeatureNames.Dimension("Эскиз@Эскиз2"));
        Assert.Equal("Вырез", FeatureNames.Dimension("Вырез"));
        Assert.Equal("Виріз", FeatureNames.Feature("Вырез"));
    }

    // Ловит: правка, сохранённая до перевода имён (палец петли Ø12 по «D1@Эскиз1»), уходит в модель по прежнему имени
    [Fact]
    public void Edits_saved_before_the_translation_reach_the_model_under_the_new_names()
    {
        var c = new FrameConstruction
        {
            PartEdits =
            [
                new PartDimension("Палець.SLDPRT", "D1@Эскиз1", 12),
                new PartDimension("Петля.SLDPRT", "D1@Бобышка-Вытянуть1", 70),
                new PartDimension("Пластина-58x100.SLDPRT", "D2@Базовая кромка1", 110),   // и старый файл пластины, и прежнее имя
            ],
        };
        var w = ConstructionPlan.For(63, c, "x");
        Assert.Contains(new PartDimension("Палець.SLDPRT", "D1@Ескіз1", 12), w.Dimensions);
        Assert.Contains(new PartDimension("Петля.SLDPRT", "D1@Бобишка-Витягнути1", 70), w.Dimensions);
        Assert.Contains(new PartDimension("Пластина.SLDPRT", "D2@Базова кромка1", 110, "58x100"), w.Dimensions);
        Assert.DoesNotContain(w.Dimensions, d => d.Dimension.Contains("Эскиз") || d.Dimension.Contains("Бобышка") || d.Dimension.Contains("Базовая"));
    }
}
