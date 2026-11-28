using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Services;

/// <summary>Последние настройки двери по каждому типу («2 ПК 63 мм» → конфигурация), переживают перезапуск:
/// фурнитура, петли, открывание, отделка и всё остальное (пользователь: «запоминать последнее сохранение»).
/// Пишутся после каждой записи в модель; хранятся в %LOCALAPPDATA%\FrontDoorDesigner\last-config.json.</summary>
public static class LastConfigStore
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "last-config.json");

    /// <summary>Нет файла или он испорчен — пусто (первый запуск).</summary>
    public static Dictionary<string, DoorConfiguration> Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            return JsonSerializer.Deserialize<Dictionary<string, DoorConfiguration>>(File.ReadAllText(path), ExportService.JsonOptions) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            return new();
        }
    }

    public static void Save(string path, IReadOnlyDictionary<string, DoorConfiguration> configs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // сначала во временный файл: оборванная запись не портит прежние настройки
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(configs, ExportService.JsonOptions), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>С чего начинать загрузку типа: запомненные настройки этого типа, иначе текущие.
    /// Размер, петли, конструкция и т. п. потом всё равно берутся из модели.</summary>
    public static DoorConfiguration Basis(IReadOnlyDictionary<string, DoorConfiguration> remembered, string type, DoorConfiguration current) =>
        remembered.TryGetValue(type, out var cfg) ? cfg : current;
}
