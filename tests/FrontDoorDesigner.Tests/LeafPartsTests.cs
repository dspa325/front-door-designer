using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Детали полотна (пользователь, 12.11.2026: «добавь детали полотна в приложение, в SolidWorks этих деталей пока нет»)
/// — по чертежу заказа №499 «Основні деталі дверного блоку 940×2080, полотно 820×1970 S55к для коробки ПБ-63 880×2050».
/// Габарит полотна — как в программе (ширина − 30, высота − порог − 7: 850×2000), полотно — на 30 меньше (820×1970); детали —
/// от полотна, поэтому при 960×2050 (по умолчанию) пересчитываются сами.</summary>
public class LeafPartsTests
{
    private static LeafPart Part(IReadOnlyList<LeafPart> parts, string key) => parts.Single(p => p.Key == key);

    // Ловит: детали не совпадают с чертежом заказа (880×2050, порог 43)
    [Fact]
    public void Sizes_match_the_order_drawing()
    {
        var parts = LeafParts.For(880, 2050, 43);
        Assert.Equal((1011.5, 2038.0), (Part(parts, "skin").LengthMm, Part(parts, "skin").WidthMm));
        Assert.Equal((818.5, 65.0), (Part(parts, "top").LengthMm, Part(parts, "top").WidthMm));
        Assert.Equal((813.5, 60.5), (Part(parts, "bottom").LengthMm, Part(parts, "bottom").WidthMm));
        Assert.Equal(787, Part(parts, "cover").LengthMm, 3);
        Assert.Equal(750, Part(parts, "ski").LengthMm, 3);
        Assert.Equal(1930, Part(parts, "ski.long").LengthMm, 3);
        Assert.Equal(785, Part(parts, "tie").LengthMm, 3);
        Assert.Equal((151.0, 100.0), (Part(parts, "lockbox").LengthMm, Part(parts, "lockbox").WidthMm));
        Assert.Equal((243.0, 100.0), (Part(parts, "lockbox.extra").LengthMm, Part(parts, "lockbox.extra").WidthMm));
        Assert.Equal((820.0, 1970.0), LeafParts.Body(880, 2050, 43));
    }

    // по умолчанию 960×2050: детали — от полотна 900×1970; развёртка обшивки — 1091,5 (как подпись в модели полотна)
    [Fact]
    public void Default_door_follows_the_leaf()
    {
        var parts = LeafParts.For(960, 2050, 43);
        Assert.Equal((900.0, 1970.0), LeafParts.Body(960, 2050, 43));
        Assert.Equal(1091.5, Part(parts, "skin").LengthMm, 3);
        Assert.Equal(898.5, Part(parts, "top").LengthMm, 3);
        Assert.Equal(893.5, Part(parts, "bottom").LengthMm, 3);
        Assert.Equal(867, Part(parts, "cover").LengthMm, 3);
        Assert.Equal(830, Part(parts, "ski").LengthMm, 3);
        Assert.Equal(865, Part(parts, "tie").LengthMm, 3);
        // порог ниже — полотно выше
        Assert.Equal(1990, LeafParts.Body(960, 2050, 23).Height, 3);
        Assert.Equal(1950, Part(LeafParts.For(960, 2050, 23), "ski.long").LengthMm, 3);
    }

    // профиль — как на чертеже: полки по порядку, размеры со звёздочкой — справочные (после гиба)
    [Fact]
    public void Profiles_follow_the_drawing()
    {
        var parts = LeafParts.For(880, 2050, 43);
        Assert.Equal(new[] { "15±0,5", "51,8*" }, Part(parts, "top").Profile.Select(s => s.Label));
        Assert.Equal(new[] { "15±0,5", "47,3*" }, Part(parts, "bottom").Profile.Select(s => s.Label));
        Assert.Equal(new[] { "25⁺¹", "21,8*" }, Part(parts, "ski").Profile.Select(s => s.Label));
        // каждая деталь из листа полотна, кроме коробочек — профиль у них не рисуется
        Assert.All(parts.Where(p => !p.Key.StartsWith("lockbox", StringComparison.Ordinal)), p => Assert.NotEmpty(p.Profile));
        Assert.Contains("55±0,5", Part(parts, "skin").Profile.Select(s => s.Label));
    }
}

