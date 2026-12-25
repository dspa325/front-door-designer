using System;

namespace FrontDoorDesigner.Views;

/// <summary>Надпись загрузки «SOLIDWORKS»: какая доля букв окрашена. Этапы загрузки приходят скачками (подключение, список типов,
/// сетки модели, размеры, сцена), а самый долгий — чтение сеток — идёт десятки секунд без промежуточных отметок, поэтому между
/// отметками буквы медленно подползают к следующей, но не переходят её, пока этап не закончился.</summary>
public static class LoadingLetters
{
    /// <summary>Отметки этапов: связь · типы · сетки модели · размеры · модель в сцене · сцена построена.</summary>
    public const double Connected = 0.1, Types = 0.2, Meshes = 0.7, Sizes = 0.8, Model = 0.9, Done = 1.0;

    private static readonly double[] Marks = { Connected, Types, Meshes, Sizes, Model, Done };

    /// <summary>Следующая отметка после stage.</summary>
    public static double Ceiling(double stage)
    {
        foreach (double mark in Marks)
            if (mark > stage + 1e-9) return mark;
        return Done;
    }

    /// <summary>Доля, показанная на следующем шаге таймера: не меньше достигнутого этапа и чуть ближе к следующей отметке.</summary>
    public static double Advance(double shown, double stage, double pace = 0.02)
    {
        if (stage >= Done) return Done;
        shown = Math.Max(shown, stage);
        double limit = Math.Max(stage, Ceiling(stage) - 0.02);
        return shown >= limit ? shown : shown + (limit - shown) * pace;
    }

    /// <summary>Сколько букв из letters окрашено.</summary>
    public static int Filled(double shown, int letters) => Math.Clamp((int)Math.Floor(shown * letters + 1e-9), 0, letters);
}
