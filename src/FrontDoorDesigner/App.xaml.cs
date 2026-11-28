using System.Windows;

namespace FrontDoorDesigner;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Services.UiWatchdog.Start(Dispatcher);   // паузы окна — в журнал
    }
}
