using FrontDoorDesigner.Services;
using Xunit;

namespace FrontDoorDesigner.Tests;

public class DocumentNameTests
{
    // запись размера из окна (23.12.2026): список типов называет сборку «Дизайнер», без расширения — её не находили
    [Theory]
    [InlineData(@"D:\[Solidworks]\Дизайнер.SLDASM", "Дизайнер", true)]
    [InlineData(@"D:\[Solidworks]\Дизайнер.SLDASM", "Дизайнер.SLDASM", true)]
    [InlineData(@"D:\[Solidworks]\Дизайнер.SLDASM", "дизайнер.sldasm", true)]
    [InlineData(@"D:\[Solidworks]\Дизайнер-2.SLDASM", "Дизайнер", false)]
    [InlineData("", "Дизайнер", false)]
    public void Document_is_found_by_name_with_or_without_extension(string path, string name, bool expected) =>
        Assert.Equal(expected, SolidWorksService.IsDocument(path, name));
}
