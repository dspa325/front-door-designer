using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Строит 3D-модель элемента по конфигурации. Геометрия повторяет то, что
/// конфигуратор передаёт в глобальные переменные сборки SolidWorks.
/// В режиме «Сцена» элемент стоит в проёме стены: снаружи — фасад, керамогранит и туи,
/// изнутри — окрашенная стена, паркет и плинтус. Пол полированный (отражение — зеркальная копия
/// геометрии под полупрозрачным полом), мягкие тени — полупрозрачные градиентные «декали».</summary>
public static class DoorSceneBuilder
{
    private const double Mm = 0.001;

    // Стена и монтаж рамы (по эскизу): рама — заподлицо с одной плоскостью стены, наличник лежит на стене
    // и перекрывает край проёма, тело стойки — в проёме; с другой стороны — откос на всю толщину стены.
    private const double WallThickness = 0.34;
    private const double Flange = 0.008;   // насколько лицо рамы выступает из плоскости стены
    private const double Overlap = 0.025;  // нахлёст рамы на стену по бокам и сверху

    /// <summary>Плоскости стены (z), проём в стене и где изнутри обрывается плинтус (SkirtX0..SkirtX1 — без плинтуса).</summary>
    private sealed record WallSpec(double Front, double Back, double X0, double X1, double Top)
    {
        public double PlantZ => Front + 0.34;
        public double SkirtX0 { get; init; } = X0 - 0.01;
        public double SkirtX1 { get; init; } = X1 + 0.01;
    }

