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
        ["mdf.outer"] = ("МДФ зовні — товщина листа", "MDF outside — sheet thickness"),
        ["mdf.inner"] = ("МДФ всередині — товщина листа", "MDF inside — sheet thickness"),
        ["mdf.thicker"] = ("Товстіший лист МДФ", "Thicker MDF sheet"),
        ["mdf.thinner"] = ("Тонший лист МДФ", "Thinner MDF sheet"),
        ["mdf.outer.short"] = ("зовні", "outside"),
        ["mdf.inner.short"] = ("всередині", "inside"),
        ["leaf.short"] = ("полотно", "leaf"),
        ["leaf.total"] = ("Полотно {0} мм: метал {1} + МДФ {2} зовні + {3} всередині, внутрішня утоплена в метал на {4}", "Leaf {0} mm: steel {1} + MDF {2} outside + {3} inside, the inner panel sits {4} into the steel"),
        ["leaf.fits"] = ("Штатна фурнітура підходить", "Standard hardware fits"),
        ["leaf.design"] = ("Фурнітура розрахована на полотно {0} мм:", "Hardware is drawn for an {0} mm leaf:"),
        ["leaf.bolts.short"] = ("болти накладки: потрібно {0} мм, штатний М5×{1} закороткий на {2} мм — брати М5×{3}", "escutcheon bolts: {0} mm needed, the standard M5×{1} is {2} mm too short — use M5×{3}"),
        ["leaf.bolts.ok"] = ("болти накладки: {0} мм — штатний М5×{1} підрізати", "escutcheon bolts: {0} mm — cut down the standard M5×{1}"),
        ["leaf.bolts.fits"] = ("болти накладки: штатний М5×{0} підходить без підрізання", "escutcheon bolts: the standard M5×{0} fits uncut"),
        ["leaf.spindle"] = ("квадрат ручки 8×8: ≈ {0} мм — брати {1} мм", "handle spindle 8×8: ≈ {0} mm — use {1} mm"),
        ["leaf.latch.ok"] = ("квадрат засувки 8×8×{0} підходить", "latch spindle 8×8×{0} fits"),
        ["leaf.latch.short"] = ("квадрат засувки 8×8×{0} закороткий на {1} мм — потрібно {2} мм", "latch spindle 8×8×{0} is {1} mm too short — {2} mm needed"),
        ["leaf.latch.long"] = ("квадрат засувки 8×8×{0} задовгий на {1} мм — підрізати до {2} мм", "latch spindle 8×8×{0} is {1} mm too long — cut to {2} mm"),
        ["leaf.cylinder"] = ("циліндр {0}/{1} (зовні/всередині), разом {2} мм", "cylinder {0}/{1} (outside/inside), {2} mm overall"),
        ["type.prev"] = ("Попередній тип дверей", "Previous door type"),
        ["type.next"] = ("Наступний тип дверей", "Next door type"),
        ["cuts.sync"] = ("Вирізи під фурнітуру: прибрати зайві, вставити потрібні", "Hardware cut-outs: remove the unused, insert the needed"),
        ["cuts.busy"] = ("Оновлюю вирізи в SolidWorks…", "Updating cut-outs in SolidWorks…"),
        ["cuts.same"] = ("Вирізи відповідають фурнітурі", "Cut-outs match the hardware"),
        ["cuts.done"] = ("Вирізи оновлено: прибрано {0}, вставлено {1}", "Cut-outs updated: {0} removed, {1} inserted"),
        ["cuts.failed"] = ("Вирізи: не все вдалося — дивіться журнал", "Cut-outs: some failed — see the log"),
        ["section.frame"] = ("Короб", "Frame"),
        ["section.leaf"] = ("Полотно", "Leaf"),
        ["section.mdf"] = ("МДФ", "MDF"),
        ["section.locks"] = ("Замки", "Locks"),
        ["section.armor"] = ("Накладки", "Escutcheons"),
        ["section.handle"] = ("Ручка", "Handle"),
        ["section.hinges"] = ("Петлі", "Hinges"),
        ["section.trim"] = ("Лиштва", "Architrave"),
        ["section.size"] = ("Розміри", "Size"),
        ["section.drawing"] = ("Креслення", "Drawing"),
        ["section.later"] = ("Ще не готово", "Not ready yet"),
        ["part.mainlock"] = ("Основний замок", "Main lock"),
        ["part.extralock"] = ("Додатковий замок", "Additional lock"),
        ["part.latch"] = ("Засувка", "Night latch"),
        ["part.inside"] = ("всередині", "inside"),
        ["part.mainplate"] = ("Накладка основного", "Main lock escutcheon"),
        ["part.extraplate"] = ("Накладка додаткового", "Additional lock escutcheon"),
        ["part.hinge.top"] = ("Петля верхня", "Top hinge"),
        ["part.hinge.middle"] = ("Петля середня", "Middle hinge"),
        ["part.hinge.bottom"] = ("Петля нижня", "Bottom hinge"),
        ["part.mdf.outer"] = ("МДФ зовнішня", "Outside MDF"),
        ["part.mdf.inner"] = ("МДФ внутрішня", "Inside MDF"),
        ["part.metal"] = ("Метал полотна", "Steel leaf"),
        ["part.leaf.total"] = ("Полотно разом", "Leaf overall"),
        ["part.post.top"] = ("Стійка верхня", "Head"),
        ["part.post.lock"] = ("Стійка замкова", "Lock jamb"),
        ["part.post.hinge"] = ("Стійка петльова", "Hinge jamb"),
        ["part.sill"] = ("Поріг", "Sill"),
        ["part.trim.top"] = ("Лиштва верхня", "Top architrave"),
        ["part.trim.left"] = ("Лиштва ліва", "Left architrave"),
        ["part.trim.right"] = ("Лиштва права", "Right architrave"),
        ["mm"] = ("мм", "mm"),
        ["fmt.size"] = ("{0} × {1} мм", "{0} × {1} mm"),
        ["fmt.size3"] = ("{0} × {1} × {2} мм", "{0} × {1} × {2} mm"),
        ["fmt.count"] = ("{0} шт.", "{0} pcs"),
        ["leaf.check"] = ("{0} мм, перевірте болти", "{0} mm, check the bolts"),
        ["handle.axis"] = ("{0}, вісь {1} мм від низу", "{0}, axis {1} mm from the floor"),
        ["kind.cylinder"] = ("циліндровий", "cylinder"),
        ["kind.lever"] = ("сувальдний", "lever"),
        ["lock.none"] = ("Без замка", "No lock"),
        ["swap.busy"] = ("SolidWorks перебудовує двері…", "SolidWorks is rebuilding the door…"),
        ["swap.done"] = ("Готово. Модель у SolidWorks змінено, але не збережено", "Done. The SolidWorks model is changed but not saved"),
        ["swap.check"] = ("Деталь стоїть, але в моделі з’явилися попередження: перелік у журналі", "The part is in place, but the model shows new warnings: see the log"),
        ["swap.offline"] = ("Немає зв’язку з SolidWorks", "SolidWorks is not connected"),
        ["swap.failed"] = ("Деталь не змінилася, подробиці в журналі", "The part did not change, see the log"),
        ["swap.no.locks"] = ("Тут замки поки не змінюються", "Locks cannot be changed here yet"),
        ["swap.no.armor"] = ("Тут накладки поки не змінюються", "Escutcheons cannot be changed here yet"),
        ["swap.no.trim"] = ("У цих дверях лиштви немає", "This door has no architrave"),
        ["swap.mainplate"] = ("Накладка основного замка", "Main lock escutcheon"),
        ["swap.extraplate"] = ("Накладка додаткового замка", "Additional lock escutcheon"),
        ["swap.trim"] = ("Стиль лиштви", "Architrave style"),
        ["swap.nolock"] = ("Додаткового замка немає, накладка не потрібна", "No additional lock, no escutcheon needed"),
        ["plate.round"] = ("кругла", "round"),
        ["plate.oval"] = ("овальна", "oval"),
        ["plate.cup"] = ("з чашкою", "with a cup"),
        ["plate.deep"] = ("глибока", "deep"),
        ["plate.none"] = ("Без накладки", "No escutcheon"),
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
