using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using SkiaSharp;

namespace CozyHouse.App.Rendering;

/// <summary>
/// Renders the virtual 340x110 cozy taskbar house scene into a single reusable
/// premultiplied BGRA bitmap with integer nearest-neighbor pixel fidelity.
/// </summary>
public sealed class HouseSceneRenderer : IDisposable
{
    public const int Width = ScreenBoundsClamp.VirtualWidth;
    public const int Height = ScreenBoundsClamp.VirtualHeight;

    private readonly SKBitmap _surface;
    private readonly SKCanvas _canvas;
    private readonly SKPaint _fillPaint;
    private readonly SKTypeface _bubbleTypeface;
    private readonly SKFont _bubbleFont;

    private bool _disposed;

    public HouseSceneRenderer()
    {
        _surface = new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        _canvas = new SKCanvas(_surface);
        _fillPaint = new SKPaint
        {
            IsAntialias = false,
            Style = SKPaintStyle.Fill
        };
        _bubbleTypeface = SKTypeface.FromFamilyName(
            "Segoe UI",
            SKFontStyleWeight.SemiBold,
            SKFontStyleWidth.Normal,
            SKFontStyleSlant.Upright);
        _bubbleFont = new SKFont(_bubbleTypeface, 9f)
        {
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.Full,
            Subpixel = false
        };
    }

    public SKBitmap RenderFrame(HouseStateEngine engine, string? speechBubbleText = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(engine);

        _canvas.Clear(SKColors.Transparent);

        RoomId activeRoom = engine.ActiveViewedRoom;
        RoomDefinition roomDefinition = engine.GetRoom(activeRoom);

        PlaceholderPixelAssets.DrawHouseShell(_canvas, _fillPaint, activeRoom);
        PlaceholderPixelAssets.DrawRoomBackdrop(_canvas, _fillPaint, activeRoom);

        foreach (FurnitureHotspot hotspot in roomDefinition.Hotspots)
        {
            PlaceholderPixelAssets.DrawFurnitureHotspot(
                _canvas,
                _fillPaint,
                hotspot,
                engine.CharacterState,
                engine.IsCharacterInViewedRoom);
        }

        if (engine.IsCharacterInViewedRoom)
        {
            PlaceholderPixelAssets.DrawCharacter(
                _canvas,
                _fillPaint,
                engine.CharacterPosX,
                HouseStateEngine.FloorY,
                engine.CharacterState,
                engine.CurrentPose);

            PlaceholderPixelAssets.DrawParticles(
                _canvas,
                _fillPaint,
                engine.CharacterPosX,
                HouseStateEngine.FloorY,
                engine.CurrentPose.Particles);
        }

        if (!string.IsNullOrWhiteSpace(speechBubbleText))
        {
            float anchorX = engine.IsCharacterInViewedRoom ? engine.CharacterPosX : Width / 2f;
            int anchorY = engine.IsCharacterInViewedRoom ? HouseStateEngine.FloorY - 26 : 54;
            PlaceholderPixelAssets.DrawSpeechBubble(
                _canvas,
                _fillPaint,
                _bubbleFont,
                anchorX,
                anchorY,
                speechBubbleText);
        }

        _canvas.Flush();
        return _surface;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _bubbleFont.Dispose();
        _bubbleTypeface.Dispose();
        _fillPaint.Dispose();
        _canvas.Dispose();
        _surface.Dispose();
    }
}
