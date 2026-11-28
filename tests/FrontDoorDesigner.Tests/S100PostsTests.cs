using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Стойки двери 100 названы по-русски («Стійка-замкова-права-2-ПК-100-мм», «Стійка-верхня-2-ПК-100-мм»), петлевая — по-украински:
/// в панели «Рама» была только петлевая (пользователь, 20.11.2026: «появилась только петлевая»).</summary>
public class S100PostsTests
{
    private static readonly string[] Names =
    {
        "2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-петльова-2-ПК-100-мм-1/Стійка-петльова-права-2-ПК-100-мм-1",
        "2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-замкова-2-ПК-100-мм-1/Стійка-замкова-права-2-ПК-100-мм-1",
        "2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-верхня-2-ПК-100-мм-1/Стійка-верхня-2-ПК-100-мм-1",
        "2-ПК-100-мм-1/Рама-2-ПК-100-мм-1/Стійка-нижня-поріг-2-ПК-100-мм-1/Поріг-2-ПК-100-мм-1",
    };

    // Ловит: замковая и верхняя стойки 100 не узнаются — в панели их нет
    [Fact]
    public void S100_posts_are_found_by_role()
    {
        Assert.Equal(Names[0], ProfileSlice.PostComponent(PostRole.Hinge, Names));
        Assert.Equal(Names[1], ProfileSlice.PostComponent(PostRole.Lock, Names));
        Assert.Equal(Names[2], ProfileSlice.PostComponent(PostRole.Top, Names));
        Assert.Equal((ProfileKind.Post, Names[1]), ProfileSlice.PartOf(Names[1]));
        Assert.Equal((ProfileKind.Sill, Names[3]), ProfileSlice.PartOf(Names[3]));
    }

    // Ловит: срез стойки берётся не с верхней (у 100 — «Стойка-верхняя»)
    [Fact]
    public void Top_post_is_the_panel_picture()
    {
        Assert.Equal(Names[2], ProfileSlice.ComponentFor(ProfileKind.Post, Names));
    }
}
