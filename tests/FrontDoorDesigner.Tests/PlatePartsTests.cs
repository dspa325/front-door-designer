using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Пластины рамы (58×32,5, 58×100, 58×140): какие размеры детали правятся и куда пишется правка.</summary>
public class PlatePartsTests
{
    // Ловит: пластина правится не тем размером детали (подписи и имена — по модели S63)
    [Fact]
    public void Plates_list_their_part_dimensions()
    {
        Assert.Equal(new[] { "58×32,5", "58×100", "58×140" }, PlateParts.All.Select(p => p.Title));
        var p100 = PlateParts.All.Single(p => p.Title == "58×100");
        Assert.Equal("Пластина.SLDPRT", p100.File);
        Assert.Equal("58x100", p100.Configuration);
        Assert.True(p100.SheetMetal);
        Assert.Equal("D2@Базова кромка1", p100.Dims.Single(d => d.Key == "plate.length").Dimension);
        Assert.Equal("D1@Основа 58x32.5", PlateParts.All[0].Dims.Single(d => d.Key == "plate.thickness").Dimension);
    }

    // Ловит: повторная правка того же размера добавляет вторую запись (в модель уходили бы оба значения по очереди)
    [Fact]
    public void Editing_a_dimension_again_replaces_it()
    {
        var c = PlateParts.WithDimension(new FrameConstruction(), "Пластина-58x100.SLDPRT", "D2@Базова кромка1", 110);
        c = PlateParts.WithDimension(c, "Пластина-58x100.SLDPRT", "D2@Базова кромка1", 120);
        c = PlateParts.WithDimension(c, "Пластина-58x100.SLDPRT", "D1@Ескіз1", 60);

        Assert.Equal(2, c.PartEdits.Count);
        Assert.Equal(120, c.PartEdits.Single(d => d.Dimension == "D2@Базова кромка1").ValueMm);
    }

    // Ловит: Ø пальца петли меняет только палец — отверстия в корпусе и подшипнике остаются прежними, палец не входит
    [Fact]
    public void Pin_diameter_changes_the_pin_and_both_bores()
    {
        var pin = HingeParts.Male.Single(d => d.Key == "pin.diameter");
        var w = ConstructionPlan.For(63, PlateParts.WithDimension(new FrameConstruction(), pin, 12), "x");

        Assert.Contains(w.Dimensions, d => d.Part == "Палець.SLDPRT" && d.Dimension == "D1@Ескіз1" && d.ValueMm == 12);
        Assert.Contains(w.Dimensions, d => d.Part == "Петля.SLDPRT" && d.Dimension == "D1@Ескіз2" && d.ValueMm == 12);
        Assert.Contains(w.Dimensions, d => d.Part == "Підшипник.SLDPRT" && d.Dimension == "D1@Ескіз2" && d.ValueMm == 12);
    }

    // Ловит: правка левой (зеркальной) петли уходит в зеркало, у которого нет размеров
    [Theory]
    [InlineData("Блок-петлів-ліва-папа-1/Петля-папа-ліва-1/Петля-ліва-1", "Петля.SLDPRT")]
    [InlineData("Блок-петлів-права-папа-1/Петля-папа-1/Палець-1", "Палець.SLDPRT")]
    [InlineData("Блок-петлів-ліва-папа-1/Петля-папа-ліва-1/Підшипник-лівий-1", "Підшипник.SLDPRT")]
    [InlineData("Блок-петлів-ліва-мама-1/Петля-мама-ліва-1/Петля-ліва-мама-1", null)]
    public void Hinge_mesh_edits_the_right_part(string mesh, string? file) => Assert.Equal(file, HingeParts.FileOf(mesh));

    // Ловит: правка пластины не доходит до записи в модель (ни размер, ни толщина листа)
    [Fact]
    public void Plate_edits_are_written()
    {
        var c = PlateParts.WithDimension(new FrameConstruction(), "Пластина-58x140.SLDPRT", "D2@Базова кромка1", 150);
        c = PlateParts.WithSheet(c, "Пластина-58x140.SLDPRT", 1.5);
        var w = ConstructionPlan.For(63, c, "x");

        // правка, сохранённая по старому файлу, уходит в общую деталь и её конфигурацию
        Assert.Contains(w.Dimensions, d => d.Part == "Пластина.SLDPRT" && d.Configuration == "58x140" && d.Dimension == "D2@Базова кромка1" && d.ValueMm == 150);
        Assert.Contains(w.Sheets, s => s.Part == "Пластина.SLDPRT" && s.ThicknessMm == 1.5);
    }
}
