using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FrontDoorDesigner.Localization;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Views;

/// <summary>Линия от детали двери к подписи. Section — какой раздел открывает щелчок по подписи. Hidden — деталь внутри полотна
/// (линия пунктиром), Warns — подпись оранжевая, At — линия идёт не к самой детали, а к этой (замок — к своей накладке).</summary>
public sealed record Callout(DoorPart Part, HomeSection Section, string Title, string Value = "", bool Hidden = false, bool Warns = false, string? Tip = null, DoorPart? At = null);

/// <summary>Что известно о показанной двери, кроме её геометрии. Толщины — null, если их в модели нет.</summary>
public sealed record HomeFacts(string? DoorType, int OuterMdfMm, int InnerMdfMm, double? LeafMm, double? MetalMm, bool LeafWarns, string LeafTip = "");

/// <summary>Подписи главного экрана: общий вид — по одной на деталь, раздел — подробнее и только свои.</summary>
public static class HomeCallouts
{
    public static IReadOnlyList<Callout> For(HomeSection section, DoorParts parts, HomeFacts facts, Strings text)
    {
        var list = new List<Callout>();
        void Add(DoorPart part, HomeSection to, string title, string value = "", bool hidden = false, bool warns = false, DoorPart? at = null)
        {
            if (parts[part] is not null) list.Add(new Callout(part, to, title, value, hidden, warns, part == DoorPart.Leaf && facts.LeafTip.Length > 0 ? facts.LeafTip : null,
                                                                    at is { } other && parts[other] is not null ? other : null));
        }
        string Mm(double value) => text.Format("fmt.mm", Math.Round(value, 1));
        string Face(DoorPart part) => parts[part] is { } p ? text.Format("fmt.size", Math.Round(p.Box.SizeX * 1000), Math.Round(p.Box.SizeY * 1000)) : "";
        string Lock(DoorPart part) => parts[part] is { } p ? LockName(p.Component, text) : "";
        string Kit(DoorPart part) => parts[part] is { } p ? HardwareNames.Kit(p.Component) : "";
        string Plate(DoorPart part) => parts[part] is { } p ? PlateName(p.Component, text) : "";
        // длина × ширина × толщина: длина своя у каждого стиля
        string TrimPiece(DoorPart part) => parts[part] is not { } p ? ""
            : text.Format("fmt.size3", Math.Round(Math.Max(p.Box.SizeX, p.Box.SizeY) * 1000), Math.Round(Math.Min(p.Box.SizeX, p.Box.SizeY) * 1000), Math.Round(p.Box.SizeZ * 1000));
        string Leaf() => facts.LeafMm is not double mm ? "" : facts.LeafWarns ? text.Format("leaf.check", Math.Round(mm, 1)) : Mm(mm);
        string TrimSize() => parts[DoorPart.TrimLock] is { } p ? text.Format("fmt.size", Math.Round(p.Box.SizeX * 1000), Math.Round(p.Box.SizeZ * 1000)) : "";
        var ofLock = parts.LockOnLeft ? ("part.trim.left", "part.trim.right") : ("part.trim.right", "part.trim.left");

        switch (section)
        {
            case HomeSection.Overview:
                Add(DoorPart.ExtraLock, HomeSection.Locks, text["part.extralock"], Lock(DoorPart.ExtraLock), at: DoorPart.ExtraPlate);
                Add(DoorPart.Handle, HomeSection.Handle, text["section.handle"], Kit(DoorPart.Handle));
                Add(DoorPart.MainLock, HomeSection.Locks, text["part.mainlock"], Lock(DoorPart.MainLock), at: DoorPart.MainPlate);
                Add(DoorPart.TrimHinge, HomeSection.Trim, text["section.trim"], TrimSize());
                Add(parts[DoorPart.HingeMiddle] is null ? DoorPart.HingeTop : DoorPart.HingeMiddle, HomeSection.Hinges, text["section.hinges"], text.Format("fmt.count", parts.HingeCount));
                Add(DoorPart.OuterMdf, HomeSection.Mdf, text["section.mdf"], $"{facts.OuterMdfMm} + {Mm(facts.InnerMdfMm)}");
                Add(DoorPart.Leaf, HomeSection.Leaf, text["section.leaf"], Leaf(), warns: facts.LeafWarns);
                break;
            case HomeSection.Frame:
                Add(DoorPart.PostTop, section, text["part.post.top"]);
                Add(DoorPart.PostLock, section, text["part.post.lock"]);
                Add(DoorPart.PostHinge, section, text["part.post.hinge"]);
                Add(DoorPart.Sill, section, text["part.sill"], SillOf(facts.DoorType) is { } sill ? sill + " " + text["mm"] : "");
                break;
            case HomeSection.Leaf:
                Add(DoorPart.Leaf, section, text["part.leaf.total"], Leaf(), warns: facts.LeafWarns);
                if (facts.MetalMm is double metal) Add(parts[DoorPart.OuterMdf] is null ? DoorPart.Leaf : DoorPart.OuterMdf, section, text["part.metal"], Mm(metal), hidden: true);
                break;
            case HomeSection.Mdf:
                Add(DoorPart.OuterMdf, section, text["part.mdf.outer"], $"{Mm(facts.OuterMdfMm)} · {Face(DoorPart.OuterMdf)}");
                Add(DoorPart.InnerMdf, section, text["part.mdf.inner"], $"{Mm(facts.InnerMdfMm)} · {Face(DoorPart.InnerMdf)}", hidden: true);
                Add(DoorPart.Leaf, section, text["part.leaf.total"], Leaf(), warns: facts.LeafWarns);
                break;
            case HomeSection.Locks:
                Add(DoorPart.ExtraLock, section, text["part.extralock"], Lock(DoorPart.ExtraLock));
                Add(DoorPart.Latch, section, text["part.latch"], text["part.inside"], hidden: true);
                Add(DoorPart.MainLock, section, text["part.mainlock"], Lock(DoorPart.MainLock));
                break;
            case HomeSection.Armor:
                Add(DoorPart.ExtraPlate, section, text["part.extraplate"], Plate(DoorPart.ExtraPlate));
                Add(DoorPart.MainPlate, section, text["part.mainplate"], Plate(DoorPart.MainPlate));
                break;
            case HomeSection.Handle:
                Add(DoorPart.Handle, section, text["section.handle"],
                    parts[DoorPart.Handle] is { } h ? text.Format("handle.axis", Kit(DoorPart.Handle), Math.Round(h.Center.Y * 1000, 1)) : "");
                break;
            case HomeSection.Hinges:
                Add(DoorPart.HingeTop, section, text["part.hinge.top"]);
                Add(DoorPart.HingeMiddle, section, text["part.hinge.middle"]);
                Add(DoorPart.HingeBottom, section, text["part.hinge.bottom"]);
                break;
            case HomeSection.Trim:
                Add(DoorPart.TrimTop, section, text["part.trim.top"], TrimPiece(DoorPart.TrimTop));
                Add(DoorPart.TrimLock, section, text[ofLock.Item1], TrimPiece(DoorPart.TrimLock));
                Add(DoorPart.TrimHinge, section, text[ofLock.Item2], TrimPiece(DoorPart.TrimHinge));
                break;
        }
        return list;
    }

