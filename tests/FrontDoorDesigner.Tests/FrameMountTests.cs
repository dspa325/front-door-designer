using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Положение рамы в проёме (по эскизу и виду сверху из SolidWorks): рама — заподлицо с наружной
/// плоскостью стены, наличник заходит на стену снаружи, тело стойки — в проёме; изнутри — откос на всю толщину стены.</summary>
public class FrameMountTests
{
    private const double Flange = 0.008;   // насколько лицо рамы выступает из плоскости стены
    private const double Overlap = 0.025;  // нахлёст рамы на стену по бокам и сверху

    // Ловит: рама не на наружной плоскости (утоплена в стену, по центру или по внутренней плоскости)
    [Fact]
    public void Frame_is_flush_with_outside_wall_face()
    {
        var scene = DoorSceneBuilder.Build(new DoorConfiguration(), SceneBackdrop.Scene);

        Assert.Equal(scene.Depth / 2 - Flange, scene.WallFront, 6);
    }

    // Ловит: стена потеряла толщину — изнутри нет откоса
    [Fact]
    public void Inside_has_full_depth_reveal()
    {
        var scene = DoorSceneBuilder.Build(new DoorConfiguration(), SceneBackdrop.Scene);

        Assert.True(scene.WallFront - scene.WallBack > 0.3, "стена должна сохранить полную толщину — откос изнутри");
        Assert.True(scene.WallBack < -scene.Depth / 2, "внутренняя плоскость стены должна быть глубже рамы");
    }

    // Ловит: проём в стене шире рамы — рама не заходит на стену, видна щель
    [Fact]
    public void Frame_laps_over_wall_at_sides_and_top()
    {
        var scene = DoorSceneBuilder.Build(new DoorConfiguration(), SceneBackdrop.Scene);

        Assert.Equal(scene.X0 + Overlap, scene.HoleX0, 6);
        Assert.Equal(scene.X1 - Overlap, scene.HoleX1, 6);
        Assert.Equal(scene.H - Overlap, scene.HoleTop, 6);
    }
}
