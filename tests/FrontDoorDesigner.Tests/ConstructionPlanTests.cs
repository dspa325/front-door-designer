using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>«Тип 5»: размеры полок стоек и порога по настройкам (ProfileFlanges.Dimensions).</summary>
public class ConstructionPlanTests
{
    // Ловит: глубина стойки растёт с толщиной (61,1 + 2t) — длина кромки должна уменьшаться (проверено на копиях: 63,1 при 1…2 мм)
    [Fact]
    public void Plan_CompensatesPostDepthAndTopWidth()
    {
        var dims = ProfileFlanges.Dimensions(new FrameConstruction { PostMetalMm = 1.25, PostPaintMm = 0.25 }).ToList();
        foreach (var side in new[] { "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", "Стійка-замкова-права-2-ПК-63-мм.SLDPRT" })
            Assert.Equal(48.4, dims.Single(d => d.Part == side && d.Dimension == "D7@Кромка глибини").ValueMm, 3);   // металл 1,25: 50,9 − 2·1,25
        Assert.Equal(48.4, dims.Single(d => d.Dimension == "D7@Кромка глибини" && d.Part == "Стійка-верхня-2-ПК-63-мм.SLDPRT").ValueMm, 3);
        Assert.Equal(48.25, dims.Single(d => d.Dimension == "D1@Ескіз стінки").ValueMm, 3);   // ширина 78: 49 − (1,25 − 1) − сдвиг под зазор 0,5 (краска стоек и полотна)
        // + ширина и стенка всех стоек (ступенька под зазор); у порога — полка и подъём выбранного; глубина порогов — только
        // прочитанная или правленная (размеры неактивной конфигурации не читаются)
        Assert.Equal(11, dims.Count);
        Assert.Equal(new[] { "D7@Підйом", "D7@Полиця порога" }, dims.Where(d => d.Part == "Поріг-2-ПК-63-мм.SLDPRT").Select(d => d.Dimension).OrderBy(d => d));
    }
}