    /// <param name="external">Модель из SolidWorks, уже посаженная в проём (ModelFitter); если задана — ставится вместо процедурной двери.</param>
    public static DoorScene Build(DoorConfiguration cfg, SceneBackdrop backdrop = SceneBackdrop.Studio,
        FittedModel? external = null, string? externalName = null)
    {
        var layout = new DoorLayout(cfg.WidthMm, cfg.HeightMm, cfg.Construction, cfg.FrameSpec.SillHeight);
        var model = Catalog.FindModel(cfg.ModelCode);
        var leafFinish = Catalog.FindFinish(cfg.LeafFinishId);
        var frameFinish = PowderColors.AsFinish(cfg.FrameSpec.FrameColor);   // рама — порошковая краска из «Конструкции»
        var handle = Catalog.FindHandle(cfg.HandleId);
        bool sceneMode = backdrop == SceneBackdrop.Scene;
        bool showroom = backdrop == SceneBackdrop.Showroom;

        double w = layout.Width * Mm, h = layout.Height * Mm;
        double p = DoorLayout.Profile * Mm, d = DoorLayout.Depth * Mm, th = DoorLayout.Threshold * Mm;
        double x0 = -w / 2, x1 = w / 2, zb = -d / 2, zf = d / 2;
        double leafX0 = x0 + layout.LeafLeft * Mm, leafX1 = leafX0 + layout.LeafWidth * Mm;
        // верх створки — как при пороге 43; ниже порог — створка длиннее вниз, процедурный порог тоньше (не меньше 3 мм)
        double gain = DoorLayout.LeafGain(layout.SillHeight) * Mm;
        double leafY1 = th + (layout.LeafHeight * Mm - gain), leafY0 = leafY1 - layout.LeafHeight * Mm;
        double sillTop = Math.Max(th - gain, 0.003);
        double yTop = h - p;

        // глубина рамы: своя у модели из SolidWorks, иначе — профиль конфигуратора
        double depth = external is not null ? external.DepthMm * Mm : d;
        // монтаж: рама заподлицо с одной плоскостью стены, наличник лежит на ней, с другой стороны — откос на всю толщину.
        // Наружу (на улицу, в подъезд) — по наружной плоскости. Внутрь (в квартиру, в дом) — по внутренней: всё то же,
        // развёрнутое на 180° вокруг вертикали. Сторона двери — со стороны, куда она открывается: правая внутрь
        // из квартиры выглядит как правая наружу с улицы. Модель SolidWorks разворачивается целиком (наличник и петли —
        // в квартире); у процедурной двери лицо и уличная ручка остаются на улице, меняется сторона ручки и петель.
        bool inward = cfg.Swing == SwingDirection.Inward;
        double wallFront = depth / 2 - Flange;
        var wall = new WallSpec(wallFront, wallFront - WallThickness, x0 + Overlap, x1 - Overlap, h - Overlap);
        // у модели из SolidWorks — по её геометрии: стена по переднему ушку наличника, проём по сечению рамы
        if (external is not null && ModelFitter.FitMount(external) is { } mount)
            wall = new WallSpec(mount.WallFront, mount.WallFront - WallThickness, mount.HoleX0, mount.HoleX1, mount.HoleTop);
        if (inward)
        {
            if (external is not null) external = Turned.GetValue(external, ModelFitter.TurnAround);
            // рама с наличником лежит на внутренней стене — плинтус обрывается у её наружного края, а не у проёма
            double frameHalf = external is not null ? external.WidthMm * Mm / 2 : w / 2;
            wall = new WallSpec(-wall.Back, -wall.Front, -wall.X1, -wall.X0, wall.Top)
            {
                SkirtX0 = Math.Min(-wall.X1 - 0.01, -frameHalf - 0.005),
                SkirtX1 = Math.Max(-wall.X0 + 0.01, frameHalf + 0.005),
            };
        }

        var scene = new DoorScene(layout)
        {
            W = w, H = h, Depth = depth, X0 = x0, X1 = x1,
            LeafX0 = leafX0, LeafX1 = leafX1, LeafY0 = leafY0, LeafY1 = leafY1, FrontZ = depth / 2,
            WallFront = wall.Front, WallBack = wall.Back, HoleX0 = wall.X0, HoleX1 = wall.X1, HoleTop = wall.Top,
            SkirtingX0 = wall.SkirtX0, SkirtingX1 = wall.SkirtX1,
        };

        var root = scene.Model;
        // Ключевой свет сверху слева — и снаружи, и изнутри (для смотрящего), плюс холодная заливка
        // сила света подобрана так, что лицевая грань получает ≈ 100 % своего цвета (рассеянный 72 + ключевой 195·0,81 + заливка
        // 51·0,56 ≈ 258 из 255): цвет детали на экране — как задан в модели. До 24.12.2026 было ×1,15 — светлое выбеливалось.
        root.Children.Add(new AmbientLight(Color.FromRgb(72, 72, 70)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(195, 188, 176), new Vector3D(0.4, -0.6, -1)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(181, 175, 164), new Vector3D(-0.4, -0.6, 1)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(51, 56, 63), new Vector3D(-0.6, -0.3, -0.45)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(48, 50, 55), new Vector3D(0.6, -0.3, 0.45)));

        var reflection = new Model3DGroup();
        var skip = new HashSet<Model3D>();
        if (sceneMode)
        {
            root.Children.Add(reflection);
            AddEnvironment(root, skip, wall);
        }
        else if (showroom)
        {
            // отражение рисуется первым: его потом накрывает полупрозрачный пол
            root.Children.Add(reflection);
        }
        else
        {
            var shadow = new MeshBuilder();
            shadow.AddBox(new Rect3D(x0 - 0.35, 0.0006, -0.3, w + 0.7, 0.0008, 1.0));
            var shadowModel = new GeometryModel3D(shadow.ToMesh(), Materials.Shadow);
            root.Children.Add(shadowModel);
            skip.Add(shadowModel);
        }

        if (external is not null)
        {
            var architraveFinish = Catalog.FindFinish(cfg.ArchitraveFinishId);
            var stageClock = System.Diagnostics.Stopwatch.StartNew();
            // МДФ — как в модели: у детали с картинкой внешнего вида (плёнка) — эта картинка; без картинки (тон) — цвет модели
            var decor = new Dictionary<string, Finish>(StringComparer.Ordinal);
            foreach (var m in external.Meshes)
                if (m.Picture is { } picture && MdfLook.ZoneOf(m.Name) is not null) decor[m.Name] = ModelDecor.FinishOf(picture);
            AddExternalModel(scene, external, externalName ?? "SolidWorks", name => decor.TryGetValue(name, out var finish) ? finish : null);
            long modelMs = stageClock.ElapsedMilliseconds;
            if (showroom) AddShowroom(scene, reflection, skip, x0, x1, depth, null, cfg.Hinge == HingeSide.Left, cfg.Swing != SwingDirection.Inward);
            if (stageClock.ElapsedMilliseconds > 300) Services.Journal.Append("Info", $"Сцена по этапам: модель {modelMs} мс, шоурум {stageClock.ElapsedMilliseconds - modelMs} мс");
            if (sceneMode)
            {
                foreach (var g in root.Children.OfType<GeometryModel3D>().Where(g => !skip.Contains(g)).ToList())
                    reflection.Children.Add(Mirror(g));
                root.Children.Add(BuildShadows(wall, x0, x1, h, leafX0, leafX1, leafY0, leafY1, cfg, includeDoor: false));
            }
            scene.BottomSegments.Add((x0, x1, layout.Width.ToString()));
            if (!showroom) root.Freeze();   // в шоуруме полотно поворачивается — его трансформация живая
            return scene;
        }

        var frameMat = Materials.Painted(frameFinish);
        var leafMat = Materials.Leaf(leafFinish);
        // для смотрящего с улицы: петли справа → ручка слева; у двери внутрь сторона считается из квартиры — зеркально
        bool handleOnLeft = (cfg.Hinge == HingeSide.Right) != inward;
        var opaque = new List<PartBuilder>();
        var glass = new List<PartBuilder>();

        // Коробка и импосты
        var frame = new PartBuilder("frame", "Коробка_80x90", $"SLDPRT · Al, терморазрыв · {frameFinish.Code}");
        frame.Box(frameMat, x0, x0 + p, 0, h, zb, zf);
        frame.Box(frameMat, x1 - p, x1, 0, h, zb, zf);
        frame.Box(frameMat, x0 + p, x1 - p, h - p, h, zb, zf);
        double mullionTop = layout.HasTransom ? leafY1 : yTop;
        if (layout.SideLeft) frame.Box(frameMat, leafX0 - p, leafX0, th, mullionTop, zb, zf);
        if (layout.SideRight) frame.Box(frameMat, leafX1, leafX1 + p, th, mullionTop, zb, zf);
        if (layout.HasTransom) frame.Box(frameMat, x0 + p, x1 - p, leafY1, leafY1 + p, zb, zf);
        opaque.Add(frame);

        var threshold = new PartBuilder("threshold", "Порог_Al_20", "SLDPRT · Al анодированный");
        threshold.Box(Materials.Steel, x0 + p, x1 - p, 0, sillTop, zb, zf + 0.006);
        opaque.Add(threshold);

        // Створка
        const double gap = 0.003;
        var leaf = new PartBuilder("leaf", $"Створка_{layout.LeafWidth}x{layout.LeafHeight}", $"SLDPRT · {leafFinish.Name}, {leafFinish.Code}");
        leaf.Box(leafMat, leafX0 + gap, leafX1 - gap, leafY0 + gap, leafY1 - gap, -0.028, 0.040, meshFace: true);
        if (!cfg.InsideSameAsOutside)
        {
            // внутренняя облицовка в белом RAL 9016
            var inside = Materials.Painted(Catalog.FindFinish("ral9016"));
            leaf.Box(inside, leafX0 + gap, leafX1 - gap, leafY0 + gap, leafY1 - gap, -0.0292, -0.028, edges: false);
        }
        opaque.Add(leaf);

        // тёмный уплотнитель в зазоре вокруг створки — виден и снаружи, и изнутри
        frame.Box(Materials.Dark, leafX0, leafX0 + gap, leafY0, leafY1, -0.02, 0.02, edges: false);
        frame.Box(Materials.Dark, leafX1 - gap, leafX1, leafY0, leafY1, -0.02, 0.02, edges: false);
        frame.Box(Materials.Dark, leafX0, leafX1, leafY1 - gap, leafY1, -0.02, 0.02, edges: false);

        if (model.InlayCount > 0)
        {
            var inlays = new PartBuilder("inlays", $"Накладка_Нерж ×{model.InlayCount}", "SLDPRT · AISI 304, шлифовка");
            double ia = handleOnLeft ? leafX0 + 0.16 : leafX0 + gap;
            double ib = handleOnLeft ? leafX1 - gap : leafX1 - 0.16;
            for (int k = 1; k <= model.InlayCount; k++)
            {
                double y = leafY0 + (leafY1 - leafY0) * k / (model.InlayCount + 1);
                inlays.Box(Materials.Steel, ia, ib, y - 0.003, y + 0.003, 0.036, 0.0425);
            }
            opaque.Add(inlays);
        }

        // Ручки: снаружи — выбранная, изнутри — всегда нажимная
        double hx = handleOnLeft ? leafX0 + 0.075 : leafX1 - 0.075;
        double towardHinge = handleOnLeft ? 1 : -1;
        var handlePart = new PartBuilder("handle", $"Ручка_{handle.Series.Replace(' ', '_')}", $"SLDPRT · {handle.Name}, {handle.Spec}");
        BuildHandle(handlePart, handle, hx, towardHinge, leafY0, leafY1);
        BuildInsideLever(handlePart, hx, towardHinge, cfg.InsideSameAsOutside ? -0.028 : -0.0292);
        opaque.Add(handlePart);

        // Остекление
        if (model.GlassStrip)
        {
            var strip = new PartBuilder("glass-strip", "Стекло_вставка", "SLDPRT · триплекс 44.2, сатинат");
            double lw = leafX1 - leafX0;
            double gx = handleOnLeft ? leafX0 + lw * 0.58 : leafX0 + lw * 0.32;
            strip.Box(Materials.Glass, gx, gx + 0.07, leafY0 + 0.3, leafY1 - 0.3, -0.0296, 0.0405, meshFace: true);
            glass.Add(strip);
        }

        if (layout.SideCount > 0)
        {
            var side = new PartBuilder("sidelight", $"Боковая_вставка_{DoorLayout.SideWidth}", "SLDPRT · стеклопакет 4-16-4, сатинат");
            if (layout.SideLeft) side.Box(Materials.Glass, x0 + p, leafX0 - p, th, yTop, -0.014, 0.014, meshFace: true);
            if (layout.SideRight) side.Box(Materials.Glass, leafX1 + p, x1 - p, th, yTop, -0.014, 0.014, meshFace: true);
            glass.Add(side);
        }

        if (layout.HasTransom)
        {
            var transom = new PartBuilder("transom", $"Фрамуга_{layout.Width - 2 * DoorLayout.Profile}x{DoorLayout.TransomHeight}", "SLDPRT · стеклопакет 4-16-4");
            transom.Box(Materials.Glass, x0 + p, x1 - p, leafY1 + p, yTop, -0.014, 0.014, meshFace: true);
            glass.Add(transom);
        }

        // Прозрачные детали добавляются последними — так WPF корректно смешивает альфу
        foreach (var part in opaque) part.AddTo(scene);
        foreach (var part in glass) part.AddTo(scene);
        if (showroom)
            AddShowroom(scene, reflection, skip, x0, x1, depth, new Rect3D(leafX0, leafY0, -depth / 2, leafX1 - leafX0, leafY1 - leafY0, depth),
                hingeOnLeft: !handleOnLeft, outward: !inward);

        if (sceneMode)
        {
            // зеркальная копия всего, что стоит на полу, — видна сквозь полупрозрачный полированный пол
            foreach (var g in root.Children.OfType<GeometryModel3D>().Where(g => !skip.Contains(g)).ToList())
                reflection.Children.Add(Mirror(g));
            root.Children.Add(BuildShadows(wall, x0, x1, h, leafX0 + gap, leafX1 - gap, leafY0 + gap, leafY1 - gap, cfg));
        }

        scene.BottomSegments.Add((leafX0, leafX1, layout.LeafWidth.ToString()));
        if (layout.SideLeft) scene.BottomSegments.Add((x0 + p, leafX0 - p, DoorLayout.SideWidth.ToString()));
        if (layout.SideRight) scene.BottomSegments.Add((leafX1 + p, x1 - p, DoorLayout.SideWidth.ToString()));

        if (!showroom) root.Freeze();
        return scene;
    }

    // ---------- шоурум (главный экран в стиле Tesla) ----------

    /// <summary>Линии стыков режутся на отрезки не длиннее этого, м: заслонение считается по каждому отрезку.</summary>
    private const double SeamPiece = 0.04;

