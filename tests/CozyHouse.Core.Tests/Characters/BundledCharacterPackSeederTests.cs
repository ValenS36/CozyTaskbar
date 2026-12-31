using System.Runtime.CompilerServices;
using CozyHouse.Core.Characters;
using Xunit;

namespace CozyHouse.Core.Tests.Characters;

public sealed class BundledCharacterPackSeederTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"cozyhouse_seeder_{Guid.NewGuid():N}");

    public BundledCharacterPackSeederTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void SeedMissingPacks_MissingSourceDirectory_ReturnsZeroWithoutCreatingFiles()
    {
        string missingSource = Path.Combine(_tempRoot, "does-not-exist");
        string targetDir = Path.Combine(_tempRoot, "target");

        int copied = BundledCharacterPackSeeder.SeedMissingPacks(missingSource, targetDir);

        Assert.Equal(0, copied);
        Assert.False(Directory.Exists(targetDir));
    }

    [Fact]
    public void SeedMissingPacks_CopiesPackFilesAndNestedVoices_PreservesExistingTargetFiles()
    {
        string sourceRoot = Path.Combine(_tempRoot, "bundled");
        string packSource = Path.Combine(sourceRoot, "sample-pack");
        string voicesSource = Path.Combine(packSource, "voices");
        Directory.CreateDirectory(voicesSource);

        File.WriteAllText(Path.Combine(packSource, "character.json"), "{\"id\":\"sample-pack\"}");
        File.WriteAllBytes(Path.Combine(packSource, "idle.png"), [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(voicesSource, "greet_morning_1.wav"), [5, 6, 7, 8]);

        string targetRoot = Path.Combine(_tempRoot, "target");
        string targetPack = Path.Combine(targetRoot, "sample-pack");
        Directory.CreateDirectory(targetPack);
        File.WriteAllText(Path.Combine(targetPack, "character.json"), "{\"id\":\"user-modified\"}");

        int copied = BundledCharacterPackSeeder.SeedMissingPacks(sourceRoot, targetRoot);

        Assert.Equal(2, copied);
        Assert.Equal("{\"id\":\"user-modified\"}", File.ReadAllText(Path.Combine(targetPack, "character.json")));
        Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(Path.Combine(targetPack, "idle.png")));
        Assert.Equal([5, 6, 7, 8], File.ReadAllBytes(Path.Combine(targetPack, "voices", "greet_morning_1.wav")));
    }

    [Fact]
    public void SeedMissingPacks_SkipsDirectoriesWithoutManifest()
    {
        string sourceRoot = Path.Combine(_tempRoot, "bundled");
        string invalidPack = Path.Combine(sourceRoot, "no-manifest");
        Directory.CreateDirectory(invalidPack);
        File.WriteAllBytes(Path.Combine(invalidPack, "idle.png"), [1, 2, 3]);

        string targetRoot = Path.Combine(_tempRoot, "target");

        int copied = BundledCharacterPackSeeder.SeedMissingPacks(sourceRoot, targetRoot);

        Assert.Equal(0, copied);
        Assert.False(Directory.Exists(Path.Combine(targetRoot, "no-manifest")));
    }

    [Fact]
    public void SeedMissingPacks_BundledRaidenMeiPack_PassesValidatorAndHasVoiceClips()
    {
        string? packPath = FindBundledRaidenMeiPack();
        Assert.NotNull(packPath);

        var (isSuccess, pack, errorMessage) = CharacterPackValidator.ValidatePackDirectory(packPath!);

        Assert.True(isSuccess, errorMessage);
        Assert.NotNull(pack);
        Assert.Equal("raiden-mei", pack!.Manifest.Id);
        Assert.NotNull(pack.ResolvedVoiceFiles);
        Assert.Equal(23, pack.ResolvedVoiceFiles!.Count);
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

    private static string? FindBundledRaidenMeiPack([CallerFilePath] string sourceFilePath = "")
    {
        string outputCandidate = Path.Combine(AppContext.BaseDirectory, "Assets", "Characters", "raiden-mei");
        if (Directory.Exists(outputCandidate))
        {
            return outputCandidate;
        }

        string? startDir = Path.GetDirectoryName(sourceFilePath);
        DirectoryInfo? dir = string.IsNullOrEmpty(startDir) ? null : new DirectoryInfo(startDir);
        while (dir is not null)
        {
            string repoCandidate = Path.Combine(dir.FullName, "src", "CozyHouse.App", "Assets", "Characters", "raiden-mei");
            if (Directory.Exists(repoCandidate))
            {
                return repoCandidate;
            }

            dir = dir.Parent;
        }

        dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string repoCandidate = Path.Combine(dir.FullName, "src", "CozyHouse.App", "Assets", "Characters", "raiden-mei");
            if (Directory.Exists(repoCandidate))
            {
                return repoCandidate;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
