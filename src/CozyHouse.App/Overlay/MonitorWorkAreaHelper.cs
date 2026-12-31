using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CozyHouse.Core.Domain;

namespace CozyHouse.App.Overlay;

/// <summary>
/// Win32 multi-monitor work-area lookup returning the hosting monitor's usable work area
/// converted into WPF device-independent pixels (DIPs).
/// </summary>
public static class MonitorWorkAreaHelper
{
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int MdtEffectiveDpi = 0;
    private const double BaseDpi = 96.0;

    public static ScreenRect GetWorkAreaForWindow(Window window, DpiScale? dpiOverride = null)
    {
        ArgumentNullException.ThrowIfNull(window);

        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd != IntPtr.Zero)
            {
                IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
                if (TryGetMonitorWorkArea(monitor, window, dpiOverride, out ScreenRect workArea))
                {
                    return workArea;
                }
            }
        }
        catch (Exception)
        {
            // Fall back cleanly to the primary work area if Win32 lookup fails.
        }

        return GetPrimaryWorkArea();
    }

    public static ScreenRect GetWorkAreaForPoint(
        double dipX,
        double dipY,
        Visual? visual = null,
        DpiScale? dpiOverride = null)
    {
        try
        {
            var (dpiX, dpiY) = GetDpiScale(visual, dpiOverride);
            var point = new POINT
            {
                X = (int)Math.Round(dipX * dpiX),
                Y = (int)Math.Round(dipY * dpiY)
            };

            IntPtr monitor = MonitorFromPoint(point, MonitorDefaultToNearest);
            if (TryGetMonitorWorkArea(monitor, visual, dpiOverride, out ScreenRect workArea))
            {
                return workArea;
            }
        }
        catch (Exception)
        {
            // Fall back cleanly to the primary work area if Win32 lookup fails.
        }

        return GetPrimaryWorkArea();
    }

    public static ScreenRect GetPrimaryWorkArea()
    {
        Rect area = SystemParameters.WorkArea;
        return new ScreenRect(area.Left, area.Top, area.Width, area.Height);
    }

    private static bool TryGetMonitorWorkArea(
        IntPtr monitor,
        Visual? visual,
        DpiScale? dpiOverride,
        out ScreenRect workArea)
    {
        workArea = default;
        if (monitor == IntPtr.Zero)
        {
            return false;
        }

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitor, ref info))
        {
            return false;
        }

        int pixelWidth = info.rcWork.Right - info.rcWork.Left;
        int pixelHeight = info.rcWork.Bottom - info.rcWork.Top;
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return false;
        }

        var (dpiX, dpiY) = GetMonitorDpiScale(monitor, visual, dpiOverride);
        workArea = new ScreenRect(
            info.rcWork.Left / dpiX,
            info.rcWork.Top / dpiY,
            pixelWidth / dpiX,
            pixelHeight / dpiY);
        return true;
    }

    private static (double DpiX, double DpiY) GetMonitorDpiScale(IntPtr monitor, Visual? visual, DpiScale? dpiOverride)
    {
        if (dpiOverride is { } overrideValue)
        {
            double ox = double.IsFinite(overrideValue.DpiScaleX) && overrideValue.DpiScaleX > 0.0 ? overrideValue.DpiScaleX : 1.0;
            double oy = double.IsFinite(overrideValue.DpiScaleY) && overrideValue.DpiScaleY > 0.0 ? overrideValue.DpiScaleY : 1.0;
            return (ox, oy);
        }

        try
        {
            if (GetDpiForMonitor(monitor, MdtEffectiveDpi, out uint mdpiX, out uint mdpiY) == 0 &&
                mdpiX > 0 && mdpiY > 0)
            {
                return (mdpiX / BaseDpi, mdpiY / BaseDpi);
            }
        }
        catch (Exception)
        {
            // Fall back to visual/system DPI if shcore GetDpiForMonitor is unavailable.
        }

        return GetDpiScale(visual, dpiOverride: null);
    }

    private static (double DpiX, double DpiY) GetDpiScale(Visual? visual, DpiScale? dpiOverride)
    {
        DpiScale dpi;
        if (dpiOverride is { } overrideValue)
        {
            dpi = overrideValue;
        }
        else if (visual is not null)
        {
            dpi = VisualTreeHelper.GetDpi(visual);
        }
        else
        {
            return GetSystemDpiScale();
        }

        double dpiX = double.IsFinite(dpi.DpiScaleX) && dpi.DpiScaleX > 0.0 ? dpi.DpiScaleX : 1.0;
        double dpiY = double.IsFinite(dpi.DpiScaleY) && dpi.DpiScaleY > 0.0 ? dpi.DpiScaleY : 1.0;
        return (dpiX, dpiY);
    }

    private static (double DpiX, double DpiY) GetSystemDpiScale()
    {
        try
        {
            uint systemDpi = GetDpiForSystem();
            if (systemDpi > 0)
            {
                double scale = systemDpi / BaseDpi;
                return (scale, scale);
            }
        }
        catch (Exception)
        {
            // Fall back to 1.0 if GetDpiForSystem is unavailable.
        }

        return (1.0, 1.0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);
}