public class LeafMeshTests
{
    private static Rendering.RawMesh M(string name) =>
        new(name, [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], System.Windows.Media.Colors.Gray, 1);

    // полотно на картинке — деталь из SolidWorks (обшивка); петли «мама» и платики на полотне — не она
    [Fact]
    public void Leaf_is_the_skin_part_of_the_scene()
    {
        var meshes = new[]
        {
            M("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1"),
            M("2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1/Полотно-праве-2-ПК-63-мм-2"),
            M("Блок-петлів-права-мама-1/Петля-мама-1/Петля-права-мама-1"),
        };
        Assert.Equal(new[] { meshes[1] }, Rendering.PartMeshes.Leaf(meshes));
        Assert.Empty(Rendering.PartMeshes.Leaf(meshes.Take(1)));
        var left = M("2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1/Полотно-ліве-2-ПК-63-мм-1");
        Assert.Equal(new[] { left }, Rendering.PartMeshes.Leaf([meshes[0], left]));
    }
}

/// <summary>Правка деталей полотна крупно (пользователь, 12.11.2026: «сделай большим размером и так же, как стойки, можно было
/// редактировать»). Правка — смещение от расчёта по чертежу: деталь и дальше следует за размером двери и порогом. В SolidWorks
/// деталей нет — правки хранятся свойством верхней сборки и читаются при загрузке.</summary>
public class LeafPartEditTests
{
    private static LeafPart Part(FrameConstruction c, string key, int width = 960, int sill = 43) =>
        LeafParts.For(width, 2050, sill, c.LeafEdits).Single(p => p.Key == key);

    // Ловит: введённая полка не меняется или теряет допуск/звёздочку
    [Fact]
    public void Flange_edit_changes_the_value_and_keeps_tolerance_marks()
    {
        var c = LeafParts.Edit(new FrameConstruction(), "top", "seg0", shownMm: 15, wantedMm: 16);
        Assert.Equal(new[] { "16±0,5", "51,8*" }, Part(c, "top").Profile.Select(s => s.Label));
        c = LeafParts.Edit(c, "top", "seg1", shownMm: 51.8, wantedMm: 50);
        Assert.Equal(new[] { "16±0,5", "50*" }, Part(c, "top").Profile.Select(s => s.Label));
        Assert.Equal(50, Part(c, "top").Profile[1].LengthMm, 3);
    }

    // правка длины — смещение: при другой ширине двери деталь короче/длиннее на столько же
    [Fact]
    public void Length_edit_follows_the_door_width()
    {
        var c = LeafParts.Edit(new FrameConstruction(), "top", "length", shownMm: 898.5, wantedMm: 897);
        Assert.Equal(897, Part(c, "top").LengthMm, 3);
        Assert.Equal(817, Part(c, "top", width: 880).LengthMm, 3);   // 818,5 − 1,5
        c = LeafParts.Edit(c, "top", "width", shownMm: 65, wantedMm: 66);
        Assert.Equal(66, Part(c, "top").WidthMm, 3);
        // повторная правка того же — заменяет прежнюю; вернули расчётное — правки нет
        c = LeafParts.Edit(c, "top", "length", shownMm: 897, wantedMm: 897.5);
        Assert.Equal(897.5, Part(c, "top").LengthMm, 3);
        Assert.Single(c.LeafEdits, e => e.Key == "top" && e.Field == "length");
        c = LeafParts.Edit(c, "top", "length", shownMm: 897.5, wantedMm: 898.5);
        Assert.DoesNotContain(c.LeafEdits, e => e.Key == "top" && e.Field == "length");
    }

