// Сверка имён между кодом и моделью SolidWorks. Только чтение: модель не меняется и не сохраняется.
// Запуск:  dotnet run --project tools\ModelCheck [-- --out отчёт.txt]
// Код возврата: 0 — всё на месте, 1 — в модели нет имён, которые ждёт код, 2 — сверку выполнить не удалось.
using System.Text;
using FrontDoorDesigner.Model;
using FrontDoorDesigner.Services;
using File = System.IO.File;
using Path = System.IO.Path;

Console.OutputEncoding = Encoding.UTF8;
string? outFile = null;
for (int i = 0; i < args.Length - 1; i++)
    if (args[i] == "--out") outFile = args[i + 1];

if (!SolidWorksService.IsProcessRunning())
{
    Console.WriteLine("SolidWorks не запущен. Откройте в нём сборку «Дизайнер» и повторите.");
    return 2;
}

var service = new SolidWorksService();
try
{
    await service.ConnectAsync();
    var items = ModelContract.Collect();
    var report = await service.CheckContractAsync(Path.GetFileNameWithoutExtension(FrameSide.TypesAssembly), items);
    string text = ModelContract.Describe(report);
    Console.WriteLine(text);
    if (outFile is not null) File.WriteAllText(outFile, text, new UTF8Encoding(true));
    return report.Missing.Count == 0 ? 0 : 1;
}
catch (Exception ex)
{
    Console.WriteLine("Сверка не выполнена: " + ex.Message);
    return 2;
}
finally
{
    service.Disconnect();
}
