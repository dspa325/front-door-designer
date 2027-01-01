using System;
using System.Collections.Generic;
using System.Linq;
using FrontDoorDesigner.Model;
using Xunit;

namespace FrontDoorDesigner.Tests;

/// <summary>Правила вырезов лежат в свойствах образцов библиотеки: какая деталь, когда нужен, куда ставится, чем задан.</summary>
public class CutSampleTests
{
    private const string Post = "Стійка-замкова-2-ПК-100-мм.SLDPRT";

    private static CutSample Lock(string number, string when) => CutSample.From($@"D:\Б\Виріз під замок-{number}-стійка.SLDLFP", new Dictionary<string, string>
    {
        ["Деталь"] = Post, ["Умова"] = when, ["Площина"] = "грань +X", ["Прив'язки"] = "Спереди; Сверху",
        ["Формула 02"] = $"\"Y@Ескіз вирізу під замок-{number}-стійка\" = 1378.474", ["Формула 01"] = $"\"X@Ескіз вирізу під замок-{number}-стійка\" = 59.74",
    })!;

    private static Func<string, double?> Numbers(double dop, double osn) => key => key switch { "Доп" => dop, "Осн" => osn, _ => null };

    [Fact]
    public void Sample_is_read_from_file_properties()
    {
        var s = Lock("10.01", "Доп = 1001");
        Assert.Equal("Виріз під замок-10.01-стійка", s.Name);
        Assert.Equal(new[] { "Спереди", "Сверху" }, s.References);
        Assert.Equal(new[] { "X@Ескіз вирізу під замок-10.01-стійка", "Y@Ескіз вирізу під замок-10.01-стійка" }, s.Targets);   // по порядку номеров
        Assert.Equal("", s.After);
    }

    [Fact]
    public void One_sample_may_serve_several_parts()
    {
        var all = CutSample.AllFrom(@"D:\Б\Виріз під замок-252-стійка-3-ПК.SLDLFP", new Dictionary<string, string>
        {
            ["Деталь"] = "Стійка-замкова-3-ПК-100-мм.SLDPRT; Стійка-замкова-3-ПК-120-мм.SLDPRT", ["Умова"] = "Осн = 252", ["Площина"] = "грань +X",
            ["Прив'язки"] = "Спереди; Низ стійки", ["Формула 01"] = "\"X@Е\" = \"Глибина@Керування замками\"",
        });
        Assert.Equal(new[] { "Стійка-замкова-3-ПК-100-мм.SLDPRT", "Стійка-замкова-3-ПК-120-мм.SLDPRT" }, all.Select(s => s.Part));
        Assert.All(all, s => Assert.Equal(new[] { "X@Е" }, s.Targets));
        Assert.All(all, s => Assert.Equal(new[] { "Спереди", "Низ стійки" }, s.References));
    }

    [Fact]
    public void File_without_rules_is_not_a_sample() =>
        Assert.Null(CutSample.From(@"D:\Б\старий.SLDLFP", new Dictionary<string, string> { ["Формула 01"] = "\"X@Е\" = 1" }));

    [Theory]
    [InlineData("Доп = 1001", 1001, true)]
    [InlineData("Доп = 257", 257.2, false)]        // цилиндровый 257 и сувальдный 257 (257.2) — разные замки
    [InlineData("Доп = 257; 257,2", 257.2, true)]
    [InlineData("Доп = 1001", 1, false)]
    public void Condition_compares_the_hardware_number(string when, double now, bool expected) =>
        Assert.Equal(expected, CutCondition.Parse(when)!.IsMet(Numbers(now, 252), _ => false));

    [Fact]
    public void Condition_can_ask_for_an_installed_component()
    {
        var when = CutCondition.Parse("Компонент = Накладки/Зовнішня")!;
        Assert.True(when.IsMet(_ => null, c => c == "Накладки/Зовнішня"));
        Assert.False(when.IsMet(_ => null, _ => false));
    }

    [Theory]
    [InlineData("Комплект-SAP-101-13-1", true)]
    [InlineData("Комплект-SAP-115-Cuadro-BLACK-1", true)]
    [InlineData("Комплект-SAP-115-Cuadro-BLACK-2", false)]
    public void Condition_accepts_any_of_several_components(string shown, bool expected)
    {
        var when = CutCondition.Parse("Компонент = Комплект-SAP-101-13-1; Комплект-SAP-115-Cuadro-BLACK-1")!;
        Assert.Equal(expected, when.IsMet(_ => null, c => c == shown));
        Assert.Equal(!expected, CutCondition.Parse("Компонент ≠ Комплект-SAP-101-13-1; Комплект-SAP-115-Cuadro-BLACK-1")!.IsMet(_ => null, c => c == shown));
    }

