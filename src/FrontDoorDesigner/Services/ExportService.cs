using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrontDoorDesigner.Services;

/// <summary>Запись конфигурации двери в JSON (настройки сериализации).</summary>
public static class ExportService
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };
}
