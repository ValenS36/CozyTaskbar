using System.Buffers.Binary;
using System.Diagnostics;
using CozyHouse.Core.Characters;
using CozyHouse.Core.Domain;
using Xunit;

namespace CozyHouse.Core.Tests.Characters;

public sealed class CharacterPackValidatorTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"cozyhouse_chars_{Guid.NewGuid():N}");

    public CharacterPackValidatorTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void ValidatePackDirectory_ValidMinimalPack_UsesIdleFallbackForOptionalAnimations()
    {
        string packDir = CreatePackDir("minimal-hero");
        WritePngHeaderFile(Path.Combine(packDir, "idle.png"), 256, 64);
        File.WriteAllText(Path.Combine(packDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "minimal-hero",
              "display_name": "Pahlawan Minimal",
              "art_style": "pixel_art",
              "nearest_neighbor": true,
              "rig_mode": "sprite_sheet",
              "frame_width": 64,
              "frame_height": 64,
              "anchor_y": 0.96,
              "facing_default": "right",
              "persona": {
                "system_prompt": "Tenang dan ramah.",
                "greeting": "Halo, siap belajar?"
              },
              "procedural_motion": {
                "breathing_enabled": true,
                "breathing_amplitude": 0.02,
                "walk_tilt_degrees": 3.0,
                "squash_stretch_strength": 0.08
              },
              "animations": {
                "idle": { "file": "idle.png", "frames": 4, "fps": 6, "loop": true }
              }
            }
            """);

        var result = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Null(result.ErrorMessage);
        Assert.NotNull(result.Pack);

        LoadedCharacterPackInfo pack = result.Pack!;
        Assert.Equal(Path.GetFullPath(packDir), pack.DirectoryPath);
        Assert.Equal(1, pack.Manifest.SchemaVersion);
        Assert.Equal("minimal-hero", pack.Manifest.Id);
        Assert.Equal("Pahlawan Minimal", pack.Manifest.DisplayName);
        Assert.Equal("pixel_art", pack.Manifest.ArtStyle);
        Assert.True(pack.Manifest.NearestNeighbor);
        Assert.Equal("sprite_sheet", pack.Manifest.RigMode);
        Assert.Equal(64, pack.Manifest.FrameWidth);
        Assert.Equal(64, pack.Manifest.FrameHeight);
        Assert.Equal(0.96f, pack.Manifest.AnchorY);
        Assert.True(pack.Manifest.FacingDefaultRight);
        Assert.Equal("Tenang dan ramah.", pack.Manifest.Persona.SystemPrompt);
        Assert.Equal("Halo, siap belajar?", pack.Manifest.Persona.Greeting);
        Assert.True(pack.Manifest.ProceduralMotion.BreathingEnabled);
        Assert.Equal(0.02f, pack.Manifest.ProceduralMotion.BreathingAmplitude);
        Assert.Equal(3.0f, pack.Manifest.ProceduralMotion.WalkTiltDegrees);
        Assert.Equal(0.08f, pack.Manifest.ProceduralMotion.SquashStretchStrength);

        string expectedIdlePath = Path.GetFullPath(Path.Combine(packDir, "idle.png"));
        string[] expectedKeys = ["idle", "walk", "cook", "eat", "study", "sleep", "talk"];
        foreach (string key in expectedKeys)
        {
            Assert.True(pack.ResolvedAnimationFiles.ContainsKey(key), $"Missing key {key}");
            Assert.Equal(expectedIdlePath, pack.ResolvedAnimationFiles[key]);
            Assert.Equal(4, pack.Manifest.Animations[key].Frames);
            Assert.Equal(6f, pack.Manifest.Animations[key].Fps);
            Assert.True(pack.Manifest.Animations[key].Loop);
        }

        Assert.Equal(6, pack.Warnings.Count);
        foreach (string optionalKey in new[] { "walk", "cook", "eat", "study", "sleep", "talk" })
        {
            Assert.Contains(pack.Warnings, w => w.Contains(optionalKey, StringComparison.OrdinalIgnoreCase)
                && w.Contains("idle.png", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void ValidatePackDirectory_PartialValidPack_KeepsValidOptionalAnimationsAndDefaultsAnchor()
    {
        string packDir = CreatePackDir("raiden-mei");
        WritePngHeaderFile(Path.Combine(packDir, "idle.png"), 128, 64);
        WritePngHeaderFile(Path.Combine(packDir, "walk.png"), 384, 64);
        WritePngHeaderFile(Path.Combine(packDir, "study.png"), 192, 64);
        File.WriteAllText(Path.Combine(packDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "raiden-mei",
              "display_name": "Mei",
              "frame_width": 64,
              "frame_height": 64,
              "facing_default": "left",
              "animations": {
                "idle": { "file": "idle.png", "frames": 2, "fps": 5, "loop": true },
                "walk": { "file": "walk.png", "frames": 6, "fps": 10, "loop": true },
                "study": { "file": "study.png", "frames": 3, "fps": 6, "loop": true },
                "cook": { "file": "", "frames": 4, "fps": 8, "loop": true }
              }
            }
            """);

        var result = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        LoadedCharacterPackInfo pack = result.Pack!;
        Assert.False(pack.Manifest.FacingDefaultRight);
        Assert.Equal(0.96f, pack.Manifest.AnchorY);
        Assert.Equal(Path.GetFullPath(Path.Combine(packDir, "idle.png")), pack.ResolvedAnimationFiles["idle"]);
        Assert.Equal(Path.GetFullPath(Path.Combine(packDir, "walk.png")), pack.ResolvedAnimationFiles["walk"]);
        Assert.Equal(Path.GetFullPath(Path.Combine(packDir, "study.png")), pack.ResolvedAnimationFiles["study"]);
        Assert.Equal(Path.GetFullPath(Path.Combine(packDir, "idle.png")), pack.ResolvedAnimationFiles["cook"]);
        Assert.Equal(6, pack.Manifest.Animations["walk"].Frames);
        Assert.Equal(3, pack.Manifest.Animations["study"].Frames);
        Assert.Equal(2, pack.Manifest.Animations["cook"].Frames);
        Assert.Equal(4, pack.Warnings.Count);
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("Raiden_Mei!")]
    [InlineData("starter")]
    [InlineData("")]
    [InlineData("UpperCase")]
    [InlineData("valid-id\n")]
    public void ValidatePackDirectory_InvalidOrReservedId_IsRejectedWithIndonesianError(string id)
    {
        string packDir = CreatePackDir($"bad-id-{Guid.NewGuid():N}");
        WritePngHeaderFile(Path.Combine(packDir, "idle.png"), 64, 64);
        File.WriteAllText(Path.Combine(packDir, "character.json"), $$"""
            {
              "schema_version": 1,
              "id": {{System.Text.Json.JsonSerializer.Serialize(id)}},
              "display_name": "Bad",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);

        var result = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Pack);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData(16, 64)]
    [InlineData(31, 64)]
    [InlineData(64, 16)]
    [InlineData(1024, 64)]
    [InlineData(64, 513)]
    public void ValidatePackDirectory_InvalidFrameDimensions_IsRejected(int width, int height)
    {
        string packDir = CreatePackDir($"bad-dim-{width}x{height}");
        WritePngHeaderFile(Path.Combine(packDir, "idle.png"), 512, 512);
        File.WriteAllText(Path.Combine(packDir, "character.json"), $$"""
            {
              "schema_version": 1,
              "id": "dim-test",
              "display_name": "Dim Test",
              "frame_width": {{width}},
              "frame_height": {{height}},
              "animations": {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);

        var result = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Pack);
        Assert.Contains("32", result.ErrorMessage);
        Assert.Contains("512", result.ErrorMessage);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-0.2")]
    [InlineData("1.51")]
    [InlineData("1e40")]
    public void ValidatePackDirectory_InvalidAnchorY_IsRejected(string rawAnchorY)
    {
        string packDir = CreatePackDir($"bad-anchor-{Guid.NewGuid():N}");
        WritePngHeaderFile(Path.Combine(packDir, "idle.png"), 64, 64);
        File.WriteAllText(Path.Combine(packDir, "character.json"), $$"""
            {
              "schema_version": 1,
              "id": "anchor-test",
              "display_name": "Anchor Test",
              "frame_width": 64,
              "frame_height": 64,
              "anchor_y": {{rawAnchorY}},
              "animations": {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);

        var result = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Pack);
        Assert.Contains("anchor_y", result.ErrorMessage);
    }

    [Theory]
    [InlineData("idle", "../outside.png")]
    [InlineData("walk", "../outside.png")]
    [InlineData("walk", "..\\outside.png")]
    [InlineData("walk", "sub/../../outside.png")]
    [InlineData("walk", "C:\\temp\\outside.png")]
    [InlineData("walk", "/outside.png")]
    [InlineData("walk", "idle.png:stream")]
    [InlineData("custom_extra", "../outside.png")]
    public void ValidatePackDirectory_PathTraversalOrAbsoluteAnimationFile_IsRejected(string animKey, string file)
    {
        string packDir = CreatePackDir($"traversal-{Guid.NewGuid():N}");
        WritePngHeaderFile(Path.Combine(_tempRoot, "outside.png"), 256, 64);
        WritePngHeaderFile(Path.Combine(packDir, "idle.png"), 64, 64);

        string animsJson = animKey == "idle"
            ? $$"""{ "idle": { "file": {{System.Text.Json.JsonSerializer.Serialize(file)}}, "frames": 1, "fps": 6, "loop": true } }"""
            : $$"""
              {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true },
                {{System.Text.Json.JsonSerializer.Serialize(animKey)}}: { "file": {{System.Text.Json.JsonSerializer.Serialize(file)}}, "frames": 1, "fps": 6, "loop": true }
              }
              """;

        File.WriteAllText(Path.Combine(packDir, "character.json"), $$"""
            {
              "schema_version": 1,
              "id": "traversal-test",
              "display_name": "Traversal",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {{animsJson}}
            }
            """);

        var result = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Pack);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ValidatePackDirectory_CorruptedJsonMissingIdleOrIdlePng_IsRejected()
    {
        string corruptDir = CreatePackDir("corrupt-json");
        File.WriteAllText(Path.Combine(corruptDir, "character.json"), "{ broken json");
        var corruptResult = CharacterPackValidator.ValidatePackDirectory(corruptDir);
        Assert.False(corruptResult.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(corruptResult.ErrorMessage));

        string missingManifestDir = CreatePackDir("no-manifest");
        var missingManifestResult = CharacterPackValidator.ValidatePackDirectory(missingManifestDir);
        Assert.False(missingManifestResult.IsSuccess);
        Assert.Contains("character.json", missingManifestResult.ErrorMessage);

        string missingIdleKeyDir = CreatePackDir("no-idle-key");
        File.WriteAllText(Path.Combine(missingIdleKeyDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "no-idle-key",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "walk": { "file": "walk.png", "frames": 2, "fps": 8, "loop": true }
              }
            }
            """);
        var missingIdleKeyResult = CharacterPackValidator.ValidatePackDirectory(missingIdleKeyDir);
        Assert.False(missingIdleKeyResult.IsSuccess);
        Assert.Contains("idle", missingIdleKeyResult.ErrorMessage);

        string missingIdleFileDir = CreatePackDir("no-idle-png");
        File.WriteAllText(Path.Combine(missingIdleFileDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "no-idle-png",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 2, "fps": 6, "loop": true }
              }
            }
            """);
        var missingIdleFileResult = CharacterPackValidator.ValidatePackDirectory(missingIdleFileDir);
        Assert.False(missingIdleFileResult.IsSuccess);
        Assert.Contains("idle.png", missingIdleFileResult.ErrorMessage);

        string badSchemaDir = CreatePackDir("bad-schema");
        WritePngHeaderFile(Path.Combine(badSchemaDir, "idle.png"), 64, 64);
        File.WriteAllText(Path.Combine(badSchemaDir, "character.json"), """
            {
              "schema_version": 2,
              "id": "bad-schema",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);
        var badSchemaResult = CharacterPackValidator.ValidatePackDirectory(badSchemaDir);
        Assert.False(badSchemaResult.IsSuccess);
        Assert.Contains("schema_version", badSchemaResult.ErrorMessage);
    }

    [Fact]
    public void ValidatePackDirectory_IdleTooSmallRejected_AndOptionalTooSmallFallsBackWithWarning()
    {
        string smallIdleDir = CreatePackDir("small-idle");
        WritePngHeaderFile(Path.Combine(smallIdleDir, "idle.png"), 192, 64); // needs 256x64 for 4 frames
        File.WriteAllText(Path.Combine(smallIdleDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "small-idle",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 4, "fps": 6, "loop": true }
              }
            }
            """);

        var smallIdleResult = CharacterPackValidator.ValidatePackDirectory(smallIdleDir);
        Assert.False(smallIdleResult.IsSuccess);
        Assert.Contains("idle", smallIdleResult.ErrorMessage);

        string shortIdleDir = CreatePackDir("short-idle");
        WritePngHeaderFile(Path.Combine(shortIdleDir, "idle.png"), 64, 48); // height < 64
        File.WriteAllText(Path.Combine(shortIdleDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "short-idle",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);
        Assert.False(CharacterPackValidator.ValidatePackDirectory(shortIdleDir).IsSuccess);

        string fallbackDir = CreatePackDir("optional-mismatch");
        WritePngHeaderFile(Path.Combine(fallbackDir, "idle.png"), 128, 64);
        WritePngHeaderFile(Path.Combine(fallbackDir, "walk.png"), 100, 64); // needs 192x64 for 3 frames
        File.WriteAllText(Path.Combine(fallbackDir, "not-a-png.png"), "not really png bytes at all!");
        File.WriteAllText(Path.Combine(fallbackDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "optional-mismatch",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 2, "fps": 6, "loop": true },
                "walk": { "file": "walk.png", "frames": 3, "fps": 10, "loop": true },
                "study": { "file": "not-a-png.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);

        var fallbackResult = CharacterPackValidator.ValidatePackDirectory(fallbackDir);
        Assert.True(fallbackResult.IsSuccess, fallbackResult.ErrorMessage);
        LoadedCharacterPackInfo pack = fallbackResult.Pack!;
        string idlePath = Path.GetFullPath(Path.Combine(fallbackDir, "idle.png"));
        Assert.Equal(idlePath, pack.ResolvedAnimationFiles["walk"]);
        Assert.Equal(idlePath, pack.ResolvedAnimationFiles["study"]);
        Assert.Equal(2, pack.Manifest.Animations["walk"].Frames);
        Assert.Equal(2, pack.Manifest.Animations["study"].Frames);
        Assert.Contains(pack.Warnings, w => w.Contains("walk", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(pack.Warnings, w => w.Contains("study", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TryReadPngDimensions_ValidatesSignatureIhdrAndHandlesMalformedOrMissingFiles()
    {
        string validPath = Path.Combine(_tempRoot, "valid.png");
        WritePngHeaderFile(validPath, 384, 128);
        Assert.True(CharacterPackValidator.TryReadPngDimensions(validPath, out int w, out int h));
        Assert.Equal(384, w);
        Assert.Equal(128, h);

        string truncatedPath = Path.Combine(_tempRoot, "truncated.png");
        File.WriteAllBytes(truncatedPath, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00]);
        Assert.False(CharacterPackValidator.TryReadPngDimensions(truncatedPath, out w, out h));
        Assert.Equal(0, w);
        Assert.Equal(0, h);

        string badChunkPath = Path.Combine(_tempRoot, "badchunk.png");
        byte[] badChunk = BuildPngHeader(64, 64);
        badChunk[12] = (byte)'I';
        badChunk[13] = (byte)'D';
        badChunk[14] = (byte)'A';
        badChunk[15] = (byte)'T';
        File.WriteAllBytes(badChunkPath, badChunk);
        Assert.False(CharacterPackValidator.TryReadPngDimensions(badChunkPath, out _, out _));

        string badLengthPath = Path.Combine(_tempRoot, "badlen.png");
        byte[] badLen = BuildPngHeader(64, 64);
        badLen[11] = 12;
        File.WriteAllBytes(badLengthPath, badLen);
        Assert.False(CharacterPackValidator.TryReadPngDimensions(badLengthPath, out _, out _));

        string zeroDimPath = Path.Combine(_tempRoot, "zerodim.png");
        WritePngHeaderFile(zeroDimPath, 0, 64);
        Assert.False(CharacterPackValidator.TryReadPngDimensions(zeroDimPath, out _, out _));

        Assert.False(CharacterPackValidator.TryReadPngDimensions(Path.Combine(_tempRoot, "missing.png"), out _, out _));
        Assert.False(CharacterPackValidator.TryReadPngDimensions("   ", out _, out _));
    }

    [Fact]
    public void ScanDirectory_CreatesMissingRootAndReturnsValidPacksPlusErrorsSafely()
    {
        string defaultDir = CharacterPackScanner.GetDefaultCharactersDirectory();
        string expectedSuffix = Path.Combine("CozyTaskbarHouse", "data", "characters");
        Assert.EndsWith(expectedSuffix, defaultDir, StringComparison.OrdinalIgnoreCase);

        string newRoot = Path.Combine(_tempRoot, "missing-root");
        Assert.False(Directory.Exists(newRoot));
        CharacterPackScanResult emptyScan = CharacterPackScanner.ScanDirectory(newRoot);
        Assert.True(Directory.Exists(newRoot));
        Assert.Empty(emptyScan.Packs);
        Assert.Empty(emptyScan.Errors);

        string goodDir = Path.Combine(newRoot, "alpha-pack");
        Directory.CreateDirectory(goodDir);
        WritePngHeaderFile(Path.Combine(goodDir, "idle.png"), 64, 64);
        File.WriteAllText(Path.Combine(goodDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "alpha-pack",
              "display_name": "Alpha",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);

        string dupDir = Path.Combine(newRoot, "beta-duplicate-id");
        Directory.CreateDirectory(dupDir);
        WritePngHeaderFile(Path.Combine(dupDir, "idle.png"), 64, 64);
        File.WriteAllText(Path.Combine(dupDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "alpha-pack",
              "display_name": "Duplicate Alpha",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);

        string brokenDir = Path.Combine(newRoot, "gamma-broken");
        Directory.CreateDirectory(brokenDir);
        File.WriteAllText(Path.Combine(brokenDir, "character.json"), "not valid json");

        // Create a junction (reparse point) targeting a valid folder outside root; scanner must skip it.
        string externalDir = Path.Combine(_tempRoot, "external-target");
        Directory.CreateDirectory(externalDir);
        WritePngHeaderFile(Path.Combine(externalDir, "idle.png"), 64, 64);
        File.WriteAllText(Path.Combine(externalDir, "character.json"), """
            {
              "schema_version": 1,
              "id": "linked-pack",
              "display_name": "Linked",
              "frame_width": 64,
              "frame_height": 64,
              "animations": {
                "idle": { "file": "idle.png", "frames": 1, "fps": 6, "loop": true }
              }
            }
            """);
        string junctionPath = Path.Combine(newRoot, "delta-junction");
        bool createdJunction = TryCreateWindowsJunction(junctionPath, externalDir);

        CharacterPackScanResult scan = CharacterPackScanner.ScanDirectory(newRoot);

        Assert.Single(scan.Packs);
        Assert.Equal("alpha-pack", scan.Packs[0].Manifest.Id);
        Assert.Equal(2, scan.Errors.Count);
        Assert.Contains(scan.Errors, e => e.Contains("beta-duplicate-id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(scan.Errors, e => e.Contains("gamma-broken", StringComparison.OrdinalIgnoreCase));
        if (createdJunction)
        {
            Assert.DoesNotContain(scan.Packs, p => p.Manifest.Id == "linked-pack");
        }
    }

    private string CreatePackDir(string name)
    {
        string path = Path.Combine(_tempRoot, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void WritePngHeaderFile(string path, uint width, uint height)
    {
        File.WriteAllBytes(path, BuildPngHeader(width, height));
    }

    private static byte[] BuildPngHeader(uint width, uint height)
    {
        byte[] header = new byte[24];
        header[0] = 0x89;
        header[1] = 0x50;
        header[2] = 0x4E;
        header[3] = 0x47;
        header[4] = 0x0D;
        header[5] = 0x0A;
        header[6] = 0x1A;
        header[7] = 0x0A;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8, 4), 13);
        header[12] = (byte)'I';
        header[13] = (byte)'H';
        header[14] = (byte)'D';
        header[15] = (byte)'R';
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20, 4), height);
        return header;
    }

    private static bool TryCreateWindowsJunction(string linkPath, string targetPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        });
        process?.WaitForExit(5000);
        return process?.ExitCode == 0 && Directory.Exists(linkPath);
    }

    public void Dispose()
    {
        string junctionPath = Path.Combine(_tempRoot, "missing-root", "delta-junction");
        if (Directory.Exists(junctionPath))
        {
            try
            {
                Directory.Delete(junctionPath, recursive: false);
            }
            catch (IOException)
            {
                // Best-effort cleanup of junction before deleting parent.
            }
        }

        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup.
            }
        }
    }
}
