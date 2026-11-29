using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Tests;

/// <summary>Конструкция, прочитанная из модели SolidWorks при загрузке типа, переносится в приложение так, чтобы первая
/// синхронизация ничего не перезаписала: лист тот же, краска — как в приложении, металл = лист − краска.</summary>
public class ConstructionReadingTests
{
    // Ловит: перезапуск возвращает значения по умолчанию поверх модели (RAL 7024, нержавейка, порог 23 → 7016, краска, 43)
    [Fact]
    public void Apply_TakesModelValues()
    {
        var read = new ModelConstruction(SillHeight: 23, PostSheetMm: 1.45, SillSheetMm: 1.5, SillStainless: true,
                                         FrameColor: "7024", LeafColor: "9005", HingeColor: "9016");
        var c = ConstructionReading.Apply(new FrameConstruction(), read);
        Assert.Equal(23, c.SillHeight);
        // свойства краски нет: лист модели — металл, краска — из программы
        Assert.Equal(1.45, c.PostMetalMm, 3);
        Assert.Equal(0.25, c.PostPaintMm, 3);
        Assert.Equal(SillMaterial.Stainless, c.SillMaterial);
        Assert.Equal(1.5, c.SillSheetMm(23), 3);
        Assert.Equal(("7024", "9005", "9016"), (c.FrameColor, c.LeafColor, c.HingeColor));
    }

    // Ловит: лист после переноса другой — синхронизация перепишет толщину и компенсацию
    [Theory]
    [InlineData(1.25, 0.25)]
    [InlineData(1.6, 0.35)]
    [InlineData(0.6, 0.25)]   // лист тоньше «металл 0,5 + краска»: краска уменьшается, лист сохраняется
    public void Apply_KeepsSheetExactly(double sheet, double paint)
    {
        var c = ConstructionReading.Apply(new FrameConstruction { PostPaintMm = paint },
                                          new ModelConstruction(PostSheetMm: sheet, SillHeight: 33, SillSheetMm: sheet, SillStainless: false));
        // лист модели — металл, ровно как в модели (иначе синхронизация перепишет толщину)
        Assert.Equal(sheet, c.PostMetalMm, 3);
        Assert.Equal(sheet, c.Sill(33).MetalMm, 3);
        Assert.Equal(paint, c.PostPaintMm, 3);
        Assert.True(c.PostMetalMm >= ThicknessInput.MinMetalMm);
    }

    // Ловит: лист 1,2 при краске по умолчанию 0,25 давал металл 0,95 — в поле «1,0», а у нержавейки «s = 0,95».
    // Металл — по сетке 0,1, краска — остаток
    [Fact]
    public void Apply_OldModelSheetIsMetal()
    {
        // 10.11.2026: лист в модели — металл; без свойства краски старая модель не делится на металл + краску (порог 1,2
        // становился 1,0 + 0,2 — синхронизация утоньшала бы лист)
        var c = ConstructionReading.Apply(new FrameConstruction(),
                                          new ModelConstruction(PostSheetMm: 1.2, SillHeight: 23, SillSheetMm: 1.2, SillStainless: false));
        Assert.Equal((1.2, 0.25), (c.PostMetalMm, c.PostPaintMm));
        Assert.Equal((1.2, 0.25), (c.Sill(23).MetalMm, c.Sill(23).PaintMm));
    }

    // Ловит: нечитаемое (нет вида, неизвестный код, странная высота) затирает текущее значение мусором
    [Fact]
    public void Apply_KeepsCurrentWhenUnknown()
    {
        var current = new FrameConstruction { FrameColor = "3590", SillHeight = 33 };
        var c = ConstructionReading.Apply(current, new ModelConstruction(SillHeight: 40, FrameColor: "1234"));
        Assert.Equal(33, c.SillHeight);
        Assert.Equal("3590", c.FrameColor);
        Assert.Equal(current.PostSheetMm, c.PostSheetMm, 3);
    }

    [Theory]
    [InlineData(@"d:\[solidworks]\внешний вид\ral 7024.p2m", "7024")]
    [InlineData(@"D:\[Solidworks]\Внешний вид\RAL 9016.p2m", "9016")]
    [InlineData(@"d:\[solidworks]\внешний вид\нержавейка.p2m", ConstructionReading.Stainless)]
    [InlineData(@"c:\program files\solidworks\data\graphics\materials\painted\powder coat\dark powdercoat.p2m", null)]
    public void LookOf_AppearanceFile(string file, string? expected) => Assert.Equal(expected, ConstructionReading.LookOf(file));

