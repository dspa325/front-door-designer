using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Развёртка листового металла для вида «2D» (пользователь, 12.11.2026: «везде, где листовой металл, справа иконка — 3D и
/// 2D, развёртка»). Из SolidWorks — треугольники большой плоской грани развёрнутой детали и линии сгиба (м); здесь — плоский
/// рисунок в мм: треугольники, контур (рёбра, что принадлежат одному треугольнику: внешний край и отверстия), линии сгиба.</summary>
public class FlatPatternTests
{
    private static Point3D P(double x, double y) => new(x / 1000, y / 1000, 0.0006);

    // квадрат 100 × 50 с квадратным отверстием 10 × 10 посередине — 8 треугольников вокруг отверстия
    private static List<Point3D> Frame()
    {
        Point3D[] o = [P(0, 0), P(100, 0), P(100, 50), P(0, 50)];
        Point3D[] i = [P(45, 20), P(55, 20), P(55, 30), P(45, 30)];
        var t = new List<Point3D>();
        for (int k = 0; k < 4; k++)
        {
            int n = (k + 1) % 4;
            t.AddRange([o[k], o[n], i[n]]);
            t.AddRange([o[k], i[n], i[k]]);
        }
        return t;
    }

    // Ловит: размер развёртки не тот (лист 0,6 толщиной — не в счёт), контур рисуется с внутренними рёбрами треугольников
    [Fact]
    public void Flat_pattern_has_size_outline_and_holes()
    {
        var flat = FlatPattern.From(Frame(), new Vector3D(0, 0, 1), [(P(30, 0), P(30, 50))]);
        Assert.Equal(100, flat.WidthMm, 3);
        Assert.Equal(50, flat.HeightMm, 3);
        Assert.Equal(8, flat.Outline.Count);   // 4 стороны листа + 4 стороны отверстия; внутренние рёбра — не контур
        Assert.Single(flat.BendLines);
        Assert.Equal(30, flat.BendLines[0].A.X, 3);
        Assert.Equal(24, flat.Triangles.Count);
        // от угла: всё в плюсе
        Assert.All(flat.Triangles, p => Assert.True(p.X >= -1e-9 && p.Y >= -1e-9));
    }

    // Деталь полотна, которой ещё нет в SolidWorks: развёртка — заготовка длина × ширина по чертежу, сгибы — между полками
    // профиля (по их длинам, сжатым до ширины заготовки). Ловит: сгиб на краю, ширина не та, сгибов не столько, сколько углов
    [Fact]
    public void Drawn_part_blank_has_bends_between_flanges()
    {
        var flat = FlatPattern.Blank(1000, 100, [20, 60, 20]);
        Assert.Equal(1000, flat.WidthMm, 3);
        Assert.Equal(100, flat.HeightMm, 3);
        Assert.Equal(2, flat.BendLines.Count);
        Assert.Equal(20, flat.BendLines[0].A.Y, 3);
        Assert.Equal(80, flat.BendLines[1].A.Y, 3);
        Assert.Equal(0, flat.BendLines[0].A.X, 3);
        Assert.Equal(1000, flat.BendLines[0].B.X, 3);
        Assert.Equal(4, flat.Outline.Count);
        Assert.Equal(6, flat.Triangles.Count);
    }

    // стойка и порог — лёжа (пользователь, 12.11.2026: развёртка стойки повёрнута горизонтально): длинная сторона — по ширине
    [Fact]
    public void Lying_puts_long_side_horizontal()
    {
        var upright = FlatPattern.From(Frame(), new Vector3D(0, 0, 1), [(P(30, 0), P(30, 50))]).Upright();
        var lying = upright.Lying();
        Assert.Equal(100, lying.WidthMm, 3);
        Assert.Equal(50, lying.HeightMm, 3);
        Assert.All(lying.Triangles, p => Assert.True(p.X >= -1e-9 && p.X <= 100 + 1e-9 && p.Y >= -1e-9 && p.Y <= 50 + 1e-9));
        Assert.Equal(lying.BendLines[0].A.X, lying.BendLines[0].B.X, 3);   // сгиб поперёк длины — снова вертикальный
    }

    // длинная сторона — вверх (как развёртка в SolidWorks у полотна): высота ≥ ширины
    [Fact]
    public void Long_side_is_vertical()
    {
        var flat = FlatPattern.From(Frame(), new Vector3D(0, 0, 1), []).Upright();
        Assert.Equal(50, flat.WidthMm, 3);
        Assert.Equal(100, flat.HeightMm, 3);
    }
}
