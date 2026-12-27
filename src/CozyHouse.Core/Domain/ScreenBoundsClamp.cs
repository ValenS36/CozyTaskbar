namespace CozyHouse.Core.Domain;

/// <summary>
/// Screen-space work-area rectangle in device-independent pixels.
/// </summary>
public readonly record struct ScreenRect(double Left, double Top, double Width, double Height);

/// <summary>
/// Screen-space or virtual-canvas 2D point.
/// </summary>
public readonly record struct ScreenPoint(double X, double Y);

/// <summary>
/// Virtual canvas scaling (340x110 integer presets) and multi-monitor work-area clamping helpers.
/// </summary>
public static class ScreenBoundsClamp
{
    public const int VirtualWidth = 340;
    public const int VirtualHeight = 110;
    public const int DefaultScale = 2;

    public static int NormalizeScale(int scale) =>
        scale is 1 or 2 or 3 ? scale : DefaultScale;

    public static (double Width, double Height) GetWindowSize(int scale)
    {
        int normalized = NormalizeScale(scale);
        return (normalized * VirtualWidth, normalized * VirtualHeight);
    }

    public static ScreenPoint GetDefaultAboveTaskbarPosition(
        ScreenRect workArea,
        int scale,
        double extraHeight = 0)
    {
        var (windowWidth, windowHeight) = GetWindowSize(scale);
        double totalHeight = windowHeight + Math.Max(0, extraHeight);
        double centeredX = workArea.Left + (workArea.Width - windowWidth) / 2.0;
        double bottomAlignedY = workArea.Top + workArea.Height - totalHeight;
        return ClampToWorkArea(new ScreenPoint(centeredX, bottomAlignedY), workArea, scale, extraHeight);
    }

    public static ScreenPoint ClampToWorkArea(
        ScreenPoint position,
        ScreenRect workArea,
        int scale,
        double extraHeight = 0)
    {
        var (windowWidth, windowHeight) = GetWindowSize(scale);
        double totalHeight = windowHeight + Math.Max(0, extraHeight);

        double x = ClampAxis(position.X, workArea.Left, workArea.Width, windowWidth);
        double y = ClampAxis(position.Y, workArea.Top, workArea.Height, totalHeight);
        return new ScreenPoint(x, y);
    }

    public static ScreenPoint ScreenToVirtual(double screenX, double screenY, int scale)
    {
        int normalized = NormalizeScale(scale);
        return new ScreenPoint(screenX / normalized, screenY / normalized);
    }

    private static double ClampAxis(double value, double origin, double workAreaExtent, double windowExtent)
    {
        // Lock to origin when the work area is smaller than the window so Math.Clamp never sees max < min.
        double max = origin + workAreaExtent - windowExtent;
        return max < origin ? origin : Math.Clamp(value, origin, max);
    }
}
