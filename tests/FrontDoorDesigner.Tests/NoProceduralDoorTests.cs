using FrontDoorDesigner.Controls;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>На экране — только дверь из SolidWorks.</summary>
public class NoProceduralDoorTests
{
    // Ловит: при запуске на миг мелькала нарисованная (процедурная) дверь — 3D-вид строил её, пока модели из SolidWorks
    // ещё нет, и показывал этот кадр, становясь видимым раньше перестройки
    [Fact]
    public void Viewport_has_no_door_without_solidworks_model()
    {
        Assert.Null(DoorViewport.SceneFor(new DoorConfiguration(), SceneBackdrop.Showroom, external: null, externalName: null));
    }
}
