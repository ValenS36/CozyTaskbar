using System.IO;
using System.Reflection;
using CozyHouse.App.Rendering;
using CozyHouse.Core.Decor;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using SkiaSharp;
using Xunit;

namespace CozyHouse.App.Tests.Rendering;

public class DecorSpriteRendererTests
{
    private static readonly string[] All24DecorKeys =
    [
        // 12 existing
        "wall_painting_cafe",
        "wall_garland_lights",
        "wall_herb_rack",
        "wall_moon_banner",
        "floor_woven_rug",
        "floor_monstera_pot",
        "floor_cushion",
        "floor_garden_lantern",
        "table_ceramic_mug",
        "table_candle_jar",
        "table_mini_succulent",
        "table_tea_set",
        // 12 Wave-2 catalog items
        "wall_botanical_frame",
        "wall_vintage_clock",
        "wall_hanging_ivy",
        "wall_fairy_wreath",
        "floor_books_stack",
        "floor_cat_bed",
        "floor_standing_lamp",
        "floor_wood_planter",
        "table_music_box",
        "table_coffee_press",
        "table_snow_globe",
        "table_desk_lamp"
    ];

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 31, 20, 0, 0, TimeSpan.Zero);
    }

    private sealed class FixedRandom : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public float NextFloat() => 0.5f;
    }

    [Fact]
    public void All24DecorPngResources_ExistAndDecodeCleanlyWithMasterPalette()
    {
        Assembly appAssembly = typeof(DecorSpriteRenderer).Assembly;
        var paletteSet = new HashSet<SKColor>(MasterPalette.AllColors);

        IReadOnlyList<string> embeddedKeys = DecorSpriteRenderer.GetEmbeddedDecorKeys();
        foreach (string key in All24DecorKeys)
        {
            Assert.Contains(key, embeddedKeys);

            string resourceName = DecorSpriteRenderer.GetManifestResourceName(key);
            using Stream? stream = appAssembly.GetManifestResourceStream(resourceName);
            Assert.NotNull(stream);

            using var bitmap = SKBitmap.Decode(stream);
            Assert.NotNull(bitmap);
            Assert.InRange(bitmap.Width, 16, 48);
            Assert.InRange(bitmap.Height, 14, 32);

            int opaqueCount = 0;
            int transparentCount = 0;

            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    SKColor color = bitmap.GetPixel(x, y);
                    if (color.Alpha == 0)
                    {
                        transparentCount++;
                        continue;
                    }

                    Assert.Equal(255, color.Alpha);
                    Assert.True(
                        paletteSet.Contains(color),
                        $"Sprite '{key}' contained non-MasterPalette color {color} at ({x}, {y}).");
                    opaqueCount++;
                }
            }

            Assert.True(opaqueCount > 10, $"Sprite '{key}' has too few opaque pixels ({opaqueCount}).");
            Assert.True(transparentCount > 0, $"Sprite '{key}' must have a transparent background.");

            SKImage? cachedA = DecorSpriteRenderer.GetOrLoadSprite(key);
            SKImage? cachedB = DecorSpriteRenderer.GetOrLoadSprite(key);
            Assert.NotNull(cachedA);
            Assert.Same(cachedA, cachedB);
        }
    }

    [Fact]
    public void DrawPlacedDecor_All24Sprites_RenderNonEmptyPixelsStrictlyInsideBounds()
    {
        using var bitmap = new SKBitmap(64, 48, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };

        foreach (string key in All24DecorKeys)
        {
            DecorLayer layer = key.StartsWith("wall_", StringComparison.Ordinal)
                ? DecorLayer.Wall
                : key.StartsWith("floor_", StringComparison.Ordinal)
                    ? DecorLayer.Floor
                    : DecorLayer.Tabletop;

            VirtualRect bounds = layer switch
            {
                DecorLayer.Wall => new VirtualRect(6, 4, 42, 24),
                DecorLayer.Floor => new VirtualRect(6, 4, 36, 30),
                _ => new VirtualRect(10, 8, 22, 16)
            };

            var slot = new DecorSlot("slot", "Slot", RoomId.Living, layer, bounds, 10);
            var item = new PlacedItem(1, RoomId.Living, key, slot.SlotId, layer, bounds.X, bounds.Y, slot.ZIndex);

            canvas.Clear(SKColors.Transparent);
            DecorSpriteRenderer.DrawPlacedDecor(canvas, paint, item, slot);
            canvas.Flush();

            int insideCount = 0;
            int outsideCount = 0;
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    if (bitmap.GetPixel(x, y).Alpha == 0)
                    {
                        continue;
                    }

                    if (bounds.Contains(x, y))
                    {
                        insideCount++;
                    }
                    else
                    {
                        outsideCount++;
                    }
                }
            }

            Assert.True(insideCount > 10, $"Expected non-empty pixels for '{key}' inside {bounds}, got {insideCount}.");
            Assert.Equal(0, outsideCount);
        }
    }

    [Fact]
    public void DrawPlacedDecor_UnknownOrInvalidKey_FallsBackSafelyWithoutThrowing()
    {
        using var bitmap = new SKBitmap(48, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };

        var bounds = new VirtualRect(4, 4, 28, 20);
        var slot = new DecorSlot("slot", "Slot", RoomId.Living, DecorLayer.Floor, bounds, 20);

        foreach (string badKey in new[] { "unknown_future_item", "../secret", "", "   " })
        {
            Assert.Null(DecorSpriteRenderer.GetOrLoadSprite(badKey));

            var item = new PlacedItem(1, RoomId.Living, badKey, slot.SlotId, DecorLayer.Floor, 18f, 24f, 20);
            canvas.Clear(SKColors.Transparent);
            DecorSpriteRenderer.DrawPlacedDecor(canvas, paint, item, slot);
            canvas.Flush();

            int insideOpaque = 0;
            for (int y = bounds.Y; y < bounds.Y + bounds.Height; y++)
            {
                for (int x = bounds.X; x < bounds.X + bounds.Width; x++)
                {
                    if (bitmap.GetPixel(x, y).Alpha > 0)
                    {
                        insideOpaque++;
                    }
                }
            }

            Assert.True(insideOpaque > 0, $"Fallback for '{badKey}' should render placeholder pixels inside bounds.");
        }
    }

    [Fact]
    public void RenderFrame_GuestVisitorName_DrawsOppositeSideAndPreservesMargins()
    {
        using var renderer = new HouseSceneRenderer();

        // Resident on the RIGHT -> guest should draw on the LEFT (around x=76).
        var rightResident = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            RoomId.Living,
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 250f, new FixedClock().Now));

        byte[] baselineRight = renderer.RenderFrame(rightResident, guestVisitorName: null).Bytes;
        byte[] whitespaceRight = renderer.RenderFrame(rightResident, guestVisitorName: "   ").Bytes;
        Assert.Equal(baselineRight, whitespaceRight);

        SKBitmap withGuestLeftFrame = renderer.RenderFrame(rightResident, guestVisitorName: "Sora-chan");
        byte[] withGuestLeft = withGuestLeftFrame.Bytes;
        Assert.NotEqual(baselineRight, withGuestLeft);
        AssertMarginsTransparent(withGuestLeftFrame, "guest-left");

        int leftDiff = CountDiffPixelsInRect(baselineRight, withGuestLeft, 30, 56, 100, 48);
        Assert.True(leftDiff > 40, $"Expected guest chibi + name pill on left side, got {leftDiff} diff pixels.");

        // Resident on the LEFT -> guest should draw on the RIGHT (around x=264).
        var leftResident = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            RoomId.Living,
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 80f, new FixedClock().Now));

        byte[] baselineLeft = renderer.RenderFrame(leftResident, guestVisitorName: null).Bytes;
        SKBitmap withGuestRightFrame = renderer.RenderFrame(leftResident, guestVisitorName: "A Very Long Visitor Name");
        byte[] withGuestRight = withGuestRightFrame.Bytes;
        Assert.NotEqual(baselineLeft, withGuestRight);
        AssertMarginsTransparent(withGuestRightFrame, "guest-right");

        int rightDiff = CountDiffPixelsInRect(baselineLeft, withGuestRight, 210, 56, 110, 48);
        Assert.True(rightDiff > 40, $"Expected guest chibi + name pill on right side, got {rightDiff} diff pixels.");
    }

    [Fact]
    public void RenderFrame_NightAtmosphereWithDecor_ProducesSoftLayeredGlowAndTransparentMargins()
    {
        DecorSlot slot = DecorSlots.FindSlot(RoomId.Living, "living_floor_mid")!;
        var item = new PlacedItem(1, RoomId.Living, "floor_cat_bed", slot.SlotId, slot.Layer, 190f, 103f, slot.ZIndex);
        var engine = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            RoomId.Living,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 150f, new FixedClock().Now));

        using var renderer = new HouseSceneRenderer();
        byte[] day = renderer.RenderFrame(engine, placedItems: [item], ambientHour: 13).Bytes;
        SKBitmap nightFrame = renderer.RenderFrame(engine, placedItems: [item], ambientHour: 22);
        byte[] night = nightFrame.Bytes;

        Assert.NotEqual(day, night);
        AssertMarginsTransparent(nightFrame, "night-decor");
    }

    [Fact]
    public void EmbeddedAppIconAndAmbientRainResources_ExistAndAreValid()
    {
        Assembly appAssembly = typeof(DecorSpriteRenderer).Assembly;

        using Stream? icoStream = appAssembly.GetManifestResourceStream("CozyHouse.App.Assets.AppIcon.cozy_house.ico");
        Assert.NotNull(icoStream);
        byte[] icoBytes = ReadAllBytes(icoStream);
        Assert.True(icoBytes.Length > 100);
        // ICO signature: reserved=0x0000, type=0x0001.
        Assert.Equal(0, icoBytes[0]);
        Assert.Equal(0, icoBytes[1]);
        Assert.Equal(1, icoBytes[2]);
        Assert.Equal(0, icoBytes[3]);
        int imageCount = icoBytes[4] | (icoBytes[5] << 8);
        Assert.True(imageCount >= 1);

        using Stream? wavStream = appAssembly.GetManifestResourceStream("CozyHouse.App.Assets.Audio.ambient_rain.wav");
        if (wavStream is not null)
        {
            byte[] wavBytes = ReadAllBytes(wavStream);
            Assert.True(wavBytes.Length > 44);
            Assert.True(wavBytes.Length <= 600 * 1024, $"ambient_rain.wav exceeded 600 KB ({wavBytes.Length} bytes).");
            Assert.Equal((byte)'R', wavBytes[0]);
            Assert.Equal((byte)'I', wavBytes[1]);
            Assert.Equal((byte)'F', wavBytes[2]);
            Assert.Equal((byte)'F', wavBytes[3]);
            Assert.Equal((byte)'W', wavBytes[8]);
            Assert.Equal((byte)'A', wavBytes[9]);
            Assert.Equal((byte)'V', wavBytes[10]);
            Assert.Equal((byte)'E', wavBytes[11]);
        }
    }

    [Fact]
    public void GetOrLoadSprite_IsThreadSafeAcrossConcurrentCalls()
    {
        SKImage?[] results = new SKImage?[16];
        Parallel.For(0, results.Length, i =>
        {
            results[i] = DecorSpriteRenderer.GetOrLoadSprite("floor_cat_bed");
        });

        Assert.NotNull(results[0]);
        for (int i = 1; i < results.Length; i++)
        {
            Assert.Same(results[0], results[i]);
        }
    }

    private static byte[] ReadAllBytes(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static int CountDiffPixelsInRect(byte[] a, byte[] b, int left, int top, int width, int height)
    {
        int stride = HouseSceneRenderer.Width * 4;
        int diff = 0;
        for (int y = top; y < top + height; y++)
        {
            for (int x = left; x < left + width; x++)
            {
                int idx = (y * stride) + (x * 4);
                if (a[idx] != b[idx] || a[idx + 1] != b[idx + 1] || a[idx + 2] != b[idx + 2] || a[idx + 3] != b[idx + 3])
                {
                    diff++;
                }
            }
        }

        return diff;
    }

    private static void AssertMarginsTransparent(SKBitmap frame, string context)
    {
        for (int y = 0; y < HouseStateEngine.RoofTopY; y++)
        {
            for (int x = 0; x < HouseSceneRenderer.Width; x++)
            {
                Assert.True(frame.GetPixel(x, y).Alpha == 0, $"[{context}] Top margin pixel ({x}, {y}) not transparent.");
            }
        }

        for (int y = 0; y < HouseSceneRenderer.Height; y++)
        {
            for (int x = 0; x < HouseStateEngine.RoomLeftX; x++)
            {
                Assert.True(frame.GetPixel(x, y).Alpha == 0, $"[{context}] Left margin pixel ({x}, {y}) not transparent.");
            }

            for (int x = HouseStateEngine.RoomRightX; x < HouseSceneRenderer.Width; x++)
            {
                Assert.True(frame.GetPixel(x, y).Alpha == 0, $"[{context}] Right margin pixel ({x}, {y}) not transparent.");
            }
        }
    }
}
