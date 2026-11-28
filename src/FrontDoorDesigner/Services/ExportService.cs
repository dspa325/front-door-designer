using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Services;

/// <summary>Файлы, которые конфигуратор формирует сам, без SolidWorks: спецификация и конфигурация.</summary>
public static class ExportService
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void WriteConfiguration(string path, DoorConfiguration cfg) =>
        File.WriteAllText(path, JsonSerializer.Serialize(cfg, JsonOptions), new UTF8Encoding(false));

    /// <summary>Заказ из JSON. Старые заказы (до «Тип 5») хранили цвет рамы как FrameFinishId из каталога отделки —
    /// он переносится в ближайшую порошковую краску.</summary>
    public static DoorConfiguration ReadConfiguration(string path)
    {
        string json = File.ReadAllText(path);
        var cfg = JsonSerializer.Deserialize<DoorConfiguration>(json, JsonOptions)
                  ?? throw new InvalidDataException("Файл не содержит конфигурацию двери.");
        var node = JsonNode.Parse(json);
        if (node?["FrameSpec"] is null && node?["FrameFinishId"]?.GetValue<string>() is { } legacy)
            cfg = cfg with { FrameSpec = cfg.FrameSpec with { FrameColor = PowderColors.Nearest(Catalog.FindFinish(legacy).Base.ToString().Remove(1, 2)).Code } };
        return cfg;
    }

    /// <summary>Спецификация в CSV (разделитель «;», UTF-8 с BOM — открывается в Excel без настройки).</summary>
    public static void WriteBom(string path, DoorConfiguration cfg)
    {
        var layout = new DoorLayout(cfg.WidthMm, cfg.HeightMm, cfg.Construction, cfg.FrameSpec.SillHeight);
        var model = Catalog.FindModel(cfg.ModelCode);
        var leaf = Catalog.FindFinish(cfg.LeafFinishId);
        var frame = PowderColors.AsFinish(cfg.FrameSpec.FrameColor);
        var architrave = Catalog.FindFinish(cfg.ArchitraveFinishId);
        var handle = Catalog.FindHandle(cfg.HandleId);
        var lockOption = Catalog.FindLock(cfg.LockId);
        var hinges = Catalog.FindHinge(cfg.HingeId);

        var sb = new StringBuilder();
        sb.AppendLine("Поз.;Обозначение;Наименование;Кол-во;Размер, мм;Отделка / примечание");
        int pos = 1;
        void Row(string code, string name, int qty, string size, string note) =>
            sb.AppendLine(string.Join(';', pos++.ToString(CultureInfo.InvariantCulture), code, name, qty, size, note));

        Row($"{model.Code}.000", $"Дверь входная «{model.Name}»", 1, $"{layout.Width}×{layout.Height}×{DoorLayout.Depth}", $"Класс {cfg.Security}");
        Row($"{model.Code}.100", "Коробка, профиль 80×90 Al с терморазрывом", 1, $"{layout.Width}×{layout.Height}", $"{frame.Name}, {frame.Code}");
        Row($"{model.Code}.200", "Створка", 1, $"{layout.LeafWidth}×{layout.LeafHeight}×{DoorLayout.LeafThickness}",
            $"накладки: {leaf.Name}, {leaf.Code}{(cfg.InsideSameAsOutside ? "" : "; изнутри — по заказу")}; полотно RAL {cfg.FrameSpec.LeafColor}");
        if (model.InlayCount > 0)
            Row($"{model.Code}.210", "Накладка декоративная AISI 304", model.InlayCount, "", "шлифовка");
        if (model.GlassStrip)
            Row($"{model.Code}.220", "Вставка стеклянная, триплекс 44.2", 1, "", "сатинат");
        if (layout.SideCount > 0)
            Row($"{model.Code}.300", "Боковая вставка, стеклопакет 4-16-4", layout.SideCount, $"{DoorLayout.SideWidth}×{layout.Height - DoorLayout.Profile - DoorLayout.Threshold}", "сатинат");
        if (layout.HasTransom)
            Row($"{model.Code}.400", "Фрамуга, стеклопакет 4-16-4", 1, $"{layout.Width - 2 * DoorLayout.Profile}×{DoorLayout.TransomHeight}", "");
        Row($"{model.Code}.500", $"Ручка {handle.Series}, {handle.Name}", 1, handle.LengthMm > 0 ? $"L {handle.LengthMm}" : "", handle.Spec);
        Row($"{model.Code}.510", "Замок", 1, "", lockOption.Name);
        Row($"{model.Code}.520", "Петли", cfg.HingeCount, "", $"{hinges.Name}, RAL {cfg.FrameSpec.HingeColor}" +
            (cfg.FrameSpec.FemaleHingeColor != cfg.FrameSpec.HingeColor ? $", мама RAL {cfg.FrameSpec.FemaleHingeColor}" : ""));
        Row($"{model.Code}.600", "Порог алюминиевый", 1, $"{layout.Width - 2 * DoorLayout.Profile}×{DoorLayout.Threshold}", "анодирование");
        Row("", "Наличник", 1, "", $"{architrave.Name}, {architrave.Code}");
        Row("", "Конструкция", 1, "", ConstructionText.ReportRow(cfg.FrameSpec));
        Row("", "Открывание", 1, "", $"петли {(cfg.Hinge == HingeSide.Left ? "слева" : "справа")}, {cfg.HingeCount} шт., {(cfg.Swing == SwingDirection.Inward ? "внутрь" : "наружу")}");

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }
}
