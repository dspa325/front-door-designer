using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace FrontDoorDesigner.Services;

/// <summary>Запущенные экземпляры SolidWorks. Каждый регистрируется в таблице запущенных объектов (ROT)
/// под именем «SolidWorks_PID_&lt;pid&gt;». Обычное подключение по ProgID берёт первый зарегистрированный,
/// даже если он пустой или зависший, поэтому выбираем экземпляр сами.</summary>
public static class SwInstances
{
    private const string Prefix = "SolidWorks_PID_";

    /// <summary>Файл — основная сборка (типы дверей): приложение работает только с ней, какой бы документ ни был активен
    /// в SolidWorks.</summary>
    public static bool IsMainAssembly(string? path) =>
        string.Equals(System.IO.Path.GetFileName(path ?? ""), Model.FrameSide.TypesAssembly, StringComparison.OrdinalIgnoreCase);

    /// <summary>Экземпляр с открытой основной сборкой; если её нет нигде — первый; null, если список пуст.</summary>
    public static T? Pick<T>(IReadOnlyList<(T App, bool HasDocument)> instances) where T : class
    {
        foreach (var (app, hasDocument) in instances)
            if (hasDocument) return app;
        return instances.Count > 0 ? instances[0].App : null;
    }

    public static bool TryParsePid(string displayName, out int pid)
    {
        pid = 0;
        string name = displayName.TrimStart('!');
        return name.StartsWith(Prefix, StringComparison.Ordinal) &&
               int.TryParse(name.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out pid);
    }

    /// <summary>Активная регистрация приложения по CLSID («!{…}» — то, что находит GetActiveObject).</summary>
    public static bool IsActiveRegistration(string displayName, Guid clsid) =>
        displayName.StartsWith("!{", StringComparison.Ordinal) &&
        Guid.TryParse(displayName.AsSpan(1), out var id) && id == clsid;

    /// <summary>Все экземпляры SolidWorks из ROT (COM-объекты SldWorks), по порядку регистрации. Если записей
    /// «SolidWorks_PID_» нет (их убирает закрытие второго запущенного SolidWorks) — экземпляр из активной регистрации
    /// по CLSID: иначе подключение запустило бы ещё один SolidWorks.</summary>
    /// <summary>Работать только с этим экземпляром SolidWorks — номер процесса из переменной окружения FDD_SW_PID (для проверок на
    /// копии модели, когда в другом SolidWorks открыт эталон с тем же именем сборки). Не задана — как обычно.</summary>
    public static int? OnlyPid { get; } = int.TryParse(Environment.GetEnvironmentVariable("FDD_SW_PID"), NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : null;

    public static List<object> Running()
    {
        var result = new List<object>();
        if (GetRunningObjectTable(0, out var table) != 0) return result;
        if (CreateBindCtx(0, out var context) != 0) return result;
        Guid? clsid = Type.GetTypeFromProgID("SldWorks.Application")?.GUID;
        object? active = null;
        table.EnumRunning(out var monikers);
        var one = new IMoniker[1];
        while (monikers.Next(1, one, IntPtr.Zero) == 0)
        {
            try
            {
                one[0].GetDisplayName(context, null, out string name);
                if (TryParsePid(name, out int pid) && (OnlyPid is not { } only || pid == only) && table.GetObject(one[0], out object app) == 0) result.Add(app);
                else if (active is null && clsid is { } id && IsActiveRegistration(name, id) && table.GetObject(one[0], out object reg) == 0) active = reg;
            }
            catch (COMException)
            {
                // запись ROT исчезла или недоступна — пропускаем
            }
        }
        if (active is not null)
        {
            // тот же экземпляр, что и по PID, — второй ссылкой не держим (Release второй ссылки снял бы и первую)
            // записи с номером процесса может не быть (её убирает закрытие второго SolidWorks) — тогда спросить номер у него самого
            if (result.Count == 0 && (OnlyPid is not { } wanted || ProcessOf(active) == wanted)) result.Add(active);
            else if (!result.Any(r => ReferenceEquals(r, active))) Marshal.ReleaseComObject(active);
        }
        return result;
    }

    private static int ProcessOf(object app)
    {
        try { return app is SolidWorks.Interop.sldworks.SldWorks sw ? sw.GetProcessID() : 0; }
        catch (COMException) { return 0; }
    }

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable table);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(int reserved, out IBindCtx context);
}