    // правки — свойство верхней сборки; читаются обратно
    [Fact]
    public void Edits_are_kept_as_model_property()
    {
        var c = LeafParts.Edit(LeafParts.Edit(new FrameConstruction(), "top", "length", 898.5, 897), "ski", "seg0", 25, 26);
        var prop = ConstructionPlan.For(63, c, "x").Properties.Single(p => p.Name == ConstructionPlan.LeafPartsProperty);
        var read = ConstructionReading.Apply(new FrameConstruction(), new ModelConstruction(LeafPartEdits: prop.Value));
        Assert.Equal(897, Part(read, "top").LengthMm, 3);
        Assert.Equal("26⁺¹", Part(read, "ski").Profile[0].Label);
        Assert.Equal("", ConstructionPlan.For(63, new FrameConstruction(), "x").Properties.Single(p => p.Name == ConstructionPlan.LeafPartsProperty).Value);
    }
}

public class LeafHingeTests
{
    private static Rendering.RawMesh Box(string name, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        System.Windows.Media.Media3D.Point3D P(double x, double y, double z) => new(x / 1000, y / 1000, z / 1000);
        var c = new[] { P(x0, y0, z0), P(x1, y0, z0), P(x1, y1, z0), P(x0, y1, z0), P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1) };
        int[] f = [0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 4, 5, 0, 5, 1, 1, 5, 6, 1, 6, 2, 2, 6, 7, 2, 7, 3, 3, 7, 4, 3, 4, 0];
        return new(name, f.Select(i => c[i]).ToList(), System.Windows.Media.Colors.Gray, 1);
    }

    // Ловит: положение петель — не из модели. В модели (12.11.2026) низ платика верхней петли — 110 от верха полотна, нижней —
    // 1860 (как на схеме чертежа); полотно 930 × 2000 × 55, Y — вверх
    [Fact]
    public void Hinges_are_measured_from_leaf_top_to_plate_bottom()
    {
        var leaf = new[] { Box("2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1/Полотно-праве-2-ПК-63-мм-1", 0, 0, 0, 930, 2000, 55) };
        var scene = leaf.Concat(new[]
        {
            Box("Блок-петлів-права-мама-1/Петля-мама-1/Платик-1", 890, 2000 - 110, 55, 930, 2000 - 58, 57),
            Box("Блок-петлів-права-мама-1/Петля-мама-1/Петля-права-мама-1", 920, 2000 - 112, 55, 940, 2000 - 45, 60),
            Box("Блок-петлів-права-мама-1/Петля-мама-3/Платик-1", 890, 2000 - 1860, 55, 930, 2000 - 1808, 57),
        }).ToList();
        var plates = Rendering.PartMeshes.LeafHingePlates(scene);
        Assert.Equal(2, plates.Count);
        Assert.Equal(new[] { 110.0, 1860.0 }, Rendering.PartDimensions.LeafHingeMarks(leaf, plates));
    }

    // Петля «мама» во вкладке «Полотно» — отдельно, как петля «папа» в «Рамі» (пользователь, 12.11.2026): одна петля (корпус и
    // её платик), не весь блок и не петли «папа»; габарит — по корпусу петли. Ловит: взяты две петли, папа, или габарит по платику
    [Fact]
    public void Female_hinge_is_one_hinge_with_its_plate()
    {
        var scene = new[]
        {
            Box("Блок-петлів-права-папа-1/Петля-папа-1/Петля-1", 0, 0, 0, 20, 100, 20),
            Box("Блок-петлів-права-мама-1/Петля-мама-1/Петля-права-мама-1", 920, 1888, 55, 940, 1955, 60),
            Box("Блок-петлів-права-мама-1/Петля-мама-1/Платик-1", 890, 1890, 55, 930, 1942, 57),
            Box("Блок-петлів-права-мама-1/Петля-мама-3/Петля-права-мама-1", 920, 138, 55, 940, 205, 60),
        };
        var hinge = Rendering.PartMeshes.FemaleHinge(scene);
        Assert.Equal(2, hinge.Count);
        Assert.All(hinge, m => Assert.StartsWith("Блок-петлів-права-мама-1/Петля-мама-1/", m.Name));
        var overall = Rendering.PartDimensions.HingeOverall(hinge, female: true);
        Assert.Single(overall);
        Assert.Equal(67, overall[0].Mm, 1);
    }
}

