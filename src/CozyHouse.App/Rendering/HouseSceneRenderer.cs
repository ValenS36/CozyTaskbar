using System.IO;
using System.Reflection;
using CozyHouse.Core.Decor;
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

    private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest, SKMipmapMode.None);
    private static readonly Assembly ResourceAssembly = typeof(HouseSceneRenderer).Assembly;

    private static readonly Comparison<PlacedItem> ComparePlacedItems = static (a, b) =>
    {
        int zCompare = a.ZIndex.CompareTo(b.ZIndex);
        return zCompare != 0 ? zCompare : a.Id.CompareTo(b.Id);
    };

    private readonly SKBitmap _surface;
    private readonly SKCanvas _canvas;
    private readonly SKPaint _fillPaint;
    private readonly SKTypeface _bubbleTypeface;
    private readonly SKFont _bubbleFont;
    private readonly List<PlacedItem> _layerBuffer = new(16);

    private (RoomId Room, bool PulledKitchenChair)? _cachedRoomKey;
    private SKImage? _cachedRoomImage;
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

    public SKBitmap RenderFrame(
        HouseStateEngine engine,
        string? speechBubbleText = null,
        IReadOnlyList<PlacedItem>? placedItems = null,
        ActiveCharacterSpriteSet? customCharacter = null,
        double animTimeSeconds = 0,
        int? ambientHour = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(engine);

        _canvas.Clear(SKColors.Transparent);

        RoomId activeRoom = engine.ActiveViewedRoom;
        RoomDefinition roomDefinition = engine.GetRoom(activeRoom);

        try
        {
            bool pullKitchenChair = activeRoom == RoomId.Kitchen &&
                                    engine.IsCharacterInViewedRoom &&
                                    engine.CharacterState == CharacterFsmState.Eat;
            SKImage? roomPlate = GetOrLoadRoomPlate(activeRoom, pullKitchenChair);
            if (roomPlate is not null)
            {
                DrawRoomPlate(roomPlate);
                if (placedItems is { Count: > 0 })
                {
                    DrawPlacedDecorLayer(activeRoom, placedItems, DecorLayer.Wall);
                    DrawPlacedDecorLayer(activeRoom, placedItems, DecorLayer.Floor);
                    DrawPlacedDecorLayer(activeRoom, placedItems, DecorLayer.Tabletop);
                }
            }
            else
            {
                PlaceholderPixelAssets.DrawHouseShell(_canvas, _fillPaint, activeRoom);
                PlaceholderPixelAssets.DrawRoomBackdrop(_canvas, _fillPaint, activeRoom);

                if (placedItems is { Count: > 0 })
                {
                    DrawPlacedDecorLayer(activeRoom, placedItems, DecorLayer.Wall);
                }

                foreach (FurnitureHotspot hotspot in roomDefinition.Hotspots)
                {
                    PlaceholderPixelAssets.DrawFurnitureHotspot(
                        _canvas,
                        _fillPaint,
                        hotspot,
                        engine.CharacterState,
                        engine.IsCharacterInViewedRoom);
                }

                if (placedItems is { Count: > 0 })
                {
                    DrawPlacedDecorLayer(activeRoom, placedItems, DecorLayer.Floor);
                    DrawPlacedDecorLayer(activeRoom, placedItems, DecorLayer.Tabletop);
                }
            }

            int renderFloorY = HouseStateEngine.FloorY + (int)MathF.Round(engine.CharacterRenderOffsetY);

            if (engine.IsCharacterInViewedRoom)
            {
                if (customCharacter is not null)
                {
                    customCharacter.DrawFrame(
                        _canvas,
                        _fillPaint,
                        engine.CharacterPosX,
                        renderFloorY,
                        engine.CharacterState,
                        engine.CurrentPose,
                        animTimeSeconds,
                        engine.ShowCharacterFloorShadow,
                        engine.SuppressCharacterTilt);
                }
                else
                {
                    PlaceholderPixelAssets.DrawCharacter(
                        _canvas,
                        _fillPaint,
                        engine.CharacterPosX,
                        renderFloorY,
                        engine.CharacterState,
                        engine.CurrentPose);
                }

                PlaceholderPixelAssets.DrawParticles(
                    _canvas,
                    _fillPaint,
                    engine.CharacterPosX,
                    renderFloorY,
                    engine.CurrentPose.Particles);
            }

            if (ambientHour is { } hour)
            {
                DrawTimeOfDayAtmosphere(activeRoom, Math.Clamp(hour, 0, 23));
            }

            if (!string.IsNullOrWhiteSpace(speechBubbleText))
            {
                float anchorX = engine.IsCharacterInViewedRoom ? engine.CharacterPosX : Width / 2f;
                int anchorY = engine.IsCharacterInViewedRoom
                    ? Math.Max(HouseStateEngine.RoofTopY + 12, renderFloorY - 64)
                    : 54;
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
        finally
        {
            _layerBuffer.Clear();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _layerBuffer.Clear();
        _cachedRoomImage?.Dispose();
        _cachedRoomImage = null;
        _cachedRoomKey = null;
        _bubbleFont.Dispose();
        _bubbleTypeface.Dispose();
        _fillPaint.Dispose();
        _canvas.Dispose();
        _surface.Dispose();
    }

    private void DrawRoomPlate(SKImage roomPlate)
    {
        // Crisp 1 px dollhouse outline strictly inside [RoomLeftX..RoomRightX) x [RoofTopY..Height).
        _fillPaint.Color = MasterPalette.Outline;
        _canvas.DrawRect(
            HouseStateEngine.RoomLeftX,
            HouseStateEngine.RoofTopY,
            HouseStateEngine.RoomRightX - HouseStateEngine.RoomLeftX,
            Height - HouseStateEngine.RoofTopY,
            _fillPaint);

        var destRect = SKRect.Create(
            HouseStateEngine.RoomLeftX + 1,
            HouseStateEngine.RoofTopY + 1,
            roomPlate.Width,
            roomPlate.Height);
        _canvas.DrawImage(roomPlate, destRect, NearestSampling);
    }

    private void DrawTimeOfDayAtmosphere(RoomId room, int hour)
    {
        HudTimeOfDayPhase phase = HudClockFormatter.GetPhase(hour);
        SKColor? wash = phase switch
        {
            HudTimeOfDayPhase.Morning => new SKColor(255, 244, 214, 10),
            HudTimeOfDayPhase.Day => null,
            HudTimeOfDayPhase.Evening => new SKColor(232, 164, 68, 22),
            _ => new SKColor(22, 26, 48, room == RoomId.Garden ? (byte)52 : (byte)38)
        };

        if (wash is not { } tint)
        {
            return;
        }

        SKRect interiorRect = SKRect.Create(
            HouseStateEngine.RoomLeftX + 1,
            HouseStateEngine.RoofTopY + 1,
            HouseStateEngine.RoomRightX - HouseStateEngine.RoomLeftX - 2,
            Height - HouseStateEngine.RoofTopY - 2);

        _fillPaint.Color = tint;
        _canvas.DrawRect(interiorRect, _fillPaint);

        if (phase == HudTimeOfDayPhase.Night)
        {
            SKRect lampRect = room switch
            {
                RoomId.Kitchen => SKRect.Create(196, 36, 58, 38),
                RoomId.Living => SKRect.Create(92, 26, 62, 46),
                RoomId.Bedroom => SKRect.Create(166, 54, 34, 22),
                RoomId.Garden => SKRect.Create(248, 24, 36, 26),
                _ => SKRect.Empty
            };

            if (!lampRect.IsEmpty)
            {
                _fillPaint.Color = new SKColor(248, 210, 122, 24);
                _canvas.DrawRect(lampRect, _fillPaint);
            }
        }
    }

    private SKImage? GetOrLoadRoomPlate(RoomId room, bool pullKitchenChair)
    {
        (RoomId, bool) key = (room, room == RoomId.Kitchen && pullKitchenChair);
        if (_cachedRoomKey == key)
        {
            return _cachedRoomImage;
        }

        _cachedRoomImage?.Dispose();
        _cachedRoomImage = null;
        _cachedRoomKey = key;

        string? resourceName = room switch
        {
            RoomId.Kitchen => pullKitchenChair
                ? "CozyHouse.App.Assets.Rooms.kitchen_eat.png"
                : "CozyHouse.App.Assets.Rooms.kitchen.png",
            RoomId.Living => "CozyHouse.App.Assets.Rooms.living.png",
            RoomId.Bedroom => "CozyHouse.App.Assets.Rooms.bedroom.png",
            RoomId.Garden => "CozyHouse.App.Assets.Rooms.garden.png",
            _ => null
        };

        if (resourceName is null)
        {
            return null;
        }

        using Stream? stream = ResourceAssembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using SKBitmap? bitmap = SKBitmap.Decode(stream);
        _cachedRoomImage = bitmap is not null ? SKImage.FromBitmap(bitmap) : null;
        return _cachedRoomImage;
    }

    private void DrawPlacedDecorLayer(RoomId activeRoom, IReadOnlyList<PlacedItem> placedItems, DecorLayer layer)
    {
        _layerBuffer.Clear();

        for (int i = 0; i < placedItems.Count; i++)
        {
            PlacedItem item = placedItems[i];
            if (item.RoomId == activeRoom && item.Layer == layer)
            {
                _layerBuffer.Add(item);
            }
        }

        if (_layerBuffer.Count == 0)
        {
            return;
        }

        if (_layerBuffer.Count > 1)
        {
            _layerBuffer.Sort(ComparePlacedItems);
        }

        for (int i = 0; i < _layerBuffer.Count; i++)
        {
            PlacedItem item = _layerBuffer[i];
            DecorSlot? slot = DecorSlots.FindSlot(activeRoom, item.SlotId);
            if (slot is null || slot.Layer != layer)
            {
                continue;
            }

            PlaceholderDecorRenderer.DrawPlacedDecor(_canvas, _fillPaint, item, slot);
        }
    }
}
