using FrontDoorDesigner.Views;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Надпись загрузки «SOLIDWORKS»: буквы окрашиваются по ходу загрузки (пользователь, 24.12.2026).</summary>
public class LoadingLettersTests
{
    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.1, 1)]
    [InlineData(0.2, 2)]
    [InlineData(0.69, 6)]
    [InlineData(0.7, 7)]
    [InlineData(0.9, 9)]
    [InlineData(1.0, 10)]
    public void Letters_are_filled_in_proportion(double shown, int filled) => Assert.Equal(filled, LoadingLetters.Filled(shown, 10));

    // Ловит: во время долгого чтения сеток надпись стоит на месте — или, наоборот, доходит до конца раньше загрузки
    [Fact]
    public void Between_marks_letters_creep_towards_the_next_mark_but_never_reach_it()
    {
        double shown = 0;
        for (int i = 0; i < 2000; i++) shown = LoadingLetters.Advance(shown, LoadingLetters.Types);

        Assert.True(shown > 0.5, $"за время чтения сеток надпись должна заметно продвинуться, а дошла до {shown:0.00}");
        Assert.True(shown < LoadingLetters.Meshes, "отметку «сетки прочитаны» надпись не переходит, пока они не прочитаны");
        Assert.Equal(6, LoadingLetters.Filled(shown, 10));
    }

    [Fact]
    public void A_reached_mark_is_shown_at_once_and_the_end_is_the_whole_word()
    {
        Assert.True(LoadingLetters.Advance(0.25, LoadingLetters.Meshes) >= LoadingLetters.Meshes);
        Assert.Equal(1.0, LoadingLetters.Advance(0.3, LoadingLetters.Done));
        Assert.Equal(LoadingLetters.Connected, LoadingLetters.Ceiling(0));
        Assert.Equal(LoadingLetters.Meshes, LoadingLetters.Ceiling(LoadingLetters.Types));
    }

    // картинка 60×20: слева эмблема из двух пятен, правее три «буквы»; каждая буква — своя фигура, эмблема — одна
    [Fact]
    public void Logo_picture_is_split_into_the_emblem_and_separate_letters()
    {
        const int w = 60, h = 20;
        var pixels = new byte[w * h * 4];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = 240;
        void Blob(int x0, int x1)
        {
            for (int y = 5; y < 15; y++)
                for (int x = x0; x < x1; x++)
                    for (int c = 0; c < 3; c++) pixels[(y * w + x) * 4 + c] = 136;
        }
        Blob(2, 8); Blob(10, 16);                    // эмблема
        Blob(22, 30); Blob(34, 42); Blob(46, 54);    // буквы
        var picture = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, w * 4);

        var units = LoadingLogo.Units(picture, letters: 3);

        Assert.Equal(4, units.Count);
        // непрозрачность фигуры в точке картинки (x, 10): маска обрезана по фигуре, Box — её место
        byte Alpha(LoadingLogo.Unit unit, int x)
        {
            if (x < unit.Box.X || x >= unit.Box.X + unit.Box.Width) return 0;
            var one = new byte[4];
            unit.Mask.CopyPixels(new System.Windows.Int32Rect(x - unit.Box.X, 10 - unit.Box.Y, 1, 1), one, 4, 0);
            return one[3];
        }
        Assert.True(Alpha(units[0], 5) > 200 && Alpha(units[0], 13) > 200, "оба пятна эмблемы — одна фигура");
        Assert.Equal(0, Alpha(units[0], 26));
        Assert.True(Alpha(units[1], 26) > 200 && Alpha(units[2], 38) > 200 && Alpha(units[3], 50) > 200, "буквы — по порядку слева направо");
        Assert.Equal(0, Alpha(units[1], 38));
        Assert.Equal(22, units[1].Box.X);
    }
}
