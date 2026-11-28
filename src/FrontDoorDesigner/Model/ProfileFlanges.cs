using System;
using System.Collections.Generic;
using System.Linq;

namespace FrontDoorDesigner.Model;

/// <summary>Деталь профиля рамы, размеры которой правятся в «профиле крупно»: три стойки и три порога. У каждой — свои
/// значения (пользователь: «общие — только цвет, толщина металла и краска; всё остальное у каждой стойки и порога своё»).</summary>
public enum ProfilePart { HingePost, TopPost, LockPost, Sill43, Sill33, Sill23 }

/// <summary>Правки полок одной детали — смещения размеров SolidWorks от исходных, мм. null — не прочитано из модели и не
/// правилось: такой размер не пишется (правка, сделанная в самом SolidWorks, остаётся).</summary>
public sealed record FlangeOffsets
{
    public static FlangeOffsets None { get; } = new();

    public double? Lip { get; init; }     // концевая полка 8
    public double? Web { get; init; }     // стенка 50 (у верхней стойки — кромка 49 с компенсацией ширины)
    public double? Step { get; init; }    // ступенька 8 / 12
    public double? Width { get; init; }   // кромка ширины профиля 12 (78)
    public double? Depth { get; init; }   // кромка глубины 49 (63; у порога 51)
    public double? Hem { get; init; }     // полка у подгиба 16
    public double? Back { get; init; }    // задняя стенка 41
    public double? Tail { get; init; }    // концевая полка 8 у задней стенки
    public double? Ledge { get; init; }   // полка порога 12
    public double? Foot { get; init; }    // концевая полка порога 8 (у высоты)
}

public enum FlangeRole { None, PostLip, PostWeb, PostStep, PostWidth, FrameDepth, PostHem, PostBack, PostTail, SillLip, SillRise, SillStep, SillLedge, SillHeight, SillFoot }

/// <summary>Какая полка среза (порядок <c>ProfileSlice.Flanges</c>) — какой размер SolidWorks и какой детали. Откалибровано
/// на модели S63: размер +3 мм — полка +3 мм; полки сопоставлены по положению.</summary>
public static class ProfileFlanges
{
    private const string Hinge = "Стійка-петльова-права-2-ПК-63-мм.SLDPRT", Lock = "Стійка-замкова-права-2-ПК-63-мм.SLDPRT",
        Top = "Стійка-верхня-2-ПК-63-мм.SLDPRT", Sill = "Поріг-2-ПК-63-мм.SLDPRT";

    private static readonly FlangeRole[] PostRoles =
        [FlangeRole.PostLip, FlangeRole.PostWeb, FlangeRole.PostStep, FlangeRole.PostWidth, FlangeRole.FrameDepth, FlangeRole.PostHem, FlangeRole.PostBack, FlangeRole.PostTail];
    private static readonly FlangeRole[] SillRoles =
        [FlangeRole.SillLip, FlangeRole.SillRise, FlangeRole.SillStep, FlangeRole.SillLedge, FlangeRole.FrameDepth, FlangeRole.SillHeight, FlangeRole.SillFoot];

    public static readonly ProfilePart[] Posts = [ProfilePart.HingePost, ProfilePart.TopPost, ProfilePart.LockPost];
    public static readonly ProfilePart[] Sills = [ProfilePart.Sill43, ProfilePart.Sill33, ProfilePart.Sill23];

    public static bool IsSill(ProfilePart part) => part is ProfilePart.Sill43 or ProfilePart.Sill33 or ProfilePart.Sill23;

