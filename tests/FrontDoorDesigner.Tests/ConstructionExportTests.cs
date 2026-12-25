using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Порошковая краска как отделка каталога.</summary>
public class ConstructionExportTests
{
    [Fact]
    public void AsFinish_PowderColorAsRalFinish()
    {
        var f = PowderColors.AsFinish("7024");
        Assert.Equal("RAL 7024", f.Code);
        Assert.Equal(FinishKind.Ral, f.Kind);
    }
}