    // Ловит: вид верхней сборки на том же компоненте перекрывает записанный ниже — цвет в SolidWorks не меняется
    // (в верхней сборке был RAL 7016 на «Полотно-2-ПК-63-мм-1», приложение писало в «2-ПК-63-мм»)
    [Theory]
    [InlineData(@"d:\[solidworks]\внешний вид\ral 7016.p2m", "Полотно-2-ПК-63-мм-1", true)]
    [InlineData(@"D:\[Solidworks]\Внешний вид\RAL 3590.p2m", "Полотно-2-ПК-63-мм-1", false)]        // тот же вид — не мешает
    [InlineData(@"d:\[solidworks]\внешний вид\ral 7016.p2m", "Лиштва-верхня-1", false)]  // чужой компонент
    [InlineData(@"d:\[solidworks]\внешний вид\ral 7016.p2m", "2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1", true)]
    public void Upper_look_on_same_component_overrides(string stored, string entity, bool expected) =>
        Assert.Equal(expected, ConstructionReading.OverridesLook(stored, @"D:\[Solidworks]\Внешний вид\RAL 3590.p2m",
            new[] { entity }, new[] { "2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1" }));

    // Ловит: у всех петель блока деталь называется одинаково («Петля-ліва-1») — вид на верхней и нижней петле
    // засчитывается и средней, она остаётся старого цвета
    [Theory]
    [InlineData("Петля-папа-ліва-2/Петля-ліва-1", "Петля-папа-ліва-2/Петля-ліва-1", true)]
    [InlineData("Блок-петлів-ліва-папа-1/Петля-папа-ліва-2/Петля-ліва-1", "Петля-папа-ліва-2/Петля-ліва-1", true)]
    [InlineData("Петля-папа-ліва-1/Петля-ліва-1", "Петля-папа-ліва-2/Петля-ліва-1", false)]
    [InlineData("Полотно-2-ПК-63-мм-1", "2-ПК-63-мм-1/Полотно-2-ПК-63-мм-1", true)]
    public void Same_instance_by_path_not_by_last_name(string entity, string target, bool expected) =>
        Assert.Equal(expected, ConstructionReading.SameInstance(entity, target));

    // Ловит: чтение смотрит не туда, куда пишет запись (переименовали деталь или сборку в одном месте)
    [Theory]
    [InlineData(HingeSide.Left)]
    [InlineData(HingeSide.Right)]
    public void Places_MatchWhatIsWritten(HingeSide hinge)
    {
        var p = ConstructionPlan.Places(63, hinge)!;
        var w = ConstructionPlan.For(63, new FrameConstruction(), "", hinge);
        Assert.All(p.Posts.Append(p.Sill), part => Assert.Contains(w.Sheets, s => s.Part == part));
        // высота порога читается там же, куда пишется: конфигурация детали порога в её подсборке
        Assert.Contains(w.Configurations, c => c.Assembly == p.SillHeightAssembly && c.Component == p.SillHeightComponent);
        Assert.Contains(w.States, s => s.Assembly == p.SillAssembly && s.Component == p.SillComponent);   // цвет порога — состояние его узла в раме
        Assert.Contains(w.States, s => s.Assembly == p.DoorAssembly && s.Component == p.LeafNode);   // цвет полотна — состояние в сборке двери
        Assert.All(p.Hinges, h => Assert.Contains(w.Components, c => c.Assembly == p.HingeAssembly && c.Component == h));
        Assert.Null(ConstructionPlan.Places(90, hinge));
    }

    // Ловит: вид уже стоит, но SolidWorks хранит путь к .p2m иначе (регистр, другая папка) — приложение переписывает его
    // при каждом запуске и пересохраняет сборку
    [Theory]
    [InlineData(@"d:\[solidworks]\внешний вид\ral 9016.p2m", @"D:\[Solidworks]\Внешний вид\RAL 9016.p2m", true)]
    [InlineData(@"C:\Users\Admin\AppData\Local\Temp\RAL 9016.p2m", @"D:\[Solidworks]\Внешний вид\RAL 9016.p2m", true)]
    [InlineData(@"d:\[solidworks]\внешний вид\ral 7016.p2m", @"D:\[Solidworks]\Внешний вид\RAL 9016.p2m", false)]
    [InlineData("", @"D:\[Solidworks]\Внешний вид\RAL 9016.p2m", false)]
    public void SameAppearance_ByFileName(string stored, string wanted, bool same) => Assert.Equal(same, ConstructionReading.SameAppearance(stored, wanted));

    [Theory]
    [InlineData("Поріг 23 мм", 23)]
    [InlineData("Поріг 43 мм", 43)]
    // имена конфигураций порога, которые пользователь дал 24.11.2026 во всех типах: «поріг [NN мм]»
    [InlineData("поріг [23 мм]", 23)]
    [InlineData("поріг [43 мм]", 43)]
    [InlineData("поріг [62 мм]", 62)]
    [InlineData("", null)]
    public void SillHeightOf_Configuration(string config, int? expected) => Assert.Equal(expected, ConstructionReading.SillHeightOf(config));
}