    /// <summary>Цвет пола шоурума — тот же, что у фона главного экрана внизу: пол без шва переходит в фон.</summary>
    public static readonly Color ShowroomFloor = Color.FromRgb(0xDC, 0xDC, 0xDC);

    /// <summary>Сетка остаётся на раме, когда полотно открывается (даже если лежит в границах полотна): стойки, порог,
    /// закривашка, лиштва, петли и заглушки стоек (компоненты папки «Заглушки» стоят в стенке стойки у кромки полотна),
    /// ванночки и эксцентрик замковой стойки, монтажная П-образная планка (добор, не часть рамы, но с полотном не открывается;
    /// «Планка замка» и «Прижимна-планка» — детали полотна).</summary>
    public static bool StaysOnFrame(string meshName) =>
        !InLeafAssembly(meshName) && StaysOnFrameByName(meshName);

    /// <summary>Деталь подсборки полотна (путь компонента идёт через «Полотно-…»): открывается с полотном, как бы она ни называлась.
    /// 23.12.2026: «Прижимна-планка» и «Лижа-петльова» внутри полотна попадали под правила рамы («планк», «петл») и оставались на месте.</summary>
    public static bool InLeafAssembly(string meshName) => PathGoesThrough(meshName, "Полотно");

    /// <summary>Деталь подсборки рамы (путь компонента идёт через «Рама-…»).</summary>
    public static bool InFrameAssembly(string meshName) => PathGoesThrough(meshName, "Рама");

