using System.Windows;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Размеры пластины и петли на картинке: каждый размер SolidWorks — на своём месте детали (по значению).</summary>
public class PartDimensionsTests
{
    // пластина 58×140 как в модели: отверстия Ø10 в 25 от торцов, 19 и 37 от края, полка 10 у края V = 58
    private static PartShape Plate140() => new(new Point3D(), new Vector3D(1, 0, 0), new Vector3D(0, 1, 0), new Vector3D(0, 0, 1), 140, 58, 10,
        [new(new Point(25, 19), 10), new(new Point(25, 37), 10), new(new Point(115, 19), 10), new(new Point(115, 37), 10)], FlangeV: 57);

    // размеры пластины с отверстиями — ключи как в PlateParts (у 58×140 в общей детали размеров отверстий нет: эскиз по координатам)
    private static readonly IReadOnlyList<PartDim> Dims140 =
        [.. new[] { "plate.width", "plate.length", "plate.flange", "plate.hole", "plate.holes.step", "plate.holes.edge", "plate.holes.end" }
            .Select(k => new PartDim(k, "Пластина.SLDPRT", k, "58x140"))];

    private static readonly double[] Values140 = [58, 140, 10, 10, 18, 19, 25];   // как у PlateParts (ширина, длина, полка, Ø, шаг, край, торец)

    // Ловит: размер встаёт не на ту линию (ширина на длину, шаг на расстояние до края)
    [Fact]
    public void Plate_dimensions_land_on_their_geometry()
    {
        var lines = PartDimensions.Plate(Plate140(), Dims140, Values140);
        var s = Plate140();
        Point3D L(Point3D p) => s.ToLocal(p);
        PartDimLine Of(string key) => lines.Single(l => Dims140[l.Dim].Key == key);

        Assert.Equal(7, lines.Count);
        Assert.Equal(140, Math.Abs(L(Of("plate.length").B).X - L(Of("plate.length").A).X), 2);
        Assert.Equal(58, Math.Abs(L(Of("plate.width").B).Y - L(Of("plate.width").A).Y), 2);
        Assert.Equal(10, Math.Abs(L(Of("plate.flange").B).Z - L(Of("plate.flange").A).Z), 2);
        Assert.Equal(18, (L(Of("plate.holes.step").B) - L(Of("plate.holes.step").A)).Length, 2);
        // от торца — вдоль пластины, от края — поперёк
        Assert.Equal(25, Math.Abs(L(Of("plate.holes.end").B).X - L(Of("plate.holes.end").A).X), 2);
        Assert.Equal(19, Math.Abs(L(Of("plate.holes.edge").B).Y - L(Of("plate.holes.edge").A).Y), 2);
    }

    // Ловит: размер, которого нет в геометрии (не прочитался или внутри детали), рисуется где попало
    [Fact]
    public void Unmatched_dimension_is_not_drawn()
    {
        var values = Values140.ToArray();
        values[4] = double.NaN;   // шаг не прочитан
        values[5] = 23;           // такого расстояния до края нет (21 — есть: от отверстия до дальнего края)
        var lines = PartDimensions.Plate(Plate140(), Dims140, values);
        Assert.DoesNotContain(lines, l => Dims140[l.Dim].Key is "plate.holes.step" or "plate.holes.edge");
    }

    // Ловит: на маленькой картинке в панели — все размеры (там место только для габарита)
    [Fact]
    public void Only_length_and_width_are_overall()
    {
        var overall = PartDimensions.Plate(Plate140(), Dims140, Values140).Where(l => l.Overall).Select(l => Dims140[l.Dim].Key);
        Assert.Equal(["plate.length", "plate.width"], overall.Order());
    }
}
