using System;

namespace FrontDoorDesigner.Rendering;

/// <summary>Тела детали в модели сцены.</summary>
public static class PartMeshes
{
    /// <summary>Тело-сварной шов («Зварний шов праворуч», «Сварной шов1»): в приложении не показывается (пользователь, 12.11.2026),
    /// в модели остаётся.</summary>
    public static bool IsWeldBody(string bodyName) =>
        bodyName.StartsWith("Зварний шов", StringComparison.OrdinalIgnoreCase) || bodyName.StartsWith("Сварной шов", StringComparison.OrdinalIgnoreCase);
}
