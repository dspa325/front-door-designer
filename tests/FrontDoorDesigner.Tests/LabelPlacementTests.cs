using System.Collections.Generic;
using System.Windows;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Tests;

/// <summary>Подписи размеров в профиле (крупно и в панели) не ложатся на размерные и выносные линии.</summary>
public class LabelPlacementTests
{
    // Ловит: число «49,4» на вертикальной размерной линии — центр подписи отодвинут меньше, чем на полширины
    [Fact]
    public void Label_stays_clear_of_its_own_line()
    {
        var a = new Point(100, 100); var b = new Point(100, 300);
        var r = LabelPlacement.Place(a, b, new Vector(-1, 0), new Size(34, 20), [(a, b)], []);
        Assert.True(r.Right < 100);
        Assert.False(LabelPlacement.Crosses(r, a, b));
    }

    // Ловит: подпись на чужой выносной линии, проходящей через её обычное место
    [Fact]
    public void Label_moves_off_a_crossing_extension_line()
    {
        var a = new Point(100, 100); var b = new Point(300, 100);
        var ext = (new Point(180, 40), new Point(220, 120));   // наискось через место над серединой
        var r = LabelPlacement.Place(a, b, new Vector(0, -1), new Size(30, 18), [(a, b), ext], []);
        Assert.True(r.Bottom < 100);
        Assert.False(LabelPlacement.Crosses(r, ext.Item1, ext.Item2));
    }

    // Ловит: у наклонной размерной линии («63,1» в изометрии) подпись уезжала вбок — отодвигалась поперёк линии, наискось;
    // подпись — по центру середины линии: у пологой — строго под ней, у крутой — строго сбоку, вплотную и не задевая линию
    [Theory]
    [InlineData(100, 200, 232, 128, 0, 1)]     // пологая, наружу — вниз-вправо
    [InlineData(300, 100, 340, 300, -1, 0.3)]  // крутая, наружу — влево
    public void Label_is_centered_on_a_sloped_line(double ax, double ay, double bx, double by, double ox, double oy)
    {
        var a = new Point(ax, ay); var b = new Point(bx, by);
        var r = LabelPlacement.Place(a, b, new Vector(ox, oy), new Size(34, 20), [(a, b)], []);
        var mid = new Point((ax + bx) / 2, (ay + by) / 2);
        var c = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        bool flat = Math.Abs(bx - ax) >= Math.Abs(by - ay);

        Assert.Equal(flat ? mid.X : mid.Y, flat ? c.X : c.Y, 3);   // по центру вдоль своей оси
        Assert.False(LabelPlacement.Crosses(r, a, b));
        Assert.True((flat ? Math.Abs(c.Y - mid.Y) : Math.Abs(c.X - mid.X)) < (flat ? 40 : 50));   // вплотную, а не далеко
    }

    // Ловит: «16» у стойки — между её размерной линией и соседней («41») 27 px; с обычным отступом и обводкой подпись не
    // помещалась и уезжала за чужую линию. Тесно — вплотную к своей линии, а не в следующий ряд
    [Fact]
    public void Label_squeezes_between_its_line_and_the_next()
    {
        var a = new Point(1017, 705); var b = new Point(1017, 785);      // своя линия «16»
        var other = (new Point(990, 597), new Point(990, 800));          // соседняя «41», левее
        var r = LabelPlacement.Place(a, b, new Vector(-1, 0), new Size(22, 20), [(a, b), other], []);

        Assert.True(r.Left > 990 && r.Right < 1017, $"подпись {r} — не между линиями 990 и 1017");
        Assert.False(LabelPlacement.Crosses(r, a, b));
        Assert.False(LabelPlacement.Crosses(r, other.Item1, other.Item2));
    }

    // Ловит: «s = 0,55» у верхней стойки — на вертикальной линии размеров «50,6 / 12»: из шести мест возле угла сечения
    // свободного не нашлось, и бралось первое, прямо на линии
    [Fact]
    public void Sheet_label_keeps_off_dimension_lines()
    {
        var at = new Point(950, 445);                                    // угол сечения
        var lines = new List<(Point, Point)>
        {
            (new Point(995, 200), new Point(995, 470)),                  // вертикальная линия размеров справа
            (new Point(950, 445), new Point(1000, 418)),                 // выносные к ней
            (new Point(950, 470), new Point(1000, 470)),
            (new Point(900, 230), new Point(1000, 200)),
            (new Point(905, 300), new Point(905, 470)),                  // и слева — выносная соседнего размера
            (new Point(850, 380), new Point(1000, 380)),                 // и сверху
        };
        var (start, box) = LabelPlacement.PlaceLeader(at, new Size(48, 18), lines);

        Assert.DoesNotContain(lines, l => LabelPlacement.Crosses(box, l.Item1, l.Item2));
        Assert.True((start - at).Length < 160);                          // у своего угла, а не где-то вдали
    }

    // Ловит: «s = 0,55» садилась на место подписи «12», и та съезжала с своей линии: подписи размеров — на своих местах,
    // «s = …» — мимо них
    [Fact]
    public void Sheet_label_keeps_off_dimension_labels()
    {
        var at = new Point(950, 445);
        var lines = new List<(Point, Point)> { (new Point(995, 420), new Point(995, 470)) };
        var twelve = new Rect(999, 435, 22, 20);                        // подпись «12» у своей линии
        var (start, box) = LabelPlacement.PlaceLeader(at, new Size(48, 18), lines, [twelve]);

        Assert.False(box.IntersectsWith(twelve));
        Assert.False(LabelPlacement.Crosses(twelve, start, at));         // и выноска — не через неё
    }

    // Ловит: «s = 0,55» стояла на белом фоне окна сбоку от детали; пользователь: «перемести на белый фон металла стойки» —
    // место на светлом металле (некрашеная грань, видна спереди) — первым, если оно есть и свободно
    [Fact]
    public void Sheet_label_prefers_light_metal()
    {
        var at = new Point(500, 300);
        var metal = new Rect(380, 300, 120, 120);                        // светлый металл — слева-снизу от угла
        var (_, box) = LabelPlacement.PlaceLeader(at, new Size(48, 18), [], null, r => metal.Contains(r));

        Assert.True(metal.Contains(box), $"подпись {box} — не на металле {metal}");
    }

    [Fact]
    public void Sheet_label_without_metal_keeps_its_place()
    {
        var at = new Point(500, 300);
        var a = LabelPlacement.PlaceLeader(at, new Size(48, 18), []);
        var b = LabelPlacement.PlaceLeader(at, new Size(48, 18), [], null, _ => false);   // металла рядом нет
        Assert.Equal(a.Box, b.Box);
    }

    // Ловит: у порога 23 в карточке «s = …» ушла за край картинки и обрезалась — место надписи целиком в картинке
    [Fact]
    public void Sheet_label_stays_inside_the_picture()
    {
        var at = new Point(290, 40);                                     // угол сечения у правого верхнего края
        var within = new Rect(0, 0, 300, 200);
        var (_, box) = LabelPlacement.PlaceLeader(at, new Size(48, 18), [], null, null, within);
        Assert.True(within.Contains(box), $"подпись {box} — за краем {within}");
    }

    // Ловит: две подписи друг на друге
    [Fact]
    public void Label_avoids_taken_places()
    {
        var a = new Point(100, 100); var b = new Point(300, 100);
        var first = LabelPlacement.Place(a, b, new Vector(0, -1), new Size(30, 18), [(a, b)], []);
        var second = LabelPlacement.Place(a, b, new Vector(0, -1), new Size(30, 18), [(a, b)], [first]);
        Assert.False(second.IntersectsWith(first));
    }
}