    /// <summary>Что обвести в разделе: замки — чертежом сквозь полотно, детали на виду — по краям, большие — рамкой.</summary>
    public static IReadOnlyList<(DoorPart Part, CalloutLayer.OutlineKind Kind)> OutlinesOf(HomeSection section)
    {
        static (DoorPart, CalloutLayer.OutlineKind)[] All(CalloutLayer.OutlineKind kind, params DoorPart[] parts) => parts.Select(p => (p, kind)).ToArray();
        return section switch
        {
            HomeSection.Locks => All(CalloutLayer.OutlineKind.Xray, DoorPart.ExtraLock, DoorPart.Latch, DoorPart.MainLock),
            HomeSection.Armor => All(CalloutLayer.OutlineKind.Edges, DoorPart.ExtraPlate, DoorPart.MainPlate),
            HomeSection.Handle => All(CalloutLayer.OutlineKind.Frame, DoorPart.Handle),
            HomeSection.Hinges => All(CalloutLayer.OutlineKind.Frame, DoorPart.HingeTop, DoorPart.HingeMiddle, DoorPart.HingeBottom),
            HomeSection.Trim => All(CalloutLayer.OutlineKind.Frame, DoorPart.TrimTop, DoorPart.TrimLock, DoorPart.TrimHinge),
            HomeSection.Frame => All(CalloutLayer.OutlineKind.Frame, DoorPart.PostTop, DoorPart.PostLock, DoorPart.PostHinge, DoorPart.Sill),
            HomeSection.Leaf => All(CalloutLayer.OutlineKind.Frame, DoorPart.Leaf),
            HomeSection.Mdf => new[] { (DoorPart.OuterMdf, CalloutLayer.OutlineKind.Frame), (DoorPart.InnerMdf, CalloutLayer.OutlineKind.FrameHidden) },
            _ => Array.Empty<(DoorPart, CalloutLayer.OutlineKind)>(),
        };
    }

