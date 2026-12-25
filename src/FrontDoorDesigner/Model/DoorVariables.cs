using System;
using System.Globalization;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Входные числа двери для модели, в которой правила построения записаны уравнениями деталей: монтажные ширина и
/// высота. Лежат в общем текстовом файле в папке проекта, к которому подключена каждая такая деталь (связанный файл уравнений
/// SolidWorks). Приложение пишет только эти числа — длины деталей модель считает сама (проба 28.11.2026: 13 размеров из 13
/// совпали с расчётом <see cref="DoorTypes"/>).</summary>
/// <para>Серия — профиль двери (63, 100…): по ней общие детали выбирают своё правило (лиштва — одна на 63 и 100, пользователь
/// 29.11.2026: «серия в Двері.txt»). Нет серии — строка не пишется (старый файл).</para>
public sealed record DoorVariables(double WidthMm, double HeightMm, int? SeriesMm = null)
{
    public const string FileName = "Двері.txt", Width = "Ширина", Height = "Висота", Series = "Серія";

    /// <summary>Эскиз с управляющими размерами двери в деталях модели (23.12.2026): размеры «Ширина» и «Висота» этого эскиза
    /// приложение пишет через API, переменные детали равны им («"Ширина"= "Ширина@Керування розмірами"»). Файл для этого не нужен.</summary>
    public const string Sketch = "Керування розмірами";

    private static string Number(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Текст файла — как его читает SolidWorks: по переменной в строке, <c>"Имя"= число</c>. Кодировка — UTF-8 с BOM.</summary>
    public string Format() => $"\"{Width}\"= {Number(WidthMm)}\r\n\"{Height}\"= {Number(HeightMm)}\r\n" +
                              (SeriesMm is int series ? $"\"{Series}\"= {series}\r\n" : "");

    /// <summary>Числа из текста файла; нет ширины или высоты (чужой или испорченный файл) — null.</summary>
    public static DoorVariables? Parse(string text)
    {
        double? Of(string name)
        {
            foreach (string line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq < 0 || line[..eq].Trim().Trim('"') != name) continue;
                return double.TryParse(line[(eq + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
            }
            return null;
        }
        return Of(Width) is { } w && Of(Height) is { } h ? new DoorVariables(w, h, Of(Series) is { } s ? (int)Math.Round(s) : null) : null;
    }

    /// <summary>Те же числа (до тысячной) и та же серия: файл переписывать не нужно.</summary>
    public bool Same(DoorVariables? other) =>
        other is not null && Math.Abs(WidthMm - other.WidthMm) < 0.001 && Math.Abs(HeightMm - other.HeightMm) < 0.001 && SeriesMm == other.SeriesMm;

    /// <summary>Чем управляет уравнение: имя слева от знака равенства без кавычек («"D2@Основа" = "Висота"» → «D2@Основа»);
    /// не уравнение — null. Размером под уравнением приложение не пишет: SolidWorks отвечает «успешно» и ничего не меняет.</summary>
    public static string? LeftSide(string equation)
    {
        int eq = equation.IndexOf('=');
        if (eq <= 0) return null;
        string left = equation[..eq].Trim();
        return left.Length >= 2 && left[0] == '"' && left[^1] == '"' && left.Count(c => c == '"') == 2 ? left[1..^1] : null;
    }
}