    public static int SillHeightOf(ProfilePart part) => part switch
    {
        ProfilePart.Sill43 => 43, ProfilePart.Sill33 => 33, ProfilePart.Sill23 => 23,
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "Не порог."),
    };

    public static ProfilePart SillPart(int height) => height switch
    {
        43 => ProfilePart.Sill43, 33 => ProfilePart.Sill33, 23 => ProfilePart.Sill23,
        _ => throw new ArgumentOutOfRangeException(nameof(height), height, "Порог бывает 43, 33 или 23 мм."),
    };

    /// <summary>Файл детали профиля (стойка — правая: левая — её зеркало; пороги — одна деталь, высота — конфигурация).</summary>
    public static string FileOf(ProfilePart part) => part switch
    {
        ProfilePart.HingePost => Hinge, ProfilePart.TopPost => Top, ProfilePart.LockPost => Lock, _ => Sill,
    };

    /// <summary>Конфигурация детали порога этой высоты: размеры порога — свои в каждой.</summary>
    public static string SillConfiguration(int height) => $"поріг [{height} мм]";   // имена пользователя, 24.11.2026 (были «Поріг NN мм»)

    /// <summary>Роль полки по её номеру в срезе; другое число полок (не та модель) — ничего не правится.</summary>
    public static FlangeRole Role(bool sill, int index, int count)
    {
        var roles = sill ? SillRoles : PostRoles;
        return count == roles.Length && index >= 0 && index < roles.Length ? roles[index] : FlangeRole.None;
    }

    // где размер полки: деталь, размер и исходное значение (у кромок глубины и ширины верхней — с компенсацией листа)
    // Shift — на сколько полка на детали длиннее своего размера SolidWorks (размер эскиза меряется не по краю полки): в поле —
    // настоящая длина полки, как её меряет «Измерить» в SolidWorks; в модель пишется размер (поле − Shift). SheetShift — полка
    // длиннее размера ещё и на толщину листа (стенка верхней стойки)
    private sealed record Place(string File, string Dimension, Func<FrameConstruction, double> Base, bool Always = false, double Shift = 0, bool SheetShift = false)
    {
        public double ShiftOf(FrameConstruction c) => Shift + (SheetShift ? c.PostSheetMm : 0);
    }

    // Стойки строят глубину цепочкой кромок, и лист растёт наружу: габарит держит длина кромки base + k·(t − 1), где base —
    // длина при листе 1 мм. У верхней стойки растёт ещё и ширина профиля 78 (на t − 1).
    // глубина стойки 63: выверено на модели 10.11.2026 (лист 0,5…2, размер 49): глубина = размер + 12,1 + 2·лист у петлевой,
    // замковой и верхней — размер 50,9 − 2·лист (при 1 мм — 48,9; прежние 49 давали 63,1, при листе 0,5 — 62,1 вместо 63)
    private const double PostDepthAt1Mm = 48.9;
    private static Func<FrameConstruction, double> Sheet(double baseMm, double k) => c => baseMm + k * (c.PostSheetMm - 1);
    private static Func<FrameConstruction, double> Fixed(double baseMm) => _ => baseMm;

    private static Place? PlaceOf(ProfilePart part, FlangeRole role) => (part, role) switch
    {
        (ProfilePart.HingePost, FlangeRole.PostLip) => new(Hinge, "D7@Кінцева полиця", Fixed(8)),
        // стенка и ширина — со сдвигом уступа под зазор полотна (GapShift): ширина длиннее, стенка короче — концевая на месте
        (ProfilePart.HingePost, FlangeRole.PostWeb) => new(Hinge, "Front@Стінка", c => 50 - c.PostGapShiftMm, Always: true),
        // ступенька петлевой и замковой: размер эскиза 12 — полка 16 (09.11.2026, пользователь: «стоит 16 мм, а в приложении 12»)
        (ProfilePart.HingePost, FlangeRole.PostStep) => new(Hinge, "D2@Ескіз сходинки", Fixed(8), Shift: 4),
        (ProfilePart.HingePost, FlangeRole.PostWidth) => new(Hinge, "D7@Кромка ширини", c => 12 + c.PostGapShiftMm, Always: true),
        (ProfilePart.HingePost, FlangeRole.FrameDepth) => new(Hinge, "D7@Кромка глибини", Sheet(PostDepthAt1Mm, -2), Always: true),
        (ProfilePart.HingePost, FlangeRole.PostHem) => new(Hinge, "D7@Підгин", Fixed(16)),
        (ProfilePart.HingePost, FlangeRole.PostBack) => new(Hinge, "Back@Профіль основи", Fixed(41)),
        (ProfilePart.HingePost, FlangeRole.PostTail) => new(Hinge, "D1@Профіль основи", Fixed(8)),

        (ProfilePart.LockPost, FlangeRole.PostLip) => new(Lock, "D7@Кінцева полиця", Fixed(8)),
        (ProfilePart.LockPost, FlangeRole.PostWeb) => new(Lock, "Front@Стінка", c => 50 - c.PostGapShiftMm, Always: true),
        (ProfilePart.LockPost, FlangeRole.PostStep) => new(Lock, "D1@Ескіз сходинки", Fixed(8), Shift: 4),
        (ProfilePart.LockPost, FlangeRole.PostWidth) => new(Lock, "D7@Кромка ширини", c => 12 + c.PostGapShiftMm, Always: true),
        (ProfilePart.LockPost, FlangeRole.FrameDepth) => new(Lock, "D7@Кромка глибини", Sheet(PostDepthAt1Mm, -2), Always: true),
        (ProfilePart.LockPost, FlangeRole.PostHem) => new(Lock, "D7@Підгин", Fixed(16)),
        (ProfilePart.LockPost, FlangeRole.PostBack) => new(Lock, "D2@Профіль основи", Fixed(41)),
        (ProfilePart.LockPost, FlangeRole.PostTail) => new(Lock, "D1@Профіль основи", Fixed(8)),

        // у верхней стойки нет отдельной кромки ширины: ширину 78 держит стенка (кромка 4) — она и правится как стенка
        (ProfilePart.TopPost, FlangeRole.PostLip) => new(Top, "D7@Кінцева полиця", Fixed(8)),
        // кромка стенки меряется не до наружной грани ступеньки: стенка на толщину листа длиннее размера (10.11.2026, пользователь:
        // «в программе 50, в SolidWorks 50,5»; лист 0,5 — размер 50, «Измерить» 50,5). У петлевой и замковой стенка = размер
        // длину стенки держит эскиз профиля кромки 4 («D1@Эскиз стенки»): «D7@Стенка» SolidWorks при перестройке сбрасывает
        // обратно (проверено 10.11.2026 — запись 49,5 возвращалась к 50, стенка не менялась)
        (ProfilePart.TopPost, FlangeRole.PostWeb) => new(Top, "D1@Ескіз стінки", c => Sheet(49, -1)(c) - c.PostGapShiftMm, Always: true, SheetShift: true),
        // ширина верхней (кромка 2) — правится только сдвигом уступа под зазор полотна (проверено на модели: двигается уступ)
        (ProfilePart.TopPost, FlangeRole.PostWidth) => new(Top, "D7@Кромка ширини", c => 12 + c.PostGapShiftMm, Always: true),
        (ProfilePart.TopPost, FlangeRole.PostStep) => new(Top, "D7@Сходинка", Fixed(12)),
        (ProfilePart.TopPost, FlangeRole.FrameDepth) => new(Top, "D7@Кромка глибини", Sheet(PostDepthAt1Mm, -2), Always: true),
        (ProfilePart.TopPost, FlangeRole.PostHem) => new(Top, "D7@Підгин", Fixed(16)),
        (ProfilePart.TopPost, FlangeRole.PostBack) => new(Top, "D2@Профіль основи", Fixed(41)),
        (ProfilePart.TopPost, FlangeRole.PostTail) => new(Top, "D1@Профіль основи", Fixed(8)),

        (_, FlangeRole.SillLip) when IsSill(part) => new(Sill, "D7@Кінцева полиця", Fixed(8)),
        (_, FlangeRole.SillStep) when IsSill(part) => new(Sill, "D7@Сходинка", Fixed(12)),
        // полка порога — со сдвигом ступеньки под зазор полотна (подъём короче на столько же — см. Dimensions)
        (_, FlangeRole.SillLedge) when IsSill(part) => new(Sill, "D7@Полиця порога", c => 12 + c.SillGapShiftMm(SillHeightOf(part))),
        // глубина порога не держит толщину листа (у порога компенсации нет): пишется, только если прочитана или правилась —
        // иначе неактивные конфигурации (их размеры не читаются) получили бы исходные 51 поверх своих
        (_, FlangeRole.FrameDepth) when IsSill(part) => new(Sill, "D7@Кромка глибини", Fixed(51)),
        (_, FlangeRole.SillFoot) when IsSill(part) => new(Sill, "D2@Профіль основи", Fixed(8)),
        _ => null,
    };

    private static double? Offset(FlangeOffsets o, FlangeRole role) => role switch
    {
        FlangeRole.PostLip or FlangeRole.SillLip => o.Lip,
        FlangeRole.PostWeb => o.Web,
        FlangeRole.PostStep or FlangeRole.SillStep => o.Step,
        FlangeRole.PostWidth => o.Width,
        FlangeRole.FrameDepth => o.Depth,
        FlangeRole.PostHem => o.Hem,
        FlangeRole.PostBack => o.Back,
        FlangeRole.PostTail => o.Tail,
        FlangeRole.SillLedge => o.Ledge,
        FlangeRole.SillFoot => o.Foot,
        _ => null,
    };

    private static FlangeOffsets WithOffset(FlangeOffsets o, FlangeRole role, double? mm) => role switch
    {
        FlangeRole.PostLip or FlangeRole.SillLip => o with { Lip = mm },
        FlangeRole.PostWeb => o with { Web = mm },
        FlangeRole.PostStep or FlangeRole.SillStep => o with { Step = mm },
        FlangeRole.PostWidth => o with { Width = mm },
        FlangeRole.FrameDepth => o with { Depth = mm },
        FlangeRole.PostHem => o with { Hem = mm },
        FlangeRole.PostBack => o with { Back = mm },
        FlangeRole.PostTail => o with { Tail = mm },
        FlangeRole.SillLedge => o with { Ledge = mm },
        FlangeRole.SillFoot => o with { Foot = mm },
        _ => o,
    };

    /// <summary>Полка правится: у неё есть размер в этой детали (у верхней стойки нет кромки ширины).</summary>
    public static bool Editable(ProfilePart part, int index, int count)
    {
        var role = Role(IsSill(part), index, count);
        return role is FlangeRole.SillHeight or FlangeRole.SillRise ? IsSill(part) : PlaceOf(part, role) is not null;
    }

    /// <summary>Что в поле полки: готовый размер с краской — размер SolidWorks этой детали по металлу (исходный плюс её правка),
    /// плюс краска на тех концах полки, где она смотрит наружу от размера (<see cref="PaintEnds"/>). Не длина полки по
    /// картинке — у порога 43 по картинке 28,5 / 13,3 / 6,8, а в модели 31 / 12 / 8. Полка без размера — null.</summary>
    public static double? Shown(FrameConstruction c, ProfilePart part, int index, int count)
    {
        var role = Role(IsSill(part), index, count);
        double paint = PaintEnds(IsSill(part), role) * PaintOf(c, part);
        double? mm = role switch
        {
            FlangeRole.SillHeight when IsSill(part) => SillHeightShown(c, SillHeightOf(part)),
            FlangeRole.SillRise when IsSill(part) => RiseBase(SillHeightOf(part)) + c.Sill(SillHeightOf(part)).RiseTweakMm - c.SillGapShiftMm(SillHeightOf(part)) + paint,
            _ => PlaceOf(part, role) is { } p ? p.Base(c) + (Offset(c.Offsets(part), role) ?? 0) + p.ShiftOf(c) + paint : null,
        };
        return mm is { } v ? Math.Round(v, 2) : null;
    }

    /// <summary>Сколько раз краска входит в готовый размер полки: конец, где краска смотрит наружу от размера, +1; внутрь — −1;
    /// свободный край (торец листа) — 0. Проверено пользователем (10.11.2026) по срезам стоек и порога: у стоек концевая и
    /// хвост — 1, стенка и задняя — 2, ступенька, ширина, глубина и подгиб — 0 (концы гасят друг друга, как ступенька 12×12);
    /// у порога концевая и носок — 1, подъём, глубина и высота — 2, ступенька и полка — 0.</summary>
    public static int PaintEnds(bool sill, FlangeRole role) => role switch
    {
        FlangeRole.PostLip or FlangeRole.PostTail or FlangeRole.SillLip or FlangeRole.SillFoot => 1,
        FlangeRole.PostWeb or FlangeRole.PostBack or FlangeRole.SillRise or FlangeRole.SillHeight => 2,
        FlangeRole.FrameDepth => sill ? 2 : 0,   // у стоек глубину гасят ступенька и загиб подгиба
        _ => 0,
    };

    // краска детали (нержавеющий порог не красится)
    private static double PaintOf(FrameConstruction c, ProfilePart part) =>
        IsSill(part) ? c.SillPaintMm(SillHeightOf(part)) : c.PostPaintMm;

    /// <summary>Полка на экране была shownMm, введено wantedMm: смещение размера этой детали меняется на разницу (в поле —
    /// размер SolidWorks, правка теми же миллиметрами). Другие детали не меняются. Полка без размера — конструкция та же.</summary>
    public static FrameConstruction Edit(FrameConstruction c, ProfilePart part, int index, int count, double shownMm, double wantedMm)
    {
        var role = Role(IsSill(part), index, count);
        double delta = wantedMm - shownMm;
        if (role is FlangeRole.SillHeight or FlangeRole.SillRise)
        {
            if (!IsSill(part)) return c;
            int h = SillHeightOf(part);
            var s = c.Sill(h);
            // высота — введена готовая, с краской (<see cref="SillHeightShown"/>): от неё, а не от картинки
            return role == FlangeRole.SillHeight
                ? c.WithSill(h, s with { HeightTweakMm = Math.Round(wantedMm - 2 * c.SillPaintMm(h) - h, 3) })
                : c.WithSill(h, s with { RiseTweakMm = Math.Round(s.RiseTweakMm + delta, 3) });
        }
        if (PlaceOf(part, role) is null) return c;
        var o = c.Offsets(part);
        return c.WithOffsets(part, WithOffset(o, role, Math.Round((Offset(o, role) ?? 0) + delta, 3)));
    }

    /// <summary>Полка становится ровно wantedMm: правка считается от нынешнего значения настроек (<see cref="Shown"/>), а не
    /// от числа в поле — оно могло устареть, и разница уводила размер мимо введённого или возвращала прежний.</summary>
    public static FrameConstruction EditTo(FrameConstruction c, ProfilePart part, int index, int count, double staleShownMm, double wantedMm) =>
        Edit(c, part, index, count, Shown(c, part, index, count) ?? staleShownMm, wantedMm);

    /// <summary>Высота порога в поле профиля: готовая — размер высоты в SolidWorks (по металлу) плюс краска сверху и снизу
    /// (нержавейка не красится).</summary>
    public static double SillHeightShown(FrameConstruction c, int height) => Math.Round(height + c.Sill(height).HeightTweakMm + 2 * c.SillPaintMm(height), 2);

    /// <summary>Высота выбранного порога в поле профиля.</summary>
    public static double SillHeightShown(FrameConstruction c) => SillHeightShown(c, c.SillHeight);


    /// <summary>Записать в модель: размеры полок всех стоек и порогов. Кромки глубины и ширины стоек (и стенка верхней) — всегда:
    /// они держат габарит при толщине листа; остальные — только прочитанные или правленные. Размеры порога — в конфигурации
    /// своей высоты.</summary>
    public static IEnumerable<PartDimension> Dimensions(FrameConstruction c)
    {
        foreach (var part in Posts.Concat(Sills))
        {
            bool sill = IsSill(part);
            string? configuration = sill ? SillConfiguration(SillHeightOf(part)) : null;
            // выбранный порог: полка и подъём — всегда (ступенька под зазор полотна); его размеры прочитаны при загрузке
            bool active = sill && SillHeightOf(part) == c.SillHeight;
            var o = c.Offsets(part);
            foreach (var role in sill ? SillRoles : PostRoles)
            {
                if (PlaceOf(part, role) is not { } p) continue;
                double? offset = Offset(o, role);
                if (offset is null && !p.Always && !(active && role == FlangeRole.SillLedge)) continue;
                yield return new PartDimension(p.File, p.Dimension, Math.Round(p.Base(c) + (offset ?? 0), 3), configuration);
            }
            if (!sill) continue;
            int h = SillHeightOf(part);
            var s = c.Sill(h);
            if (Math.Abs(s.HeightTweakMm) > 1e-9) yield return new PartDimension(Sill, SillHeightDim, Math.Round(h + s.HeightTweakMm, 3), configuration);
            if (active || Math.Abs(s.RiseTweakMm) > 1e-9)
                yield return new PartDimension(Sill, SillRiseDim, Math.Round(RiseBase(h) + s.RiseTweakMm - c.SillGapShiftMm(h), 3), configuration);
        }
    }

    /// <summary>Подъём порога без правки — у каждой высоты свой: высота − 12 (43 → 31, 33 → 21, 23 → 11).</summary>
    public static double RiseBase(int sillHeight) => sillHeight - 12;

    /// <summary>Правка подъёма порога по прочитанному в его конфигурации; 6 мм и больше — не правка: пороги отличаются на 10,
    /// это подъём соседнего порога (прочитан не из той конфигурации) или испорченная модель. shiftMm — сдвиг ступеньки под
    /// зазор полотна (подъём в модели на столько короче — это не правка).</summary>
    public static double RiseTweak(int sillHeight, double readMm, double shiftMm = 0)
    {
        double tweak = Math.Round(readMm + shiftMm - RiseBase(sillHeight), 3);
        return double.IsNaN(tweak) || Math.Abs(tweak) >= 6 ? 0 : tweak;
    }

    /// <summary>Деталь порога и размеры высоты и подъёма — они свои в каждой конфигурации (читать в конфигурации порога).</summary>
    public const string SillFile = Sill;
    public const string SillHeightDim = "D1@Профіль основи", SillRiseDim = "D7@Підйом";

    /// <summary>Чтение при загрузке: файл детали и её размеры полок (порядок — как у <see cref="FromModel"/>).</summary>
    public static (string File, IReadOnlyList<string> Dimensions) ReadPlan(ProfilePart part)
    {
        var places = ReadRoles(part).Select(r => PlaceOf(part, r)!).ToList();
        return (places[0].File, places.Select(p => p.Dimension).ToList());
    }

    private static IEnumerable<FlangeRole> ReadRoles(ProfilePart part) =>
        (IsSill(part) ? SillRoles : PostRoles).Where(r => PlaceOf(part, r) is not null);

    /// <summary>Правки детали из прочитанных размеров (порядок — как у <see cref="ReadPlan"/>); не прочиталось — null (не
    /// пишется и не правится).</summary>
    public static FlangeOffsets FromModel(FrameConstruction c, ProfilePart part, IReadOnlyList<double> read)
    {
        var o = FlangeOffsets.None;
        int i = 0;
        foreach (var role in ReadRoles(part))
        {
            double mm = i < read.Count ? read[i] : double.NaN;
            i++;
            if (!double.IsNaN(mm)) o = WithOffset(o, role, Math.Round(mm - PlaceOf(part, role)!.Base(c), 3));
        }
        return o;
    }

    /// <summary>Все размеры детали прочитались — её правки известны, полки можно править.</summary>
    public static bool Known(IReadOnlyList<double> read) => read.Count > 0 && read.All(v => !double.IsNaN(v));
}
