using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Полки профиля: какая полка — какой размер SolidWorks какой детали (откалибровано на модели S63:
/// размер +3 мм → полка +3 мм). У каждой стойки и порога — свои значения.</summary>
public class ProfileFlangesTests
{
    private const string Hinge = "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", Lock = "Стійка-замкова-права-2-ПК-63-мм.SLDPRT",
        Top = "Стійка-верхня-2-ПК-63-мм.SLDPRT", Sill = "Поріг-2-ПК-63-мм.SLDPRT";

    // Ловит: после перезапуска правки полок забываются — первая же запись их затирает; читаются у каждой детали свои
    [Fact]
    public void Offsets_are_read_back_per_part()
    {
        var c = new FrameConstruction();
        var (file, dims) = ProfileFlanges.ReadPlan(ProfilePart.LockPost);
        Assert.Equal(Lock, file);
        var read = dims.Select(d => d switch { "D7@Підгин" => 18.0, "D7@Кромка глибини" => 50.0, _ => double.NaN }).ToList();

        var o = ProfileFlanges.FromModel(c, ProfilePart.LockPost, read);

        Assert.Equal(2, o.Hem!.Value, 3);
        Assert.Equal(1.1, o.Depth!.Value, 3);   // металл 1,0: кромка без правки — 48,9
        Assert.Null(o.Back);   // не прочиталось — не пишется
        Assert.Equal(Sill, ProfileFlanges.ReadPlan(ProfilePart.Sill23).File);
    }

    // Ловит: план пишет нетронутые полки поверх правок, сделанных в самом SolidWorks
    [Fact]
    public void Untouched_flanges_are_not_written()
    {
        var dims = ProfileFlanges.Dimensions(new FrameConstruction()).ToList();
        Assert.DoesNotContain(dims, d => d.Dimension is "D7@Підгин" or "Back@Профіль основи" or "D7@Кінцева полиця" or "D2@Профіль основи");
    }

    // Ловит: без правки пишется подъём невыбранного порога (его размеры не прочитаны); у выбранного — всегда, со сдвигом под зазор
    [Fact]
    public void Untouched_sill_rise_is_written_only_for_the_selected_sill()
    {
        var dims = ProfileFlanges.Dimensions(new FrameConstruction { SillHeight = 23 }).Where(d => d.Part == Sill && d.Dimension == "D7@Підйом").ToList();
        var rise = Assert.Single(dims);
        Assert.Equal("поріг [23 мм]", rise.Configuration);
        Assert.Equal(10.5, rise.ValueMm, 3);   // 11 − (зазор 3 − 3 + краска порога 0,25 + краска полотна 0,25)
    }
}
