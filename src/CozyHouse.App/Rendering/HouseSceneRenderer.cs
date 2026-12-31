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
        int? ambientHour = null,
        string? guestVisitorName = null)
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

            if (!string.IsNullOrWhiteSpace(guestVisitorName))
            {
                bool residentOnRight = engine.IsCharacterInViewedRoom && engine.CharacterPosX >= Width / 2f;
                float guestX = residentOnRight ? 76f : 264f;
                DrawGuestVisitor(guestX, HouseStateEngine.FloorY, facingRight: residentOnRight, guestVisitorName.Trim());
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
                float cx = lampRect.MidX;
                float cy = lampRect.MidY;
                float rx = lampRect.Width * 0.5f;
                float ry = lampRect.Height * 0.5f;

                _canvas.Save();
                _canvas.ClipRect(interiorRect);
                bool prevAa = _fillPaint.IsAntialias;
                _fillPaint.IsAntialias = true;
                try
                {
                    _fillPaint.Color = new SKColor(232, 164, 68, 8);
                    _canvas.DrawOval(cx, cy, rx * 1.45f, ry * 1.45f, _fillPaint);
                    _fillPaint.Color = new SKColor(248, 210, 122, 12);
                    _canvas.DrawOval(cx, cy, rx * 1.08f, ry * 1.08f, _fillPaint);
                    _fillPaint.Color = new SKColor(248, 220, 146, 16);
                    _canvas.DrawOval(cx, cy, rx * 0.72f, ry * 0.72f, _fillPaint);
                    _fillPaint.Color = new SKColor(255, 243, 196, 18);
                    _canvas.DrawOval(cx, cy, rx * 0.36f, ry * 0.36f, _fillPaint);
                }
                finally
                {
                    _fillPaint.IsAntialias = prevAa;
                    _canvas.Restore();
                }
            }
        }
    }

    private void DrawGuestVisitor(float posX, int floorY, bool facingRight, string rawName)
    {
        int anchorX = (int)MathF.Round(posX);
        float facing = facingRight ? 1f : -1f;

        SKColor prevColor = _fillPaint.Color;
        bool prevAa = _fillPaint.IsAntialias;
        _fillPaint.IsAntialias = false;

        try
        {
            // Ground contact shadow.
            FillPixelRect(anchorX - 6, floorY - 1, 12, 2, MasterPalette.Outline.WithAlpha(105));

            _canvas.Save();
            _canvas.Translate(anchorX, floorY);
            _canvas.Scale(facing, 1f);

            // Shoes & legs.
            FillPixelRect(-4, -3, 3, 3, MasterPalette.Outline);
            FillPixelRect(-3, -2, 1, 1, MasterPalette.WoodEspresso);
            FillPixelRect(1, -3, 3, 3, MasterPalette.Outline);
            FillPixelRect(2, -2, 1, 1, MasterPalette.WoodEspresso);

            // Cozy sage-blue visitor coat & cream scarf.
            FillPixelRect(-6, -11, 12, 8, MasterPalette.Outline);
            FillPixelRect(-5, -10, 10, 6, MasterPalette.WindowSkyDeep);
            FillPixelRect(-3, -8, 6, 4, MasterPalette.FabricSage);
            FillPixelRect(-4, -10, 8, 2, MasterPalette.FabricCream);
            FillPixelRect(-1, -10, 3, 3, MasterPalette.FabricCoral);

            // Tiny waving hand.
            FillPixelRect(-7, -9, 2, 5, MasterPalette.Outline);
            FillPixelRect(-6, -8, 1, 2, MasterPalette.WindowSkyDeep);
            FillPixelRect(-6, -6, 1, 1, MasterPalette.SkinBase);
            FillPixelRect(5, -13, 3, 5, MasterPalette.Outline);
            FillPixelRect(6, -12, 1, 2, MasterPalette.SkinBase);
            FillPixelRect(6, -10, 1, 1, MasterPalette.WindowSkyDeep);

            // Chibi head with warm chestnut hair & tiny beret/bow.
            FillPixelRect(-6, -21, 12, 10, MasterPalette.Outline);
            FillPixelRect(-5, -22, 10, 2, MasterPalette.Outline);
            FillPixelRect(-5, -21, 10, 9, MasterPalette.WoodMid);
            FillPixelRect(-4, -20, 4, 1, MasterPalette.WoodHighlight);
            FillPixelRect(-4, -17, 8, 5, MasterPalette.SkinBase);
            FillPixelRect(-4, -17, 1, 2, MasterPalette.WoodMid);
            FillPixelRect(3, -17, 1, 2, MasterPalette.WoodMid);
            // Happy eyes & rosy cheeks.
            FillPixelRect(-3, -15, 2, 1, MasterPalette.Outline);
            FillPixelRect(1, -15, 2, 1, MasterPalette.Outline);
            FillPixelRect(-4, -14, 1, 1, MasterPalette.FabricCoral);
            FillPixelRect(3, -14, 1, 1, MasterPalette.FabricCoral);
            // Cozy brass star hair pin.
            FillPixelRect(2, -21, 2, 2, MasterPalette.BrassGold);

            _canvas.Restore();

            // Dark-walnut name pill right above the guest chibi.
            string displayName = TruncateGuestName(rawName);
            if (displayName.Length == 0)
            {
                return;
            }

            const int paddingX = 8;
            const int pillHeight = 13;
            const int maxPillWidth = 96;
            const int hamburgerAvoidBottomY = 36;
            const int hamburgerAvoidMaxRightX = 300;

            float measured = _bubbleFont.MeasureText(displayName, _fillPaint);
            int pillWidth = Math.Clamp((int)MathF.Ceiling(measured) + paddingX, 24, maxPillWidth);
            int top = Math.Clamp(floorY - 22 - pillHeight - 4, HouseStateEngine.RoofTopY + 2, floorY - 36);
            int minLeft = HouseStateEngine.RoomLeftX + 2;
            int maxRight = top < hamburgerAvoidBottomY
                ? Math.Min(HouseStateEngine.RoomRightX - 2, hamburgerAvoidMaxRightX)
                : HouseStateEngine.RoomRightX - 2;
            int left = Math.Clamp(anchorX - (pillWidth / 2), minLeft, Math.Max(minLeft, maxRight - pillWidth));

            // Pill shadow, brass border, dark-walnut body.
            FillPixelRect(left + 1, top + 1, pillWidth, pillHeight, MasterPalette.Outline.WithAlpha(90));
            FillPixelRect(left, top, pillWidth, pillHeight, MasterPalette.BrassGold);
            FillPixelRect(left + 1, top + 1, pillWidth - 2, pillHeight - 2, new SKColor(0x2B, 0x1B, 0x17));

            _canvas.Save();
            _canvas.ClipRect(SKRect.Create(left + 2, top + 1, pillWidth - 4, pillHeight - 2));
            _fillPaint.Color = MasterPalette.WallHighlight;
            _canvas.DrawText(displayName, left + (pillWidth / 2f), top + 9.5f, SKTextAlign.Center, _bubbleFont, _fillPaint);
            _canvas.Restore();
        }
        finally
        {
            _fillPaint.Color = prevColor;
            _fillPaint.IsAntialias = prevAa;
        }
    }

    private void FillPixelRect(int x, int y, int width, int height, SKColor color)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        _fillPaint.Color = color;
        _canvas.DrawRect(SKRect.Create(x, y, width, height), _fillPaint);
    }

    private static string TruncateGuestName(string rawName)
    {
        const int maxChars = 14;
        string trimmed = rawName.Trim();
        if (trimmed.Length <= maxChars)
        {
            return trimmed;
        }

        int cut = maxChars - 1;
        if (cut > 0 && char.IsHighSurrogate(trimmed[cut - 1]))
        {
            cut--;
        }

        return string.Concat(trimmed.AsSpan(0, cut), "…");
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

            DecorSpriteRenderer.DrawPlacedDecor(_canvas, _fillPaint, item, slot);
        }
    }
}
