using System.Windows.Media;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Итог шага «Конструкция», строка отчёта и цвет деталей рамы и полотна в 3D-сцене.</summary>
public class ConstructionTextTests
{
    [Fact]
    public void Summary_Defaults() => Assert.Equal(
        "Стойки: RAL 7016 — серый шагрень, металл 1,0 + краска 0,25 с двух сторон = 1,5 мм, габарит 78 × 63\n" +
        "Порог 43 мм: RAL 7016, металл 1,0 + краска 0,25 с двух сторон = 1,5 мм, габарит 43 × 63\n" +
        "Полотно: RAL 7016 — серый шагрень, металл 0,6 + краска 0,25 с двух сторон = 1,1 мм",
        ConstructionText.Summary(new FrameConstruction()));

    // Ловит: в итоге для нержавейки показана краска
    [Fact]
    public void Summary_StainlessSill() => Assert.Contains(
        "Порог 23 мм: нержавеющая сталь, лист 1,5 мм (без покраски), габарит 23 × 63",
        ConstructionText.Summary(new FrameConstruction { SillHeight = 23, SillMaterial = SillMaterial.Stainless }.WithSill(23, new(1.5, 0.25))));

    [Fact]
    public void ReportRow_Stainless() => Assert.Equal(
        "Тип 5 · стойки 1,5 мм · порог 23 мм нерж. 1,5 мм · рама RAL 7016 · полотно RAL 7016 1,1 мм",   // стойки — готовый лист: 1,0 + 2·0,25
        ConstructionText.ReportRow(new FrameConstruction { SillHeight = 23, SillMaterial = SillMaterial.Stainless }.WithSill(23, new(1.5, 0))));

    // Ловит: петли не в своём цвете (в цвете рамы или как в модели) или порог из нержавейки в цвет рамы
    [Theory]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-замкова-2-ПК-63-мм-1/Стійка-замкова-права-2-ПК-63-мм-1", "#8C5A3C")]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-нижня-поріг-2-ПК-63-мм-1/Поріг-2-ПК-63-мм-2", "#B8BDC2")]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-нижня-поріг-2-ПК-63-мм-1/Закривашка-1", "#B8BDC2")]
    [InlineData("2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1/Полотно-праве-2-ПК-63-мм-2", "#1B1C1E")]
    [InlineData("Блок-петлів-права-папа-1/Петля-папа-2/Петля-1", "#919392")]
    [InlineData("Блок-петлів-права-папа-1/Петля-папа-2/Підшипник-1", "#D4AF37")]        // подшипник — всегда золото
    [InlineData("Блок-петлів-права-папа-1/Петля-папа-2/Палець-1", null)]
    [InlineData("Блок-петлів-права-мама-1/Петля-мама-1/Петля-права-мама-1", "#919392")]
    [InlineData("Блок-петлів-права-мама-1/Петля-мама-1/Платик-1", "#1B1C1E")]          // платик — в цвет полотна
    [InlineData("Блок-петлів-ліва-папа-1/Петля-папа-ліва-2/Петля-ліва-1", "#919392")]
    [InlineData("Блок-петлів-ліва-папа-1/Петля-папа-ліва-2/Підшипник-лівий-1", "#D4AF37")]
    [InlineData("Блок-петлів-ліва-мама-1/Петля-мама-ліва-2/Платик-лівий-1", "#1B1C1E")]
    // заглушки — тела внутри детали стойки со своим цветом: не перекрашиваются в цвет рамы (синие, как в модели)
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-петльова-2-ПК-63-мм-1/Стійка-петльова-права-2-ПК-63-мм-1/<Заглушка-анкерна>-<Скругление1>", null)]
    [InlineData("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-замкова-2-ПК-63-мм-1/Стійка-замкова-ліва-2-ПК-63-мм-1/<Стійка-замкова-права-2-ПК-63-мм>-<<Заглушка-анкерна>-<Скругление1>>", null)]
    public void ColorOf_FramePartsLeafAndHardware(string mesh, string? hex)
    {
        var c = new FrameConstruction { FrameColor = "3590", LeafColor = "9005", HingeColor = "7036", FemaleHingeColor = "7036", SillMaterial = SillMaterial.Stainless };
        Assert.Equal(hex, ConstructionLook.ColorOf(mesh, c)?.ToString().Replace("#FF", "#"));
    }