    private static bool PathGoesThrough(string meshName, string assembly)
    {
        var path = meshName.Split('/');
        for (int i = 0; i < path.Length - 1; i++)
            if (path[i].StartsWith(assembly, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Деталь петли: путь компонента идёт через блок петель («Блок-петлів-…») или петлю («Петля-…»). Не всё, где в имени
    /// есть «петл»: «Стійка-петльова», «Лижа-петльова», «Лиштва-під-петлі» сдвигали ось поворота полотна (23.12.2026).</summary>
    public static bool IsHinge(string meshName) =>
        meshName.Split('/').Any(part => part.StartsWith("Блок-петл", StringComparison.OrdinalIgnoreCase) ||
                                        part.StartsWith("Петля", StringComparison.OrdinalIgnoreCase));

    /// <summary>Палец петли — он стоит точно на оси поворота полотна.</summary>
    public static bool IsHingePin(string meshName) =>
        IsHinge(meshName) && meshName.Split('/')[^1].StartsWith("Палець", StringComparison.OrdinalIgnoreCase);

    /// <summary>По чему искать ось поворота полотна: по пальцам петель, а если их в модели нет — по всем деталям петель.</summary>
    public static IReadOnlyList<T> HingeAxisParts<T>(IEnumerable<T> parts, Func<T, string> nameOf)
    {
        var hinges = parts.Where(p => IsHinge(nameOf(p))).ToList();
        var pins = hinges.Where(p => IsHingePin(nameOf(p))).ToList();
        return pins.Count > 0 ? pins : hinges;
    }

    private static bool StaysOnFrameByName(string meshName) =>
        meshName.Contains("Стійк", StringComparison.OrdinalIgnoreCase) || meshName.Contains("Поріг", StringComparison.OrdinalIgnoreCase) ||
        meshName.Contains("Закривашк", StringComparison.OrdinalIgnoreCase) || meshName.Contains("Лиштв", StringComparison.OrdinalIgnoreCase) ||
        meshName.Contains("петл", StringComparison.OrdinalIgnoreCase) || meshName.Contains("заглушк", StringComparison.OrdinalIgnoreCase) ||
        meshName.Contains("Ванночк", StringComparison.OrdinalIgnoreCase) || meshName.Contains("Ексцентрик", StringComparison.OrdinalIgnoreCase) ||
        meshName.Contains("П-подібна-планк", StringComparison.OrdinalIgnoreCase) ||
        // погонажный комплект стоит на стене: добор, телескопический наличник, стартовый брус, фрамуга
        // (24.12.2026, дверь 63: «добор и телеск. наличник выезжают вместе с полотном»)
        meshName.Contains("Погонажн", StringComparison.OrdinalIgnoreCase) || meshName.Contains("Добір", StringComparison.OrdinalIgnoreCase) ||
        meshName.Contains("Телеск", StringComparison.OrdinalIgnoreCase) || meshName.Contains("Стартов", StringComparison.OrdinalIgnoreCase) ||
        meshName.Contains("Фрамуг", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Зеркальный пол: зеркальная копия двери (y → −y) под полупрозрачной плоскостью цвета фона.
    /// У двери пол прозрачнее — отражение видно, к краям плотнее — пол растворяется в фоне. Под дверью — мягкая тень.
    /// </summary>
    private static void AddShowroom(DoorScene scene, Model3DGroup reflection, HashSet<Model3D> skip, double x0, double x1, double depth,
        Rect3D? leafBox, bool hingeOnLeft, bool outward)
    {
        var root = scene.Model;
        var door = root.Children.OfType<GeometryModel3D>().Where(g => !skip.Contains(g)).ToList();

        // Полотно — в свою группу с поворотом вокруг оси петель. У модели SolidWorks полотно — компоненты «Полотно…»,
        // с ним едет всё, что лежит в его границах (накладки, ручка, замок); рама, порог, лиштва и петли — на месте.
        string NameOf(GeometryModel3D g) => scene.MeshNames.TryGetValue(g, out var n) ? n : "";
        static bool IsFrame(string n) => StaysOnFrame(n);
        var leaf = leafBox ?? Rect3D.Empty;
        if (leafBox is null)
            foreach (var g in door.Where(g => NameOf(g).Contains("Полотн", StringComparison.OrdinalIgnoreCase)))
                leaf.Union(g.Bounds);
        var leafMeshes = new List<GeometryModel3D>();
        if (!leaf.IsEmpty)
        {
            const double tol = 0.02;
            foreach (var g in door)
            {
                var b = g.Bounds;
                bool inside = b.X >= leaf.X - tol && b.X + b.SizeX <= leaf.X + leaf.SizeX + tol &&
                              b.Y >= leaf.Y - tol && b.Y + b.SizeY <= leaf.Y + leaf.SizeY + tol;
                if (inside && !IsFrame(NameOf(g))) leafMeshes.Add(g);
            }
        }
        if (leafMeshes.Count > 0)
        {
            var hinges = HingeAxisParts(door, NameOf).Select(g => g.Bounds);
            var swing = LeafSwing.From(leaf, hinges, hingeOnLeft, outward);
            scene.LeafSwingSign = swing.OpenSign;
            // полотно модели SolidWorks может стоять приоткрытым: насколько — по граням «Полотна»; закрыть = довернуть назад,
            // открывать — дальше в ту же сторону, куда оно уже приоткрыто
            if (leafBox is null)
            {
                var plate = new List<Point3D>();
                foreach (var g in door.Where(g => NameOf(g).Contains("Полотн", StringComparison.OrdinalIgnoreCase)))
                    if (g.Geometry is MeshGeometry3D m)
                        foreach (int i in m.TriangleIndices) plate.Add(m.Positions[i]);
                double yaw = LeafSwing.YawOf(plate);
                if (Math.Abs(yaw) > 1)
                {
                    scene.LeafClosedAngle = -yaw;
                    swing = swing with { OpenSign = Math.Sign(yaw) };
                }
            }
            var rotation = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
            var transform = new RotateTransform3D(rotation, swing.Center);
            var leafGroup = new Model3DGroup { Transform = transform };
            foreach (var g in leafMeshes)
            {
                root.Children.Remove(g);
                leafGroup.Children.Add(g);
            }
            root.Children.Add(leafGroup);
            // отражение полотна — тот же поворот (ось вертикальна, зеркало по полу её не меняет)
            var mirroredLeaf = new Model3DGroup { Transform = transform };
            foreach (var g in leafMeshes) if (Mirror(g, ReflectionDepth) is { } m) mirroredLeaf.Children.Add(m);
            reflection.Children.Add(mirroredLeaf);
            scene.LeafRotation = rotation;
            scene.LeafOpenSign = swing.OpenSign;
            scene.LeafTransform = transform;
        }
        foreach (var g in door.Except(leafMeshes))
            if (Mirror(g, ReflectionDepth) is { } m) reflection.Children.Add(m);

        // линии стыков: рёбра лиштвы и накладок (МДФ одного декора иначе сливается — грани смотрят в одну сторону и освещены одинаково)
        var whole = Rect3D.Empty;
        foreach (var g in door) whole.Union(g.Bounds);
        scene.MiddleZ = whole.IsEmpty ? 0 : whole.Z + whole.SizeZ / 2;
        // линии рисуются поверх картинки, поэтому закрытое убирается расчётом: ребро под деталью, стоящей поверх (вырез в МДФ под
        // броненакладкой), — сразу; линии рамы за полотном — при каждой отрисовке (полотно поворачивается), по коробке полотна
        var onLeaf = new HashSet<GeometryModel3D>(leafMeshes);
        var leafBoxes = leafMeshes.ToDictionary(g => g, g => g.Bounds);
        var frameBoxes = door.Where(g => !onLeaf.Contains(g)).ToDictionary(g => g, g => g.Bounds);
        if (leafMeshes.Count > 0)
        {
            // коробка полотна — его большие листы: стальное полотно и накладки (ручка и петли её не раздувают)
            var slab = Rect3D.Empty;
            foreach (var b in leafBoxes.Values.Where(b => b.SizeX > leaf.SizeX / 2 && b.SizeY > leaf.SizeY / 2)) slab.Union(b);
            scene.LeafSlab = slab;
            // рама как коробки — её длинные детали: стойки, порог, лиштва (мелочь — заглушки, петли — линий полотна не закрывает)
            foreach (var pair in frameBoxes)
                if (Math.Max(pair.Value.SizeX, pair.Value.SizeY) > 0.3 && (InFrameAssembly(NameOf(pair.Key)) || MdfLook.ZoneOf(NameOf(pair.Key)) == FinishZone.Architrave))
                    scene.FrameBlocks.Add(pair.Value);
        }
        foreach (var g in door)
        {
            string name = NameOf(g);
            if (!name.Contains("Лиштв", StringComparison.OrdinalIgnoreCase) && !name.Contains("Накладк", StringComparison.OrdinalIgnoreCase)) continue;
            if (g.Geometry is not MeshGeometry3D m) continue;
            var points = m.TriangleIndices.Select(i => m.Positions[i]).ToList();
            bool outside = g.Bounds.Z + g.Bounds.SizeZ / 2 > scene.MiddleZ;
            bool leafPart = onLeaf.Contains(g);
            var above = (leafPart ? leafBoxes : frameBoxes).Where(pair => !ReferenceEquals(pair.Key, g)).Select(pair => pair.Value).ToList();
            (leafPart ? scene.LeafSeams : scene.Seams).AddRange(
                SeamEdges.Find(points, 30).SelectMany(e => SeamEdges.Split(e, SeamPiece)).Where(e => !SeamEdges.Covered(e, outside, above)).Select(e => (e, outside)));
        }

        var c = ShowroomFloor;
        // Прозрачность пола по радиусу: у двери пол полупрозрачный (видно отражение), дальше плотный, к краям исчезает —
        // плоскость растворяется в фоне без видимой кромки. Материал: чёрная подложка и цвет с ОДИНАКОВОЙ прозрачностью
        // (подложка гасит то, что под полом, цвет добавляется сверху) — обычное смешивание по альфе.
        // Слои под полом видны только сквозь полупрозрачный центр пола (дальше ~2,5 м от двери пол плотный) и там ровные —
        // небольшие квадраты ровного цвета; градиент самого пола — заранее в картинке. Градиентные кисти на плоскостях 12×12 м
        // WPF заново рисовал на процессоре каждый кадр движения камеры: поворот и сдвиг двери шли 17–23 кадра в секунду.
        void Layer(double y, (double At, byte Alpha)[] stops)
        {
            bool under = y < 0;
            var material = new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(under ? Solid(Colors.Black, stops[0].Alpha) : FadeTexture(Colors.Black, stops)));
            material.Children.Add(new EmissiveMaterial(under ? Solid(c, stops[0].Alpha) : FadeTexture(c, stops)));
            material.Freeze();
            double e = under ? UnderFloorHalf : 6;
            var mesh = new MeshBuilder();
            var q = Floor(-e, e, -e, e, y);
            mesh.AddQuad(q[0], q[1], q[2], q[3], new Vector3D(0, 1, 0));
            var model = new GeometryModel3D(mesh.ToMesh(), material);
            root.Children.Add(model);
            skip.Add(model);
        }
        // «Туман» под полом: несколько полупрозрачных слоёв цвета пола, глубже — непрозрачный.
        // Отражение у самого пола чёткое и тает с глубиной; сквозь прозрачный край пола оно не проступает.
        // Слои — снизу вверх (так WPF правильно смешивает прозрачность).
        Layer(-0.75, new (double, byte)[] { (0, 255), (0.62, 255), (0.98, 0) });
        foreach (double y in new[] { -0.5, -0.32, -0.18, -0.08 })
            Layer(y, new (double, byte)[] { (0, 70), (0.62, 70), (0.98, 0) });
        // сам пол — чуть выше нуля (без мерцания с нижними гранями двери)
        Layer(0.0004, new (double, byte)[] { (0, 120), (0.16, 190), (0.42, 255), (0.62, 255), (0.98, 0) });

        // мягкая тень: широкое светлое пятно и плотная полоса прямо под рамой
        var shadows = new Model3DGroup();
        double zb = -depth / 2, zf = depth / 2;
        // как Radial(…, центр): от тёмного в середине к прозрачному на краю — тоже заранее в картинке
        Decal(shadows, Floor(x0 - 0.22, x1 + 0.22, zb - 0.28, zf + 0.28, 0.0008), new(0, 1, 0), FadeTexture(Colors.Black, [(0, (byte)(0.34 * 255)), (1, 0)]));
        Decal(shadows, Floor(x0 - 0.04, x1 + 0.04, zb - 0.05, zf + 0.05, 0.0012), new(0, 1, 0), FadeTexture(Colors.Black, [(0, (byte)(0.5 * 255)), (1, 0)]));
        root.Children.Add(shadows);
        skip.Add(shadows);
    }

    // туман под полом — до ±2,6 м от двери: дальше 2,5 м пол уже плотный (прозрачность 255 с 0,42 радиуса 6 м) и его закрывает
    private const double UnderFloorHalf = 2.6;

    private static Brush Solid(Color color, byte alpha)
    {
        var b = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        b.Freeze();
        return b;
    }

    private static readonly Dictionary<string, Brush> Fades = new();

    /// <summary>Радиальный градиент прозрачности (центр — середина, радиус — полкартинки, за краем — последняя точка), как
    /// RadialGradientBrush, но посчитанный один раз в картинку 512×512: картинку WPF кладёт в видеокарту один раз.</summary>
    private static Brush FadeTexture(Color color, (double At, byte Alpha)[] stops)
    {
        string key = $"{color}|{string.Join(";", stops.Select(x => $"{x.At}:{x.Alpha}"))}";
        lock (Fades)
        {
            if (Fades.TryGetValue(key, out var cached)) return cached;
            const int n = 512;
            var px = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double dx = (x + 0.5) / n - 0.5, dy = (y + 0.5) / n - 0.5;
                    double r = Math.Sqrt(dx * dx + dy * dy) / 0.5;
                    double a = stops[^1].Alpha;
                    if (r <= stops[0].At) a = stops[0].Alpha;
                    else
                        for (int k = 1; k < stops.Length; k++)
                            if (r <= stops[k].At)
                            {
                                double t = (r - stops[k - 1].At) / (stops[k].At - stops[k - 1].At);
                                a = stops[k - 1].Alpha + (stops[k].Alpha - stops[k - 1].Alpha) * t;
                                break;
                            }
                    double f = a / 255;   // Pbgra32 — цвет, умноженный на прозрачность
                    int i = (y * n + x) * 4;
                    px[i] = (byte)Math.Round(color.B * f);
                    px[i + 1] = (byte)Math.Round(color.G * f);
                    px[i + 2] = (byte)Math.Round(color.R * f);
                    px[i + 3] = (byte)Math.Round(a);
                }
            var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
            bitmap.Freeze();
            var brush = new ImageBrush(bitmap);
            brush.Freeze();
            Fades[key] = brush;
            return brush;
        }
    }

    // ---------- окружение ----------

    private static void AddEnvironment(Model3DGroup root, HashSet<Model3D> skip, WallSpec wall)
    {
        double WallFront = wall.Front, WallBack = wall.Back, x0 = wall.X0, x1 = wall.X1, h = wall.Top;
        const double e = SceneTextures.Extent, top = SceneTextures.WallHeight;

        // Полы — огромные плоскости с повторяющейся бесшовной текстурой (UV в метрах / размер плитки),
        // чтобы край пола не попадал в кадр ни при каком размере окна. Полупрозрачные — сквозь них видно отражение.
        const double ft = SceneTextures.FloorTile, wt = SceneTextures.WallTile;
        var outsideFloor = new MeshBuilder();
        FloorQuad(outsideFloor, -e, e, WallFront, e, (x, z) => new Point(x / ft, z / ft));
        var insideFloor = new MeshBuilder();
        // паркет: доски идут от стены вглубь комнаты; u — слева направо для смотрящего из комнаты
        FloorQuad(insideFloor, -e, e, -e, WallBack, (x, z) => new Point(-x / ft, -z / ft));
        var f1 = new GeometryModel3D(outsideFloor.ToMesh(), Materials.Lit(Tiled(SceneTextures.StoneTiles(), 0.86), 0.35, 60));
        var f2 = new GeometryModel3D(insideFloor.ToMesh(), Materials.Lit(Tiled(SceneTextures.ParquetBlock(), 0.9), 0.3, 40));
        // под проёмом, между наружной и внутренней стеной, — тот же паркет, что в комнате: доски продолжаются без шва
        var opening = new MeshBuilder();
        FloorQuad(opening, x0, x1, WallBack, WallFront, (x, z) => new Point(-x / ft, -z / ft));
        var f3 = new GeometryModel3D(opening.ToMesh(), f2.Material);
        root.Children.Add(f1);
        root.Children.Add(f2);
        root.Children.Add(f3);
        skip.Add(f1);
        skip.Add(f2);
        skip.Add(f3);

        // Стена: сетка 3×2 без среднего нижнего блока (проём) — вершины соседних блоков совпадают, швов нет
        var front = new MeshBuilder();
        var back = new MeshBuilder();
        double[] xs = { -e, x0, x1, e };
        double[] ys = { 0, h, top };
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                if (i == 1 && j == 0) continue;
                double xa = xs[i], xb = xs[i + 1], ya = ys[j], yb = ys[j + 1];
                Point Out(double x, double y) => new(x / wt, (top - y) / wt);
                Point In(double x, double y) => new(-x / wt, (top - y) / wt);
                front.AddQuadUv(new(xa, ya, WallFront), new(xb, ya, WallFront), new(xb, yb, WallFront), new(xa, yb, WallFront), new(0, 0, 1),
                    Out(xa, ya), Out(xb, ya), Out(xb, yb), Out(xa, yb));
                back.AddQuadUv(new(xb, ya, WallBack), new(xa, ya, WallBack), new(xa, yb, WallBack), new(xb, yb, WallBack), new(0, 0, -1),
                    In(xb, ya), In(xa, ya), In(xa, yb), In(xb, yb));
            }
        }
        root.Children.Add(new GeometryModel3D(front.ToMesh(), Materials.Lit(Tiled(SceneTextures.Plaster(false), 1), 0.02, 6)));
        root.Children.Add(new GeometryModel3D(back.ToMesh(), Materials.Lit(Tiled(SceneTextures.Plaster(true), 1), 0.04, 8)));

        // Откосы проёма освещаются по-настоящему — так виден объём
        var reveal = new MeshBuilder();
        reveal.AddQuad(new(x0, 0, WallFront), new(x0, 0, WallBack), new(x0, h, WallBack), new(x0, h, WallFront), new(1, 0, 0));
        reveal.AddQuad(new(x1, 0, WallBack), new(x1, 0, WallFront), new(x1, h, WallFront), new(x1, h, WallBack), new(-1, 0, 0));
        reveal.AddQuad(new(x0, h, WallBack), new(x1, h, WallBack), new(x1, h, WallFront), new(x0, h, WallFront), new(0, -1, 0));
        root.Children.Add(new GeometryModel3D(reveal.ToMesh(), Materials.Lit(Color.FromRgb(0xEA, 0xE8, 0xE3), 0.02, 6)));

        // Плинтус изнутри
        var skirting = new MeshBuilder();
        skirting.AddBox(new Rect3D(-e, 0, WallBack - 0.016, wall.SkirtX0 + e, 0.08, 0.016));
        skirting.AddBox(new Rect3D(wall.SkirtX1, 0, WallBack - 0.016, e - wall.SkirtX1, 0.08, 0.016));
        root.Children.Add(new GeometryModel3D(skirting.ToMesh(), Materials.Lit(Color.FromRgb(0xF2, 0xF1, 0xEC), 0.25, 30)));

        // Туи в глянцевых кашпо у входа
        var potMat = Materials.Lit(Color.FromRgb(0xF3, 0xF3, 0xF0), 0.5, 45);
        var foliage = new ImageBrush(SceneTextures.Foliage());
        var bushMat = Materials.Lit(foliage, 0.05, 8);
        double PlantZ = wall.PlantZ;
        foreach (double px in PlantX(x0, x1))
        {
            var pot = new MeshBuilder();
            pot.AddCylinderY(px, PlantZ, 0.17, 0, 0.41, 40);
            pot.AddCylinderY(px, PlantZ, 0.185, 0.41, 0.45, 40);
            root.Children.Add(new GeometryModel3D(pot.ToMesh(), potMat));
            var bush = new MeshBuilder();
            bush.AddSphere(new Point3D(px, 0.45 + 0.25, PlantZ), 0.27, 48, 30, roughness: 0.09);
            root.Children.Add(new GeometryModel3D(bush.ToMesh(), bushMat));
        }
    }


