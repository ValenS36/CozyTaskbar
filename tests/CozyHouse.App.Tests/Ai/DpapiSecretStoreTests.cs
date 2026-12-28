using System.IO;
using System.Text;
using CozyHouse.App.Ai;
using CozyHouse.Core.Ai;
using Xunit;

namespace CozyHouse.App.Tests.Ai;

public sealed class DpapiSecretStoreTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _secretPath;

    public DpapiSecretStoreTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"cozyhouse_dpapi_{Guid.NewGuid():N}");
        _secretPath = Path.Combine(_tempRoot, "data", "ai_key.bin");
    }

    [Fact]
    public void GetDefaultSecretPath_ReturnsExpectedAppDataPath()
    {
        string expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozyTaskbarHouse",
            "data",
            "ai_key.bin");

        Assert.Equal(expected, DpapiSecretStore.GetDefaultSecretPath());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsEmptyOrWhitespacePath(string invalidPath)
    {
        Assert.Throws<ArgumentException>(() => new DpapiSecretStore(invalidPath));
    }

    [Fact]
    public void Save_WritesEncryptedBytesWithoutPlaintext_AndLoadRoundTripsExactSecret()
    {
        const string secret = "sk-test-secret-12345";
        ISecretStore store = new DpapiSecretStore(_secretPath);

        Assert.False(store.HasSecret);
        Assert.Null(store.Load());

        store.Save(secret);

        Assert.True(store.HasSecret);
        Assert.True(File.Exists(_secretPath));

        byte[] rawBytes = File.ReadAllBytes(_secretPath);
        byte[] plaintextBytes = Encoding.UTF8.GetBytes(secret);
        Assert.NotEmpty(rawBytes);
        Assert.False(ContainsSequence(rawBytes, plaintextBytes));
        Assert.Equal(secret, store.Load());
    }

    [Fact]
    public void Save_OverwritesExistingSecretAtomically_WithoutTempFilesLeftBehind()
    {
        var store = new DpapiSecretStore(_secretPath);

        store.Save("first-secret-value");
        store.Save("second-secret-kunci-✓");

        Assert.True(store.HasSecret);
        Assert.Equal("second-secret-kunci-✓", store.Load());

        string[] files = Directory.GetFiles(Path.GetDirectoryName(_secretPath)!);
        Assert.Single(files);
        Assert.Equal(Path.GetFullPath(_secretPath), Path.GetFullPath(files[0]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Save_RejectsNullOrWhitespaceSecret(string? invalidSecret)
    {
        var store = new DpapiSecretStore(_secretPath);

        Assert.ThrowsAny<ArgumentException>(() => store.Save(invalidSecret!));
        Assert.False(store.HasSecret);
        Assert.False(File.Exists(_secretPath));
    }

    [Fact]
    public void Load_ReturnsNull_WhenFileIsCorrupt()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_secretPath)!);
        File.WriteAllBytes(_secretPath, [0x01, 0x02, 0x03]);

        var store = new DpapiSecretStore(_secretPath);

        Assert.True(store.HasSecret);
        Assert.Null(store.Load());
    }

    [Fact]
    public void Load_AndHasSecret_HandleEmptyFile()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_secretPath)!);
        File.WriteAllBytes(_secretPath, []);

        var store = new DpapiSecretStore(_secretPath);

        Assert.False(store.HasSecret);
        Assert.Null(store.Load());
    }

    [Fact]
    public void Delete_RemovesFile_AndDoesNotThrowWhenMissing()
    {
        var store = new DpapiSecretStore(_secretPath);

        // Missing parent directory and file.
        store.Delete();
        Assert.False(store.HasSecret);
        Assert.Null(store.Load());

        store.Save("sk-delete-me-98765");
        Assert.True(store.HasSecret);

        store.Delete();
        Assert.False(File.Exists(_secretPath));
        Assert.False(store.HasSecret);
        Assert.Null(store.Load());

        // Second delete on missing file.
        store.Delete();
        Assert.False(store.HasSecret);
    }

    private static bool ContainsSequence(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || needle.Length > haystack.Length)
        {
            return false;
        }

        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