    // Ловит: лиштва и накладки остаются в цвете модели SolidWorks (одинаковом) — лиштва сливается с наружной накладкой;
    // лиштва — цвет наличника, накладки (наружная и внутренняя) — цвет отделки накладок
    [Theory]
    [InlineData("Лиштва-1/Лиштва-верхня-1", "#112233")]
    [InlineData("Лиштва-1/Лиштва-під-петлі-права-1", "#112233")]
    [InlineData("Накладки-1/573.1-Зовнішня-1", "#445566")]
    [InlineData("Накладки-1/573.1-Внутрішня-1", "#445566")]
    [InlineData("2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1/Полотно-праве-2-ПК-63-мм-2", "#1B1C1E")]
    public void ColorOf_ArchitraveAndOverlays(string mesh, string hex)
    {
        var c = new FrameConstruction { LeafColor = "9005" };
        var overlay = Color.FromRgb(0x44, 0x55, 0x66);
        var architrave = Color.FromRgb(0x11, 0x22, 0x33);
        Assert.Equal(hex, ConstructionLook.ColorOf(mesh, c, overlay, architrave)?.ToString().Replace("#FF", "#"));
    }

    [Fact]
    public void Recolor_ChangesOnlyMatchedMeshes()
    {
        var model = new FittedModel(new[]
        {
            new RawMesh("Рама 63 мм-1/Стійка-верхня-2-ПК-63-мм-1", [], Colors.Gray, 1),
            new RawMesh("Фурнітура/Петля-1", [], Colors.Gray, 1),
        }, 1, 1, 1);
        var recolored = ModelFitter.Recolor(model, name => ConstructionLook.ColorOf(name, new FrameConstruction { FrameColor = "9005" }));
        Assert.Equal(Color.FromRgb(0x1b, 0x1c, 0x1e), recolored.Meshes[0].Color);
        Assert.Equal(Colors.Gray, recolored.Meshes[1].Color);
    }
}

public class BodyMeshNameTests
{
    // Ловит: заглушки (тела со своим цветом внутри детали стойки) сливаются со стойкой в одну сетку цвета рамы —
    // тело со своим цветом — отдельная сетка «компонент/тело», остальные тела — под именем компонента (цвет рамы)
    [Theory]
    [InlineData(true, "Стійка-петльова-права-2-ПК-63-мм-1/<Заглушка-анкерна>-<Скругление1>")]
    [InlineData(false, "Стійка-петльова-права-2-ПК-63-мм-1")]
    public void Body_with_own_color_gets_own_mesh_name(bool ownColor, string expected)
    {
        Assert.Equal(expected, FrontDoorDesigner.Services.SolidWorksService.BodyMeshName("Стійка-петльова-права-2-ПК-63-мм-1", "<Заглушка-анкерна>-<Скругление1>", ownColor));
    }
}

public class UnresolvedComponentTests
{
    // Ловит: модель грузится без порога — порог в верхней сборке неразрешён, а ближайшая подсборка «Стійка-нижня-поріг-2-ПК-63-мм»
    // числит его в «Поріг 33 мм», хотя в двери (в «2-ПК-63-мм» и выше) он «Поріг 43 мм»: конфигурация не та — пропущен.
    // Положение и конфигурация — из самой верхней сборки, где компонент разрешён
    [Fact]
    public void Unresolved_component_is_taken_from_the_topmost_parent_first()
    {
        Assert.Equal([1, 2, 3], FrontDoorDesigner.Services.SolidWorksService.ParentLevels("2-ПК-63-мм-1/Рама-2-ПК-63-мм-1/Стійка-нижня-поріг-2-ПК-63-мм-1/Поріг-2-ПК-63-мм-2"));
    }
}
