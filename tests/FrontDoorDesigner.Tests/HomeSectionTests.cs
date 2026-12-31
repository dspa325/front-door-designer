using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Xml.Linq;
using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;
using FrontDoorDesigner.Views;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Нижний ряд главного экрана, линии от двери и быстрая смена замков (31.12.2026).</summary>
public class HomeSectionTests
{
    // коробка мм → сетка в метрах: передняя и задняя грани
    private static RawMesh Box(string name, double x0, double x1, double y0, double y1, double z0 = 100, double z1 = 120)
    {
        Point3D P(double x, double y, double z) => new(x / 1000, y / 1000, z / 1000);
        var t = new List<Point3D>
        {
            P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y0, z1), P(x1, y1, z1), P(x0, y1, z1),
            P(x0, y0, z0), P(x1, y1, z0), P(x1, y0, z0), P(x0, y0, z0), P(x0, y1, z0), P(x1, y1, z0),
        };
        return new RawMesh(name, t, Colors.Gray, 1, Oriented: true);
    }

    private static FittedModel Door(params RawMesh[] extra) => Fitted(new[]
    {
        Box("Накладки-1/Зовнішня-1", -434, 436, 11, 2006, 145, 155),
        Box("Накладки-1/Внутрішня-1", -417, 418, 14, 1989, 75, 85),
        Box("Осн. замок-1/Замок (цил.) KALE 252-1/Корпус замка", -416, -309, 853, 1063),
        Box("Осн. замок-1/Замок (цил.) KALE 252-1/Планка замка", -419, -416, 808, 1108),
        Box("Осн. замок-1/К-Осн.-замок-2/K-252-1", -440, -300, 700, 1200),
        Box("Комплект-SAP-101-13-1/Накладка-SAP-зовнішня-1", -386, -331, 860, 915, 155, 164),
        Box("S.A.P. 206-1/Накладка-SAP-206-зовнішня-1", -393, -341, 1310, 1379, 155, 164),
        Box("Комплект-ручок-SAP-527-1/Ручка-SAP-527-Priorita-1", -385, -246, 955, 1008, 155, 219),
        Box("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/Блок-петлів-мама-1/Петля-мама-1/Петля-мама-1", 438, 458, 100, 190),
        Box("2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Блок-петлів-папа-1/Петля-папа-1/Петля-папа-1", 438, 458, 190, 240),
        Box("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/Блок-петлів-мама-1/Петля-мама-2/Петля-мама-1", 438, 458, 1480, 1570),
        Box("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/Блок-петлів-мама-1/Петля-мама-3/Петля-мама-1", 438, 458, 1850, 1940),
        Box("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/2-ПК-100-мм-порог-20-мм-1", -435, 436, 11, 2006, 85, 145),
        Box("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/Лижа-1", -430, -400, 80, 1980, 90, 110),
        Box("Лиштва-1/Лиштва-верхня-1", -517, 517, 2010, 2089, 146, 156),
        Box("Лиштва-1/Лиштва-суцільна-1", -517, -438, 10, 2010, 146, 156),
        Box("Лиштва-1/Лиштва-під-петлі-1", 438, 517, 10, 2010, 146, 156),
    }.Concat(extra));

    private static FittedModel Fitted(IEnumerable<RawMesh> meshes) => new(meshes.ToList(), 1034, 2089, 219);

    private static readonly RawMesh Lever = Box("Доп. замок-1/Замок (сув.) S.A.P 10.01-1/Корпус замка", -417, -335, 1328, 1413);

    // Ловит: линия уходит не к той детали — накладки двух замков перепутаны, петли не разделены по высоте, боковая лиштва принята за верхнюю,
    // вместо замка взята его рамка-вырез (К-252)
    [Fact]
    public void Parts_are_found_by_the_model_itself()
    {
        var parts = DoorParts.Of(Door(Lever));

        Assert.True(parts.LockOnLeft);
        Assert.Equal(3, parts.HingeCount);
        Assert.Equal("S.A.P. 206-1", parts[DoorPart.ExtraPlate]!.Component);
        Assert.Equal("Комплект-SAP-101-13-1", parts[DoorPart.MainPlate]!.Component);
        Assert.Equal(958, parts[DoorPart.MainLock]!.Center.Y * 1000, 3);
        Assert.Equal(1895, parts[DoorPart.HingeTop]!.Center.Y * 1000, 3);
        Assert.Equal(170, parts[DoorPart.HingeBottom]!.Center.Y * 1000, 3);   // «мама» и «папа» — одна петля
        Assert.True(parts[DoorPart.TrimTop]!.Box.SizeX > 1);
        Assert.True(parts[DoorPart.TrimLock]!.Center.X < 0 && parts[DoorPart.TrimHinge]!.Center.X > 0);
        Assert.Equal("2-ПК-100-мм-порог-20-мм-1", parts[DoorPart.Leaf]!.Component);
        Assert.Null(parts[DoorPart.Latch]);
    }

    // Ловит: без доп. замка его линия остаётся или накладка основного становится накладкой доп. замка
    [Fact]
    public void Missing_lock_has_no_line()
    {
        var parts = DoorParts.Of(Door());
        var lines = HomeCallouts.For(HomeSection.Locks, parts, new HomeFacts("2 ПК 100 мм", 10, 10, 80, 60, false), Strings.Instance);

        Assert.DoesNotContain(lines, l => l.Part == DoorPart.ExtraLock);
        Assert.Contains(lines, l => l.Part == DoorPart.MainLock);
        Assert.Equal(LockKind.None, LockChoice.Installed(LockPlace.Extra, null)!.Kind);
        Assert.Null(DoorParts.Of(null)[DoorPart.MainLock]);
    }

    // Ловит: на карточке отмечен не тот замок — KALE 257 цилиндровый и сувальдный называются одинаково
    [Theory]
    [InlineData(LockPlace.Main, "Замок (цил.) KALE 252-1", "KALE 252")]
    [InlineData(LockPlace.Main, "Замок (цил.) S.A.P 12.11-1", "S.A.P 12.11")]
    [InlineData(LockPlace.Extra, "Замок (цил.) KALE 257-1", "KALE 257")]
    [InlineData(LockPlace.Extra, "Замок (сув.) KALE 257-1", "Замок (сув.) KALE 257")]
    [InlineData(LockPlace.Extra, "Замок (сув.) S.A.P 10.01-1", "S.A.P 10.01")]
    public void Installed_lock_is_recognised(LockPlace place, string component, string configuration) =>
        Assert.Equal(configuration, LockChoice.Installed(place, component)!.Configuration);

    // Ловит: сменили замок — и он остался без накладки (115 только под цилиндр, 215 только под сувальдный)
    [Theory]
    [InlineData(206, LockKind.Cylinder, true)]
    [InlineData(206, LockKind.Lever, true)]
    [InlineData(115, LockKind.Lever, false)]
    [InlineData(1150, LockKind.Lever, false)]
    [InlineData(215, LockKind.Cylinder, false)]
    [InlineData(2150, LockKind.Cylinder, false)]
    [InlineData(2150, LockKind.Lever, true)]
    [InlineData(1, LockKind.Cylinder, true)]
    public void Plate_must_fit_the_new_lock(int plate, LockKind kind, bool fits) => Assert.Equal(fits, LockChoice.PlateFits(plate, kind));

    [Theory]
    [InlineData("2 ПК 100 мм · поріг 57", true)]
    [InlineData("2 ПК 63 мм", false)]
    [InlineData("2 ПК 90 мм", false)]
    [InlineData("3 ПК 100 мм", true)]
    [InlineData("3 ПК 120 мм", true)]
    [InlineData(null, false)]
    public void Locks_change_only_where_cuts_follow_them(string? type, bool can) => Assert.Equal(can, LockChoice.CanSwap(type));

    [Theory]
    [InlineData("Комплект-SAP-101-13-1", "S.A.P. 101-13")]
    [InlineData("S.A.P. 206-1", "S.A.P. 206")]
    [InlineData("Комплект-SAP-215-Cuadro-BLACK-1", "S.A.P. 215")]
    [InlineData("Комплект-ручок-SAP-527-1", "S.A.P. 527")]
    [InlineData("Ручка скоба-2", "Ручка скоба")]
    public void Kit_is_called_by_its_number(string component, string name) => Assert.Equal(name, HardwareNames.Kit(component));

    [Theory]
    [InlineData("2 ПК 100 мм · поріг 57", "57")]
    [InlineData("2 ПК 100 мм · поріг 20 · 15°", "20 · 15°")]
    [InlineData("2 ПК 63 мм", null)]
    public void Sill_is_read_from_the_type_name(string type, string? sill) => Assert.Equal(sill, HomeCallouts.SillOf(type));

    // Ловит: щелчок по детали двери открывает чужой раздел
    [Theory]
    [InlineData("Комплект-SAP-101-13-1/Накладка-SAP-зовнішня-1", HomeSection.Armor)]
    [InlineData("Комплект-ручок-SAP-527-1/Ручка-SAP-527-Priorita-1", HomeSection.Handle)]
    [InlineData("Накладки-1/Зовнішня-1", HomeSection.Mdf)]
    [InlineData("Лиштва-1/Лиштва-верхня-1", HomeSection.Trim)]
    [InlineData("2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Блок-петлів-папа-1/Петля-папа-1/Петля-папа-1", HomeSection.Hinges)]
    [InlineData("2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-верхня-1", HomeSection.Frame)]
    [InlineData("2-ПК-100-мм-1/Полотно-2-ПК-100-мм-1/2-ПК-100-мм-порог-20-мм-1", HomeSection.Leaf)]
    [InlineData(null, HomeSection.Overview)]
    public void Click_on_a_part_opens_its_section(string? mesh, HomeSection section) => Assert.Equal(section, HomeCallouts.SectionOf(mesh));

    // Ловит: подписи налезают друг на друга (ручка и накладка рядом) или выходят из отведённого места
    [Theory]
    [InlineData(new[] { 400.0, 404, 420 }, 100, 600)]
    [InlineData(new[] { 90.0, 95, 610, 615 }, 100, 600)]
    [InlineData(new[] { 300.0 }, 100, 600)]
    [InlineData(new[] { 420.0, 400, 404, 410, 415, 402, 401, 399 }, 100, 400)]
    public void Labels_do_not_overlap(double[] anchors, double top, double bottom)
    {
        var y = LabelLayout.Place(anchors, top, bottom, 84);
        double gap = anchors.Length > 1 ? Math.Min(84, (bottom - top) / (anchors.Length - 1)) : 0;
        var order = Enumerable.Range(0, anchors.Length).OrderBy(i => anchors[i]).Select(i => y[i]).ToArray();

        Assert.All(y, v => Assert.InRange(v, top - 0.001, bottom + 0.001));
        for (int i = 1; i < order.Length; i++) Assert.True(order[i] - order[i - 1] >= gap - 0.001);
    }

    // Ловит: точка линии не на детали — экранная точка считается не так, как рамка двери
    [Fact]
    public void Front_point_agrees_with_the_door_frame()
    {
        var (distance, targetY) = ViewAngles.ShowroomCamera(30, 1.86, 0.1);
        var door = ViewAngles.DoorRect(0.96, 2.05, distance, targetY, 30, 1536, 824);
        var top = ViewAngles.FrontPoint(new Point3D(-0.48, 2.05, 0), distance, 0, targetY, 30, 1536, 824);
        var bottom = ViewAngles.FrontPoint(new Point3D(0.48, 0, 0), distance, 0, targetY, 30, 1536, 824);

        Assert.InRange(top.X, door.Left - 1, door.Left + 1);
        Assert.InRange(top.Y, door.Top - 1, door.Top + 1);
        Assert.InRange(bottom.X, door.Right - 1, door.Right + 1);
        Assert.InRange(bottom.Y, door.Bottom - 1, door.Bottom + 1);
    }

    // Ловит: контур детали — путаница треугольников вместо её края
    [Fact]
    public void Outline_of_a_box_is_its_four_edges()
    {
        var drawing = PartOutline.Of(new[] { Lever }, new Point3D(-0.376, 1.3705, 0));
        var lines = PathGeometry.CreateFromGeometry(drawing.Lines);

        Assert.Equal(4, lines.Figures.Sum(f => f.Segments.Sum(s => s is PolyLineSegment p ? p.Points.Count : 1)));
        Assert.Equal(82, drawing.Lines.Bounds.Width, 1);
        Assert.Equal(85, drawing.Fill.Bounds.Height, 1);
    }

    // Ловит: у значка нет рисунка, раздела нет среди текстов на одном из языков
    [Fact]
    public void Every_section_has_an_icon_and_a_name()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var keys = XDocument.Load(Path.Combine(Source(), "Themes", "Icons.xaml")).Descendants().Select(e => (string?)e.Attribute(x + "Key")).ToHashSet();

        Assert.Equal(10, HomeSectionInfo.All.Count);
        Assert.All(HomeSectionInfo.All, s =>
        {
            Assert.Contains(s.IconKey, keys);
            Assert.Contains(s.DetailsKey, keys);
            Assert.NotEqual(s.TextKey, Strings.Instance[s.TextKey]);
        });
    }

    // Ловит: у карточки нет картинки или у замка нет контура — на экране он не сменится сразу
    [Fact]
    public void Every_lock_has_a_picture_and_an_outline()
    {
        string folder = Path.Combine(Source(), "Assets", "hardware");
        var shapes = JsonSerializer.Deserialize<Dictionary<string, LockShapes.Shape>>(File.ReadAllText(Path.Combine(folder, "locks.json")))!;
        var parts = DoorParts.Of(Door(Lever));
        Assert.All(LockChoice.Main.Concat(LockChoice.Extra).Where(o => o.Kind != LockKind.None), option =>
        {
            Assert.True(File.Exists(Path.Combine(folder, option.Picture + ".png")), option.Title);
            Assert.Equal(option, LockChoice.Installed(option.Place, shapes[option.Configuration].Component));
            var shown = LockShapes.With(parts, option, shapes[option.Configuration])[option.Place == LockPlace.Main ? DoorPart.MainLock : DoorPart.ExtraLock]!;
            // замок — у замкового края полотна, не дальше 15 см
            Assert.InRange(shown.Center.X * 1000, -480, -300);
            Assert.False(shown.Drawing!.Lines.IsEmpty());
        });
        Assert.Null(LockShapes.With(parts, LockChoice.Extra.Single(o => o.Kind == LockKind.None))[DoorPart.ExtraLock]);
    }

    // Ловит: в 3 ПК замок и накладка сразу после щелчка рисуются на месте двери 100, а не там, где они встанут
    [Fact]
    public void Drawn_lock_follows_the_door_it_stands_in()
    {
        var parts = DoorParts.Of(Door(Lever));
        var own = LockChoice.Installed(LockPlace.Extra, parts[DoorPart.ExtraLock]!.Component)!;
        var now = parts[DoorPart.ExtraLock]!.Center;
        double edge = parts[DoorPart.OuterMdf]!.Box.X * 1000;
        var shapes = new Dictionary<string, LockShapes.Shape> { [own.Configuration] = new("Замок-1", now.X * 1000 - edge - 17, now.Y * 1000 - 3, now.Z * 1000 + 21, 20, 200, "", "") };
        var shift = LockShapes.Shift(parts, LockPlace.Extra, shapes);
        Assert.Equal(17, shift.X, 3);
        Assert.Equal(3, shift.Y, 3);
        Assert.Equal(-21, shift.Z, 3);
        Assert.Equal(new System.Windows.Media.Media3D.Vector3D(), LockShapes.Shift(parts, LockPlace.Extra, new Dictionary<string, LockShapes.Shape>()));
    }

    private static string Source([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", "FrontDoorDesigner"));

    [Theory]
    [InlineData("S.A.P. 206-1", true)]
    [InlineData("Комплект-SAP-101-13-2", true)]
    [InlineData("Комплект-SAP-115-Cuadro-BLACK-1", true)]
    [InlineData("Осн. замок-1", false)]
    [InlineData("Доп. замок-1", false)]
    [InlineData("Засувка-1", false)]
    public void Only_plate_kits_leave_the_door_with_a_lock(string component, bool leaves) =>
        Assert.Equal(leaves, LockChoice.IsPlateKit(component));

    // Ловит: у накладки на двери не подсвечена её карточка — номер экземпляра или вариант «з чашкою» / «глибока» спутан с простым
    [Fact]
    public void Installed_plate_is_recognised()
    {
        Assert.All(PlateChoice.Main.Concat(PlateChoice.Extra), o => Assert.Equal(o, PlateChoice.Installed(o.Place, o.Component)));
        Assert.Null(PlateChoice.Installed(LockPlace.Main, null));
        Assert.Null(PlateChoice.Installed(LockPlace.Extra, "Комплект-SAP-102-25-старого-зразка-1"));
        Assert.Equal("S.A.P. 115, з чашкою", HomeCallouts.PlateName("Комплект-SAP-115-Cuadro-BLACK-з-чашкою-2", Strings.Instance));
        Assert.Equal("S.A.P. 206", HomeCallouts.PlateName("S.A.P. 206-1", Strings.Instance));
    }

    // Ловит: к замку предлагается накладка, которую уравнения модели к нему не поставят (замок останется голым), или нет «без накладки»
    [Theory]
    [InlineData(LockKind.Cylinder, "101 115 115c none")]
    [InlineData(LockKind.Lever, "206 215 215g none")]
    [InlineData(LockKind.None, "")]
    public void Plates_follow_the_kind_of_the_lock(LockKind kind, string keys)
    {
        var offered = PlateChoice.Extra.Where(o => PlateChoice.Fits(o, kind)).ToList();
        Assert.Equal(keys, string.Join(" ", offered.Select(o => o.Key)));
        Assert.All(offered, o => Assert.True(LockChoice.PlateFits(o.Number, kind)));
    }

    // Ловит: стиль лиштвы не узнан по двери или контур выбранного стиля не такой, каким его построит модель (замер 31.12.2026)
    [Theory]
    [InlineData(TrimChoice.OnTop, 1034, 2000)]
    [InlineData(TrimChoice.Between, 876, 2079)]
    [InlineData(TrimChoice.Mitre, 1034, 2079)]
    public void Trim_style_is_drawn_as_the_model_builds_it(string style, double top, double side)
    {
        var was = DoorParts.Of(Door());
        Assert.Equal(TrimChoice.OnTop, TrimShapes.StyleOf(was)!.Configuration);
        var option = TrimChoice.All.Single(o => o.Configuration == style);
        // из любого стиля в любой: размеры не накапливают ошибку
        foreach (var from in TrimChoice.All)
        {
            var parts = TrimShapes.With(TrimShapes.With(was, from), option);
            Assert.Equal(option, TrimShapes.StyleOf(parts));
            Assert.Equal(top, parts[DoorPart.TrimTop]!.Box.SizeX * 1000, 3);
            Assert.Equal(side, parts[DoorPart.TrimLock]!.Box.SizeY * 1000, 3);
            Assert.Equal(side, parts[DoorPart.TrimHinge]!.Box.SizeY * 1000, 3);
            Assert.Equal(10, parts[DoorPart.TrimHinge]!.Box.Y * 1000, 3);
            Assert.True(parts[DoorPart.TrimLock]!.Center.X < 0 && parts[DoorPart.TrimHinge]!.Center.X > 0);
        }
    }

    [Fact]
    public void Door_without_architrave_has_no_style() =>
        Assert.Null(TrimShapes.StyleOf(DoorParts.Of(Fitted(new[] { Box("Накладки-1/Зовнішня-1", -434, 436, 11, 2006) }))));

    // Ловит: у карточки накладки нет картинки, у накладки — контура, у замка — оси; контур встаёт мимо оси замка
    [Fact]
    public void Every_plate_has_a_picture_and_an_outline_on_the_lock_axis()
    {
        string folder = Path.Combine(Source(), "Assets", "hardware");
        var store = JsonSerializer.Deserialize<PlateShapes.Store>(File.ReadAllText(Path.Combine(folder, "plates.json")))!;
        var parts = DoorParts.Of(Door(Lever));
        foreach (var own in LockChoice.Main.Concat(LockChoice.Extra).Where(o => o.Kind != LockKind.None))
            foreach (var option in PlateChoice.For(own.Place).Where(o => PlateChoice.Fits(o, own.Kind)))
            {
                var part = option.Place == LockPlace.Main ? DoorPart.MainPlate : DoorPart.ExtraPlate;
                var shown = PlateShapes.With(parts, option, own, store)[part];
                if (option.Component is null) { Assert.Null(shown); continue; }
                Assert.True(File.Exists(Path.Combine(folder, option.Picture + ".png")), option.Key);
                Assert.Equal(option.Component, shown!.Component);
                // ось цилиндра/ключа проходит через накладку: по ширине посередине, по высоте не дальше 9 мм от середины (замер в двери 100)
                var axis = store.Axes[own.Configuration];
                Assert.InRange(shown.Center.X * 1000 - (parts[DoorPart.OuterMdf]!.Box.X * 1000 + axis[0]), -0.5, 0.5);
                Assert.InRange(shown.Center.Y * 1000 - axis[1], -9, 9);
                Assert.False(shown.Drawing!.Lines.IsEmpty());
                Assert.NotNull(shown.Drawing.Body);
            }
    }
}
