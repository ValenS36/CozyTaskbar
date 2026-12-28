using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CozyHouse.Core.Domain;
using SkiaSharp;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using WpfHitTestResult = System.Windows.Media.HitTestResult;

namespace CozyHouse.App.Rendering;

/// <summary>
/// Displays the 340x110 pixel-art frame using a single reusable Pbgra32
/// <see cref="WriteableBitmap"/> with integer nearest-neighbor scaling and
/// O(1) alpha-aware hit testing for transparent click-through.
/// </summary>
public sealed class PixelCanvasControl : FrameworkElement
{
    public const int VirtualWidth = ScreenBoundsClamp.VirtualWidth;
    public const int VirtualHeight = ScreenBoundsClamp.VirtualHeight;

    private const int BytesPerPixel = 4;
    private static readonly Int32Rect FullFrameRect = new(0, 0, VirtualWidth, VirtualHeight);

    private readonly WriteableBitmap _bitmap;
    private readonly byte[] _alphaCache;

    private int _scale = ScreenBoundsClamp.DefaultScale;
    private bool _hasFrame;

    public PixelCanvasControl()
    {
        _bitmap = new WriteableBitmap(
            VirtualWidth,
            VirtualHeight,
            96,
            96,
            PixelFormats.Pbgra32,
            null);
        _alphaCache = new byte[VirtualWidth * VirtualHeight];

        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Focusable = false;
        ApplyScale(ScreenBoundsClamp.DefaultScale);
    }

    public int Scale => _scale;
    public bool HasFrame => _hasFrame;

    public void Present(SKBitmap bitmap, int scale)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        if (bitmap.Width != VirtualWidth || bitmap.Height != VirtualHeight)
        {
            throw new ArgumentException(
                $"Expected {VirtualWidth}x{VirtualHeight} bitmap, received {bitmap.Width}x{bitmap.Height}.",
                nameof(bitmap));
        }

        if (bitmap.ColorType != SKColorType.Bgra8888)
        {
            throw new ArgumentException(
                $"Expected {SKColorType.Bgra8888} bitmap, received {bitmap.ColorType}.",
                nameof(bitmap));
        }

        int stride = bitmap.RowBytes;
        int minRowBytes = VirtualWidth * BytesPerPixel;
        int requiredBytes = stride * (VirtualHeight - 1) + minRowBytes;
        if (stride < minRowBytes || bitmap.ByteCount < requiredBytes)
        {
            throw new ArgumentException(
                "Bitmap pixel buffer is smaller than required for the 340x110 BGRA8888 surface.",
                nameof(bitmap));
        }

        IntPtr pixels = bitmap.GetPixels();
        if (pixels == IntPtr.Zero)
        {
            return;
        }

        bool scaleChanged = ApplyScale(scale);
        _bitmap.WritePixels(FullFrameRect, pixels, bitmap.ByteCount, stride);
        UpdateAlphaCache(bitmap.GetPixelSpan(), stride);

        if (!_hasFrame || scaleChanged)
        {
            _hasFrame = true;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(VirtualWidth * _scale, VirtualHeight * _scale);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (!_hasFrame)
        {
            return;
        }

        double drawWidth = ActualWidth > 0 ? ActualWidth : VirtualWidth * _scale;
        double drawHeight = ActualHeight > 0 ? ActualHeight : VirtualHeight * _scale;
        drawingContext.DrawImage(_bitmap, new Rect(0, 0, drawWidth, drawHeight));
    }

    protected override WpfHitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        if (!_hasFrame)
        {
            return null;
        }

        Point point = hitTestParameters.HitPoint;
        if (point.X < 0 || point.Y < 0)
        {
            return null;
        }

        double renderWidth = ActualWidth > 0 ? ActualWidth : VirtualWidth * _scale;
        double renderHeight = ActualHeight > 0 ? ActualHeight : VirtualHeight * _scale;
        if (point.X >= renderWidth || point.Y >= renderHeight)
        {
            return null;
        }

        int vx = (int)Math.Floor(point.X * VirtualWidth / renderWidth);
        int vy = (int)Math.Floor(point.Y * VirtualHeight / renderHeight);
        if ((uint)vx >= VirtualWidth || (uint)vy >= VirtualHeight)
        {
            return null;
        }

        return _alphaCache[vy * VirtualWidth + vx] == 0
            ? null
            : new PointHitTestResult(this, point);
    }

    private bool ApplyScale(int scale)
    {
        int normalized = ScreenBoundsClamp.NormalizeScale(scale);
        double targetWidth = normalized * VirtualWidth;
        double targetHeight = normalized * VirtualHeight;
        bool changed = _scale != normalized || Width != targetWidth || Height != targetHeight;

        _scale = normalized;
        if (changed)
        {
            Width = targetWidth;
            Height = targetHeight;
            InvalidateMeasure();
        }

        return changed;
    }

    private void UpdateAlphaCache(ReadOnlySpan<byte> bgraPixels, int stride)
    {
        for (int y = 0; y < VirtualHeight; y++)
        {
            int srcRow = y * stride;
            int dstRow = y * VirtualWidth;
            for (int x = 0; x < VirtualWidth; x++)
            {
                _alphaCache[dstRow + x] = bgraPixels[srcRow + (x << 2) + 3];
            }
        }
    }
}
