using System.Linq;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Пластины — одна деталь библиотеки «Пластина.SLDPRT» с конфигурациями «58x32.5», «58x100», «58x140» (пользователь,
/// 25.11.2026: «Пластины (в имени убрать размер)», «Да, объедини»). Вид пластины — конфигурация, а не файл. Пластины — компоненты
/// главной сборки «Дизайнер» (пользователь, 25.11.2026: «убери их из внутри подсборок стоек … пластины в главной сборке»),
/// в папке «Бібліотека» → «Пластини», имена «Пластина-1 … -23».</summary>
public class PlateLibraryTests
{
    private const string File = "Пластина.SLDPRT", Top = "Дизайнер.SLDASM";
    private static PlatePart Plate(string title) => PlateParts.All.Single(p => p.Title == title);

    // Ловит: пластины по-прежнему ищутся в трёх старых файлах, которых больше нет
    [Fact]
    public void All_plates_are_one_file_with_a_configuration_each()
    {
        Assert.All(PlateParts.All, p => Assert.Equal(File, p.File));
        Assert.Equal(new[] { "58x32.5", "58x100", "58x140" }, PlateParts.All.Select(p => p.Configuration));
    }

    // Ловит: размер пластины пишется во все конфигурации детали — длина 58×100 меняет и 58×140
    [Fact]
    public void Every_plate_dimension_is_written_into_its_own_configuration()
    {
        foreach (var p in PlateParts.All)
            Assert.All(p.Dims.SelectMany(d => d.Targets), t => { Assert.Equal(File, t.File); Assert.Equal(p.Configuration, t.Configuration); });
        var c = PlateParts.WithDimension(new FrameConstruction(), Plate("58×140").Dims.Single(d => d.Key == "plate.length"), 150);
        var w = ConstructionPlan.For(63, c, "x");
        Assert.Contains(new PartDimension(File, "D2@Базова кромка1", 150, "58x140"), w.Dimensions);
    }

    // Ловит: один и тот же размер («длина») у двух пластин считается одной правкой — вторая затирает первую
    [Fact]
    public void Same_dimension_in_two_configurations_is_two_edits()
    {
        var c = PlateParts.WithDimension(new FrameConstruction(), Plate("58×100").Dims.Single(d => d.Key == "plate.length"), 110);
        c = PlateParts.WithDimension(c, Plate("58×140").Dims.Single(d => d.Key == "plate.length"), 150);
        c = PlateParts.WithDimension(c, Plate("58×100").Dims.Single(d => d.Key == "plate.length"), 120);
        Assert.Equal(2, c.PartEdits.Count);
        Assert.Equal(120, c.PartEdits.Single(d => d.Configuration == "58x100").ValueMm);
        Assert.Equal(150, c.PartEdits.Single(d => d.Configuration == "58x140").ValueMm);
    }

    // Ловит: правки, сохранённые до объединения (по старым файлам), уходят в модель как есть — «нет файла» при каждой записи;
    // размеры, которых в новой детали нет (отверстия 58×140, ширина и длина 58×32,5), пишутся и дают ошибку
    [Fact]
    public void Edits_saved_for_the_old_files_follow_the_plates_into_the_library()
    {
        var c = new FrameConstruction
        {
            PartEdits =
            [
                new PartDimension("Пластина-58x100.SLDPRT", "D2@Базова кромка1", 110),
                new PartDimension("Пластина-58x140.SLDPRT", "D2@Ескіз1", 60),            // ширина: в старом файле D2, в общей детали D1
                new PartDimension("Пластина-58x140.SLDPRT", "D1@Ескіз1", 12),            // полка: наоборот
                new PartDimension("Пластина-58x140.SLDPRT", "D4@Ескіз6", 20),            // шаг отверстий — такого размера больше нет
                new PartDimension("Пластина-58x32.5.SLDPRT", "D1@Основа", 1.5),
                new PartDimension("Пластина-58x32.5.SLDPRT", "D2@Ескіз1", 35),           // длина — такого размера больше нет
                new PartDimension("Палець.SLDPRT", "D1@Ескіз1", 12),
            ],
            PartSheets = [new SheetThickness("Пластина-58x140.SLDPRT", 1.5)],
        };
        var w = ConstructionPlan.For(63, c, "x");
        Assert.Contains(new PartDimension(File, "D2@Базова кромка1", 110, "58x100"), w.Dimensions);
        Assert.Contains(new PartDimension(File, "D1@Ескіз1", 60, "58x140"), w.Dimensions);
        Assert.Contains(new PartDimension(File, "D2@Ескіз1", 12, "58x140"), w.Dimensions);
        Assert.Contains(new PartDimension(File, "D1@Основа 58x32.5", 1.5, "58x32.5"), w.Dimensions);
        Assert.Contains(new PartDimension("Палець.SLDPRT", "D1@Ескіз1", 12), w.Dimensions);
        Assert.DoesNotContain(w.Dimensions, d => d.Part.StartsWith("Пластина-58"));
        Assert.DoesNotContain(w.Dimensions, d => d.Dimension.Contains("Эскиз6") || (d.Configuration == "58x32.5" && d.Dimension.Contains("Эскиз1")));
        Assert.Contains(new SheetThickness(File, 1.5), w.Sheets);
        Assert.DoesNotContain(w.Sheets, s => s.Part.StartsWith("Пластина-58"));
    }

    private static RawMesh M(string name) => new(name, [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], System.Windows.Media.Colors.Gray, 1);

    // Ловит: картинка пластины ищет её внутри стоек, где пластин больше нет, или берёт пластину другого вида;
    // одноимённый компонент внутри чужой подсборки — не пластина рамы 63
    [Fact]
    public void Plates_are_top_level_components_of_the_main_assembly()
    {
        var scene = new[]
        {
            M("Пластина-1"), M("Пластина-14"), M("Пластина-15"),
            M("2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-верхня-2-ПК-100-мм-1/Пластина-1"),
        };
        Assert.Equal(["Пластина-1"], PartMeshes.Plate(scene, Plate("58×32,5")).Select(m => m.Name));
        Assert.Equal(["Пластина-14"], PartMeshes.Plate(scene, Plate("58×100")).Select(m => m.Name));
        Assert.Equal(["Пластина-15"], PartMeshes.Plate(scene, Plate("58×140")).Select(m => m.Name));
    }

    // Ловит: пластина приписана не к своему виду или пропущена — 23 пластины: 11 × 58×32,5, 8 × 58×100, 4 × 58×140
    [Fact]
    public void Every_plate_instance_belongs_to_exactly_one_kind()
    {
        var names = PlateParts.All.SelectMany(p => p.Instances).ToList();
        Assert.Equal(Enumerable.Range(1, 23).Select(n => $"Пластина-{n}"), names.OrderBy(n => int.Parse(n[(n.IndexOf('-') + 1)..])));
        Assert.Equal(new[] { 11, 8, 4 }, PlateParts.All.Select(p => p.Instances.Count));
    }

    // Ловит: смена стороны двери гасит и включает пластины в подсборках стоек, где их больше нет, — компоненты не находятся
    [Theory]
    [InlineData(HingeSide.Left)]
    [InlineData(HingeSide.Right)]
    public void Side_switch_finds_the_plates_in_the_main_assembly(HingeSide side)
    {
        var plan = FrameSide.Plan(63, side);
        bool left = side == HingeSide.Left;
        Assert.DoesNotContain(plan, s => s.Component.StartsWith("Пластина-") && s.Assembly != Top);
        // 58×32,5 вверху и внизу стоек: замковая и петлевая
        Assert.All(new[] { 12, 13, 22, 23 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", left), plan));
        Assert.All(new[] { 7, 8, 17, 18 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", !left), plan));
        // 58×100: три замковой стойки и одна петлевой
        Assert.All(new[] { 9, 10, 11, 19 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", left), plan));
        Assert.All(new[] { 2, 5, 6, 14 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", !left), plan));
        // 58×140 у петель
        Assert.All(new[] { 20, 21 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", left), plan));
        Assert.All(new[] { 15, 16 }, n => Assert.Contains(new ComponentSwitch(Top, $"Пластина-{n}", !left), plan));
        // три пластины верхней стойки стоят при любой стороне
        Assert.DoesNotContain(plan, s => s.Component is "Пластина-1" or "Пластина-3" or "Пластина-4");
    }

    // Ловит: при переводе стороны конфигурациями пластины главной сборки остаются на прежней стороне
    [Fact]
    public void Plates_switch_with_the_top_level_hardware_when_the_side_goes_by_configurations()
    {
        var plan = FrameSide.ConfigPlan(63, HingeSide.Left)!;
        Assert.Contains(new ComponentSwitch(Top, "Пластина-19", true), plan.Rest);
        Assert.Contains(new ComponentSwitch(Top, "Пластина-14", false), plan.Rest);
    }
}