    private static double[] PlantX(double x0, double x1) => new[] { x0 - 0.5, x1 + 0.5 };

    /// <summary>Кисть, повторяющая текстуру каждую единицу UV (одна плитка на единицу).</summary>
    private static Brush Tiled(BitmapSource texture, double opacity) => new ImageBrush(texture)
    {
        TileMode = TileMode.Tile,
        ViewportUnits = BrushMappingMode.Absolute,
        Viewport = new Rect(0, 0, 1, 1),
        Opacity = opacity,
    };

    private static void FloorQuad(MeshBuilder m, double xa, double xb, double za, double zb, Func<double, double, Point> uv) =>
        m.AddQuadUv(new(xa, 0, zb), new(xb, 0, zb), new(xb, 0, za), new(xa, 0, za), new(0, 1, 0),
            uv(xa, zb), uv(xb, zb), uv(xb, za), uv(xa, za));

    /// <summary>Мягкие тени: у основания стены, под кашпо, от кроны на стене, от откосов на коробке
    /// и от коробки на створке. Свет падает сверху слева, поэтому тени — справа и снизу.</summary>
    private static Model3DGroup BuildShadows(WallSpec wall, double x0, double x1, double h, double lx0, double lx1, double ly0, double ly1,
        DoorConfiguration cfg, bool includeDoor = true)
    {
        double WallFront = wall.Front, WallBack = wall.Back, PlantZ = wall.PlantZ;
        bool sameInside = cfg.InsideSameAsOutside;
        var group = new Model3DGroup();
        const double e = SceneTextures.Extent;
        const double y = 0.0012;

        // --- свет: мягкое пятно у двери, к краям сцена темнеет (вместо запекания в текстуры, которые теперь повторяются) ---
        WallLight(group, wall, inside: false);
        WallLight(group, wall, inside: true);
        Decal(group, Floor(-e, e, WallFront, e, y * 0.5), new(0, 1, 0),
            Vignette(0.34, new((-0.3 + e) / (2 * e), (0.9 - WallFront) / (e - WallFront)), 5.5 / (2 * e), 5.5 / (e - WallFront)));
        Decal(group, Floor(-e, e, -e, WallBack, y * 0.5), new(0, 1, 0),
            Vignette(0.34, new((0.3 + e) / (2 * e), (-0.9 + e) / (WallBack + e)), 5.5 / (2 * e), 5.5 / (WallBack + e)));

        // --- снаружи ---
        Decal(group, Floor(-e, e, WallFront, WallFront + 0.4, y), new(0, 1, 0), Linear(0.2, new(0.5, 0), new(0.5, 1)));
        Decal(group, Floor(x0 - 0.05, x1 + 0.05, WallFront, WallFront + 0.16, y * 2), new(0, 1, 0), Linear(0.22, new(0.5, 0), new(0.5, 1)));
        foreach (double px in PlantX(wall.X0, wall.X1))
        {
            Decal(group, Floor(px - 0.3, px + 0.38, PlantZ - 0.32, PlantZ + 0.3, y * 3), new(0, 1, 0), Radial(0.5, new(0.45, 0.42)));
            Decal(group, Front(px - 0.2, px + 0.62, 0.05, 0.95, WallFront + 0.0012), new(0, 0, 1), Radial(0.16, new(0.55, 0.55)));
        }
        if (!includeDoor)
        {
            // у модели из SolidWorks своя геометрия коробки и полотна — тени на них не рисуем
            Decal(group, Floor(-e, e, WallBack - 0.4, WallBack - 0.016, y), new(0, 1, 0), Linear(0.2, new(0.5, 1), new(0.5, 0)));
            return group;
        }
        const double leafZ = 0.0406;
        Decal(group, Front(lx0, lx1, ly1 - 0.06, ly1, leafZ), new(0, 0, 1), Linear(0.3, new(0.5, 0), new(0.5, 1)));
        Decal(group, Front(lx0, lx0 + 0.04, ly0, ly1, leafZ + 0.0002), new(0, 0, 1), Linear(0.28, new(0, 0.5), new(1, 0.5)));
        Decal(group, Front(lx1 - 0.02, lx1, ly0, ly1, leafZ + 0.0002), new(0, 0, 1), Linear(0.12, new(1, 0.5), new(0, 0.5)));

        // --- изнутри (левый край для смотрящего из комнаты — это +x) ---
        Decal(group, Floor(-e, e, WallBack - 0.4, WallBack - 0.016, y), new(0, 1, 0), Linear(0.2, new(0.5, 1), new(0.5, 0)));
        double frameBack = -DoorLayout.Depth * Mm / 2 - 0.0006;
        // изнутри откос глубокий — он отбрасывает тень на раму у края проёма
        Decal(group, Back(wall.X1 - 0.1, wall.X1, 0, wall.Top, frameBack), new(0, 0, -1), Linear(0.36, new(0, 0.5), new(1, 0.5)));
        Decal(group, Back(wall.X0, wall.X1, wall.Top - 0.1, wall.Top, frameBack - 0.0002), new(0, 0, -1), Linear(0.32, new(0.5, 0), new(0.5, 1)));
        double leafBack = (sameInside ? -0.028 : -0.0292) - 0.0006;
        Decal(group, Back(lx0, lx1, ly1 - 0.06, ly1, leafBack), new(0, 0, -1), Linear(0.28, new(0.5, 0), new(0.5, 1)));
        Decal(group, Back(lx1 - 0.04, lx1, ly0, ly1, leafBack - 0.0002), new(0, 0, -1), Linear(0.26, new(0, 0.5), new(1, 0.5)));
        return group;
    }

