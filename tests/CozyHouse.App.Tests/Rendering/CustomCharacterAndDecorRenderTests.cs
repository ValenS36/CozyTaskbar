using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using CozyHouse.App.Rendering;
using CozyHouse.Core.Characters;
using CozyHouse.Core.Decor;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;
using SkiaSharp;
using Xunit;

namespace CozyHouse.App.Tests.Rendering;

public class CustomCharacterAndDecorRenderTests : IDisposable
{
    private readonly string _tempRoot;

    public CustomCharacterAndDecorRenderTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"CozyHouse_M4T3_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
    }

    private sealed class FixedRandom : IRandomSource
    {
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public float NextFloat() => 0.5f;
    }

    [Fact]
    public void RenderFrame_All12DecorItems_PreserveMarginsAndModifySlotBoundsInAllFourRooms()
    {
        string dbPath = Path.Combine(_tempRoot, "decor_test.db");
        var db = new HouseDatabase(dbPath);
        db.Initialize();
        var decorRepo = new DecorRepository(db);
        decorRepo.SeedDefaultCatalog();
        IReadOnlyList<ShopItem> catalog = decorRepo.ListCatalog();

        Assert.Equal(12, catalog.Count);

        var testedItems = new HashSet<string>(StringComparer.Ordinal);
        using var renderer = new HouseSceneRenderer();

        foreach (RoomId room in Enum.GetValues<RoomId>())
        {
            RoomId otherRoom = room == RoomId.Kitchen ? RoomId.Living : RoomId.Kitchen;
            var engine = new HouseStateEngine(
                new FixedClock(),
                new FixedRandom(),
                room,
                new CharacterState("starter", otherRoom, CharacterFsmState.Idle, 170f, new FixedClock().Now));

            SKBitmap baseline = renderer.RenderFrame(engine);
            byte[] baselinePixels = baseline.Bytes;

            IReadOnlyList<DecorSlot> roomSlots = DecorSlots.GetSlotsForRoom(room);

            foreach (ShopItem item in catalog)
            {
                if (!DecorRoomScope.RoomScopeMatches(item.RoomScope, room))
                {
                    continue;
                }

                DecorSlot? slot = roomSlots.FirstOrDefault(s => s.Layer == item.Layer);
                Assert.NotNull(slot);

                testedItems.Add(item.SpriteKey);

                var placed = new PlacedItem(
                    Id: 1,
                    RoomId: room,
                    ItemId: item.ItemId,
                    SlotId: slot.SlotId,
                    Layer: slot.Layer,
                    PosX: slot.Bounds.X + (slot.Bounds.Width / 2f),
                    PosY: slot.Bounds.Y + slot.Bounds.Height,
                    ZIndex: slot.ZIndex);

                SKBitmap rendered = renderer.RenderFrame(engine, null, [placed]);

                // Transparent click-through margins must remain alpha == 0.
                AssertMarginsTransparent(rendered, $"{room}/{item.SpriteKey}@{slot.SlotId}");
                // Floor reference pixel must stay fully opaque.
                Assert.Equal(255, rendered.GetPixel(170, 95).Alpha);

                // Every modified pixel must lie strictly inside slot.Bounds, and at least one pixel must change.
                byte[] currentPixels = rendered.Bytes;
                int changedInsideSlot = 0;
                int changedOutsideSlot = 0;
                int stride = rendered.RowBytes;

                for (int y = 0; y < HouseSceneRenderer.Height; y++)
                {
                    int rowOffset = y * stride;
                    for (int x = 0; x < HouseSceneRenderer.Width; x++)
                    {
                        int idx = rowOffset + (x * 4);
                        bool differs =
                            currentPixels[idx] != baselinePixels[idx] ||
                            currentPixels[idx + 1] != baselinePixels[idx + 1] ||
                            currentPixels[idx + 2] != baselinePixels[idx + 2] ||
                            currentPixels[idx + 3] != baselinePixels[idx + 3];

                        if (!differs)
                        {
                            continue;
                        }

                        if (slot.Bounds.Contains(x, y))
                        {
                            changedInsideSlot++;
                        }
                        else
                        {
                            changedOutsideSlot++;
                        }
                    }
                }

                Assert.True(
                    changedInsideSlot > 0,
                    $"Expected '{item.SpriteKey}' in {room} slot '{slot.SlotId}' ({slot.Bounds}) to modify pixels inside slot bounds.");
                Assert.Equal(0, changedOutsideSlot);
            }
        }

        string[] canonicalKeys =
        [
            "wall_painting_cafe", "wall_garland_lights", "wall_herb_rack", "wall_moon_banner",
            "floor_woven_rug", "floor_monstera_pot", "floor_cushion", "floor_garden_lantern",
            "table_ceramic_mug", "table_candle_jar", "table_mini_succulent", "table_tea_set"
        ];
        foreach (string key in canonicalKeys)
        {
            Assert.Contains(key, testedItems);
        }
    }

    [Fact]
    public void RenderFrame_DrawsAllDecorItemsUsingOnlyMasterPaletteColors()
    {
        var paletteSet = new HashSet<SKColor>(MasterPalette.AllColors);
        string[] canonicalKeys =
        [
            "wall_painting_cafe", "wall_garland_lights", "wall_herb_rack", "wall_moon_banner",
            "floor_woven_rug", "floor_monstera_pot", "floor_cushion", "floor_garden_lantern",
            "table_ceramic_mug", "table_candle_jar", "table_mini_succulent", "table_tea_set"
        ];

        using var bitmap = new SKBitmap(64, 48, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };

        foreach (string key in canonicalKeys)
        {
            canvas.Clear(SKColors.Transparent);
            DecorLayer layer = key.StartsWith("wall_", StringComparison.Ordinal)
                ? DecorLayer.Wall
                : key.StartsWith("floor_", StringComparison.Ordinal)
                    ? DecorLayer.Floor
                    : DecorLayer.Tabletop;
            VirtualRect bounds = layer switch
            {
                DecorLayer.Wall => new VirtualRect(4, 4, 34, 14),
                DecorLayer.Floor => new VirtualRect(4, 4, 28, 20),
                _ => new VirtualRect(4, 4, 19, 16)
            };

            var slot = new DecorSlot("test_slot", "Test", RoomId.Living, layer, bounds, 10);
            var item = new PlacedItem(1, RoomId.Living, key, slot.SlotId, layer, bounds.X, bounds.Y, slot.ZIndex);

            PlaceholderDecorRenderer.DrawPlacedDecor(canvas, paint, item, slot);
            canvas.Flush();

            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    SKColor color = bitmap.GetPixel(x, y);
                    if (color.Alpha == 0)
                    {
                        continue;
                    }

                    Assert.True(bounds.Contains(x, y), $"Item '{key}' leaked pixel ({x}, {y}) outside {bounds}.");
                    Assert.True(
                        paletteSet.Contains(color),
                        $"Item '{key}' drew non-MasterPalette color {color} at ({x}, {y}).");
                }
            }
        }
    }

    [Fact]
    public void ActiveCharacterSpriteSet_SingleIdleFileFallback_AllocatesSingleUniqueBitmapAndDrawsAndDisposesSafely()
    {
        string packDir = CreatePackDirectory(
            packId: "solo-fallback",
            frameWidth: 32,
            frameHeight: 32,
            facingDefault: "right",
            nearestNeighbor: true,
            writeIdleSheet: path => WriteSolidSpritePng(path, 32, 32, new SKColor(0x20, 0xA0, 0xE0, 0xFF)));

        (bool ok, LoadedCharacterPackInfo? pack, string? validateError) = CharacterPackValidator.ValidatePackDirectory(packDir);
        Assert.True(ok, validateError);
        Assert.NotNull(pack);

        using ActiveCharacterSpriteSet? spriteSet = ActiveCharacterSpriteSet.Load(pack, out string? loadError);
        Assert.NotNull(spriteSet);
        Assert.Null(loadError);
        Assert.Equal(1, spriteSet.UniqueBitmapCount);
        Assert.Equal("solo-fallback", spriteSet.Manifest.Id);

        var presentEngine = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            RoomId.Living,
            new CharacterState("solo-fallback", RoomId.Living, CharacterFsmState.Idle, 170f, new FixedClock().Now));
        var emptyEngine = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            RoomId.Living,
            new CharacterState("solo-fallback", RoomId.Kitchen, CharacterFsmState.Idle, 170f, new FixedClock().Now));

        using var renderer = new HouseSceneRenderer();
        SKBitmap withoutChar = renderer.RenderFrame(emptyEngine);
        byte[] withoutCharBytes = withoutChar.Bytes;

        SKBitmap withCustom = renderer.RenderFrame(presentEngine, null, null, spriteSet, 0.0);
        AssertMarginsTransparent(withCustom, "custom-single-idle");
        Assert.Equal(255, withCustom.GetPixel(170, 95).Alpha);

        // Verify the custom cyan color actually rendered near character position (170, 74).
        SKColor sample = withCustom.GetPixel(170, 74);
        Assert.Equal(0x20, sample.Red);
        Assert.Equal(0xA0, sample.Green);
        Assert.Equal(0xE0, sample.Blue);
        Assert.NotEqual(withoutCharBytes, withCustom.Bytes);

        // Fallback states (Walk, Study, TendGarden) must also render cleanly from the shared bitmap.
        SKBitmap walkFrame = renderer.RenderFrame(
            new HouseStateEngine(
                new FixedClock(),
                new FixedRandom(),
                RoomId.Living,
                new CharacterState("solo-fallback", RoomId.Living, CharacterFsmState.Study, 170f, new FixedClock().Now)),
            null,
            null,
            spriteSet,
            1.25);
        SKColor studySample = walkFrame.GetPixel(170, 74);
        Assert.Equal(0x20, studySample.Red);
        Assert.Equal(0xA0, studySample.Green);
        Assert.Equal(0xE0, studySample.Blue);

        // Dispose must be idempotent and subsequent DrawFrame must throw.
        spriteSet.Dispose();
        spriteSet.Dispose();

        using var dummyBitmap = new SKBitmap(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var dummyCanvas = new SKCanvas(dummyBitmap);
        using var dummyPaint = new SKPaint { IsAntialias = false };
        Assert.Throws<ObjectDisposedException>(() =>
            spriteSet.DrawFrame(dummyCanvas, dummyPaint, 32f, 50, CharacterFsmState.Idle, presentEngine.CurrentPose, 0));
    }

    [Fact]
    public void ActiveCharacterSpriteSet_SupportsMultiFrameAnimationAndHorizontalFlip()
    {
        string packDir = CreatePackDirectory(
            packId: "flip-anim",
            frameWidth: 32,
            frameHeight: 32,
            facingDefault: "right",
            nearestNeighbor: true,
            frames: 2,
            fps: 2f,
            writeIdleSheet: path =>
            {
                using var bmp = new SKBitmap(64, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var canvas = new SKCanvas(bmp);
                canvas.Clear(SKColors.Transparent);

                // Frame 0: red bar on the LEFT half only (x = 2..10).
                using var redPaint = new SKPaint { Color = new SKColor(0xE0, 0x20, 0x20, 0xFF), IsAntialias = false };
                canvas.DrawRect(SKRect.Create(2, 8, 8, 16), redPaint);

                // Frame 1: blue bar on the LEFT half only (x = 34..42).
                using var bluePaint = new SKPaint { Color = new SKColor(0x20, 0x40, 0xE0, 0xFF), IsAntialias = false };
                canvas.DrawRect(SKRect.Create(34, 8, 8, 16), bluePaint);

                canvas.Flush();
                SavePng(bmp, path);
            });

        (bool ok, LoadedCharacterPackInfo? pack, string? validateError) = CharacterPackValidator.ValidatePackDirectory(packDir);
        Assert.True(ok, validateError);
        Assert.NotNull(pack);

        using ActiveCharacterSpriteSet? spriteSet = ActiveCharacterSpriteSet.Load(pack, out string? loadError);
        Assert.NotNull(spriteSet);
        Assert.Null(loadError);

        using var target = new SKBitmap(100, 100, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(target);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };

        var poseRight = new ProceduralPose(0f, 0f, 1f, 1f, FacingRight: true, Array.Empty<ParticleSnapshot>());
        var poseLeft = new ProceduralPose(0f, 0f, 1f, 1f, FacingRight: false, Array.Empty<ParticleSnapshot>());

        // Frame 0 facing right -> red appears on left side of center (x = 40), transparent on right (x = 60).
        canvas.Clear(SKColors.Transparent);
        spriteSet.DrawFrame(canvas, paint, 50f, 90, CharacterFsmState.Idle, poseRight, 0.0);
        canvas.Flush();
        Assert.Equal(0xE0, target.GetPixel(40, 76).Red);
        Assert.Equal(0, target.GetPixel(60, 76).Alpha);

        // Frame 0 facing left -> flipped horizontally so red appears on right side (x = 60).
        canvas.Clear(SKColors.Transparent);
        spriteSet.DrawFrame(canvas, paint, 50f, 90, CharacterFsmState.Idle, poseLeft, 0.0);
        canvas.Flush();
        Assert.Equal(0, target.GetPixel(40, 76).Alpha);
        Assert.Equal(0xE0, target.GetPixel(60, 76).Red);

        // Frame 1 at t = 0.5s (fps = 2) -> blue bar appears on left side when facing right.
        canvas.Clear(SKColors.Transparent);
        spriteSet.DrawFrame(canvas, paint, 50f, 90, CharacterFsmState.Idle, poseRight, 0.5);
        canvas.Flush();
        Assert.Equal(0xE0, target.GetPixel(40, 76).Blue);
    }

    [Fact]
    public void ActiveCharacterSpriteSet_ScalesOversizedSpriteDownToChibiRoomScale()
    {
        string packDir = CreatePackDirectory(
            packId: "oversized-128",
            frameWidth: 128,
            frameHeight: 128,
            facingDefault: "right",
            nearestNeighbor: false,
            writeIdleSheet: path => WriteSolidSpritePng(path, 128, 128, new SKColor(0x90, 0x50, 0xD0, 0xFF)));

        (bool ok, LoadedCharacterPackInfo? pack, string? validateError) = CharacterPackValidator.ValidatePackDirectory(packDir);
        Assert.True(ok, validateError);
        Assert.NotNull(pack);

        using ActiveCharacterSpriteSet? spriteSet = ActiveCharacterSpriteSet.Load(pack, out string? loadError);
        Assert.NotNull(spriteSet);
        Assert.Null(loadError);

        using var target = new SKBitmap(340, 110, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(target);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };
        var pose = new ProceduralPose(0f, 0f, 1f, 1f, FacingRight: true, Array.Empty<ParticleSnapshot>());

        canvas.Clear(SKColors.Transparent);
        spriteSet.DrawFrame(canvas, paint, 170f, HouseStateEngine.FloorY, CharacterFsmState.Idle, pose, 0.0);
        canvas.Flush();

        // Drawn height should be ~48 px above FloorY=103 (anchor_y=0.96 -> top ~57, so y < 52 must be transparent).
        for (int y = 0; y < 52; y++)
        {
            Assert.Equal(0, target.GetPixel(170, y).Alpha);
        }

        // Core body area around y = 80 must be opaque purple.
        Assert.Equal(255, target.GetPixel(170, 80).Alpha);
        AssertMarginsTransparent(target, "oversized-128");
    }

    [Fact]
    public void RenderFrame_KitchenEat_SwapsToPulledBackDiningChairAndRestoresOnOtherStates()
    {
        var clock = new FixedClock();
        // Put character outside dining chair x=179..202 (using Living/other room trick? No, need Kitchen+Eat in viewed room,
        // so compare pixels inside the tucked-vs-pulled chair backrest region x=179..183, y=66..72 where character is not).
        var eatEngine = new HouseStateEngine(
            clock,
            new FixedRandom(),
            RoomId.Kitchen,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Eat, 280f, clock.Now));
        var idleEngine = new HouseStateEngine(
            clock,
            new FixedRandom(),
            RoomId.Kitchen,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 280f, clock.Now));

        using var renderer = new HouseSceneRenderer();
        byte[] idleBytes = renderer.RenderFrame(idleEngine).Bytes;
        byte[] eatBytes = renderer.RenderFrame(eatEngine).Bytes;
        byte[] restoredBytes = renderer.RenderFrame(idleEngine).Bytes;

        // Pulled-back chair backrest appears at x=179..183, y=68..84 during Kitchen+Eat.
        int diffPixels = 0;
        int stride = HouseSceneRenderer.Width * 4;
        for (int y = 68; y < 85; y++)
        {
            for (int x = 179; x < 184; x++)
            {
                int idx = (y * stride) + (x * 4);
                if (eatBytes[idx] != idleBytes[idx] ||
                    eatBytes[idx + 1] != idleBytes[idx + 1] ||
                    eatBytes[idx + 2] != idleBytes[idx + 2])
                {
                    diffPixels++;
                }
            }
        }

        Assert.True(diffPixels > 10, $"Expected pulled-back dining chair pixels in x=179..183, y=68..84 during Kitchen+Eat, got {diffPixels}.");
        Assert.Equal(idleBytes, restoredBytes);
    }

    [Fact]
    public void ActiveCharacterSpriteSet_RejectsOversizedPngHeaderWithoutCrashing()
    {
        string validIdlePath = Path.Combine(_tempRoot, "valid_idle.png");
        WriteSolidSpritePng(validIdlePath, 32, 32, new SKColor(0x50, 0x90, 0x40, 0xFF));

        string hugeWalkPath = Path.Combine(_tempRoot, "huge_walk.png");
        WriteFakePngHeaderOnly(hugeWalkPath, 5000, 128);

        var idleDef = new CharacterAnimationDef("valid_idle.png", 1, 6f, true);
        var walkDef = new CharacterAnimationDef("huge_walk.png", 1, 6f, true);
        var manifest = new CharacterPackManifest(
            SchemaVersion: 1,
            Id: "too-big",
            DisplayName: "Too Big",
            ArtStyle: "pixel_art",
            NearestNeighbor: true,
            RigMode: "sprite_sheet",
            FrameWidth: 32,
            FrameHeight: 32,
            AnchorY: 0.96f,
            FacingDefaultRight: true,
            Persona: new CharacterPersonaDef(string.Empty, string.Empty),
            ProceduralMotion: new CharacterProceduralMotionDef(true, 0.02f, 3f, 0.08f),
            Animations: new Dictionary<string, CharacterAnimationDef>
            {
                ["idle"] = idleDef,
                ["walk"] = walkDef
            });

        var pack = new LoadedCharacterPackInfo(
            _tempRoot,
            manifest,
            new Dictionary<string, string>
            {
                ["idle"] = validIdlePath,
                ["walk"] = hugeWalkPath
            },
            Array.Empty<string>());

        ActiveCharacterSpriteSet? spriteSet = ActiveCharacterSpriteSet.Load(pack, out string? errorMessage);
        Assert.Null(spriteSet);
        Assert.False(string.IsNullOrWhiteSpace(errorMessage));
    }

    [Fact]
    public void ActiveCharacterSpriteSet_DeduplicatesFilePathsCaseInsensitively()
    {
        string idlePath = Path.Combine(_tempRoot, "idle.png");
        WriteSolidSpritePng(idlePath, 32, 32, new SKColor(0x40, 0xC0, 0x80, 0xFF));
        string upperIdlePath = Path.Combine(_tempRoot, "IDLE.PNG");

        var idleDef = new CharacterAnimationDef("idle.png", 1, 6f, true);
        var manifest = new CharacterPackManifest(
            SchemaVersion: 1,
            Id: "dedup-case",
            DisplayName: "Dedup Case",
            ArtStyle: "pixel_art",
            NearestNeighbor: true,
            RigMode: "sprite_sheet",
            FrameWidth: 32,
            FrameHeight: 32,
            AnchorY: 0.96f,
            FacingDefaultRight: true,
            Persona: new CharacterPersonaDef(string.Empty, string.Empty),
            ProceduralMotion: new CharacterProceduralMotionDef(true, 0.02f, 3f, 0.08f),
            Animations: new Dictionary<string, CharacterAnimationDef>
            {
                ["idle"] = idleDef,
                ["walk"] = idleDef
            });

        var pack = new LoadedCharacterPackInfo(
            _tempRoot,
            manifest,
            new Dictionary<string, string>
            {
                ["idle"] = idlePath,
                ["walk"] = upperIdlePath
            },
            Array.Empty<string>());

        using ActiveCharacterSpriteSet? spriteSet = ActiveCharacterSpriteSet.Load(pack, out string? errorMessage);
        Assert.NotNull(spriteSet);
        Assert.Null(errorMessage);
        Assert.Equal(1, spriteSet.UniqueBitmapCount);
    }

    [Fact]
    public void RenderFrame_CharacterDrawsAboveFloorDecorAtSamePosition()
    {
        var charEngine = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            RoomId.Kitchen,
            new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Idle, 142f, new FixedClock().Now));

        DecorSlot slot = DecorSlots.FindSlot(RoomId.Kitchen, "kitchen_floor_mid")!;
        var rug = new PlacedItem(1, RoomId.Kitchen, "floor_woven_rug", slot.SlotId, DecorLayer.Floor, 142f, 90f, slot.ZIndex);

        using var renderer = new HouseSceneRenderer();
        SKBitmap charOnly = renderer.RenderFrame(charEngine);
        SKColor charDressPixel = charOnly.GetPixel(142, 85);
        SKColor charShoePixel = charOnly.GetPixel(140, 87);

        var noCharEngine = new HouseStateEngine(
            new FixedClock(),
            new FixedRandom(),
            RoomId.Kitchen,
            new CharacterState("starter", RoomId.Living, CharacterFsmState.Idle, 142f, new FixedClock().Now));
        SKBitmap rugOnly = renderer.RenderFrame(noCharEngine, null, [rug]);
        SKColor rugAtDress = rugOnly.GetPixel(142, 85);
        SKColor rugAtShoe = rugOnly.GetPixel(140, 87);

        SKBitmap withRugAndChar = renderer.RenderFrame(charEngine, null, [rug]);

        // At overlapping floor pixels, character must render on top of the rug.
        Assert.NotEqual(rugAtDress, charDressPixel);
        Assert.Equal(charDressPixel, withRugAndChar.GetPixel(142, 85));
        Assert.NotEqual(rugAtShoe, charShoePixel);
        Assert.Equal(charShoePixel, withRugAndChar.GetPixel(140, 87));
        AssertMarginsTransparent(withRugAndChar, "kitchen-rug-char");
    }

    [Fact]
    public void ActiveCharacterSpriteSet_LargeAnimTimeDoesNotOverflowFrameIndex()
    {
        string packDir = CreatePackDirectory(
            packId: "huge-time",
            frameWidth: 32,
            frameHeight: 32,
            facingDefault: "right",
            nearestNeighbor: true,
            frames: 2,
            fps: 6f,
            writeIdleSheet: path => WriteSolidSpritePng(path, 64, 32, new SKColor(0x30, 0x90, 0xD0, 0xFF)));

        (bool ok, LoadedCharacterPackInfo? pack, string? validateError) = CharacterPackValidator.ValidatePackDirectory(packDir);
        Assert.True(ok, validateError);
        Assert.NotNull(pack);

        using ActiveCharacterSpriteSet? spriteSet = ActiveCharacterSpriteSet.Load(pack, out string? loadError);
        Assert.NotNull(spriteSet);
        Assert.Null(loadError);

        using var target = new SKBitmap(100, 100, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(target);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };
        var pose = new ProceduralPose(0f, 0f, 1f, 1f, FacingRight: true, Array.Empty<ParticleSnapshot>());

        canvas.Clear(SKColors.Transparent);
        spriteSet.DrawFrame(canvas, paint, 50f, 90, CharacterFsmState.Idle, pose, 1e12);
        canvas.Flush();
        Assert.Equal(255, target.GetPixel(50, 74).Alpha);

        canvas.Clear(SKColors.Transparent);
        spriteSet.DrawFrame(canvas, paint, 50f, 90, CharacterFsmState.Idle, pose, double.NaN);
        canvas.Flush();
        Assert.Equal(255, target.GetPixel(50, 74).Alpha);
    }

    private string CreatePackDirectory(
        string packId,
        int frameWidth,
        int frameHeight,
        string facingDefault,
        bool nearestNeighbor,
        Action<string> writeIdleSheet,
        int frames = 1,
        float fps = 6f)
    {
        string dir = Path.Combine(_tempRoot, packId);
        Directory.CreateDirectory(dir);
        writeIdleSheet(Path.Combine(dir, "idle.png"));

        var manifest = new
        {
            schema_version = 1,
            id = packId,
            display_name = packId,
            art_style = nearestNeighbor ? "pixel_art" : "chibi_hd",
            nearest_neighbor = nearestNeighbor,
            rig_mode = "sprite_sheet",
            frame_width = frameWidth,
            frame_height = frameHeight,
            anchor_y = 0.96,
            facing_default = facingDefault,
            animations = new
            {
                idle = new { file = "idle.png", frames, fps, loop = true }
            }
        };

        File.WriteAllText(Path.Combine(dir, "character.json"), JsonSerializer.Serialize(manifest));
        return dir;
    }

    private static void WriteSolidSpritePng(string path, int width, int height, SKColor color)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(color);
        canvas.Flush();
        SavePng(bmp, path);
    }

    private static void SavePng(SKBitmap bitmap, string path)
    {
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static void WriteFakePngHeaderOnly(string path, int width, int height)
    {
        byte[] header = new byte[24];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8, 4), 13);
        header[12] = (byte)'I';
        header[13] = (byte)'H';
        header[14] = (byte)'D';
        header[15] = (byte)'R';
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20, 4), (uint)height);
        File.WriteAllBytes(path, header);
    }

    private static void AssertMarginsTransparent(SKBitmap frame, string context)
    {
        for (int y = 0; y < HouseStateEngine.RoofTopY; y++)
        {
            for (int x = 0; x < HouseSceneRenderer.Width; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"[{context}] Expected alpha 0 at top margin ({x}, {y}), got {alpha}.");
            }
        }

        for (int y = 0; y < HouseSceneRenderer.Height; y++)
        {
            for (int x = 0; x < HouseStateEngine.RoomLeftX; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"[{context}] Expected alpha 0 at left margin ({x}, {y}), got {alpha}.");
            }

            for (int x = HouseStateEngine.RoomRightX; x < HouseSceneRenderer.Width; x++)
            {
                byte alpha = frame.GetPixel(x, y).Alpha;
                Assert.True(alpha == 0, $"[{context}] Expected alpha 0 at right margin ({x}, {y}), got {alpha}.");
            }
        }
    }
}
