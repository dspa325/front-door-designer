using System.IO;
using FrontDoorDesigner.Localization;

namespace FrontDoorDesigner.Tests;

/// <summary>Язык и шрифт главного экрана: украинский (по умолчанию) и английский; выбор сохраняется между запусками.</summary>
public class LocalizationTests
{
    // Ловит: строку добавили на одном языке и забыли на другом — на экране вместо текста окажется ключ
    [Fact]
    public void Every_key_is_translated_to_both_languages()
    {
        foreach (var key in Strings.Keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(Strings.Text("uk", key)), $"нет украинского: {key}");
            Assert.False(string.IsNullOrWhiteSpace(Strings.Text("en", key)), $"нет английского: {key}");
        }
    }

    // Ловит: переключатель языка ничего не меняет на экране
    [Fact]
    public void Switching_language_changes_text_and_notifies()
    {
        var strings = new Strings(new UiSettings());
        var changed = new List<string?>();
        strings.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal("Налаштування", strings["settings.title"]);
        strings.Language = "en";

        Assert.Equal("Settings", strings["settings.title"]);
        Assert.Contains("Item[]", changed);
    }

    // Ловит: число с единицей по-английски с запятой или по-украински с точкой
    [Theory]
    [InlineData("uk", "0,5 мм")]
    [InlineData("en", "0.5 mm")]
    public void Millimetres_follow_language(string language, string text)
    {
        var strings = new Strings(new UiSettings { Language = language });

        Assert.Equal(text, strings.Format("fmt.mm1", 0.5));
    }

    // Ловит: язык и шрифт сбрасываются при перезапуске; без файла — украинский и Segoe UI
    [Fact]
    public void Settings_survive_restart()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fdd-ui-{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal(new UiSettings { Language = "uk", Font = "Segoe UI" }, UiSettings.Load(path));
            new UiSettings { Language = "en", Font = "Montserrat" }.Save(path);

            Assert.Equal(new UiSettings { Language = "en", Font = "Montserrat" }, UiSettings.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
