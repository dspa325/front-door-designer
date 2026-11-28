using System.Reflection;
using System.Runtime.InteropServices;
using FrontDoorDesigner.Services;
using FrontDoorDesigner.ViewModels;

namespace FrontDoorDesigner.Tests;

/// <summary>Текст, который уходит в SolidWorks, и разбор ответов SolidWorks.</summary>
public class SolidWorksTextTests
{
    // Регрессия: с суффиксом «mm» («1480mm») SolidWorks молча отклонял уравнение глобальной переменной
    [Theory]
    [InlineData(1480, "мм", "1480")]
    [InlineData(3, "", "3")]
    public void Equation_value_is_a_plain_number(int value, string unit, string expected)
    {
        Assert.Equal(expected, new GlobalVariable("Door_Width", value, unit, "ввод").SwExpression);
    }

    // Ловит: неверное соответствие номера версии и года (SolidWorks 2025 = ревизия 33)
    [Theory]
    [InlineData("33.1.1", "2025 SP1")]
    [InlineData("32.0.0", "2024")]
    [InlineData("не версия", "не версия")]
    public void Revision_is_shown_as_year_and_service_pack(string revision, string expected)
    {
        Assert.Equal(expected, SolidWorksService.FormatRevision(revision));
    }

    // Ловит: закрытый SolidWorks не распознан — индикатор вечно «на связи»
    [Fact]
    public void Rpc_server_unavailable_is_a_disconnect()
    {
        Assert.True(SolidWorksService.IsDisconnect(new COMException("RPC", unchecked((int)0x800706BA))));
    }

    // Ловит: обрыв, пришедший через позднее связывание (InvokeMember оборачивает исключение), не распознан
    [Fact]
    public void Wrapped_rpc_failure_is_a_disconnect()
    {
        var wrapped = new TargetInvocationException(new COMException("RPC", unchecked((int)0x800706BE)));
        Assert.True(SolidWorksService.IsDisconnect(wrapped));
    }

    // Ловит: обрыв не распознан, когда ошибка вызова обёрнута с именем члена COM (диагностика «какой вызов упал»)
    [Fact]
    public void Disconnect_inside_named_call_error_is_detected()
    {
        var call = new SwCallException("GetComponents", new TargetInvocationException(new COMException("RPC", unchecked((int)0x800706BA))));
        Assert.True(SolidWorksService.IsDisconnect(call));
    }

    // Ловит: сообщение об ошибке не называет вызов SolidWorks — непонятно, что именно не поддерживается
    [Fact]
    public void Named_call_error_mentions_member_and_cause()
    {
        var call = new SwCallException("GetComponents", new COMException("Неизвестное имя.", unchecked((int)0x80020006)));
        Assert.Contains("GetComponents", call.Message);
        Assert.Contains("Неизвестное имя", call.Message);
    }

    // Ловит: обычная ошибка (нет документа) принята за обрыв — соединение сбрасывается зря
    [Fact]
    public void Ordinary_error_is_not_a_disconnect()
    {
        Assert.False(SolidWorksService.IsDisconnect(new InvalidOperationException("Нет активного документа")));
    }
}
