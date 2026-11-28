using System.Diagnostics;
using FrontDoorDesigner.Rendering;
using FrontDoorDesigner.Services;

// Замер (только чтение): сколько занимает каждая часть превью типов — тем же кодом, что в приложении.
var thread = new Thread(() => { var fit = Run().GetAwaiter().GetResult(); if (fit is not null) Render(fit); });
thread.SetApartmentState(ApartmentState.STA);   // рендер WPF — только в STA
thread.Start();
thread.Join();

static async Task<FittedModel?> Run()
{
    var sw = new SolidWorksService();
    var t = Stopwatch.StartNew();
    await sw.ConnectAsync();
    Console.WriteLine($"подключение к SolidWorks:        {t.ElapsedMilliseconds,6} мс");

    t.Restart();
    var types = await sw.GetTypesAsync();
    Console.WriteLine($"список типов ({types.Configurations.Count}):              {t.ElapsedMilliseconds,6} мс");

    long total = 0;
    foreach (var name in types.Configurations)
    {
        t.Restart();
        string result;
        try { var p = await sw.GetPreviewAsync(name); result = p is null ? "нет" : $"{p.PixelWidth}×{p.PixelHeight}"; }
        catch (Exception ex) { result = "ошибка: " + ex.Message; }
        total += t.ElapsedMilliseconds;
        Console.WriteLine($"  эскиз «{name}»: {result}, {t.ElapsedMilliseconds} мс");
    }
    Console.WriteLine($"эскизы всех типов:               {total,6} мс");

    if (types.Active != "2 ПК 63 мм") return null;
    t.Restart();
    var data = await sw.LoadModelAsync(types.Document, types.Active);
    Console.WriteLine($"геометрия «{types.Active}»:         {t.ElapsedMilliseconds,6} мс ({data.Meshes.Count} тел)");
    t.Restart();
    var fit = ModelFitter.Fit(data.Meshes)!;
    Console.WriteLine($"посадка в проём:                 {t.ElapsedMilliseconds,6} мс");
    return fit;
}

// рендер WPF — на STA-потоке (после await продолжения идут в пуле потоков)
static void Render(FittedModel fit)
{
    var t = Stopwatch.StartNew();
    ThumbnailRenderer.Render(fit);
    Console.WriteLine($"рендер миниатюры (первый):       {t.ElapsedMilliseconds,6} мс");
    t.Restart();
    ThumbnailRenderer.Render(fit);
    Console.WriteLine($"рендер миниатюры (повторный):    {t.ElapsedMilliseconds,6} мс");
}
