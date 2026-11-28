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
/// Числа с единицами — через <see cref="Format"/> (в разметке — FormatConverter): «0,5 мм» / «0.5 mm».</summary>
public sealed class Strings : INotifyPropertyChanged
{
    public static Strings Instance { get; } = new(UiSettings.Load(UiSettings.DefaultPath), UiSettings.DefaultPath);

    /// <summary>Языки на выбор — каждый своим названием.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } = new[] { ("uk", "Українська"), ("en", "English") };

    /// <summary>Шрифты на выбор (из установленных в системе); первый — по умолчанию.</summary>
    public static IReadOnlyList<string> FontChoices { get; } = new[] { "Segoe UI", "Montserrat", "Open Sans", "e-Ukraine", "Calibri", "Bahnschrift" };

    /// <summary>Те из FontChoices, что установлены в системе (Segoe UI — всегда).</summary>
    public static IReadOnlyList<string> InstalledFonts { get; } = FontChoices
        .Where(f => f == "Segoe UI" || Fonts.SystemFontFamilies.Any(s => string.Equals(s.Source, f, StringComparison.OrdinalIgnoreCase)))
        .ToList();

    private static readonly Dictionary<string, (string Uk, string En)> Table = new()
    {
        ["loading.wait"] = ("Очікування SolidWorks…", "Waiting for SolidWorks…"),
        ["loading.load"] = ("Завантаження з SolidWorks…", "Loading from SolidWorks…"),
        ["loading.from"] = ("Завантаження з {0}", "Loading from {0}"),   // {0} — «SolidWorks 2025 SP1»
        ["lock.open"] = ("Відкрити двері", "Open the door"),
        ["lock.close"] = ("Закрити двері", "Close the door"),
        ["turn.inside"] = ("Показати зсередини", "Show inside"),
        ["turn.outside"] = ("Показати ззовні", "Show outside"),
        ["hinge.right"] = ("Петлі праворуч — натисніть, щоб ліворуч", "Hinges on the right — click for left"),
        ["hinge.left"] = ("Петлі ліворуч — натисніть, щоб праворуч", "Hinges on the left — click for right"),
        ["swing.in"] = ("Відкривання всередину — натисніть, щоб назовні", "Opens inward — click for outward"),
        ["swing.out"] = ("Відкривання назовні — натисніть, щоб усередину", "Opens outward — click for inward"),
        ["refresh"] = ("Оновити з SolidWorks", "Refresh from SolidWorks"),
        ["profile.edit"] = ("Введіть розмір і натисніть Enter; у SolidWorks зміни підуть після Esc", "Type a size and press Enter; changes go to SolidWorks on Esc"),
        ["profile.hint"] = ("Esc — назад до дверей", "Esc — back to the door"),
        ["size.narrower"] = ("Вужче на 10 мм", "10 mm narrower"),
        ["size.wider"] = ("Ширше на 10 мм", "10 mm wider"),
        ["size.width"] = ("Ширина", "Width"),
        ["size.taller"] = ("Вище на 10 мм", "10 mm taller"),
        ["size.lower"] = ("Нижче на 10 мм", "10 mm lower"),
        ["size.height"] = ("Висота", "Height"),
        ["step.less"] = ("Менше на 0,1 мм", "0.1 mm less"),
        ["step.less.paint"] = ("Менше на 0,05 мм", "0.05 mm less"),
        ["step.more"] = ("Більше на 0,1 мм", "0.1 mm more"),
        ["step.more.paint"] = ("Більше на 0,05 мм", "0.05 mm more"),
        ["thick.metal"] = ("Метал", "Metal"),
        ["thick.paint"] = ("Фарбування", "Paint"),
        ["fmt.mm"] = ("{0} мм", "{0} mm"),
        ["fmt.mm1"] = ("{0:0.0#} мм", "{0:0.0#} mm"),   // металл: 1,0 мм; не по сетке 0,1 (0,95 из модели) — как есть, не «1,0»
        ["fmt.mm2"] = ("{0:0.00} мм", "{0:0.00} mm"),   // покраска: 0,15 мм
        ["fmt.sill"] = ("Поріг {0} мм", "Sill {0} mm"),
        ["flat.reading"] = ("Розгортка з SolidWorks…", "Flat pattern from SolidWorks…"),
        ["flat.none"] = ("Розгортки немає (немає звʼязку з SolidWorks)", "No flat pattern (no SolidWorks connection)"),
        ["fmt.likepost"] = ("Як у стійки · {0}", "Same as post · {0}"),
        ["menu.home"] = ("Дім", "Home"),
        ["menu.build"] = ("Конструкція", "Construction"),
        ["menu.finish"] = ("Оздоблення", "Finish"),
        ["menu.hardware"] = ("Фурнітура", "Hardware"),
        ["menu.export"] = ("Експорт", "Export"),
        ["menu.settings"] = ("Налаштування", "Settings"),
        ["tab.frame"] = ("Рама", "Frame"),
        ["tab.leaf"] = ("Полотно", "Leaf"),
        ["cat.metal"] = ("Метал", "Metal"),
        ["cat.mdf"] = ("МДФ", "MDF"),
        ["cat.hardware"] = ("Фурнітура", "Hardware"),
        ["mdf.overlay"] = ("Накладка", "Overlay"),
        ["mdf.architrave"] = ("Лиштва", "Architrave"),
        ["mdf.transom"] = ("Фрамуга", "Transom"),
        ["mdf.extension"] = ("Погонажний комплект", "Moulding kit"),
        ["ext.strip"] = ("Монтажна П-подібна планка", "Mounting U-strip"),
        ["ext.brus"] = ("Стартовий брус", "Starter beam"),
        ["ext.base"] = ("Основа", "Base"),
        ["ext.kit.on"] = ("Увімкнено", "On"),
        ["ext.kit.off"] = ("Вимкнено", "Off"),
        ["ext.kit.missing"] = ("У цьому типі немає погонажного комплекту", "This type has no moulding kit"),
        ["ext.sizes.later"] = ("Розміри планки й добору поки не пишуться в модель", "Strip and extension sizes are not written to the model yet"),
        ["ext.metal"] = ("Метал планки", "Strip metal"),
        ["ext.width"] = ("Ширина добору", "Extension width"),
        ["ext.slot"] = ("Паз планки: {0:0.##} мм", "Strip slot: {0:0.##} mm"),
        ["hw.handles"] = ("Ручки", "Handles"),
        ["hw.peephole"] = ("Вічко", "Peephole"),
        ["hw.lock"] = ("Замок", "Lock"),
        ["sec.post"] = ("СТІЙКА", "POST"),
        ["post.hinge"] = ("Петльова", "Hinge"),
        ["post.top"] = ("Верхня", "Top"),
        ["post.lock"] = ("Замкова", "Lock"),
        ["sec.sill"] = ("ПОРІГ", "SILL"),
        ["sec.overlays"] = ("НАКЛАДКИ", "OVERLAYS"),
        ["sec.architrave"] = ("ЛИШТВА", "ARCHITRAVE"),
        ["sec.hinges"] = ("ПЕТЛІ", "HINGES"),
        ["sec.plates"] = ("ПЛАСТИНИ", "PLATES"),
        ["hinges.count"] = ("Кількість", "Count"),
        ["hinges.locked"] = ("Петлі «мама» — стільки ж, скільки в рамі: кількість задається в «Рамі»", "Female hinges match the frame: the count is set in “Frame”"),
        ["plate.name"] = ("Пластина {0}", "Plate {0}"),
        ["plate.shared"] = ("Деталь спільна: зміниться в усіх стійках", "Shared part: changes in every post"),
        ["plate.width"] = ("Ширина", "Width"),
        ["plate.length"] = ("Довжина", "Length"),
        ["plate.flange"] = ("Полиця", "Flange"),
        ["plate.thickness"] = ("Товщина", "Thickness"),
        ["plate.sheet"] = ("Товщина листа", "Sheet thickness"),
        ["plate.hole"] = ("Отвір Ø", "Hole Ø"),
        ["plate.holes.step"] = ("Між отворами", "Hole spacing"),
        ["plate.holes.edge"] = ("Отвір від краю", "Hole from edge"),
        ["plate.holes.end"] = ("Отвір від торця", "Hole from end"),
        ["hinge.name"] = ("Петля «папа»", "Male hinge"),
        ["hinge.female.name"] = ("Петля «мама»", "Female hinge"),
        ["hinge.shared"] = ("Деталь спільна: зміниться в усіх петлях, ліва — дзеркало правої", "Shared part: changes in every hinge, the left one mirrors the right"),
        ["hinge.length"] = ("Висота корпусу", "Body height"),
        ["hinge.depth"] = ("Глибина корпусу", "Body depth"),
        ["hinge.width"] = ("Ширина корпусу", "Body width"),
        ["hinge.bore"] = ("Глибина отвору під палець", "Pin bore depth"),
        ["pin.length"] = ("Довжина пальця", "Pin length"),
        ["pin.diameter"] = ("Ø пальця (і отворів під нього)", "Pin Ø (and its bores)"),
        ["bearing.diameter"] = ("Ø підшипника", "Bearing Ø"),
        ["bearing.thickness"] = ("Товщина підшипника", "Bearing thickness"),
        ["plate.offline"] = ("Немає зв’язку з SolidWorks — розміри не прочитано", "No SolidWorks connection — sizes not read"),
        ["color"] = ("Колір", "Color"),
        ["material"] = ("Матеріал", "Material"),
        ["thick.metal"] = ("Метал", "Metal"),
        ["thick.paint"] = ("Фарба", "Paint"),
        ["paint"] = ("Метал", "Metal"),   // материал порога: крашеный метал или нержавейка
        ["stainless"] = ("Нержавійка", "Stainless"),
        ["hinges"] = ("Петлі", "Hinges"),
        ["wip"] = ("Розділ у роботі", "Section in progress"),
        ["hint"] = ("Потягніть, щоб повернути · натисніть на двері, щоб відсунути", "Drag to rotate · click the door to move it aside"),
        ["type.prev"] = ("Попередній тип дверей", "Previous door type"),
        ["type.next"] = ("Наступний тип дверей", "Next door type"),
        ["power"] = ("Вимкнути", "Turn off"),
        ["settings.title"] = ("Налаштування", "Settings"),
        ["settings.language"] = ("МОВА", "LANGUAGE"),
        ["settings.font"] = ("ШРИФТ", "FONT"),
        ["settings.sample"] = ("Міністерство дверей", "Ministry of Doors"),
        ["settings.gap"] = ("ЗАЗОР ПОЛОТНА", "LEAF GAP"),
        ["sec.leafsheet"] = ("ЛИСТ ПОЛОТНА", "LEAF SHEET"),
        ["sec.leaf"] = ("ПОЛОТНО", "LEAF"),
        ["sec.leafparts"] = ("ДЕТАЛІ ПОЛОТНА", "LEAF PARTS"),
        ["leaf.sill"] = ("Під поріг {0} мм", "For the {0} mm sill"),
        ["leaf.scheme.width"] = ("габарит по ширині", "overall width"),
        ["leaf.scheme.height"] = ("габарит по висоті", "overall height"),
        ["leaf.scheme.bodyheight"] = ("висота полотна", "leaf height"),
        ["leaf.scheme.bodywidth"] = ("ширина полотна", "leaf width"),
        ["leaf.blank"] = ("РОЗГОРТКА", "BLANK"),
        ["leaf.length"] = ("Довжина", "Length"),
        ["leaf.width"] = ("Ширина", "Width"),

        ["leaf.parts.note"] = ("Обшивка — з SolidWorks; решта — за кресленням, у SolidWorks їх поки немає. Розгортка — довжина × ширина, мм.",
                               "Skin — from SolidWorks; the rest — from the drawing, not in SolidWorks yet. Blank — length × width, mm."),
        ["leaf.part.skin"] = ("Обшивка зовнішня", "Outer skin"),
        ["leaf.part.top"] = ("Поперечка верхня", "Top cross rail"),
        ["leaf.part.bottom"] = ("Поперечка нижня", "Bottom cross rail"),
        ["leaf.part.cover"] = ("Планка прикриваюча", "Cover strip"),
        ["leaf.part.ski"] = ("Лижа поперечна", "Cross runner"),
        ["leaf.part.ski.long"] = ("Лижа поздовжня", "Long runner"),
        ["leaf.part.tie"] = ("Стяжка", "Tie"),
        ["leaf.part.lockbox"] = ("Коробочка замку 151", "Lock box 151"),
        ["leaf.part.lockbox.extra"] = ("Коробочка замку 243", "Lock box 243"),
        ["leaf.finished"] = ("Готовий лист: {0} + 2 × {1} = {2} мм", "Finished sheet: {0} + 2 × {1} = {2} mm"),
        ["settings.gap.hint"] = ("Між полотном і рамою після фарбування — з усіх боків", "Between leaf and frame after painting, on all sides"),
        ["step.less.gap"] = ("Менше на 0,1 мм", "0.1 mm less"),
        ["step.more.gap"] = ("Більше на 0,1 мм", "0.1 mm more"),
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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnglish)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsUkrainian)));
        }
    }

    public bool IsUkrainian { get => Language == "uk"; set { if (value) Language = "uk"; } }
    public bool IsEnglish { get => Language == "en"; set { if (value) Language = "en"; } }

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
