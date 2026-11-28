using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Зазор полотна (пользователь, 10.11.2026): параметр в настройках, по умолчанию 3 мм, со всех сторон — у петель, у
/// замка, сверху и снизу. Краска на стойках и пороге растёт в проём и съедает зазор: уступ, в который смотрит кромка полотна,
/// отходит на Δ = зазор − 3 + краска (модель по металлу — зазор 3). У стоек ширина 12 + Δ, стенка 50 − Δ (концевая и габарит
/// на месте); у порога полка 12 + Δ, подъём − Δ (низ и высота на месте) — проверено на модели: двигается только уступ.</summary>
public class LeafGapTests
{
    private const string Hinge = "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", Lock = "Стійка-замкова-права-2-ПК-63-мм.SLDPRT",
        Top = "Стійка-верхня-2-ПК-63-мм.SLDPRT", Sill = "Поріг-2-ПК-63-мм.SLDPRT";

    private static double Dim(FrameConstruction c, string part, string dim) =>
        ConstructionPlan.For(63, c, "x").Dimensions.Single(d => d.Part == part && d.Dimension == dim).ValueMm;

    // Ловит: краска уменьшала зазор полотна до 2,9 — уступы не двигались
    [Theory]
    [InlineData(3.0, 0.1, 0.0, 0.1)]
    [InlineData(3.0, 0.0, 0.0, 0.0)]
    [InlineData(4.0, 0.0, 0.0, 1.0)]
    [InlineData(3.0, 0.1, 0.2, 0.1)]   // у порога своя краска
    public void Steps_move_away_from_the_leaf_by_gap_and_paint(double gap, double postPaint, double sillPaintExtra, double postShift)
    {
        var c = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = postPaint, LeafPaintMm = 0, LeafGapMm = gap, SillHeight = 43 }
            .WithSill(43, new SillSpec(1.0, postPaint + sillPaintExtra));
        double sillShift = gap - 3 + postPaint + sillPaintExtra;

        foreach (var (part, width, web) in new[] { (Hinge, "D7@Кромка ширини", "Front@Стінка"), (Lock, "D7@Кромка ширини", "Front@Стінка") })
        {
            Assert.Equal(12 + postShift, Dim(c, part, width), 3);
            Assert.Equal(50 - postShift, Dim(c, part, web), 3);
        }
        Assert.Equal(12 + postShift, Dim(c, Top, "D7@Кромка ширини"), 3);
        Assert.Equal(49.5 - postShift, Dim(c, Top, "D1@Ескіз стінки"), 3);   // стенка верхней: 49 − (0,5 − 1) при металле 0,5
        Assert.Equal(12 + sillShift, Dim(c, Sill, "D7@Полиця порога"), 3);
        Assert.Equal(31 - sillShift, Dim(c, Sill, "D7@Підйом"), 3);
        Assert.Equal("поріг [43 мм]", ConstructionPlan.For(63, c, "x").Dimensions.Single(d => d.Part == Sill && d.Dimension == "D7@Підйом").Configuration);
    }

    // в полях — настоящие размеры (со сдвигом и краской): ширина 12,1, стенка 49,9 + 2·0,1 = 50,1
    [Fact]
    public void Fields_show_shifted_sizes()
    {
        var c = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = 0.1, LeafPaintMm = 0, LeafGapMm = 3 }.WithSill(43, new SillSpec(1.0, 0.1));
        Assert.Equal(12.1, ProfileFlanges.Shown(c, ProfilePart.HingePost, 3, 8));
        Assert.Equal(50.1, ProfileFlanges.Shown(c, ProfilePart.HingePost, 1, 8));
        Assert.Equal(12.1, ProfileFlanges.Shown(c, ProfilePart.Sill43, 3, 7));
        Assert.Equal(31.1, ProfileFlanges.Shown(c, ProfilePart.Sill43, 1, 7));   // 31 − 0,1 + 2·0,1
    }

    // прочитанное из модели — уже со сдвигом: правкой он не задваивается
    [Fact]
    public void Read_back_does_not_double_the_shift()
    {
        var c = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = 0.1, LeafPaintMm = 0, LeafGapMm = 3 };
        var (_, dims) = ProfileFlanges.ReadPlan(ProfilePart.HingePost);
        var read = dims.Select(d => d switch { "D7@Кромка ширини" => 12.1, "Front@Стінка" => 49.9, _ => double.NaN }).ToList();
        var o = ProfileFlanges.FromModel(c, ProfilePart.HingePost, read);
        Assert.Equal(0, o.Width!.Value, 3);
        Assert.Equal(0, o.Web!.Value, 3);
        Assert.Equal(0, ProfileFlanges.RiseTweak(43, 30.9, shiftMm: 0.1), 3);
    }

    // зазор хранится свойством верхней сборки и читается обратно
    [Fact]
    public void Gap_is_kept_as_model_property()
    {
        var c = new FrameConstruction { LeafGapMm = 3.5 };
        Assert.Equal("3.5", ConstructionPlan.For(63, c, "x").Properties.Single(p => p.Name == ConstructionPlan.LeafGapProperty).Value);
        var read = ConstructionReading.Apply(new FrameConstruction(), new ModelConstruction(LeafGapMm: 3.5));
        Assert.Equal(3.5, read.LeafGapMm, 3);
        Assert.Equal(3, ConstructionReading.Apply(new FrameConstruction(), new ModelConstruction()).LeafGapMm, 3);
    }
}
