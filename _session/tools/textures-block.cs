/// <summary>Процедурные текстуры интерьерной сцены. Стена и пол — бесшовные плитки (SeamlessNoise),
/// повторяются по огромным плоскостям сцены, поэтому край пола никогда не попадает в кадр.
/// Освещение в текстуры не запекается: пятно света и затемнение — отдельные полупрозрачные слои.</summary>
public static class SceneTextures
{
    /// <summary>Полуширина пола и стены в метрах — с запасом больше любого вида камеры.</summary>
    public const double Extent = 40;
    public const double WallHeight = 6;

    /// <summary>Размер одной плитки текстуры в метрах.</summary>
    public const double WallTile = 2.0;
    public const double FloorTile = 2.4;

    private static readonly Dictionary<string, BitmapSource> Cache = new();

    /// <summary>Штукатурка, плитка 2 × 2 м. Снаружи — фасадная «шуба», изнутри — гладкая тёплая краска.
    /// Цвет подобран с учётом освещения сцены (стена, обращённая к свету, высвечивается примерно в 1,2 раза).</summary>
    public static BitmapSource Plaster(bool inside) => Cached(inside ? "plaster-in" : "plaster-out", () =>
    {
        const int size = 512;
        double r0 = inside ? 0xD4 : 0xC9, g0 = inside ? 0xCE : 0xC7, b0 = inside ? 0xC5 : 0xC2;
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double u = x / (double)size, v = y / (double)size;
                double grain = inside
                    ? (SeamlessNoise.Fbm(u * 128, v * 128, 1, 128, 4) - 0.5) * 0.014
                    : (SeamlessNoise.Fbm(u * 160, v * 160, 2, 160, 3) - 0.5) * 0.07;
                double cloud = (SeamlessNoise.Fbm(u * 6, v * 6, 3, 6, 5) - 0.5) * 0.03;
                double k = 1 + grain + cloud;
                Put(px, size, x, y, r0 * k, g0 * k, b0 * k);
            }
        }
        return Make(size, size, px);
    });

    /// <summary>Керамогранит: блок 2,4 × 2,4 м из 4 × 4 плиток 600 мм со швами по краям — повторяется без шва.</summary>
    public static BitmapSource StoneTiles() => Cached("stone", () =>
    {
        const int size = 1024, tiles = 4;
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double fx = x * tiles / (double)size, fz = y * tiles / (double)size;
                int tx = (int)fx, tz = (int)fz;
                double ex = fx - tx, ez = fz - tz;
                double tileTone = (WoodTexture.Noise(tx * 1.7 + 0.3, tz * 1.9 + 0.7, 9) - 0.5) * 0.06;
                double u = x / (double)size, v = y / (double)size;
                double stone = (SeamlessNoise.Fbm(u * 48, v * 48, 3, 48, 13) - 0.5) * 0.08
                             + (SeamlessNoise.Fbm(u * 400, v * 400, 1, 400, 17) - 0.5) * 0.03;
                double seam = ex < 0.005 || ez < 0.005 ? 0.78 : ex < 0.01 || ez < 0.01 ? 1.03 : 1.0;
                double k = (1 + tileTone + stone) * seam;
                Put(px, size, x, y, 0xBC * k, 0xB6 * k, 0xAC * k);
            }
        }
        return Make(size, size, px);
    });

    /// <summary>Дубовый паркет: блок 2,4 × 2,4 м — 15 досок 160 мм в ширину, по две длины 1200 мм вразбежку.
    /// Рисунок каждой доски считается в её собственных координатах, поэтому блок повторяется без шва.</summary>
    public static BitmapSource ParquetBlock() => Cached("parquet", () =>
    {
        const int size = 1024, columns = 15;
        const double block = 2.4, plankL = 1.2;
        Color dark = Color.FromRgb(0x72, 0x51, 0x30), light = Color.FromRgb(0xA6, 0x82, 0x58);
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            double wz = block * y / size;
            for (int x = 0; x < size; x++)
            {
                double fx = x * columns / (double)size;
                int col = (int)fx;
                double ex = fx - col;
                double shift = WoodTexture.Noise(col * 0.73 + 0.5, 3.1, 51) * plankL;
                double fz = (wz + shift) / plankL;
                int row = ((int)Math.Floor(fz)) % 2;
                double ez = fz - Math.Floor(fz);

                double plankTone = (WoodTexture.Noise(col * 1.37 + 0.2, row * 2.11 + 0.4, 53) - 0.5) * 0.35;
                double grain = WoodTexture.Fbm(ex * 6 + col * 3.3 + row * 11, ez * 2.6, 3, 57);
                double lines = Math.Pow(Math.Abs(Math.Sin((ex * 9 + grain * 3.5) * Math.PI)), 6) * 0.18;
                double t = Math.Clamp(0.55 + plankTone + (grain - 0.5) * 0.5 - lines, 0, 1);
                double seam = ex < 0.025 || ez < 0.004 ? 0.72 : 1.0;
                Put(px, size, x, y, WoodTexture.Lerp(dark.R, light.R, t) * seam, WoodTexture.Lerp(dark.G, light.G, t) * seam, WoodTexture.Lerp(dark.B, light.B, t) * seam);
            }
        }
        return Make(size, size, px);
    });

