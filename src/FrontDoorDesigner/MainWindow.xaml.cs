using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using FrontDoorDesigner.ViewModels;

namespace FrontDoorDesigner;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        StateChanged += (_, _) => SyncWindowState();
        Closing += OnClosing;
    }

    // закрытие (кнопка, Alt+F4, закрытие из панели задач): сначала неотправленные правки — в SolidWorks, потом окно
    // закрывается; SolidWorks завис — не дольше минуты
    private bool _flushed;

    private async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_flushed || DataContext is not MainViewModel vm || !(vm.HasUnsentEdits || vm.IsCutting || vm.IsSwapping)) return;
        e.Cancel = true;
        _flushed = true;
        IsEnabled = false;   // правок больше не принимать — они бы уже не ушли
        // вырезы меняются до минуты — дождаться полностью: оборванная команда оставила бы деталь откаченной
        if (vm.IsCutting || vm.IsSwapping) { Hide(); await vm.SwapFinished; await vm.CutsFinished; }
        try { await System.Threading.Tasks.Task.WhenAny(vm.FlushLiveSyncAsync(), System.Threading.Tasks.Task.Delay(TimeSpan.FromMinutes(1))); }
        catch (Exception ex) { Services.Journal.Append("Warn", "Закрытие: правки не отправлены — " + ex.Message); }
        Close();
    }

    // развёрнутое — без рамки по краю (окно во весь экран)
    private void SyncWindowState() =>
        RootBorder.BorderThickness = WindowState == WindowState.Maximized ? new Thickness(0) : new Thickness(1);

    // Без системной рамки (WindowStyle=None) Windows разворачивает окно на весь монитор плюс ширину рамки: окно выходило за
    // края экрана на 7 px и заезжало на панель задач (она мигала, перекрытая окном). Развёрнутое окно — ровно рабочая
    // область монитора, на котором оно стоит (без панели задач).
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 2;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmGetMinMaxInfo) return IntPtr.Zero;
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;
        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        // положение — относительно монитора, размер — рабочей области
        mmi.MaxPosition = new NativePoint { X = info.Work.Left - info.Monitor.Left, Y = info.Work.Top - info.Monitor.Top };
        mmi.MaxSize = new NativePoint { X = info.Work.Right - info.Work.Left, Y = info.Work.Bottom - info.Work.Top };
        Marshal.StructureToPtr(mmi, lParam, true);
        // не «обработано»: дальше WPF добавит свои пределы (MinWidth / MinHeight окна)
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
