using System.IO;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Внешние виды порошковой краски (.p2m) из стандартного «dark powdercoat» SolidWorks: свой цвет, без цветовой
/// текстуры; шагрень — рельеф шаблона, муар — крупнее, матовая — без рельефа. Свои правки пользователя не затираются.</summary>
public class PowderAppearanceTests
{
    private const string Template =
        "\"SurfaceFinishShaderType\" 0\n" +
        "\"bumpIsNormalMap\" on\n" +
        "\"bumpStrength\" 0.001\n" +
        "\"bumpTexture\" \"images\\shaders\\surfacefinish/powdercoat_n.dds\"\n" +
        "color texture \"bump_file_texture\" \"images\\shaders\\surfacefinish/powdercoat_n.dds\" \n" +
        "color texture \"color_texname\" \"Images\\textures\\painted\\powdercoat_dark.jpg\" \n" +
        "\"col1\" 0.192157 0.203922 0.203922\n" +
        "\"roughness\" 0.92\n" +
        "\"sw_shader\" darkpowdercoat\n";

    // Ловит: цвет не подставлен или осталась цветовая текстура, которая перекрывает цвет
    [Fact]
    public void Build_SetsColorAndDropsColorTexture()
    {
        string p2m = PowderAppearance.Build(Template, PowderColors.Find("7016"));
        Assert.Contains("\"col1\" 0.219608 0.243137 0.258824", p2m);
        Assert.DoesNotContain("color_texname", p2m);
        Assert.Contains("\"bumpStrength\" 0.001", p2m);
        Assert.Contains("bump_file_texture", p2m);
        Assert.Contains("\"sw_shader\" darkpowdercoat", p2m);
    }

    [Fact]
    public void Build_Moire_StrongerBump() => Assert.Contains("\"bumpStrength\" 0.003", PowderAppearance.Build(Template, PowderColors.Find("9005")));

    [Fact]
    public void Build_Matte_NoBump()
    {
        string p2m = PowderAppearance.Build(Template, PowderColors.Find("7036"));
        Assert.DoesNotContain("bump_file_texture", p2m);
        Assert.DoesNotContain("\"bumpTexture\"", p2m);
        Assert.Contains("\"bumpStrength\" 0\n", p2m);
    }

    // Ловит: пересоздание файлов затирает оттенок, который пользователь подправил вручную
    [Fact]
    public void EnsureFiles_DoesNotOverwriteExisting()
    {
        string root = Path.Combine(Path.GetTempPath(), "fdd-p2m-" + Guid.NewGuid().ToString("N"));
        string sw = Path.Combine(root, "sw"), dir = Path.Combine(root, "Внешний вид");
        try
        {
            Directory.CreateDirectory(Path.Combine(sw, @"data\graphics\Materials\painted\powder coat"));
            Directory.CreateDirectory(Path.Combine(sw, @"data\graphics\Materials\metal\steel"));
            Directory.CreateDirectory(Path.Combine(sw, @"data\graphics\Materials\metal\gold"));
            File.WriteAllText(Path.Combine(sw, @"data\graphics\Materials\painted\powder coat\dark powdercoat.p2m"), Template);
            File.WriteAllText(Path.Combine(sw, @"data\graphics\Materials\metal\steel\satin finish stainless steel.p2m"), "нерж");
            File.WriteAllText(Path.Combine(sw, @"data\graphics\Materials\metal\gold\polished gold.p2m"), "золото");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "RAL 7016.p2m"), "свой");

            Assert.Equal(10, PowderAppearance.EnsureFiles(dir, sw));   // 8 цветов + нержавейка + золото
            Assert.Equal("свой", File.ReadAllText(Path.Combine(dir, "RAL 7016.p2m")));
            Assert.Equal("нерж", File.ReadAllText(Path.Combine(dir, "Нержавейка.p2m")));
            Assert.Equal("золото", File.ReadAllText(Path.Combine(dir, "Золото.p2m")));
            Assert.Contains("0.105882 0.109804 0.117647", File.ReadAllText(Path.Combine(dir, "RAL 9005.p2m")));
            Assert.Equal(0, PowderAppearance.EnsureFiles(dir, sw));
        }
        finally { Directory.Delete(root, true); }
    }
}
