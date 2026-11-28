using System.IO;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Заказ (JSON) и спецификация с типом конструкции: старые заказы с цветом рамы из «Отделки» открываются,
/// цвет рамы — ближайшая порошковая краска.</summary>
public class ConstructionExportTests
{
    private static string Temp(string ext) => Path.Combine(Path.GetTempPath(), $"fdd-{Guid.NewGuid():N}{ext}");

    // Ловит: старый заказ теряет цвет рамы или не открывается
    [Fact]
    public void Load_LegacyFrameFinish_MapsToNearestPowderColor()
    {
        string path = Temp(".json");
        try
        {
            File.WriteAllText(path, "{ \"ModelCode\": \"ДМ-103\", \"WidthMm\": 960, \"FrameFinishId\": \"ral9005\" }");
            var cfg = ExportService.ReadConfiguration(path);
            Assert.Equal("9005", cfg.FrameSpec.FrameColor);
            Assert.Equal(960, cfg.WidthMm);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SaveLoad_RoundTripsConstruction()
    {
        string path = Temp(".json");
        try
        {
            var cfg = new DoorConfiguration
            {
                FrameSpec = new FrameConstruction { SillHeight = 23, SillMaterial = SillMaterial.Stainless, FrameColor = "3590" }.WithSill(23, new(1.5, 0)),
                ArchitraveFinishId = "oak",
            };
            ExportService.WriteConfiguration(path, cfg);
            var back = ExportService.ReadConfiguration(path);
            Assert.Equal(cfg.FrameSpec, back.FrameSpec);
            Assert.Equal("oak", back.ArchitraveFinishId);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Bom_HasConstructionRow()
    {
        string path = Temp(".csv");
        try
        {
            var cfg = new DoorConfiguration { FrameSpec = new FrameConstruction { SillHeight = 33 } };
            ExportService.WriteBom(path, cfg);
            Assert.Contains("Конструкция;1;;" + ConstructionText.ReportRow(cfg.FrameSpec), File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AsFinish_PowderColorAsRalFinish()
    {
        var f = PowderColors.AsFinish("7024");
        Assert.Equal("RAL 7024", f.Code);
        Assert.Equal(FinishKind.Ral, f.Kind);
    }
}
