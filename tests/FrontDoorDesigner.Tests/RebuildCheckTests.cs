using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Ошибки перестройки после записи: с ними документы не сохраняются, а в журнале названы файл и элемент.</summary>
public class RebuildCheckTests
{
    // Ловит: предупреждение («висячий размер») блокирует сохранение наравне с ошибкой
    [Fact]
    public void Warnings_do_not_count_as_errors()
    {
        var errors = RebuildCheck.Errors("Полотно.SLDPRT",
            new[] { "Отв 7,5__", "Ескіз8", "Отв 4,0__" }, new[] { 12, 31, 12 }, new[] { false, true, false });

        Assert.Equal(new[]
        {
            new RebuildProblem("Полотно.SLDPRT", "Отв 7,5__", 12),
            new RebuildProblem("Полотно.SLDPRT", "Отв 4,0__", 12),
        }, errors);
    }

    // Ловит: SolidWorks вернул список элементов без кодов или признаков — ошибка пропущена и модель сохранена
    [Fact]
    public void Entry_without_code_or_warning_flag_is_an_error()
    {
        var errors = RebuildCheck.Errors("Рама.SLDASM", new[] { "Збіг1", "Збіг2" }, new[] { 47 }, Array.Empty<bool>());

        Assert.Equal(new[] { new RebuildProblem("Рама.SLDASM", "Збіг1", 47), new RebuildProblem("Рама.SLDASM", "Збіг2", 0) }, errors);
    }

    [Fact]
    public void Clean_document_has_no_errors() =>
        Assert.Empty(RebuildCheck.Errors("Поріг.SLDPRT", Array.Empty<string>(), Array.Empty<int>(), Array.Empty<bool>()));

    // Ловит: в журнале нет имени файла или элемента — непонятно, что чинить
    [Fact]
    public void Description_names_document_and_feature()
    {
        var text = RebuildCheck.Describe(new[]
        {
            new RebuildProblem("Полотно.SLDPRT", "Отв 7,5__", 12),
            new RebuildProblem("Полотно.SLDPRT", "Отв 4,0__", 12),
            new RebuildProblem("Рама.SLDASM", "Збіг1", 47),
        });

        Assert.Equal("Полотно.SLDPRT: «Отв 7,5__» (код 12), «Отв 4,0__» (код 12); Рама.SLDASM: «Збіг1» (код 47)", text);
    }

    // Ловит: сотня ошибок сопряжений превращает строку журнала в простыню
    [Fact]
    public void Long_description_is_cut_with_a_count_of_the_rest()
    {
        var problems = Enumerable.Range(1, 9).Select(i => new RebuildProblem("Рама.SLDASM", $"Збіг{i}", 47)).ToList();

        var text = RebuildCheck.Describe(problems, limit: 2);

        Assert.Equal("Рама.SLDASM: «Збіг1» (код 47), «Збіг2» (код 47); ещё 7", text);
    }

    // Ловит: один и тот же элемент назван дважды (документ проверен и как изменённый, и как сохраняемый)
    [Fact]
    public void Same_problem_is_listed_once()
    {
        var one = new RebuildProblem("Рама.SLDASM", "Збіг1", 47);

        Assert.Equal("Рама.SLDASM: «Збіг1» (код 47)", RebuildCheck.Describe(new[] { one, one }));
    }
}
