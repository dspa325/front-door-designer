using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Привязка зеркальных деталей: конфигурация зеркала должна следить за одноимённой конфигурацией оригинала.</summary>
public class MirrorCheckTests
{
    private static readonly string[] Post = ["катаний [тип 5]", "катаний [В. О. тип 5]"];
    private const int Live = 4;

    // так устроена левая петлевая стойка — образец
    [Fact]
    public void Each_configuration_following_its_namesake_is_fine() =>
        Assert.Empty(MirrorCheck.Problems([new("катаний [тип 5]", "катаний [тип 5]", Live), new("катаний [В. О. тип 5]", "катаний [В. О. тип 5]", Live)], Post));

    // Ловит: обе конфигурации зеркала следят за одной конфигурацией оригинала — высота, записанная в другую, до левой детали
    // не доходит (левая замковая стойка, 28.11.2026)
    [Fact]
    public void Configuration_following_another_one_is_reported()
    {
        var problems = MirrorCheck.Problems([new("катаний [тип 5]", "катаний [тип 5]", Live), new("катаний [В. О. тип 5]", "катаний [тип 5]", Live)], Post);

        Assert.Equal(["«катаний [В. О. тип 5]» следит за «катаний [тип 5]» оригинала, а не за одноимённой"], problems);
    }

    // Ловит: у зеркала есть свои конфигурации, которых у оригинала нет («За замовчуванням<Як оброблений>» у полотна), — сверка
    // на них ругается, хотя следить им не за чем
    [Fact]
    public void Configurations_the_original_does_not_have_are_skipped()
    {
        string[] leaf = ["поріг [43 мм]", "поріг [33 мм]"];

        var problems = MirrorCheck.Problems(
            [new("За замовчуванням<Як оброблений>", "поріг [43 мм]", Live), new("поріг [43 мм]", "поріг [43 мм]", Live), new("поріг [33 мм]", "поріг [43 мм]", Live)], leaf);

        Assert.Equal(["«поріг [33 мм]» следит за «поріг [43 мм]» оригинала, а не за одноимённой"], problems);
    }

    // Ловит: ссылка разорвана или заблокирована — имя конфигурации верное, а зеркало за оригиналом не следит вовсе
    [Theory]
    [InlineData(MirrorCheck.Broken, "разорвана")]
    [InlineData(MirrorCheck.Locked, "заблокирована")]
    public void Dead_link_is_reported_even_with_the_right_name(int status, string word) =>
        Assert.Equal([$"«катаний [тип 5]»: ссылка на оригинал {word}"], MirrorCheck.Problems([new("катаний [тип 5]", "катаний [тип 5]", status)], Post));

    [Fact]
    public void Missing_link_is_reported() =>
        Assert.Equal(["«катаний [тип 5]»: ссылки на оригинал нет"], MirrorCheck.Problems([new("катаний [тип 5]", "", Live)], Post));

    // Ловит: зеркало из нескольких цепочек (лиштва: своя на каждую конфигурацию) — действующая верна, но считается ошибкой
    [Fact]
    public void Several_links_in_one_configuration_must_all_follow_the_namesake()
    {
        Assert.Empty(MirrorCheck.Problems([new("катаний [тип 5]", "катаний [тип 5]", Live), new("катаний [тип 5]", "катаний [тип 5]", Live)], Post));
        Assert.Single(MirrorCheck.Problems([new("катаний [тип 5]", "катаний [тип 5]", Live), new("катаний [тип 5]", "катаний [В. О. тип 5]", Live)], Post));
    }
}