    /// <summary>Раздел детали, по которой щёлкнули (имя её сетки в сцене); не деталь двери — Overview.</summary>
    public static HomeSection SectionOf(string? meshName)
    {
        if (string.IsNullOrEmpty(meshName)) return HomeSection.Overview;
        string top = meshName.Split('/')[0];
        bool Starts(string start) => top.StartsWith(start, StringComparison.OrdinalIgnoreCase);
        if (Starts(LockChoice.MainComponent) || Starts(LockChoice.ExtraComponent) || Starts("Засувка")) return HomeSection.Locks;
        if (Starts("Комплект-ручок")) return HomeSection.Handle;
        if (Starts("Комплект-SAP") || Starts("S.A.P.")) return HomeSection.Armor;
        if (Starts("Накладки")) return HomeSection.Mdf;
        if (Starts("Лиштва")) return HomeSection.Trim;
        if (meshName.Contains("Петля", StringComparison.OrdinalIgnoreCase)) return HomeSection.Hinges;
        if (meshName.Contains("Рама", StringComparison.OrdinalIgnoreCase)) return HomeSection.Frame;
        return meshName.Contains("Полотно", StringComparison.OrdinalIgnoreCase) ? HomeSection.Leaf : HomeSection.Overview;
    }

    /// <summary>«Замок (сув.) S.A.P 10.01-1» → «S.A.P 10.01, сувальдний».</summary>
    public static string LockName(string component, Strings text)
    {
        var (title, kind) = HardwareNames.Lock(component);
        return $"{title}, {text[kind == LockKind.Cylinder ? "kind.cylinder" : "kind.lever"]}";
    }

    /// <summary>«Комплект-SAP-115-Cuadro-BLACK-з-чашкою-1» → «S.A.P. 115, з чашкою»; у круглой и овальной хватает номера.</summary>
    public static string PlateName(string component, Strings text) =>
        (PlateChoice.Installed(LockPlace.Main, component) ?? PlateChoice.Installed(LockPlace.Extra, component)) is { Look: not ("plate.round" or "plate.oval") } known
            ? $"{known.Title}, {ViewModels.SwapCard.SubtitleOf(known, text)}" : HardwareNames.Kit(component);

    /// <summary>Порог — из названия типа: «2 ПК 100 мм · поріг 57» → 57, «… поріг 20 · 15°» → «20 · 15°»; не назван — null.</summary>
    public static string? SillOf(string? doorType)
    {
        if (doorType is null) return null;
        int at = doorType.IndexOf("поріг", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        string rest = doorType[(at + "поріг".Length)..].Replace("мм", "", StringComparison.OrdinalIgnoreCase).Trim(' ', '·', '-', '–');
        return rest.Length > 0 ? rest : null;
    }
}