    // Четырёхугольники с UV (0,1)(1,1)(1,0)(0,0): u слева направо для смотрящего, v = 0 сверху / дальний край
    private static Point3D[] Front(double xa, double xb, double ya, double yb, double z) =>
        new Point3D[] { new(xa, ya, z), new(xb, ya, z), new(xb, yb, z), new(xa, yb, z) };

    private static Point3D[] Back(double xa, double xb, double ya, double yb, double z) =>
        new Point3D[] { new(xb, ya, z), new(xa, ya, z), new(xa, yb, z), new(xb, yb, z) };

    private static Point3D[] Floor(double xa, double xb, double za, double zb, double y) =>
        new Point3D[] { new(xa, y, zb), new(xb, y, zb), new(xb, y, za), new(xa, y, za) };

    private static void Decal(Model3DGroup group, Point3D[] q, Vector3D n, Brush brush)
    {
        var m = new MeshBuilder();
        m.AddQuad(q[0], q[1], q[2], q[3], n);
        var material = new DiffuseMaterial(brush);
        material.Freeze();
        group.Children.Add(new GeometryModel3D(m.ToMesh(), material));
    }

    /// <summary>Пятно света на стене вокруг проёма: та же сетка без проёма, UV — по всей стене,
    /// поэтому градиент непрерывен, а сама дверь в проёме не затемняется.</summary>
    private static void WallLight(Model3DGroup group, WallSpec wall, bool inside)
    {
        double WallFront = wall.Front, WallBack = wall.Back, x0 = wall.X0, x1 = wall.X1, h = wall.Top;
        const double e = SceneTextures.Extent, top = SceneTextures.WallHeight;
        double z = inside ? WallBack - 0.0008 : WallFront + 0.0008;
        var n = new Vector3D(0, 0, inside ? -1 : 1);
        double[] xs = { -e, x0, x1, e };
        double[] ys = { 0, h, top };
        Point Uv(double x, double y) => new((inside ? e - x : x + e) / (2 * e), (top - y) / top);
        var m = new MeshBuilder();
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                if (i == 1 && j == 0) continue;
                double xa = xs[i], xb = xs[i + 1], ya = ys[j], yb = ys[j + 1];
                if (inside)
                    m.AddQuadUv(new(xb, ya, z), new(xa, ya, z), new(xa, yb, z), new(xb, yb, z), n, Uv(xb, ya), Uv(xa, ya), Uv(xa, yb), Uv(xb, yb));
                else
                    m.AddQuadUv(new(xa, ya, z), new(xb, ya, z), new(xb, yb, z), new(xa, yb, z), n, Uv(xa, ya), Uv(xb, ya), Uv(xb, yb), Uv(xa, yb));
            }
        }
        // центр пятна — чуть выше и левее двери для смотрящего (свет падает сверху слева)
        double cx = inside ? 0.6 : -0.6;
        var brush = Vignette(inside ? 0.3 : 0.24, Uv(cx, 2.5), 4.5 / (2 * e), 3.2 / top);
        var material = new DiffuseMaterial(brush);
        material.Freeze();
        group.Children.Add(new GeometryModel3D(m.ToMesh(), material));
    }

    /// <summary>Прозрачный центр и затемнение к краю; за пределами радиуса затемнение сохраняется (Pad).</summary>
    private static Brush Vignette(double alpha, Point center, double radiusX, double radiusY)
    {
        var b = new RadialGradientBrush
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = radiusX,
            RadiusY = radiusY,
            SpreadMethod = GradientSpreadMethod.Pad,
        };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.35));
        b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 255), 0, 0, 0), 1));
        b.Freeze();
        return b;
    }

    private static Brush Linear(double alpha, Point dark, Point clear)
    {
        var b = new LinearGradientBrush(Color.FromArgb((byte)(alpha * 255), 0, 0, 0), Color.FromArgb(0, 0, 0, 0), dark, clear);
        b.Freeze();
        return b;
    }

    private static Brush Radial(double alpha, Point center)
    {
        var b = new RadialGradientBrush(Color.FromArgb((byte)(alpha * 255), 0, 0, 0), Color.FromArgb(0, 0, 0, 0))
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        b.Freeze();
        return b;
    }

    // шоурум: пол у двери полупрозрачный, дальше плотный — в отражении видны только нижние ~30 см двери; выше отражение
    // не строится (вращение — каждый кадр рисуется и отражение: всё, что выше, — лишняя работа)
    private const double ReflectionDepth = 0.5;   // м от пола

    /// <summary>Зеркальная копия относительно плоскости пола (y → −y) с перевёрнутым обходом треугольников. below — только
    /// треугольники, хоть одной вершиной ниже этой высоты; нет таких — null.</summary>
    private static GeometryModel3D? Mirror(GeometryModel3D source, double below)
    {
        var mesh = (MeshGeometry3D)source.Geometry;
        if (mesh.Bounds.Y >= below) return null;
        var kept = new List<int>(mesh.TriangleIndices.Count);
        for (int i = 0; i + 2 < mesh.TriangleIndices.Count; i += 3)
        {
            int a = mesh.TriangleIndices[i], b = mesh.TriangleIndices[i + 1], c = mesh.TriangleIndices[i + 2];
            if (Math.Min(mesh.Positions[a].Y, Math.Min(mesh.Positions[b].Y, mesh.Positions[c].Y)) < below) kept.AddRange([a, b, c]);
        }
        if (kept.Count == 0) return null;
        if (kept.Count == mesh.TriangleIndices.Count) return Mirror(source);
        var part = new MeshGeometry3D { Positions = mesh.Positions, Normals = mesh.Normals, TextureCoordinates = mesh.TextureCoordinates, TriangleIndices = new Int32Collection(kept) };
        return Mirror(new GeometryModel3D(part, source.Material) { BackMaterial = source.BackMaterial });
    }

    /// <summary>Зеркальная копия относительно плоскости пола (y → −y) с перевёрнутым обходом треугольников.</summary>
    private static GeometryModel3D Mirror(GeometryModel3D source)
    {
        var mesh = (MeshGeometry3D)source.Geometry;
        var positions = new Point3DCollection(mesh.Positions.Count);
        foreach (var p in mesh.Positions) positions.Add(new Point3D(p.X, -p.Y, p.Z));
        var normals = new Vector3DCollection(mesh.Normals.Count);
        foreach (var n in mesh.Normals) normals.Add(new Vector3D(n.X, -n.Y, n.Z));
        var indices = new Int32Collection(mesh.TriangleIndices.Count);
        for (int i = 0; i + 2 < mesh.TriangleIndices.Count; i += 3)
        {
            indices.Add(mesh.TriangleIndices[i]);
            indices.Add(mesh.TriangleIndices[i + 2]);
            indices.Add(mesh.TriangleIndices[i + 1]);
        }
        var mirrored = new MeshGeometry3D { Positions = positions, Normals = normals, TextureCoordinates = mesh.TextureCoordinates, TriangleIndices = indices };
        mirrored.Freeze();
        return new GeometryModel3D(mirrored, source.Material) { BackMaterial = source.BackMaterial };
    }

    // покраска детали рамы зависит только от её треугольников и оцинковки — для той же сетки не пересчитывается
    // (сцена пересобирается при смене цвета, размера, вида — сетки модели те же)
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<Point3D>, Tuple<IReadOnlyList<bool>?, List<Point3D>, List<Point3D>>> Paintings = new();

    // модель двери внутрь — развёрнутая, одна и та же на все перестройки: покраска запоминается по её сеткам
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FittedModel, FittedModel> Turned = new();

    private static IEnumerable<RawMesh> FrameMeshes(DoorConfiguration cfg, FittedModel model) =>
        (cfg.Swing == SwingDirection.Inward ? Turned.GetValue(model, ModelFitter.TurnAround) : model).Meshes.Where(m => PaintSides.IsFramePart(m.Name));

    /// <summary>Покраска граней рамы для сцены по этой модели уже посчитана (сцена строится быстро).</summary>
    public static bool IsPrepared(DoorConfiguration cfg, FittedModel model) =>
        FrameMeshes(cfg, model).All(m => Paintings.TryGetValue(m.Triangles, out var known) && ReferenceEquals(known.Item1, m.Bare));

    /// <summary>Покраска граней рамы — заранее, в фоновом потоке (секунды расчёта; в окне оно переставало отвечать).</summary>
    public static void Prepare(DoorConfiguration cfg, FittedModel model)
    {
        foreach (var m in FrameMeshes(cfg, model)) PaintedOf(m);
        WarmTextures(cfg);
    }

    /// <summary>Текстуры дерева МДФ (накладки и лиштва) — заранее, в фоновом потоке: первое создание текстуры — секунды
    /// (замер 23.12.2026: 2,4 с в потоке окна при первой постройке сцены). Материал заморожен — годится в любом потоке.</summary>
    public static void WarmTextures(DoorConfiguration cfg)
    {
        foreach (string id in new[] { cfg.LeafFinishId, cfg.ArchitraveFinishId })
            if (Catalog.FindFinish(id) is { Kind: FinishKind.Wood } wood) Materials.Mdf(wood);
    }

    /// <summary>Покраска граней детали рамы (крашеные и некрашеные треугольники) — для сохранения вместе со сценой; не рама — null.</summary>
    public static (IReadOnlyList<Point3D> Painted, IReadOnlyList<Point3D> Bare)? PaintingOf(RawMesh m)
    {
        if (!PaintSides.IsFramePart(m.Name)) return null;
        var (painted, bare) = PaintedOf(m);
        return (painted, bare);
    }

    /// <summary>Покраска граней детали рамы, посчитанная раньше (из сохранённой сцены): расчёт — секунды, с ней сцена строится сразу.</summary>
    public static void RememberPainting(RawMesh m, List<Point3D> painted, List<Point3D> bare) =>
        Paintings.AddOrUpdate(m.Triangles, Tuple.Create(m.Bare, painted, bare));

    private static (List<Point3D> Painted, List<Point3D> Bare) PaintedOf(RawMesh m)
    {
        if (Paintings.TryGetValue(m.Triangles, out var known) && ReferenceEquals(known.Item1, m.Bare)) return (known.Item2, known.Item3);
        var (painted, bare) = PaintSides.Painted(m.Triangles, m.Bare);
        Paintings.AddOrUpdate(m.Triangles, Tuple.Create(m.Bare, painted, bare));
        return (painted, bare);
    }

    /// <summary>Модель из SolidWorks: по сетке на компонент, с цветом компонента; вся модель — одна выбираемая деталь.
    /// Обход треугольников тесселяции SolidWorks не гарантирован, поэтому обратная сторона рисуется тем же материалом.</summary>
    private static void AddExternalModel(DoorScene scene, FittedModel model, string name, Func<string, Finish?> mdfFinish)
    {
        var part = new ScenePart("sw-model", name, $"SLDASM · {model.WidthMm:0}×{model.HeightMm:0}×{model.DepthMm:0} мм");
        var transparent = new List<GeometryModel3D>();
        var clock = System.Diagnostics.Stopwatch.StartNew(); long tBounds, tSplit, tAdd = 0, tMesh = 0, tUnion = 0, mark;
        // стойки и порог: грани с оцинковкой в SolidWorks — некрашеный металл (отдельной сеткой, та же деталь)
        // грани лицом наружу — без обратной стороны (иначе стороны листа просвечивают друг сквозь друга)
        var meshes = model.Meshes.SelectMany(m =>
        {
            // развёрнута по нормалям SolidWorks — без обратной стороны (вдвое меньше треугольников на кадр, и в отражении тоже)
            if (!PaintSides.IsFramePart(m.Name)) return new[] { (Mesh: m, Oriented: m.Oriented, Wood: (Finish?)null) };
            var (outer, inner) = PaintedOf(m);
            return new[] { (m with { Triangles = outer }, true, (Finish?)null), (m with { Triangles = inner, Color = PaintSides.InnerColor(m.Color) }, true, (Finish?)null) };
        });
        // МДФ с декором дерева: лицевая сторона — текстурой вдоль детали, остальное (тыл, кромки) — цветом отделки;
        // лицо — от середины двери (см. MdfLook.FaceSplit). Краска RAL — цветом, как остальное
        var all = Rect3D.Empty;
        foreach (var m in model.Meshes) foreach (var p in m.Triangles) all.Union(p);
        var middle = all.IsEmpty ? new Point3D() : new Point3D(all.X + all.SizeX / 2, all.Y + all.SizeY / 2, all.Z + all.SizeZ / 2);
        tBounds = clock.ElapsedMilliseconds;
        var uvOf = new Dictionary<string, Func<Point3D, Vector3D, Point>>();
        meshes = meshes.SelectMany(x =>
        {
            if (mdfFinish(x.Item1.Name) is not { Kind: FinishKind.Wood } wood || x.Item1.Opacity < 1) return new[] { x };
            uvOf[x.Item1.Name] = MdfLook.Uv(x.Item1.Triangles, x.Item1.Name);   // развёртка — по всей детали
            var (face, rest) = MdfLook.FaceSplit(x.Item1.Triangles, middle);
            return new[] { (x.Item1 with { Triangles = face }, false, (Finish?)wood), (x.Item1 with { Triangles = rest }, x.Item2, (Finish?)null) };
        }).ToList();
        tSplit = clock.ElapsedMilliseconds - tBounds;
        foreach (var (mesh, oriented, wood) in meshes)
        {
            mark = clock.ElapsedMilliseconds;
            var builder = new MeshBuilder();
            if (wood is null) builder.AddTriangles(mesh.Triangles);
            else builder.AddTriangles(mesh.Triangles, uvOf[mesh.Name]);
            tAdd += clock.ElapsedMilliseconds - mark;
            if (builder.TriangleCount == 0) continue;
            mark = clock.ElapsedMilliseconds;
            var material = wood is null ? Materials.Lit(new SolidColorBrush(mesh.Color) { Opacity = mesh.Opacity }, 0.3, 30) : Materials.Mdf(wood);
            var geometry = new GeometryModel3D(builder.ToMesh(), material) { BackMaterial = oriented ? null : material };
            tMesh += clock.ElapsedMilliseconds - mark;
            mark = clock.ElapsedMilliseconds;
            foreach (var p in mesh.Triangles) part.Bounds = Rect3D.Union(part.Bounds, new Rect3D(p, new Size3D(0, 0, 0)));
            tUnion += clock.ElapsedMilliseconds - mark;
            scene.Lookup[geometry] = part;
            scene.MeshNames[geometry] = mesh.Name;
            scene.Triangles += builder.TriangleCount;
            if (mesh.Opacity < 1) transparent.Add(geometry);
            else scene.Model.Children.Add(geometry);
        }
        foreach (var g in transparent) scene.Model.Children.Add(g);
        scene.Parts.Add(part);
        if (clock.ElapsedMilliseconds > 300)
            Services.Journal.Append("Info", $"Модель в сцене по шагам: габарит {tBounds} мс, покраска и дерево {tSplit} мс, треугольники {tAdd} мс, сетки WPF {tMesh} мс, границы {tUnion} мс; сеток {meshes.Count()}");
    }

    // ---------- ручки ----------

    private static void BuildHandle(PartBuilder part, HandleOption handle, double hx, double towardHinge, double leafY0, double leafY1)
    {
        const double centerY = 1.05;
        if (handle.Style == HandleStyle.Lever)
        {
            part.Box(Materials.Steel, hx - 0.014, hx + 0.014, centerY - 0.11, centerY + 0.05, 0.040, 0.050);
            part.Box(Materials.Steel, hx - 0.008, hx + 0.008, centerY - 0.008, centerY + 0.008, 0.050, 0.072);
            part.Box(Materials.Steel, hx, hx + towardHinge * 0.14, centerY - 0.009, centerY + 0.009, 0.064, 0.080);
            part.Box(Materials.Dark, hx - 0.007, hx + 0.007, centerY - 0.095, centerY - 0.07, 0.050, 0.051, edges: false);
            return;
        }

        double length = Math.Min(handle.LengthMm * 0.001, leafY1 - leafY0 - 0.3);
        double y0 = Math.Max(leafY0 + 0.12, centerY - length / 2);
        double y1 = y0 + length;

        switch (handle.Style)
        {
            case HandleStyle.BarRound:
                part.Box(Materials.Steel, hx - 0.008, hx + 0.008, y0 + 0.06, y0 + 0.076, 0.040, 0.100);
                part.Box(Materials.Steel, hx - 0.008, hx + 0.008, y1 - 0.076, y1 - 0.06, 0.040, 0.100);
                part.Cylinder(Materials.Steel, hx, 0.111, 0.016, y0, y1);
                break;
            case HandleStyle.BarSquare:
                part.Box(Materials.Steel, hx - 0.008, hx + 0.008, y0 + 0.06, y0 + 0.076, 0.040, 0.096);
                part.Box(Materials.Steel, hx - 0.008, hx + 0.008, y1 - 0.076, y1 - 0.06, 0.040, 0.096);
                part.Box(Materials.Steel, hx - 0.020, hx + 0.020, y0, y1, 0.096, 0.116);
                break;
            case HandleStyle.Flush:
                part.Box(Materials.Dark, hx - 0.018, hx + 0.018, y0, y1, 0.0395, 0.0408);
                part.Box(Materials.Led, hx - 0.004, hx + 0.004, y0 + 0.012, y1 - 0.012, 0.0408, 0.0414, edges: false);
                break;
        }
        // цилиндр замка
        part.Box(Materials.Steel, hx + towardHinge * 0.05 - 0.009, hx + towardHinge * 0.05 + 0.009, 0.95, 0.985, 0.040, 0.047);
    }

    /// <summary>Нажимная ручка и поворотник замка с внутренней стороны.</summary>
    private static void BuildInsideLever(PartBuilder part, double hx, double towardHinge, double backZ)
    {
        const double centerY = 1.05;
        part.Box(Materials.Steel, hx - 0.014, hx + 0.014, centerY - 0.11, centerY + 0.05, backZ - 0.01, backZ);
        part.Box(Materials.Steel, hx - 0.008, hx + 0.008, centerY - 0.008, centerY + 0.008, backZ - 0.032, backZ - 0.01);
        part.Box(Materials.Steel, hx, hx + towardHinge * 0.14, centerY - 0.009, centerY + 0.009, backZ - 0.04, backZ - 0.024);
        part.Box(Materials.Steel, hx - 0.004, hx + 0.004, centerY - 0.1, centerY - 0.066, backZ - 0.022, backZ - 0.01);
    }

    private sealed class PartBuilder
    {
        private readonly List<(Material Material, MeshBuilder Mesh)> _meshes = new();

        public PartBuilder(string key, string title, string subtitle) => Part = new ScenePart(key, title, subtitle);

        public ScenePart Part { get; }

        public void Box(Material material, double xa, double xb, double ya, double yb, double za, double zb,
            bool meshFace = false, bool edges = true)
        {
            double x0 = Math.Min(xa, xb), x1 = Math.Max(xa, xb);
            double y0 = Math.Min(ya, yb), y1 = Math.Max(ya, yb);
            double z0 = Math.Min(za, zb), z1 = Math.Max(za, zb);
            var rect = new Rect3D(x0, y0, z0, x1 - x0, y1 - y0, z1 - z0);
            MeshFor(material).AddBox(rect);
            Part.Bounds = Rect3D.Union(Part.Bounds, rect);
            if (meshFace) Part.MeshFaces.Add(new Rect3D(x0, y0, z1, x1 - x0, y1 - y0, 0));
            if (!edges) return;

            var c = new[]
            {
                new Point3D(x0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0),
                new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1),
            };
            for (int i = 0; i < 4; i++)
            {
                Part.Edges.Add((c[i], c[(i + 1) % 4]));
                Part.Edges.Add((c[i + 4], c[(i + 1) % 4 + 4]));
                Part.Edges.Add((c[i], c[i + 4]));
            }
        }

        public void Cylinder(Material material, double cx, double cz, double radius, double y0, double y1)
        {
            const int segments = 24;
            MeshFor(material).AddCylinderY(cx, cz, radius, y0, y1, segments);
            Part.Bounds = Rect3D.Union(Part.Bounds, new Rect3D(cx - radius, y0, cz - radius, 2 * radius, y1 - y0, 2 * radius));
            for (int i = 0; i < 12; i++)
            {
                double a0 = Math.PI * i / 6, a1 = Math.PI * (i + 1) / 6;
                var p0 = new Point3D(cx + radius * Math.Cos(a0), 0, cz + radius * Math.Sin(a0));
                var p1 = new Point3D(cx + radius * Math.Cos(a1), 0, cz + radius * Math.Sin(a1));
                Part.Edges.Add((p0 with { Y = y0 }, p1 with { Y = y0 }));
                Part.Edges.Add((p0 with { Y = y1 }, p1 with { Y = y1 }));
                if (i % 3 == 0) Part.Edges.Add((p0 with { Y = y0 }, p0 with { Y = y1 }));
            }
        }

        public void AddTo(DoorScene scene)
        {
            foreach (var (material, mesh) in _meshes)
            {
                var geometry = new GeometryModel3D(mesh.ToMesh(), material);
                scene.Model.Children.Add(geometry);
                scene.Lookup[geometry] = Part;
                scene.Triangles += mesh.TriangleCount;
            }
            scene.Parts.Add(Part);
        }

        private MeshBuilder MeshFor(Material material)
        {
            foreach (var (m, mesh) in _meshes)
                if (ReferenceEquals(m, material)) return mesh;
            var builder = new MeshBuilder();
            _meshes.Add((material, builder));
            return builder;
        }
    }
}
