using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Деталь сцены: рёбра для каркасного наложения, лицевые грани для сетки
/// триангуляции и габарит для выделения.</summary>
public sealed class ScenePart
{
    public ScenePart(string key, string title, string subtitle)
    {
        Key = key;
        Title = title;
        Subtitle = subtitle;
    }

    public string Key { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public List<(Point3D A, Point3D B)> Edges { get; } = new();
    public List<Rect3D> MeshFaces { get; } = new();
    public Rect3D Bounds { get; set; } = Rect3D.Empty;
}

/// <summary>Результат сборки сцены. Все координаты — в метрах, Y вверх, лицо двери смотрит в +Z.</summary>
public sealed class DoorScene
{
    public DoorScene(DoorLayout layout) => Layout = layout;

    public DoorLayout Layout { get; }
    public Model3DGroup Model { get; } = new();
    public List<ScenePart> Parts { get; } = new();
    public Dictionary<GeometryModel3D, ScenePart> Lookup { get; } = new();
    public int Triangles { get; set; }

    /// <summary>Имена компонентов SolidWorks у сеток модели (путь в сборке) — чтобы узнать полотно, петли, раму.</summary>
    public Dictionary<GeometryModel3D, string> MeshNames { get; } = new();

    /// <summary>Шоурум: угол открывания полотна (0 — закрыто). Полотно с накладками и ручкой — отдельная группа,
    /// её RotateTransform3D крутится вокруг оси петель; отражение в полу — та же ось. null — полотно не выделено.</summary>
    public AxisAngleRotation3D? LeafRotation { get; set; }

    /// <summary>Знак угла, при котором полотно открывается (см. LeafSwing).</summary>
    public int LeafOpenSign { get; set; } = 1;

    /// <summary>Угол «закрыто»: в модели SolidWorks полотно может стоять приоткрытым — его доворачивают в плоскость рамы.</summary>
    public double LeafClosedAngle { get; set; }

    /// <summary>Знак открывания по петлям и стороне (наружу / внутрь) — без поправки на то, как полотно стоит в модели.</summary>
    public int LeafSwingSign { get; set; } = 1;

    public double W { get; set; }
    public double H { get; set; }
    public double Depth { get; set; }
    public double X0 { get; set; }
    public double X1 { get; set; }
    public double LeafX0 { get; set; }
    public double LeafX1 { get; set; }
    public double LeafY0 { get; set; }
    public double LeafY1 { get; set; }

    /// <summary>Шоурум: рёбра лиштвы и накладок — по ним рисуются линии стыков, чтобы детали одного цвета не сливались.
    /// Деталь стоит снаружи (Outside = true: дальше середины толщины двери по +Z) или изнутри — её рёбра видны только с её стороны,
    /// иначе закрытые рёбра (вырезы лиштвы под петли) просвечивают сквозь накладку.
    /// LeafSeams — рёбра деталей на полотне: поворачиваются вместе с ним (LeafTransform).</summary>
    public List<(SeamEdge Edge, bool Outside)> Seams { get; } = new();
    public List<(SeamEdge Edge, bool Outside)> LeafSeams { get; } = new();
    public Transform3D? LeafTransform { get; set; }
    /// <summary>Середина толщины двери по Z: камера дальше неё — смотрим снаружи.</summary>
    public double MiddleZ { get; set; }
    public double FrontZ { get; set; }

    /// <summary>Наружная и внутренняя плоскости стены (z) и проём в стене (уже рамы на нахлёст наличника).</summary>
    public double WallFront { get; set; }
    public double WallBack { get; set; }
    public double HoleX0 { get; set; }
    public double HoleX1 { get; set; }
    public double HoleTop { get; set; }

    /// <summary>Где обрывается плинтус изнутри (x): у проёма или — если рама на внутренней плоскости — у края рамы.</summary>
    public double SkirtingX0 { get; set; }
    public double SkirtingX1 { get; set; }

    /// <summary>Отрезки нижней размерной цепочки (створка и боковые вставки).</summary>
    public List<(double A, double B, string Label)> BottomSegments { get; } = new();

    public Point3D Target => new(0, H / 2, 0);
}

internal static class Materials
{
    public static readonly Material Steel = Build(new SolidColorBrush(Color.FromRgb(0xA9, 0xAF, 0xAC)), 0.95, 70);
    public static readonly Material Dark = Build(new SolidColorBrush(Color.FromRgb(0x0B, 0x0C, 0x0A)), 0, 0);
    public static readonly Material Glass = Build(new ImageBrush(SceneTextures.SatinGlass()), 0.55, 70);
    public static readonly Material Led = BuildLed();
    public static readonly Material Shadow = BuildShadow();

    public static Material Painted(Finish f) => Build(new SolidColorBrush(f.Base), 0.16, 24);

    // шпон под лаком: заметный, но мягкий блик
    public static Material Leaf(Finish f) => f.Kind == FinishKind.Wood
        ? Build(new ImageBrush(WoodTexture.Get(f)), 0.22, 28)
        : Painted(f);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Material> MdfCache = new();

    /// <summary>МДФ с декором дерева на деталях модели: текстура повторяется плиткой (координаты — в плитках, см. MdfLook.Uv).</summary>
    public static Material Mdf(Finish f) => MdfCache.GetOrAdd(f.Id, _ =>
    {
        var brush = new ImageBrush(WoodTexture.Get(f)) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new System.Windows.Rect(0, 0, 1, 1) };
        brush.Freeze();
        return Build(brush, 0.18, 26);
    });

    public static Material Lit(Color color, double specular, double power) => Build(new SolidColorBrush(color), specular, power);

    public static Material Lit(Brush brush, double specular, double power) => Build(brush, specular, power);

    /// <summary>Неосвещаемый материал: цвет берётся прямо из текстуры с «запечённым» светом.
    /// opacity &lt; 1 — полупрозрачная поверхность (полированный пол, сквозь который видно отражение).</summary>
    public static Material Unlit(Brush brush, double opacity = 1)
    {
        var black = new SolidColorBrush(Colors.Black) { Opacity = opacity };
        brush.Opacity = opacity;
        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(black));
        group.Children.Add(new EmissiveMaterial(brush));
        group.Freeze();
        return group;
    }

    private static Material Build(Brush diffuse, double specular, double power)
    {
        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(diffuse));
        if (specular > 0)
        {
            byte s = (byte)Math.Round(255 * specular);
            group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(s, s, s)), power));
        }
        group.Freeze();
        return group;
    }

    private static Material BuildLed()
    {
        var accent = new SolidColorBrush(Color.FromRgb(0xFE, 0x81, 0x3C));
        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(accent));
        group.Children.Add(new EmissiveMaterial(accent));
        group.Freeze();
        return group;
    }

    private static Material BuildShadow()
    {
        var brush = new RadialGradientBrush(Color.FromArgb(150, 0, 0, 0), Color.FromArgb(0, 0, 0, 0));
        var m = new DiffuseMaterial(brush);
        m.Freeze();
        return m;
    }
}
