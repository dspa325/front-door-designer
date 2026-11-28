using System.IO;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Последние настройки каждого типа двери переживают перезапуск приложения (пользователь: «запоминать последнее
/// сохранение фурнитуры, петель и всего остального»).</summary>
public class LastConfigStoreTests
{
    // Ловит: после перезапуска выбор ручки, петель, открывания и отделки сбрасывается на значения по умолчанию
    [Fact]
    public void Saved_configs_come_back_per_type()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fdd-last-{Guid.NewGuid():N}.json");
        try
        {
            var door63 = new DoorConfiguration { WidthMm = 860, HingeCount = 2, Swing = SwingDirection.Inward, HandleId = "sap-527", LeafFinishId = "ral-8017" };
            var door100 = new DoorConfiguration { WidthMm = 960, Hinge = HingeSide.Left };
            LastConfigStore.Save(path, new Dictionary<string, DoorConfiguration> { ["2 ПК 63 мм"] = door63, ["2 ПК 100 мм"] = door100 });

            var read = LastConfigStore.Load(path);

            Assert.Equal(door63, read["2 ПК 63 мм"]);
            Assert.Equal(door100, read["2 ПК 100 мм"]);
        }
        finally { File.Delete(path); }
    }

    // Ловит: первый запуск (файла нет) или испорченный файл роняют приложение
    [Fact]
    public void Missing_or_broken_file_gives_nothing()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fdd-last-{Guid.NewGuid():N}.json");
        Assert.Empty(LastConfigStore.Load(path));
        try
        {
            File.WriteAllText(path, "{ не json");
            Assert.Empty(LastConfigStore.Load(path));
        }
        finally { File.Delete(path); }
    }

    // Ловит: при загрузке типа запомненные настройки теряются — основа берётся запомненная, иначе текущая
    [Fact]
    public void Load_starts_from_remembered_config()
    {
        var current = new DoorConfiguration();
        var remembered = new DoorConfiguration { HandleId = "sap-527", Swing = SwingDirection.Inward };
        var memory = new Dictionary<string, DoorConfiguration> { ["2 ПК 63 мм"] = remembered };

        Assert.Same(remembered, LastConfigStore.Basis(memory, "2 ПК 63 мм", current));
        Assert.Same(current, LastConfigStore.Basis(memory, "2 ПК 100 мм", current));
    }
}
