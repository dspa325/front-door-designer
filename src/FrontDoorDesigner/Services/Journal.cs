using System;
using System.IO;

namespace FrontDoorDesigner.Services;

/// <summary>Журнал в файле (%LOCALAPPDATA%\FrontDoorDesigner\journal.log): время этапов загрузки, записи и кадров анимации —
/// сравнивать «до» и «после» правок, когда окна журнала не видно.</summary>
public static class Journal
{
    public static string File { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "journal.log");

    public static void Append(string level, string text)
    {
        try { System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {text}{Environment.NewLine}"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
