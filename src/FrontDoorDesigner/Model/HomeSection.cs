using System.Collections.Generic;

namespace FrontDoorDesigner.Model;

/// <summary>Разделы нижнего ряда главного экрана (пользователь, 31.12.2026: «иконки внизу, просто контуром, подсвечивались синим»,
/// линии от двери «как в тесле»). Overview — общий вид, ни один раздел не выбран.</summary>
public enum HomeSection { Overview, Frame, Leaf, Mdf, Locks, Armor, Handle, Hinges, Trim, Size, Drawing }

/// <summary>Значок нижнего ряда: рисунок (I.Section.… в Themes/Icons.xaml: основная линия и тонкие детали) и ключ подписи.
/// Enabled — раздел уже что-то показывает; остальные стоят приглушённо.</summary>
public sealed record HomeSectionInfo(HomeSection Section, bool Enabled = true)
{
    public string TextKey => "section." + Section.ToString().ToLowerInvariant();
    public string IconKey => "I.Section." + Section;
    public string DetailsKey => IconKey + ".Details";

    public static IReadOnlyList<HomeSectionInfo> All { get; } = new HomeSectionInfo[]
    {
        new(HomeSection.Frame), new(HomeSection.Leaf), new(HomeSection.Mdf), new(HomeSection.Locks), new(HomeSection.Armor),
        new(HomeSection.Handle), new(HomeSection.Hinges), new(HomeSection.Trim), new(HomeSection.Size), new(HomeSection.Drawing, Enabled: false),
    };
}
