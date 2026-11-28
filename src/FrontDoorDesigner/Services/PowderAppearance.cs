using System;
using System.Globalization;
using System.IO;
using System.Linq;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Services;

/// <summary>Внешние виды порошковой краски для SolidWorks (.p2m). Основа — стандартный «dark powdercoat»
/// (painted\powder coat): цвет col1, шероховатость 0,92, рельеф порошка. Цветовая текстура шаблона убирается —
/// иначе она перекрывает цвет. Шагрень — рельеф шаблона, муар — крупнее, матовая — без рельефа.</summary>
public static class PowderAppearance
{
    public const string TemplatePath = @"data\graphics\Materials\painted\powder coat\dark powdercoat.p2m";
    public const string StainlessPath = @"data\graphics\Materials\metal\steel\satin finish stainless steel.p2m";
    public const string GoldPath = @"data\graphics\Materials\metal\gold\polished gold.p2m";

    public static string Build(string template, PowderColor color)
    {
        var (r, g, b) = PowderColors.Rgb(color.Hex);
        string Unit(int v) => (v / 255.0).ToString("0.000000", CultureInfo.InvariantCulture);
        var lines = template.Replace("\r\n", "\n").Split('\n')
            .Where(l => !l.Contains("\"color_texname\""))
            .Where(l => color.Texture != PowderTexture.Matte || !(l.StartsWith("\"bumpTexture\"") || l.Contains("\"bump_file_texture\"")))
            .Select(l =>
                l.StartsWith("\"col1\"") ? $"\"col1\" {Unit(r)} {Unit(g)} {Unit(b)}" :
                l.StartsWith("\"bumpStrength\"") ? $"\"bumpStrength\" {Bump(color.Texture)}" :
                l.StartsWith("\"roughness\"") ? "\"roughness\" 0.92" : l);
        return string.Join("\n", lines);
    }

    private static string Bump(PowderTexture t) => t switch
    {
        PowderTexture.Moire => "0.003",
        PowderTexture.Matte => "0",
        _ => "0.001",
    };

    /// <summary>Создаёт недостающие «RAL {код}.p2m», «Нержавейка.p2m» и «Золото.p2m» (подшипник петли); существующие
    /// не трогает (пользователь мог подправить оттенок). Возвращает число созданных файлов.</summary>
    public static int EnsureFiles(string appearanceDir, string swInstallDir) => EnsureFiles(new AppearanceFolders(appearanceDir, appearanceDir), swInstallDir);

    /// <summary>RAL — в папке красок, нержавейка и золото — в папке материалов.</summary>
    public static int EnsureFiles(AppearanceFolders folders, string swInstallDir)
    {
        string appearanceDir = folders.Paint;
        Directory.CreateDirectory(appearanceDir);
        Directory.CreateDirectory(folders.Material);
        int created = 0;
        string template = File.ReadAllText(Path.Combine(swInstallDir, TemplatePath));
        foreach (var color in PowderColors.All)
        {
            string path = ConstructionPlan.AppearanceFile(appearanceDir, color.Code);
            if (File.Exists(path)) continue;
            File.WriteAllText(path, Build(template, color));
            created++;
        }
        foreach (var (file, source) in new[] { (ConstructionPlan.StainlessFile(folders.Material), StainlessPath), (ConstructionPlan.GoldFile(folders.Material), GoldPath) })
        {
            if (File.Exists(file)) continue;
            File.Copy(Path.Combine(swInstallDir, source), file);
            created++;
        }
        return created;
    }
}
