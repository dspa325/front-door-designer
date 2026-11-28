using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FrontDoorDesigner.Localization;

/// <summary>Настройки интерфейса, которые переживают перезапуск: язык (uk — по умолчанию, en) и шрифт.
/// Хранятся в %LOCALAPPDATA%\FrontDoorDesigner\ui-settings.json.</summary>
public sealed record UiSettings
{
    public string Language { get; init; } = "uk";
    public string Font { get; init; } = "Segoe UI";

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "ui-settings.json");

    /// <summary>Нет файла или он испорчен — настройки по умолчанию.</summary>
    public static UiSettings Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(path)) ?? new UiSettings() : new UiSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new UiSettings();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this), new UTF8Encoding(false));
    }
}
