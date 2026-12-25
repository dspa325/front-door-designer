using System.Windows.Media;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Перекраска сеток по имени.</summary>
public class ConstructionTextTests
{
    [Fact]
    public void Recolor_ChangesOnlyMatchedMeshes()
    {
        var model = new FittedModel(new[]
        {
            new RawMesh("Лиштва-1/Лиштва-верхня-1", [], Colors.Gray, 1),
            new RawMesh("Фурнітура/Петля-1", [], Colors.Gray, 1),
        }, 1, 1, 1);
        var recolored = ModelFitter.Recolor(model, name => name.StartsWith("Лиштва") ? Color.FromRgb(0x1b, 0x1c, 0x1e) : null);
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
