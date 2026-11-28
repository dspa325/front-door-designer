using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Правка полки в «профиле крупно»: какая полка — какой размер SolidWorks какой детали (откалибровано на модели S63:
/// размер +3 мм → полка +3 мм), во что превращается правка и куда пишется. У каждой стойки и порога — свои значения.</summary>
public class ProfileFlangesTests
{
    private const string Hinge = "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", Lock = "Стійка-замкова-права-2-ПК-63-мм.SLDPRT",
        Top = "Стійка-верхня-2-ПК-63-мм.SLDPRT", Sill = "Поріг-2-ПК-63-мм.SLDPRT";

    // Ловит: полка на экране правит не тот размер (откалибровано: полки сопоставлены по положению, размер +3 → полка +3)
    [Fact]
    public void Flanges_have_roles_in_slice_order()
    {
        Assert.Equal(new[] { FlangeRole.PostLip, FlangeRole.PostWeb, FlangeRole.PostStep, FlangeRole.PostWidth, FlangeRole.FrameDepth,
                             FlangeRole.PostHem, FlangeRole.PostBack, FlangeRole.PostTail },
            Enumerable.Range(0, 8).Select(i => ProfileFlanges.Role(sill: false, i, count: 8)));
        Assert.Equal(new[] { FlangeRole.SillLip, FlangeRole.SillRise, FlangeRole.SillStep, FlangeRole.SillLedge, FlangeRole.FrameDepth,
                             FlangeRole.SillHeight, FlangeRole.SillFoot },
            Enumerable.Range(0, 7).Select(i => ProfileFlanges.Role(sill: true, i, count: 7)));
    }

    // Ловит: срез с другим числом полок (другая модель) — роли по номеру уже не те, правка ушла бы не в тот размер
    [Fact]
    public void Unexpected_flange_count_is_not_editable()
    {
        Assert.All(Enumerable.Range(0, 7), i => Assert.Equal(FlangeRole.None, ProfileFlanges.Role(sill: false, i, count: 7)));
        Assert.All(Enumerable.Range(0, 7), i => Assert.False(ProfileFlanges.Editable(ProfilePart.HingePost, i, 7)));
        var c = new FrameConstruction();
        Assert.Same(c, ProfileFlanges.Edit(c, ProfilePart.HingePost, 7, 9, shownMm: 8, wantedMm: 10));
    }

    // Пользователь: «общие размеры — только цвет, толщина металла и краска; всё остальное у каждой стойки и порога свои».
    // Ловит: правка полки одной стойки меняла все три (и глубина — ещё и порог)
    [Theory]
    [InlineData(ProfilePart.HingePost)]
    [InlineData(ProfilePart.TopPost)]
    [InlineData(ProfilePart.LockPost)]
    public void Post_edit_changes_only_that_post(ProfilePart part)
    {
        var c = new FrameConstruction();
        foreach (int index in new[] { 0, 4, 5, 6, 7 })   // концевая, глубина, подгиб, задняя, хвост
        {
            var e = ProfileFlanges.EditTo(c, part, index, 8, staleShownMm: 0, wantedMm: 30);
            Assert.Equal(30, ProfileFlanges.Shown(e, part, index, 8)!.Value, 3);
            foreach (var other in ProfileFlanges.Posts.Where(p => p != part))
                Assert.Equal(ProfileFlanges.Shown(c, other, index, 8), ProfileFlanges.Shown(e, other, index, 8));
            Assert.Equal(ProfileFlanges.Shown(c, ProfilePart.Sill43, 4, 7), ProfileFlanges.Shown(e, ProfilePart.Sill43, 4, 7));   // глубина порога — своя
        }
    }

    // Ловит: правка полки одного порога меняла все три высоты (размер писался во все конфигурации)
    [Theory]
    [InlineData(ProfilePart.Sill43)]
    [InlineData(ProfilePart.Sill33)]
    [InlineData(ProfilePart.Sill23)]
    public void Sill_edit_changes_only_that_sill(ProfilePart part)
    {
        var c = new FrameConstruction();
        foreach (int index in Enumerable.Range(0, 7))
        {
            double wanted = (ProfileFlanges.Shown(c, part, index, 7) ?? 0) + 2;
            var e = ProfileFlanges.EditTo(c, part, index, 7, staleShownMm: 0, wantedMm: wanted);
            Assert.Equal(wanted, ProfileFlanges.Shown(e, part, index, 7)!.Value, 3);
            foreach (var other in ProfileFlanges.Sills.Where(p => p != part))
                Assert.Equal(ProfileFlanges.Shown(c, other, index, 7), ProfileFlanges.Shown(e, other, index, 7));
            foreach (var post in ProfileFlanges.Posts)
                Assert.Equal(ProfileFlanges.Shown(c, post, 4, 8), ProfileFlanges.Shown(e, post, 4, 8));
        }
    }

    // Ловит: размер порога пишется во все конфигурации (у 43, 33 и 23 становится один) — только в конфигурацию своей высоты
    [Fact]
    public void Sill_dimensions_go_to_their_own_configuration()
    {
        var c = ProfileFlanges.EditTo(new FrameConstruction(), ProfilePart.Sill33, 4, 7, staleShownMm: 0, wantedMm: 50.6);   // готовая: + 2·0,25
        c = ProfileFlanges.EditTo(c, ProfilePart.Sill33, 0, 7, staleShownMm: 0, wantedMm: 9.25);   // готовая: + 0,25
        var dims = ConstructionPlan.For(63, c, "x").Dimensions.Where(d => d.Part == Sill).ToList();

        Assert.Equal(50.1, dims.Single(d => d.Dimension == "D7@Кромка глибини").ValueMm, 3);
        Assert.Equal("поріг [33 мм]", dims.Single(d => d.Dimension == "D7@Кромка глибини").Configuration);   // 43 и 23 не тронуты — не пишутся
        Assert.Equal(9, dims.Single(d => d.Dimension == "D7@Кінцева полиця").ValueMm, 3);
        Assert.Equal("поріг [33 мм]", dims.Single(d => d.Dimension == "D7@Кінцева полиця").Configuration);
        Assert.All(dims, d => Assert.NotNull(d.Configuration));
    }

    // Ловит: введённое число считается от устаревшего показанного (в поле ещё 50,1, а в настройках уже 50): правка «50»
    // уводила глубину на 0,1 дальше, а повторная — возвращала прежнее. В модель — ровно введённое
    [Fact]
    public void Edit_sets_exactly_the_typed_value_even_from_a_stale_field()
    {
        var c = new FrameConstruction();   // глубина порога в поле — 51
        var once = ProfileFlanges.EditTo(c, ProfilePart.Sill23, 4, 7, staleShownMm: 50.1, wantedMm: 50);
        Assert.Equal(50, ProfileFlanges.Shown(once, ProfilePart.Sill23, 4, 7)!.Value, 3);
        var hem = ProfileFlanges.EditTo(c, ProfilePart.LockPost, 5, 8, staleShownMm: 15, wantedMm: 18);
        Assert.Equal(18, ProfileFlanges.Shown(hem, ProfilePart.LockPost, 5, 8)!.Value, 3);
    }

    // Ловит: полка стойки пишется не в ту деталь или не в тот размер (у замковой и верхней — те же полки под другими именами)
    [Fact]
    public void Each_post_flange_goes_to_its_own_part()
    {
        var c = new FrameConstruction();
        c = ProfileFlanges.EditTo(c, ProfilePart.HingePost, 5, 8, 0, 18);
        c = ProfileFlanges.EditTo(c, ProfilePart.LockPost, 5, 8, 0, 17);
        c = ProfileFlanges.EditTo(c, ProfilePart.TopPost, 5, 8, 0, 19);
        var dims = ConstructionPlan.For(63, c, "x").Dimensions;

        Assert.Equal(18, dims.Single(d => d.Part == Hinge && d.Dimension == "D7@Підгин").ValueMm, 3);
        Assert.Equal(17, dims.Single(d => d.Part == Lock && d.Dimension == "D7@Підгин").ValueMm, 3);
        Assert.Equal(19, dims.Single(d => d.Part == Top && d.Dimension == "D7@Підгин").ValueMm, 3);
        Assert.All(dims.Where(d => d.Part != Sill), d => Assert.Null(d.Configuration));
    }

    // Ловит: план пишет нетронутые полки поверх правок, сделанных в самом SolidWorks
    [Fact]
    public void Untouched_flanges_are_not_written()
    {
        var dims = ConstructionPlan.For(63, new FrameConstruction(), "x").Dimensions;
        Assert.DoesNotContain(dims, d => d.Dimension is "D7@Підгин" or "Back@Профіль основи" or "D7@Кінцева полиця" or "D2@Профіль основи");
    }

    // Ловит: глубина и ширина профиля при толщине листа не держатся (лист растёт наружу: кромка 49 − 2·(t − 1)), а правка
    // глубины одной стойки — сдвигает и другие
    [Fact]
    public void Depth_edges_compensate_sheet_and_stay_per_post()
    {
        var c = new FrameConstruction { PostMetalMm = 1.25, PostPaintMm = 0.25 };   // металл 1,25 (в модели), готовый лист 1,75
        Assert.Equal(48.4, ProfileFlanges.Shown(c, ProfilePart.HingePost, 4, 8)!.Value, 3);
        c = ProfileFlanges.EditTo(c, ProfilePart.LockPost, 4, 8, 0, 55);
        var dims = ConstructionPlan.For(63, c, "x").Dimensions;

        Assert.Equal(48.4, dims.Single(d => d.Part == Hinge && d.Dimension == "D7@Кромка глибини").ValueMm, 3);
        Assert.Equal(55, dims.Single(d => d.Part == Lock && d.Dimension == "D7@Кромка глибини").ValueMm, 3);
        Assert.Equal(48.4, dims.Single(d => d.Part == Top && d.Dimension == "D7@Кромка глибини").ValueMm, 3);
        Assert.Equal(48.25, dims.Single(d => d.Part == Top && d.Dimension == "D1@Ескіз стінки").ValueMm, 3);   // ширина 78 у верхней: 49 − (1,25 − 1) − сдвиг под зазор 0,5 (краска стоек и полотна)
        // толщина листа — общая: компенсация вместе с правкой
        var thicker = c with { PostMetalMm = 1.75 };
        Assert.Equal(54, ProfileFlanges.Shown(thicker, ProfilePart.LockPost, 4, 8)!.Value, 3);
    }

    // Ловит: у петлевой и замковой ступенька в поле — размер эскиза (12), а полка на детали 16 («Измерить» в SolidWorks).
    // В поле — полка; в модель — размер: ввели 18 — размер эскиза 14
    [Theory]
    [InlineData(ProfilePart.HingePost, "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", "D2@Ескіз сходинки")]
    [InlineData(ProfilePart.LockPost, "Стійка-замкова-права-2-ПК-63-мм.SLDPRT", "D1@Ескіз сходинки")]
    public void Post_step_field_is_the_real_flange(ProfilePart part, string file, string dimension)
    {
        var read = new FrameConstruction();
        var (_, dims) = ProfileFlanges.ReadPlan(part);
        var c = read.WithOffsets(part, ProfileFlanges.FromModel(read, part, dims.Select(d => d == dimension ? 12.0 : double.NaN).ToList()));
        Assert.Equal(16, ProfileFlanges.Shown(c, part, 2, 8)!.Value, 3);

        var edited = ProfileFlanges.EditTo(c, part, 2, 8, staleShownMm: 0, wantedMm: 18);
        Assert.Equal(18, ProfileFlanges.Shown(edited, part, 2, 8)!.Value, 3);
        Assert.Equal(14, ConstructionPlan.For(63, edited, "x").Dimensions.Single(d => d.Part == file && d.Dimension == dimension).ValueMm, 3);
    }

    // ширина верхней — её кромка 2 (ступенька отходит под зазор полотна, проверено на модели)
    [Fact]
    public void Top_post_width_is_editable()
    {
        Assert.True(ProfileFlanges.Editable(ProfilePart.TopPost, 3, 8));
        Assert.True(ProfileFlanges.Editable(ProfilePart.HingePost, 3, 8));
        Assert.True(ProfileFlanges.Editable(ProfilePart.TopPost, 1, 8));   // стенка верхней — её кромка 4
    }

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
        Assert.False(ProfileFlanges.Known(read));
        Assert.True(ProfileFlanges.Known(dims.Select(_ => 10.0).ToList()));
        Assert.Equal(Sill, ProfileFlanges.ReadPlan(ProfilePart.Sill23).File);
    }

    // Ловит: высота порога правится во всех трёх конфигурациях сразу — только у своего порога и только в его конфигурации
    [Fact]
    public void Sill_height_goes_to_its_own_configuration_only()
    {
        var c = ProfileFlanges.Edit(new FrameConstruction(), ProfilePart.Sill33, 5, 7, shownMm: 33.5, wantedMm: 35.5);   // готовая: краска 0,25 сверху и снизу

        Assert.Equal(2, c.Sill33.HeightTweakMm, 3);
        Assert.Equal(0, c.Sill43.HeightTweakMm, 3);
        var height = ConstructionPlan.For(63, c, "x").Dimensions.Single(d => d.Part == Sill && d.Dimension == "D1@Профіль основи");
        Assert.Equal(35, height.ValueMm, 3);
        Assert.Equal("поріг [33 мм]", height.Configuration);
    }

    // Ловит: в полях профиля — измеренное по картинке (у порога 43: 28,5 вместо 31), а не размеры SolidWorks
    [Fact]
    public void Fields_show_solidworks_dimensions()
    {
        var c = new FrameConstruction();
        Assert.Equal(new double?[] { 8.25, 31, 12, 12.5, 51.5, 43.5, 8.25 }, Enumerable.Range(0, 7).Select(i => ProfileFlanges.Shown(c, ProfilePart.Sill43, i, 7)));   // + краска 0,25
        Assert.Equal(21, ProfileFlanges.Shown(c, ProfilePart.Sill33, 1, 7));   // подъём порога 33 — свой

        var post = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = 0.1, LeafPaintMm = 0 };
        // концевая, стенка, ступенька, ширина (кромка 12), глубина (кромка с компенсацией листа), подгиб, задняя, хвост
        Assert.Equal(new double?[] { 8.1, 50.1, 12, 12.1, 49.9, 16, 41.2, 8.1 }, Enumerable.Range(0, 8).Select(i => ProfileFlanges.Shown(post, ProfilePart.HingePost, i, 8)));
        Assert.Null(ProfileFlanges.Shown(post, ProfilePart.HingePost, 0, 9));   // не та модель
    }

    // Ловит: подъём порога у каждой высоты свой (43 → 31, 33 → 21, 23 → 11); «правка» в 6 мм и больше — соседний порог
    [Theory]
    [InlineData(23, 11, 0)]
    [InlineData(43, 31, 0)]
    [InlineData(33, 22.5, 1.5)]
    [InlineData(43, 11, 0)]
    [InlineData(33, 31, 0)]
    public void Sill_rise_is_read_against_its_own_sill(int height, double readMm, double tweak) =>
        Assert.Equal(tweak, ProfileFlanges.RiseTweak(height, readMm), 3);

    // Ловит: без правки пишется подъём невыбранного порога (его размеры не прочитаны); у выбранного — всегда, со сдвигом под зазор
    [Fact]
    public void Untouched_sill_rise_is_written_only_for_the_selected_sill()
    {
        var dims = ConstructionPlan.For(63, new FrameConstruction { SillHeight = 23 }, "x").Dimensions.Where(d => d.Part == Sill && d.Dimension == "D7@Підйом").ToList();
        var rise = Assert.Single(dims);
        Assert.Equal("поріг [23 мм]", rise.Configuration);
        Assert.Equal(10.5, rise.ValueMm, 3);   // 11 − (зазор 3 − 3 + краска порога 0,25 + краска полотна 0,25)
    }

    // Ловит: в поле высоты порога — внутренняя высота по срезу, а не наружная с краской
    [Fact]
    public void Sill_height_shows_outer_height_with_paint()
    {
        Assert.Equal(43.5, ProfileFlanges.SillHeightShown(new FrameConstruction { SillHeight = 43 }), 3);   // + краска 0,25 сверху и снизу
        var tweaked = new FrameConstruction { SillHeight = 23 }.WithSill(23, new SillSpec(1.0, 0.3, HeightTweakMm: 2));
        Assert.Equal(25.6, ProfileFlanges.SillHeightShown(tweaked), 3);
        Assert.Equal(43, ProfileFlanges.SillHeightShown(new FrameConstruction { SillHeight = 43, SillMaterial = SillMaterial.Stainless }), 3);
        var bare = new FrameConstruction { SillHeight = 43 }.WithSill(43, new SillSpec(1.0, 0));
        Assert.Equal(43, ProfileFlanges.SillHeightShown(bare), 3);
        Assert.Equal(0, ProfileFlanges.Edit(bare, ProfilePart.Sill43, 5, 7, shownMm: 43, wantedMm: 43).Sill43.HeightTweakMm, 3);
    }

    // Ловит: высота считается от показанного на картинке (картинка прежнего порога) — введённое — наружная высота
    [Fact]
    public void Sill_height_is_the_entered_outer_height_whatever_was_shown()
    {
        var c = ProfileFlanges.Edit(new FrameConstruction(), ProfilePart.Sill23, 5, 7, shownMm: 41.8, wantedMm: 23.5);
        Assert.Equal(0, c.Sill23.HeightTweakMm, 3);
        var raised = ProfileFlanges.Edit(new FrameConstruction(), ProfilePart.Sill23, 5, 7, shownMm: 41.8, wantedMm: 25.5);
        Assert.Equal(2, raised.Sill23.HeightTweakMm, 3);
    }

    // Пользователь (10.11.2026): «в программе стоит 50, в SolidWorks 50,5; размеры указывает программа». У верхней стойки кромка
    // стенки меряется не до наружной грани ступеньки: стенка на детали длиннее размера на толщину листа (лист 0,5: размер 50 —
    // «Измерить» 50,5). Ловит: в поле был размер, а не стенка; введённое 50 давало 50,5. У петлевой и замковой стенка = размер.
    // Длину стенки держит эскиз профиля кромки («D1@Эскиз стенки»): запись в «D7@Подъём» SolidWorks сбрасывал при перестройке
    [Fact]
    public void Top_post_web_is_shown_as_measured_and_written_without_sheet()
    {
        var c = new FrameConstruction { PostMetalMm = 0.5, PostPaintMm = 0, LeafPaintMm = 0 };
        // прочитано из модели: размер 50 → на экране стенка 50,5
        var read = ProfileFlanges.ReadPlan(ProfilePart.TopPost).Dimensions.Select(d => d == "D1@Ескіз стінки" ? 50.0 : double.NaN).ToList();
        var fromModel = c.WithOffsets(ProfilePart.TopPost, ProfileFlanges.FromModel(c, ProfilePart.TopPost, read));
        Assert.Equal(50.5, ProfileFlanges.Shown(fromModel, ProfilePart.TopPost, 1, 8)!.Value, 3);
        // введено 50 → в модель 49,5
        var e = ProfileFlanges.EditTo(fromModel, ProfilePart.TopPost, 1, 8, staleShownMm: 50.5, wantedMm: 50);
        Assert.Equal(50, ProfileFlanges.Shown(e, ProfilePart.TopPost, 1, 8)!.Value, 3);
        Assert.Equal(49.5, ProfileFlanges.Dimensions(e).Single(d => d.Dimension == "D1@Ескіз стінки").ValueMm, 3);
        // без правки — стенка 50 (ширина профиля 78); металл 1,0 и краска 0,25 — готовая 50 + 2·0,25
        Assert.Equal(50, ProfileFlanges.Shown(c, ProfilePart.TopPost, 1, 8)!.Value, 3);
        Assert.Equal(50, ProfileFlanges.Shown(new FrameConstruction(), ProfilePart.TopPost, 1, 8)!.Value, 3);   // − сдвиг под зазор 0,5 (краска стоек и полотна)
        // петлевая и замковая: стенка = размер
        Assert.Equal(50, ProfileFlanges.Shown(c, ProfilePart.HingePost, 1, 8)!.Value, 3);
        Assert.Equal(50, ProfileFlanges.Shown(c, ProfilePart.LockPost, 1, 8)!.Value, 3);
    }

    // Выверено на модели 10.11.2026 (лист 0,5…2, размер глубины 49): глубина стойки = размер + 12,1 + 2·лист — у петлевой,
    // замковой и верхней одинаково. Ловит: прежняя поправка 51 − 2·лист давала 63,1 при любом листе (при 0,5 в модели было
    // 62,1 — пользователь: «у всех стоек 62,1, а должно быть 63, как у порога»)
    [Theory]
    [InlineData(0.5, 0, 49.9)]
    [InlineData(0.5, 0.1, 49.9)]   // по металлу: краска глубину не меняет
    [InlineData(0.8, 0, 49.3)]
    [InlineData(1.0, 0, 48.9)]
    [InlineData(1.25, 0.25, 48.4)]
    [InlineData(2.0, 0, 46.9)]
    public void Post_depth_gives_63_at_any_sheet(double metal, double paint, double depthDim)
    {
        var c = new FrameConstruction { PostMetalMm = metal, PostPaintMm = paint };
        var dims = ProfileFlanges.Dimensions(c).ToList();
        foreach (var (part, dim) in new[] { (Hinge, "D7@Кромка глибини"), (Lock, "D7@Кромка глибини"), (Top, "D7@Кромка глибини") })
        {
            double d = dims.Single(x => x.Part == part && x.Dimension == dim).ValueMm;
            Assert.Equal(depthDim, d, 3);
            Assert.Equal(63, d + 12.1 + 2 * c.PostSheetMm, 3);
        }
        Assert.Equal(depthDim, ProfileFlanges.Shown(c, ProfilePart.HingePost, 4, 8)!.Value, 3);
    }
}
