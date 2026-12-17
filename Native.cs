using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Nova;

/// <summary>Системные мелочи окна: скруглённые углы Windows 11, разворачивание по рабочей области, положение курсора.</summary>
internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public int dwFlags;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    private const int WmGetMinMaxInfo = 0x0024;

    /// <summary>
    /// Окно-панель не забирает фокус при щелчках (в браузере остаётся ввод с клавиатуры) и не показывается в Alt+Tab.
    /// </summary>
    public static void MakeNoActivateToolWindow(IntPtr hwnd)
    {
        const int GwlExStyle = -20;
        const int WsExToolWindow = 0x00000080;
        const int WsExNoActivate = 0x08000000;
        var style = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, style | WsExToolWindow | WsExNoActivate);
    }

    /// <summary>Скруглённые углы и тёмная рамка окна (Windows 11; на Windows 10 просто игнорируется).</summary>
    public static void StyleWindow(IntPtr hwnd)
    {
        try
        {
            var round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            var dark = 1; // DWMWA_USE_IMMERSIVE_DARK_MODE
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        }
        catch
        {
            // старая версия Windows
        }
    }

    /// <summary>
    /// Окно без рамки разворачивается по рабочей области: панель задач остаётся видна, где бы она ни стояла
    /// (снизу, сверху, слева или справа). Если у окна Tag = "fullscreen", занимает весь монитор.
    /// </summary>
    public static void InstallWorkAreaHook(Window window)
    {
        HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(WndProc);
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmGetMinMaxInfo) return IntPtr.Zero;

        try
        {
            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            var monitor = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                var window = HwndSource.FromHwnd(hwnd)?.RootVisual as Window;
                var full = window is { Tag: "fullscreen" };
                var area = full ? info.rcMonitor : info.rcWork;
                mmi.ptMaxPosition.X = area.Left - info.rcMonitor.Left;
                mmi.ptMaxPosition.Y = area.Top - info.rcMonitor.Top;
                mmi.ptMaxSize.X = area.Right - area.Left;
                mmi.ptMaxSize.Y = area.Bottom - area.Top;

                if (window != null)
                {
                    var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
                    mmi.ptMinTrackSize.X = (int)Math.Round(window.MinWidth * scale);
                    mmi.ptMinTrackSize.Y = (int)Math.Round(window.MinHeight * scale);
                }
            }

            Marshal.StructureToPtr(mmi, lParam, true);
            handled = true;
        }
        catch
        {
            // стандартное поведение
        }
        return IntPtr.Zero;
    }
}
