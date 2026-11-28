using FrontDoorDesigner.Services;

namespace FrontDoorDesigner.Tests;

/// <summary>Несколько запущенных SolidWorks: подключаться к тому, где открыт документ, а не к первому в системе.</summary>
public class SwInstancesTests
{
    // Ловит: пустой (зависший) SolidWorks, зарегистрированный первым, перехватывает подключение — типы не грузятся
    [Fact]
    public void Prefers_instance_with_document()
    {
        var picked = SwInstances.Pick(new[] { ("пустой", false), ("рабочий", true) });

        Assert.Equal("рабочий", picked);
    }

    // Ловит: приложение берёт активный документ SolidWorks (открытую пользователем деталь «Стійка-верхня-2-ПК-63-мм» — вверху
    // «За замовчуванням», двери нет); пользователь: «открывай только основную сборку»
    [Theory]
    [InlineData(@"D:\[Solidworks]\Дизайнер.SLDASM", true)]
    [InlineData(@"D:\[Solidworks]\дизайнер.sldasm", true)]
    [InlineData(@"D:\[Solidworks]\S63\Рама\Стійка верхня\Стійка-верхня-2-ПК-63-мм.SLDPRT", false)]
    [InlineData(@"D:\[Solidworks]\S63\2-ПК-63-мм.SLDASM", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_main_assembly_is_the_model(string? path, bool main)
    {
        Assert.Equal(main, SwInstances.IsMainAssembly(path));
    }

    // Ловит: без открытых документов не подключается вовсе
    [Fact]
    public void Falls_back_to_first_instance_without_documents()
    {
        Assert.Equal("первый", SwInstances.Pick(new[] { ("первый", false), ("второй", false) }));
    }

    [Fact]
    public void No_instances_gives_null()
    {
        Assert.Null(SwInstances.Pick(Array.Empty<(string, bool)>()));
    }

    // Ловит: экземпляры SolidWorks не распознаются в таблице запущенных объектов (ROT)
    [Theory]
    [InlineData("!SolidWorks_PID_1076", 1076)]
    [InlineData("SolidWorks_PID_22064", 22064)]
    public void Recognises_solidworks_moniker(string name, int pid)
    {
        Assert.True(SwInstances.TryParsePid(name, out int parsed));
        Assert.Equal(pid, parsed);
    }

    [Theory]
    [InlineData("!{00020905-0000-0000-C000-000000000046}")]
    [InlineData("!SolidWorks_PID_")]
    [InlineData("C:\\Doors\\Сборка.SLDASM")]
    public void Ignores_other_monikers(string name)
    {
        Assert.False(SwInstances.TryParsePid(name, out _));
    }

    // Ловит: SolidWorks, чья запись «SolidWorks_PID_» пропала (после закрытия второго SolidWorks), не находится —
    // и приложение запускает ещё один. Остаётся его активная регистрация по CLSID SldWorks.Application
    [Theory]
    [InlineData("!{6AF263BB-EB9F-4176-89E9-4F892EB0CA3D}", true)]
    [InlineData("!{6af263bb-eb9f-4176-89e9-4f892eb0ca3d}", true)]
    [InlineData("!{00020905-0000-0000-C000-000000000046}", false)]
    [InlineData("!SolidWorks_PID_1076", false)]
    public void Recognises_active_registration_by_clsid(string name, bool expected)
    {
        Assert.Equal(expected, SwInstances.IsActiveRegistration(name, new Guid("6AF263BB-EB9F-4176-89E9-4F892EB0CA3D")));
    }
}
