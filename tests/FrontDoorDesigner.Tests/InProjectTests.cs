using FrontDoorDesigner.Services;
using Directory = System.IO.Directory;
using File = System.IO.File;
using Path = System.IO.Path;

namespace FrontDoorDesigner.Tests;

/// <summary>Документы открываются только в папке проекта: сборка, скопированная на другой диск, хранит пути на прежнее место,
/// и по ним приложение правило бы чужую копию модели.</summary>
public class InProjectTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "fdd-inproject-" + Guid.NewGuid().ToString("N"));
    private readonly string _project, _other;

    public InProjectTests()
    {
        _project = Path.Combine(_base, "X", "[Solidworks]");
        _other = Path.Combine(_base, "D", "[Solidworks]");
        foreach (string root in new[] { _project, _other })
        {
            Directory.CreateDirectory(Path.Combine(root, "Рама", "Стійка петльова"));
            File.WriteAllText(Path.Combine(root, "Рама", "Стійка петльова", "Стійка-петльова-права.SLDPRT"), "");
        }
        File.WriteAllText(Path.Combine(_other, "Тільки-там.SLDPRT"), "");
    }

    public void Dispose() => Directory.Delete(_base, recursive: true);

    private string InProject(string root, params string[] rel) => Path.Combine(new[] { root }.Concat(rel).ToArray());

    // Ловит: сохранённый путь ведёт в другую копию модели, и приложение открывает и правит её (28.11.2026: высота стоек — в D:\)
    [Fact]
    public void Path_into_another_copy_resolves_to_the_same_file_in_the_project()
    {
        string stored = InProject(_other, "Рама", "Стійка петльова", "Стійка-петльова-права.SLDPRT");

        Assert.Equal(InProject(_project, "Рама", "Стійка петльова", "Стійка-петльова-права.SLDPRT"), SolidWorksService.InProject(stored, _project));
    }

    [Fact]
    public void Path_inside_the_project_stays_as_is()
    {
        string stored = InProject(_project, "Рама", "Стійка петльова", "Стійка-петльова-права.SLDPRT");

        Assert.Equal(stored, SolidWorksService.InProject(stored, _project));
    }

    // Ловит: файла в проекте нет — приложение всё-таки открывает тот, что лежит по сохранённому пути вне проекта
    [Fact]
    public void File_that_exists_only_outside_the_project_is_not_opened() =>
        Assert.Null(SolidWorksService.InProject(InProject(_other, "Тільки-там.SLDPRT"), _project));

    // Ловит: папки внутри проекта переименованы — файл по сохранённому пути не найден и деталь считается отсутствующей
    [Fact]
    public void Moved_inside_the_project_is_found_by_name() =>
        Assert.Equal(InProject(_project, "Рама", "Стійка петльова", "Стійка-петльова-права.SLDPRT"),
                     SolidWorksService.InProject(InProject(_project, "Стара папка", "Стійка-петльова-права.SLDPRT"), _project));

    [Fact]
    public void Empty_path_or_root_gives_nothing()
    {
        Assert.Null(SolidWorksService.InProject("", _project));
        Assert.Null(SolidWorksService.InProject(InProject(_other, "Тільки-там.SLDPRT"), ""));
    }
}
