using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace FrontDoorDesigner.Localization;

/// <summary>Тексты главного экрана на выбранном языке (украинский — по умолчанию, английский) и выбранный шрифт.
/// В разметке: <c>{Binding [ключ], Source={x:Static loc:Strings.Instance}}</c> — при смене языка обновляется сам.
/// Числа с единицами — через <see cref="Format"/> (в разметке — FormatConverter): «960 мм» / «960 mm».</summary>
public sealed class Strings : INotifyPropertyChanged
{
    public static Strings Instance { get; } = new(UiSettings.Load(UiSettings.DefaultPath), UiSettings.DefaultPath);

    /// <summary>Языки на выбор — каждый своим названием.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } = new[] { ("uk", "Українська"), ("en", "English") };

    private static readonly Dictionary<string, (string Uk, string En)> Table = new()
    {
        ["lock.open"] = ("Відкрити двері", "Open the door"),
        ["lock.close"] = ("Закрити двері", "Close the door"),
        ["size.narrower"] = ("Вужче на 10 мм", "10 mm narrower"),
        ["size.wider"] = ("Ширше на 10 мм", "10 mm wider"),
        ["size.width"] = ("Ширина", "Width"),
        ["size.taller"] = ("Вище на 10 мм", "10 mm taller"),
        ["size.lower"] = ("Нижче на 10 мм", "10 mm lower"),
        ["size.height"] = ("Висота", "Height"),
        ["fmt.mm"] = ("{0} мм", "{0} mm"),
        ["type.prev"] = ("Попередній тип дверей", "Previous door type"),
        ["type.next"] = ("Наступний тип дверей", "Next door type"),
        ["cuts.sync"] = ("Вирізи під фурнітуру: прибрати зайві, вставити потрібні", "Hardware cut-outs: remove the unused, insert the needed"),
        ["cuts.busy"] = ("Оновлюю вирізи в SolidWorks…", "Updating cut-outs in SolidWorks…"),
        ["cuts.same"] = ("Вирізи відповідають фурнітурі", "Cut-outs match the hardware"),
        ["cuts.done"] = ("Вирізи оновлено: прибрано {0}, вставлено {1}", "Cut-outs updated: {0} removed, {1} inserted"),
        ["cuts.failed"] = ("Вирізи: не все вдалося — дивіться журнал", "Cut-outs: some failed — see the log"),
        ["power"] = ("Вимкнути", "Turn off"),
    };

    public static IEnumerable<string> Keys => Table.Keys;

    public static string Text(string language, string key) =>
        Table.TryGetValue(key, out var t) ? (language == "en" ? t.En : t.Uk) : key;

    private readonly string? _path;
    private UiSettings _settings;

    public Strings(UiSettings settings, string? path = null)
    {
        _settings = settings;
        _path = path;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key] => Text(Language, key);

    public string Language
    {
        get => _settings.Language;
        set
        {
            if (value == _settings.Language || Languages.All(l => l.Code != value)) return;
            Update(_settings with { Language = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        }
    }

    public string Font
    {
        get => _settings.Font;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == _settings.Font) return;
            Update(_settings with { Font = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Font)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FontFamily)));
        }
    }

    /// <summary>Шрифт интерфейса; если выбранного нет в системе — Segoe UI.</summary>
    public FontFamily FontFamily => new($"{Font}, Segoe UI");

    public CultureInfo Culture => CultureInfo.GetCultureInfo(Language == "en" ? "en-US" : "uk-UA");

    public string Format(string key, params object?[] args) => string.Format(Culture, this[key], args);

    private void Update(UiSettings settings)
    {
        _settings = settings;
        if (_path is null) return;
        try { settings.Save(_path); }
        catch (IOException) { }   // не сохранилось — выбор действует до перезапуска
        catch (UnauthorizedAccessException) { }
    }
}
