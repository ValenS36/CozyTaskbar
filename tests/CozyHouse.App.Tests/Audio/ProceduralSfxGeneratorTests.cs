using System.IO;
using System.Text;
using CozyHouse.App.Audio;
using CozyHouse.Core.Domain;
using Xunit;

namespace CozyHouse.App.Tests.Audio;

public sealed class ProceduralSfxGeneratorTests : IDisposable
{
    private readonly string _tempRoot;

    public ProceduralSfxGeneratorTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"CozyHouse_SfxTests_{Guid.NewGuid():N}");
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

    [Fact]
    public void EnsureDefaultSfxFiles_GeneratesAllSevenSmallValidWavFiles()
    {
        IReadOnlyDictionary<string, string> files = ProceduralSfxGenerator.EnsureDefaultSfxFiles(_tempRoot);

        string[] expected =
        [
            "sfx_click.wav",
            "sfx_headpat.wav",
            "sfx_coin.wav",
            "sfx_pomodoro_done.wav",
            "sfx_break_done.wav",
            "sfx_decor.wav",
            "sfx_activity.wav"
        ];

        Assert.Equal(expected.Length, files.Count);
        foreach (string name in expected)
        {
            Assert.True(files.TryGetValue(name, out string? path));
            Assert.True(File.Exists(path));

            byte[] bytes = File.ReadAllBytes(path);
            Assert.InRange(bytes.Length, 512, 32 * 1024);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
            Assert.Equal("WAVE", Encoding.ASCII.GetString(bytes, 8, 4));
            Assert.Equal("fmt ", Encoding.ASCII.GetString(bytes, 12, 4));
            Assert.Equal("data", Encoding.ASCII.GetString(bytes, 36, 4));
        }
    }

    [Fact]
    public void GetSfxFileName_MapsPhaseBCuesToGeneratedSfxFiles()
    {
        IReadOnlyDictionary<string, string> files = ProceduralSfxGenerator.EnsureDefaultSfxFiles(_tempRoot);

        (VoiceCueKind Cue, string ExpectedFile)[] mappings =
        [
            (VoiceCueKind.ShopBuy, "sfx_coin.wav"),
            (VoiceCueKind.PomodoroStart, "sfx_activity.wav"),
            (VoiceCueKind.AppStartup, "sfx_headpat.wav"),
            (VoiceCueKind.AppGoodbye, "sfx_headpat.wav"),
            (VoiceCueKind.FriendVisitIn, "sfx_headpat.wav"),
            (VoiceCueKind.FriendVisitOut, "sfx_headpat.wav")
        ];

        foreach ((VoiceCueKind cue, string expectedFile) in mappings)
        {
            string actual = ProceduralSfxGenerator.GetSfxFileName(cue);
            Assert.Equal(expectedFile, actual);
            Assert.True(files.ContainsKey(actual));
        }
    }

    [Theory]
    [InlineData("rain", ProceduralSfxGenerator.AmbientRainFileName)]
    [InlineData("fireplace", ProceduralSfxGenerator.AmbientFireplaceFileName)]
    public void EnsureAmbientFile_CreatesValidSmallLoopWav(string mode, string expectedFileName)
    {
        string? path = ProceduralSfxGenerator.EnsureAmbientFile(mode, _tempRoot);
        Assert.NotNull(path);
        Assert.Equal(expectedFileName, Path.GetFileName(path));
        Assert.True(File.Exists(path));

        byte[] bytes = File.ReadAllBytes(path!);
        Assert.InRange(bytes.Length, 44 * 100, ProceduralSfxGenerator.MaxAmbientWavBytes);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(bytes, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(bytes, 12, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(bytes, 36, 4));
    }

    [Fact]
    public void EnsureAmbientFile_ReturnsNullWhenOff()
    {
        Assert.Null(ProceduralSfxGenerator.EnsureAmbientFile("off", _tempRoot));
        Assert.Null(ProceduralSfxGenerator.EnsureAmbientFile(null, _tempRoot));
    }
}