    [Fact]
    public void Component_with_configuration_is_passed_whole()
    {
        // «имя@конфигурация» разбирает уже проверка установленных компонентов: условие отдаёт строку как есть
        var asked = new List<string>();
        var when = CutCondition.Parse("Компонент = Комплект-SAP-115-Cuadro-BLACK-з-чашкою-1@Внутр. откр.")!;
        Assert.True(when.IsMet(_ => null, c => { asked.Add(c); return true; }));
        Assert.Equal(new[] { "Комплект-SAP-115-Cuadro-BLACK-з-чашкою-1@Внутр. откр." }, asked);
    }

    [Theory]
    [InlineData(257.2, 1, true)]        // сувальдный 257 без накладки — прорезь ключа нужна
    [InlineData(257.2, 206.2, false)]   // накладка 206 режет свою
    [InlineData(1001, 1, false)]
    public void Condition_joins_demands_with_and(double dop, double plate, bool expected) =>
        Assert.Equal(expected, CutCondition.Parse("Доп = 257.2 & Накладка ≠ 206; 206.2")!.IsMet(k => k == "Доп" ? dop : k == "Накладка" ? plate : null, _ => false));

    [Fact]
    public void Failed_demand_decides_even_when_another_is_unknown() =>
        Assert.False(CutCondition.Parse("Доп = 1001 & Накладка = 206")!.IsMet(k => k == "Доп" ? 1 : null, _ => false));

    [Theory]
    [InlineData("Накладки/Зовнішня", "Накладки-1/Зовнішня-1", true)]
    [InlineData("Засувка-1", "Засувка-1", true)]
    [InlineData("Засувка-1", "Засувка-2", false)]
    [InlineData("Комплект-SAP-101-13-1", "Комплект-SAP-101-13-2", false)]   // второй экземпляр — накладка доп. замка
    [InlineData("Зовнішня", "Накладки-1/Зовнішня-1", false)]
    public void Component_is_matched_by_its_place_in_the_tree(string wanted, string component, bool expected) =>
        Assert.Equal(expected, CutCondition.SameComponent(wanted, component));

    [Theory]
    [InlineData("")]
    [InlineData("Доп = 1001 &")]
    [InlineData("Доп")]
    [InlineData("Доп = ")]
    [InlineData("Доп = замок")]
    public void Broken_condition_is_refused(string when) => Assert.Null(CutCondition.Parse(when));

    [Fact]
    public void Plan_replaces_only_what_changed()
    {
        var samples = new[] { Lock("10.01", "Доп = 1001"), Lock("257", "Доп = 257"), Lock("252", "Осн = 252"), Lock("12.11", "Осн = 1211") };
        var tree = new[] { "Основа", "Виріз під замок-10.01-стійка<1>", "Виріз під замок-252-стійка<1>", "Ескіз4" };
        var plan = CutPlan.For(samples, tree, Numbers(257, 252), _ => false);
        Assert.Equal("Виріз під замок-10.01-стійка", Assert.Single(plan.Remove).Name);
        Assert.Equal("Виріз під замок-257-стійка", Assert.Single(plan.Insert).Name);
        Assert.True(CutPlan.For(samples, tree, Numbers(1001, 252), _ => false).IsEmpty);
    }

    [Fact]
    public void Broken_or_doubled_cut_is_removed_first()
    {
        var sample = Lock("10.01", "Доп = 1001");
        var once = new[] { "Виріз під замок-10.01-стійка<1>" };
        Assert.True(CutPlan.For(new[] { sample }, once, Numbers(1001, 252), _ => false, _ => true).IsEmpty);
        var broken = CutPlan.For(new[] { sample }, once, Numbers(1001, 252), _ => false, _ => false);   // без формул или с ошибкой
        Assert.Single(broken.Remove);
        Assert.Empty(broken.Insert);                                                                    // вставится следующим проходом
        var twice = CutPlan.For(new[] { sample }, new[] { "Виріз під замок-10.01-стійка<1>", "Виріз під замок-10.01-стійка<2>" }, Numbers(1001, 252), _ => false, _ => true);
        Assert.Single(twice.Remove);
    }

    [Fact]
    public void Unknown_number_leaves_the_cut_alone()
    {
        var plan = CutPlan.For(new[] { Lock("10.01", "Доп = 1001") }, new[] { "Виріз під замок-10.01-стійка<1>" }, _ => null, _ => false);
        Assert.True(plan.IsEmpty);
    }

    [Theory]
    [InlineData("Спереди", "Спереду", true)]
    [InlineData("Сверху", "Зверху", true)]
    [InlineData("Справа", "Справа", true)]
    [InlineData("Спереди", "Зверху", false)]
    [InlineData("Вісь накладки", "Спереду", false)]
    public void Base_planes_are_the_same_in_any_language(string wanted, string plane, bool expected) =>
        Assert.Equal(expected, CutSample.SamePlane(wanted, plane));

    [Fact]
    public void Similar_names_are_not_mixed_up()
    {
        var s = Lock("257", "Доп = 257");
        Assert.True(s.Owns("Виріз під замок-257-стійка<2>"));
        Assert.False(s.Owns("Виріз під замок-257-стійка"));        // вырез внутри вставки, а не сама вставка
        Assert.False(s.Owns("Виріз під замок-257 L-стійка<1>"));
    }
}