public class LeafInnerSidesTests
{
    private static IEnumerable<System.Windows.Media.Media3D.Point3D> Quad(double z, double x0, double x1)
    {
        System.Windows.Media.Media3D.Point3D P(double x, double y) => new(x / 1000, y / 1000, z / 1000);
        return [P(x0, 0), P(x1, 0), P(x1, 100), P(x0, 0), P(x1, 100), P(x0, 100)];
    }

    // Ловит: полотно изнутри было краской (пользователь: «внутри цвет метал»). Лист — две параллельные стороны на толщину листа:
    // ближняя к середине полотна — внутренняя (металл), дальняя — наружная (краска); торцы и одиночные грани — краска
    [Fact]
    public void Side_nearer_the_middle_is_inner()
    {
        var tris = Quad(0, 0, 900).Concat(Quad(0.6, 0, 900)).Concat(Quad(54.16, 0, 13)).Concat(Quad(54.76, 0, 13)).ToList();
        var inner = Rendering.PaintSides.LeafInner(tris, new System.Windows.Media.Media3D.Point3D(0.45, 0.05, 0.027));
        Assert.Equal(new[] { false, false, true, true, true, true, false, false }, inner);
    }

    // Ловит: видимая боковая стенка полотна (лист 0,6 на 17,32/17,92 от кромки) была металлом — её «парой» считалась стенка
    // ступеньки в 1,97 мм (15,35); пара — только на толщину листа
    [Fact]
    public void Pair_is_only_one_sheet_apart()
    {
        System.Windows.Media.Media3D.Point3D P(double x, double y, double z) => new(x / 1000, y / 1000, z / 1000);
        IEnumerable<System.Windows.Media.Media3D.Point3D> Wall(double x) => [P(x, 0, 0), P(x, 100, 0), P(x, 100, 50), P(x, 0, 0), P(x, 100, 50), P(x, 0, 50)];
        var tris = Wall(14.75).Concat(Wall(15.35)).Concat(Wall(17.32)).Concat(Wall(17.92))
            .Concat(Quad(0, 0, 900)).Concat(Quad(0.6, 0, 900)).ToList();
        var inner = Rendering.PaintSides.LeafInner(tris, new System.Windows.Media.Media3D.Point3D(0.465, 0.05, 0.027));
        // стенки: дальняя от середины в каждой паре — наружная (14,75 и 17,32), ближняя — внутренняя
        Assert.Equal(new[] { false, false, true, true, false, false, true, true }, inner.Take(8));
    }
}

/// <summary>Сварные швы в приложении не показываются (пользователь, 12.11.2026: «убери сварной шов с петли — в приложении»; в модели
/// они остаются). Шов в деталях петель — отдельное тело «Зварний шов …» (петля, петля «мама», платик).</summary>
public class WeldBodyTests
{
    // Ловит: шов показан (не узнан по имени тела) или спрятано тело детали
    [Theory]
    [InlineData("Зварний шов праворуч", true)]
    [InlineData("Зварний шов кут зверху", true)]
    [InlineData("Сварной шов1", true)]
    [InlineData("Фаска1", false)]
    [InlineData("Основа", false)]
    [InlineData("Скругление1", false)]
    public void Weld_bodies_are_recognised_by_name(string body, bool weld) =>
        Assert.Equal(weld, Rendering.PartMeshes.IsWeldBody(body));
}
