using FrontDoorDesigner.Model;
using FrontDoorDesigner.ViewModels;

namespace FrontDoorDesigner.Tests;

/// <summary>Порог из нержавейки не красится.</summary>
public class StainlessSillTests
{
    // Ловит: при нержавейке краска порога менялась (блокировка была только у кнопок — правка мимо них проходила в модель)
    [Fact]
    public void Stainless_sill_paint_is_locked()
    {
        var c = new FrameConstruction { SillMaterial = SillMaterial.Stainless, SillHeight = 43 }.WithSill(43, new SillSpec(1.0, 0.25));
        var card = new SillCard(43, () => c, v => c = v);

        Assert.False(card.PaintEnabled);
        Assert.Equal(0, card.PaintMm);                     // в поле — 0 (пользователь: «заблокирован и в поле должно стоять 0»)
        card.PaintMm += ThicknessInput.PaintStepMm;
        Assert.Equal(0.25, c.Sill(43).PaintMm);            // не изменилась
        Assert.Equal(1.0, card.SheetMm);                   // лист — только металл

        c = c with { SillMaterial = SillMaterial.Paint };    // снова крашеный — прежняя краска на месте
        Assert.Equal(0.25, card.PaintMm);
    }

    [Fact]
    public void Painted_sill_paint_changes()
    {
        var c = new FrameConstruction { SillMaterial = SillMaterial.Paint, SillHeight = 43 }.WithSill(43, new SillSpec(1.0, 0.25));
        var card = new SillCard(43, () => c, v => c = v);

        Assert.True(card.PaintEnabled);
        card.PaintMm += ThicknessInput.PaintStepMm;
        Assert.Equal(0.25 + ThicknessInput.PaintStepMm, c.Sill(43).PaintMm, 3);
    }
}
