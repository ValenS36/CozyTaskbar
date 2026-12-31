using CozyHouse.App.Rendering;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using SkiaSharp;
using Xunit;

namespace CozyHouse.App.Tests.Rendering;

public class HouseSceneRendererTests
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
    }

    private sealed class FixedRandom : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public float NextFloat() => 0.5f;
    }

    [Fact]
    public void MasterPalette_Contains36WarmColorsAndExactOutline()
    {
        Assert.Equal(36, MasterPalette.AllColors.Count);
        Assert.Equal(new SKColor(0x1E, 0x13, 0x10), MasterPalette.Outline);
        Assert.Equal(36, MasterPalette.AllColors.Distinct().Count());
    }

    [Fact]
    public void RenderFrame_Produces340x110BufferWithTransparentTopMarginAndSolidFloor()
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Bedroom);
        using var renderer = new HouseSceneRenderer();
        SKBitmap frame = renderer.RenderFrame(engine);

        Assert.Equal(340, frame.Width);
        Assert.Equal(110, frame.Height);
        Assert.Equal(SKColorType.Bgra8888, frame.ColorType);
        Assert.Equal(SKAlphaType.Premul, frame.AlphaType);
        Assert.Equal(0, frame.GetPixel(4, 2).Alpha);
        Assert.Equal(255, frame.GetPixel(170, 95).Alpha);
    }

    [Theory]
    [InlineData(RoomId.Kitchen)]
    [InlineData(RoomId.Living)]
    [InlineData(RoomId.Bedroom)]
    [InlineData(RoomId.Garden)]
    public void RenderFrame_AllFourRoomsUseMasterOutlineColor(RoomId room)
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), room);
        using var renderer = new HouseSceneRenderer();
        SKBitmap frame = renderer.RenderFrame(engine);

        bool hasOutline = false;
        for (int y = 12; y < 105 && !hasOutline; y++)
        {
            for (int x = 10; x < 330 && !hasOutline; x++)
            {
                if (frame.GetPixel(x, y) == MasterPalette.Outline)
                {
                    hasOutline = true;
                }
            }
        }

        Assert.True(hasOutline);
    }

    [Fact]
    public void RenderFrame_NightAtmosphereTintsInteriorWhileKeepingMarginsTransparent()
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Garden);
        using var renderer = new HouseSceneRenderer();

        byte[] dayPixels = renderer.RenderFrame(engine, ambientHour: 13).Bytes;
        byte[] nightPixels = renderer.RenderFrame(engine, ambientHour: 22).Bytes;

        Assert.NotEqual(dayPixels, nightPixels);

        SKBitmap nightFrame = renderer.RenderFrame(engine, ambientHour: 22);
        for (int y = 0; y < HouseStateEngine.RoofTopY; y++)
        {
            for (int x = 0; x < HouseSceneRenderer.Width; x++)
            {
                Assert.Equal(0, nightFrame.GetPixel(x, y).Alpha);
            }
        }

        for (int y = 0; y < HouseSceneRenderer.Height; y++)
        {
            for (int x = 0; x < HouseStateEngine.RoomLeftX; x++)
            {
                Assert.Equal(0, nightFrame.GetPixel(x, y).Alpha);
            }

            for (int x = HouseStateEngine.RoomRightX; x < HouseSceneRenderer.Width; x++)
            {
                Assert.Equal(0, nightFrame.GetPixel(x, y).Alpha);
            }
        }
    }

    [Theory]
    [InlineData(CharacterFsmState.Talk)]
    [InlineData(CharacterFsmState.Study)]
    [InlineData(CharacterFsmState.TendGarden)]
    public void RenderFrame_Elevated72pxParticles_NeverBleedIntoTransparentMargins(CharacterFsmState state)
    {
        var engine = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            state == CharacterFsmState.TendGarden ? RoomId.Garden : RoomId.Bedroom,
            new CharacterState("starter", state == CharacterFsmState.TendGarden ? RoomId.Garden : RoomId.Bedroom, state, 165f, new FixedClock().Now));

        for (int i = 0; i < 12; i++)
        {
            engine.Tick(0.1f);
        }

        using var renderer = new HouseSceneRenderer();
        SKBitmap frame = renderer.RenderFrame(engine);

        for (int y = 0; y < HouseStateEngine.RoofTopY; y++)
        {
            for (int x = 0; x < HouseSceneRenderer.Width; x++)
            {
                Assert.Equal(0, frame.GetPixel(x, y).Alpha);
            }
        }
    }

    [Theory]
    [InlineData(RoomId.Kitchen)]
    [InlineData(RoomId.Living)]
    [InlineData(RoomId.Bedroom)]
    [InlineData(RoomId.Garden)]
    public void RenderFrame_TopAndSideMarginsRemainTransparentWithoutBubbleOrParticles(RoomId room)
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), room);
        using var renderer = new HouseSceneRenderer();
        SKBitmap frame = renderer.RenderFrame(engine);

        for (int y = 0; y < HouseStateEngine.RoofTopY; y++)
        {
            for (int x = 0; x < HouseSceneRenderer.Width; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"Expected alpha 0 at top margin ({x}, {y}) in {room}, got {alpha}.");
            }
        }

        for (int y = 0; y < HouseSceneRenderer.Height; y++)
        {
            for (int x = 0; x < HouseStateEngine.RoomLeftX; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"Expected alpha 0 at left margin ({x}, {y}) in {room}, got {alpha}.");
            }

            for (int x = HouseStateEngine.RoomRightX; x < HouseSceneRenderer.Width; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"Expected alpha 0 at right margin ({x}, {y}) in {room}, got {alpha}.");
            }
        }
    }

    [Fact]
    public void RenderFrame_ReusesSingleBitmapInstanceAcrossFrames()
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Kitchen);
        using var renderer = new HouseSceneRenderer();

        SKBitmap first = renderer.RenderFrame(engine);
        engine.SwitchViewedRoom(RoomId.Garden);
        SKBitmap second = renderer.RenderFrame(engine);

        Assert.Same(first, second);
    }

    [Theory]
    [InlineData(RoomId.Kitchen)]
    [InlineData(RoomId.Living)]
    [InlineData(RoomId.Bedroom)]
    [InlineData(RoomId.Garden)]
    public void RenderFrame_DrawsEveryFurnitureHotspotInsideItsBounds(RoomId room)
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), room);
        // Move character view away so hotspot pixels reflect the furniture itself.
        RoomId otherRoom = room == RoomId.Kitchen ? RoomId.Living : RoomId.Kitchen;
        var detachedEngine = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            room,
            new CharacterState("starter", otherRoom, CharacterFsmState.Idle, 170f, new FixedClock().Now));

        using var renderer = new HouseSceneRenderer();
        SKBitmap frame = renderer.RenderFrame(detachedEngine);

        foreach (FurnitureHotspot hotspot in engine.GetRoom(room).Hotspots)
        {
            var distinctColors = new HashSet<SKColor>();
            int opaquePixels = 0;
            for (int y = hotspot.Bounds.Y; y < hotspot.Bounds.Y + hotspot.Bounds.Height; y++)
            {
                for (int x = hotspot.Bounds.X; x < hotspot.Bounds.X + hotspot.Bounds.Width; x++)
                {
                    SKColor px = frame.GetPixel(x, y);
                    if (px.Alpha == 255)
                    {
                        opaquePixels++;
                        distinctColors.Add(px);
                    }
                }
            }

            Assert.True(opaquePixels > 0, $"Hotspot '{hotspot.Id}' in {room} has no opaque pixels inside {hotspot.Bounds}.");
            Assert.True(distinctColors.Count >= 2, $"Hotspot '{hotspot.Id}' in {room} appears blank/uniform inside {hotspot.Bounds}.");
        }
    }

    [Fact]
    public void RenderFrame_SpeechBubbleDrawsVisiblePixelsAndStaysClampedAtEdges()
    {
        var leftEdge = new CharacterState("starter", RoomId.Bedroom, CharacterFsmState.Idle, 24f, new FixedClock().Now);
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Bedroom, leftEdge);
        using var renderer = new HouseSceneRenderer();

        SKBitmap baseline = renderer.RenderFrame(engine);
        int baselineHash = ComputePixelChecksum(baseline);

        SKBitmap withBubble = renderer.RenderFrame(engine, "Halo! Selamat datang di rumah.");
        int bubbleHash = ComputePixelChecksum(withBubble);

        Assert.NotEqual(baselineHash, bubbleHash);

        // Outer transparent side click-through margins must stay clean even for a clamped bubble.
        for (int y = 0; y < HouseSceneRenderer.Height; y++)
        {
            for (int x = 0; x < HouseStateEngine.RoomLeftX; x++)
            {
                byte alpha = withBubble.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"Expected alpha 0 at left margin ({x}, {y}), got {alpha}.");
            }

            for (int x = HouseStateEngine.RoomRightX; x < HouseSceneRenderer.Width; x++)
            {
                byte alpha = withBubble.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"Expected alpha 0 at right margin ({x}, {y}), got {alpha}.");
            }
        }
    }

    [Fact]
    public void RenderFrame_SpeechBubbleAtRightEdgeStaysInsideRoomBounds()
    {
        var rightEdge = new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 316f, new FixedClock().Now);
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Kitchen, rightEdge);
        using var renderer = new HouseSceneRenderer();

        SKBitmap frame = renderer.RenderFrame(engine, "Pesan yang cukup panjang di sisi kanan.");

        for (int y = 0; y < HouseSceneRenderer.Height; y++)
        {
            for (int x = HouseStateEngine.RoomRightX; x < HouseSceneRenderer.Width; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"Expected alpha 0 at right margin ({x}, {y}), got {alpha}.");
            }
        }
    }

    [Fact]
    public void RenderFrame_WideSpeechBubbleAtRightEdgeIsTruncatedAndClipped()
    {
        var rightEdge = new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, HouseStateEngine.FloorRightX, new FixedClock().Now);
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Kitchen, rightEdge);
        using var renderer = new HouseSceneRenderer();

        SKBitmap frame = renderer.RenderFrame(engine, new string('W', 34));

        for (int y = 0; y < HouseStateEngine.RoofTopY; y++)
        {
            for (int x = 0; x < HouseSceneRenderer.Width; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"Expected alpha 0 at top margin ({x}, {y}), got {alpha}.");
            }
        }

        for (int y = 0; y < HouseSceneRenderer.Height; y++)
        {
            for (int x = HouseStateEngine.RoomRightX; x < HouseSceneRenderer.Width; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"Expected alpha 0 at right margin ({x}, {y}), got {alpha}.");
            }
        }
    }

    [Theory]
    [InlineData(CharacterFsmState.Cook, RoomId.Kitchen)]
    [InlineData(CharacterFsmState.Sleep, RoomId.Bedroom)]
    [InlineData(CharacterFsmState.Talk, RoomId.Living)]
    [InlineData(CharacterFsmState.Study, RoomId.Bedroom)]
    public void RenderFrame_EmitsVisibleActivityParticlesAndProps(CharacterFsmState state, RoomId room)
    {
        var initial = new CharacterState("starter", room, state, 170f, new FixedClock().Now);
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), room, initial);
        using var renderer = new HouseSceneRenderer();

        SKBitmap before = renderer.RenderFrame(engine);
        int beforeHash = ComputePixelChecksum(before);

        for (int i = 0; i < 6; i++)
        {
            engine.Tick(0.1f);
        }

        Assert.NotEmpty(engine.CurrentPose.Particles);
        SKBitmap after = renderer.RenderFrame(engine);
        int afterHash = ComputePixelChecksum(after);

        Assert.NotEqual(beforeHash, afterHash);
    }

    [Fact]
    public void RenderFrame_RendersCharacterOnlyWhenInViewedRoom()
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Living);
        using var renderer = new HouseSceneRenderer();

        // Character starts in Bedroom, so switching to Living hides the resident.
        SKBitmap withoutResident = renderer.RenderFrame(engine);
        int emptyCenterHash = ComputeRegionChecksum(withoutResident, 158, 60, 24, 30);

        engine.SwitchViewedRoom(RoomId.Bedroom);
        // Move character away from the study desk center or compare same room via two engines.
        var presentEngine = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            RoomId.Living,
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 170f, new FixedClock().Now));
        SKBitmap withResident = renderer.RenderFrame(presentEngine);
        int residentCenterHash = ComputeRegionChecksum(withResident, 158, 60, 24, 30);

        Assert.NotEqual(emptyCenterHash, residentCenterHash);
    }

    [Fact]
    public void RenderFrame_RightSideSpeechBubble_StaysClearOfTopRightHamburgerArea()
    {
        var rightEdge = new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, HouseStateEngine.FloorRightX, new FixedClock().Now);
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Kitchen, rightEdge);
        using var renderer = new HouseSceneRenderer();

        byte[] baseline = renderer.RenderFrame(engine).Bytes;
        byte[] withBubble = renderer.RenderFrame(engine, "Pesan panjang di pojok kanan atas!").Bytes;

        Assert.NotEqual(baseline, withBubble);

        using var baselineBitmap = new SKBitmap(HouseSceneRenderer.Width, HouseSceneRenderer.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bubbleBitmap = new SKBitmap(HouseSceneRenderer.Width, HouseSceneRenderer.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        System.Runtime.InteropServices.Marshal.Copy(baseline, 0, baselineBitmap.GetPixels(), baseline.Length);
        System.Runtime.InteropServices.Marshal.Copy(withBubble, 0, bubbleBitmap.GetPixels(), withBubble.Length);

        // Top-right hamburger zone (x >= 302, y < 36) must be completely untouched by the bubble.
        for (int y = 0; y < 36; y++)
        {
            for (int x = 302; x < HouseSceneRenderer.Width; x++)
            {
                Assert.Equal(baselineBitmap.GetPixel(x, y), bubbleBitmap.GetPixel(x, y));
            }
        }

        // Confirm the bubble actually rendered visibly just to the left of x = 300.
        bool hasBubblePixelInLeftZone = false;
        for (int y = 12; y < 36 && !hasBubblePixelInLeftZone; y++)
        {
            for (int x = 200; x <= 300 && !hasBubblePixelInLeftZone; x++)
            {
                if (baselineBitmap.GetPixel(x, y) != bubbleBitmap.GetPixel(x, y))
                {
                    hasBubblePixelInLeftZone = true;
                }
            }
        }

        Assert.True(hasBubblePixelInLeftZone);
    }

    [Fact]
    public void DrawSpeechBubble_DirectCallAtTopRight_LeavesHamburgerCornerTransparent()
    {
        using var bitmap = new SKBitmap(HouseSceneRenderer.Width, HouseSceneRenderer.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
        using var font = new SKFont(typeface, 9f);

        canvas.Clear(SKColors.Transparent);
        PlaceholderPixelAssets.DrawSpeechBubble(canvas, paint, font, anchorX: 330f, anchorY: 30, "Halo dari kanan atas!");
        canvas.Flush();

        for (int y = 0; y < 36; y++)
        {
            for (int x = 302; x < HouseSceneRenderer.Width; x++)
            {
                Assert.True(bitmap.GetPixel(x, y).Alpha == 0, $"Expected transparent pixel at ({x}, {y}) inside hamburger corner.");
            }
        }

        bool hasOpaqueBubblePixel = false;
        for (int y = 0; y < 36 && !hasOpaqueBubblePixel; y++)
        {
            for (int x = 100; x <= 300 && !hasOpaqueBubblePixel; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha > 0)
                {
                    hasOpaqueBubblePixel = true;
                }
            }
        }

        Assert.True(hasOpaqueBubblePixel);
    }

    [Fact]
    public void DrawTimeOfDayAtmosphere_MatchesHudClockFormatterPhaseAtBoundaries()
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Bedroom);
        using var renderer = new HouseSceneRenderer();

        byte[] hour4 = renderer.RenderFrame(engine, ambientHour: 4).Bytes;
        byte[] hour5 = renderer.RenderFrame(engine, ambientHour: 5).Bytes;
        byte[] hour10 = renderer.RenderFrame(engine, ambientHour: 10).Bytes;
        byte[] hour11 = renderer.RenderFrame(engine, ambientHour: 11).Bytes;
        byte[] hour14 = renderer.RenderFrame(engine, ambientHour: 14).Bytes;
        byte[] hour15 = renderer.RenderFrame(engine, ambientHour: 15).Bytes;
        byte[] hour17 = renderer.RenderFrame(engine, ambientHour: 17).Bytes;
        byte[] hour18 = renderer.RenderFrame(engine, ambientHour: 18).Bytes;
        byte[] hour23 = renderer.RenderFrame(engine, ambientHour: 23).Bytes;

        Assert.Equal(HudTimeOfDayPhase.Night, HudClockFormatter.GetPhase(4));
        Assert.Equal(HudTimeOfDayPhase.Morning, HudClockFormatter.GetPhase(5));
        Assert.Equal(HudTimeOfDayPhase.Day, HudClockFormatter.GetPhase(11));
        Assert.Equal(HudTimeOfDayPhase.Evening, HudClockFormatter.GetPhase(15));
        Assert.Equal(HudTimeOfDayPhase.Night, HudClockFormatter.GetPhase(18));

        // Intra-phase frames must match identically.
        Assert.Equal(hour5, hour10);
        Assert.Equal(hour11, hour14);
        Assert.Equal(hour15, hour17);
        Assert.Equal(hour18, hour23);
        Assert.Equal(hour4, hour18);

        // Every phase boundary must transition visibly.
        Assert.NotEqual(hour4, hour5);
        Assert.NotEqual(hour10, hour11);
        Assert.NotEqual(hour14, hour15);
        Assert.NotEqual(hour17, hour18);
    }

    [Fact]
    public void TruncateSpeechBubbleText_NormalizesWhitespaceAndIsIdempotent()
    {
        string longText = "  Halo   dunia,   ini pesan   yang sangat panjang sekali ya!  ";
        string once = PlaceholderPixelAssets.TruncateSpeechBubbleText(longText);
        string twice = PlaceholderPixelAssets.TruncateSpeechBubbleText(once);

        Assert.Equal(once, twice);
        Assert.True(once.Length <= PlaceholderPixelAssets.MaxSpeechBubbleChars);
        Assert.EndsWith("…", once);
        Assert.DoesNotContain("  ", once);
    }

    [Fact]
    public void RenderFrame_ThrowsAfterDispose()
    {
        var engine = new HouseStateEngine(new FixedClock(), new FixedRandom(), RoomId.Bedroom);
        var renderer = new HouseSceneRenderer();
        renderer.Dispose();
        renderer.Dispose(); // Dispose must be idempotent.

        Assert.Throws<ObjectDisposedException>(() => renderer.RenderFrame(engine));
    }

    private static int ComputePixelChecksum(SKBitmap bitmap) =>
        ComputeRegionChecksum(bitmap, 0, 0, bitmap.Width, bitmap.Height);

    private static int ComputeRegionChecksum(SKBitmap bitmap, int left, int top, int width, int height)
    {
        unchecked
        {
            int hash = 17;
            for (int y = top; y < top + height; y++)
            {
                for (int x = left; x < left + width; x++)
                {
                    hash = hash * 31 + (int)(uint)bitmap.GetPixel(x, y);
                }
            }

            return hash;
        }
    }
}
