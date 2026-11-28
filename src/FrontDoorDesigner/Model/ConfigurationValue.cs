using System;
using System.Collections.Generic;
using System.Globalization;

namespace FrontDoorDesigner.Model;

/// <summary>Значение размера SolidWorks в указанной (возможно, неактивной) конфигурации детали, в системных единицах (м, рад).
/// У размера без своих значений по конфигурациям SolidWorks отдаёт для неактивной конфигурации 0 в системных единицах, а в единицах
/// документа — верное число (замер на «Пластина.SLDPRT», 25.11.2026). Тогда значение пересчитывается из единиц документа
/// по соотношению того же размера в активной конфигурации.</summary>
public static class ConfigurationValue
{
    /// <param name="system">значение в конфигурации, системные единицы (GetSystemValue3)</param>
    /// <param name="user">значение в конфигурации, единицы документа (GetValue3)</param>
    /// <param name="activeSystem">значение в активной конфигурации, системные единицы</param>
    /// <param name="activeUser">значение в активной конфигурации, единицы документа</param>
    /// <returns>NaN — значение не определить</returns>
    public static double Of(double system, double user, double activeSystem, double activeUser)
    {
        if (!double.IsNaN(system) && system != 0) return system;
        if (double.IsNaN(user)) return double.NaN;
        if (user == 0) return 0;
        return activeSystem != 0 && activeUser != 0 ? user * activeSystem / activeUser : double.NaN;
    }

    /// <summary>Значение размера из таблицы параметров конфигурации (IConfiguration.GetParameters: имена и значения строками,
    /// единицы документа); null — размера в таблице нет: своего значения у конфигурации нет, оно общее. Таблица верна при любой
    /// активной конфигурации детали, а прямое чтение размера «в указанной конфигурации» — нет (замер 25.11.2026: при активной
    /// «58x32.5» длина пластины «58x140» читалась как 100 — значение активной).</summary>
    public static double? Listed(IReadOnlyList<string?> names, IReadOnlyList<string?> values, string dimension)
    {
        for (int i = 0; i < names.Count && i < values.Count; i++)
            if (string.Equals(names[i], dimension, StringComparison.OrdinalIgnoreCase))
                return double.TryParse(values[i]?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
        return null;
    }

    /// <summary>Значение размера в конфигурации, системные единицы: из таблицы параметров конфигурации (пересчёт из единиц документа
    /// по соотношению в активной конфигурации), а если размера в таблице нет — значение активной (оно общее).</summary>
    public static double InConfiguration(double? listed, double activeSystem, double activeUser) =>
        listed is double user ? Of(0, user, activeSystem, activeUser) : activeSystem;
}
