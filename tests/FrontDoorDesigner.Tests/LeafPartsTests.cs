using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Тела детали в модели сцены: сварные швы не показываются.</summary>
public class LeafPartsTests
{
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
