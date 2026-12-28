using CozyHouse.Core.Ai;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Ai;

public sealed class AiSettingsAndChatRepositoryTests : IDisposable
{
    private readonly string _tempDb = Path.Combine(Path.GetTempPath(), $"cozyhouse_ai_{Guid.NewGuid():N}.db");
    private readonly HouseDatabase _db;

    public AiSettingsAndChatRepositoryTests()
    {
        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
    }

    [Fact]
    public void AiSettings_CreateDefault_MatchesExpectedDefaults()
    {
        var defaults = AiSettings.CreateDefault();

        Assert.Equal(AiProviderKind.OpenAiCompatible, defaults.Provider);
        Assert.Equal("https://api.openai.com/v1/chat/completions", defaults.EndpointUrl);
        Assert.Equal(string.Empty, defaults.ModelName);
        Assert.Equal("Penghuni", defaults.CharacterDisplayName);
        Assert.False(string.IsNullOrWhiteSpace(defaults.SystemPrompt));
        Assert.False(string.IsNullOrWhiteSpace(defaults.Greeting));
        Assert.False(defaults.MuteNotifications);
    }

    [Fact]
    public void AiSettingsRepository_ReturnsDefaultsWhenTableIsEmpty()
    {
        var loaded = new AiSettingsRepository(_db).Load();
        Assert.Equal(AiSettings.CreateDefault(), loaded);
    }

    [Fact]
    public void AiSettingsRepository_RoundTripsSevenNonSecretKeysAndPreservesOverlaySettings()
    {
        var overlayRepo = new SettingsRepository(_db);
        var overlay = new OverlaySettings(140, 520, true, 3, RoomId.Garden, "starter");
        overlayRepo.Save(overlay);

        var aiRepo = new AiSettingsRepository(_db);
        var expected = new AiSettings(
            Provider: AiProviderKind.Gemini,
            EndpointUrl: "https://generativelanguage.googleapis.com",
            ModelName: "gemini-2.5-flash",
            CharacterDisplayName: "Miko",
            SystemPrompt: "Kamu adalah teman belajar yang tenang.",
            Greeting: "Halo, siap lanjut fokus hari ini?",
            MuteNotifications: true);

        aiRepo.Save(expected);

        Assert.Equal(expected, aiRepo.Load());
        Assert.Equal(overlay, overlayRepo.Load());

        var keys = ReadAllSettingKeys();
        string[] expectedAiKeys =
        [
            "ai_provider",
            "ai_endpoint_url",
            "ai_model_name",
            "character_display_name",
            "character_system_prompt",
            "character_greeting",
            "mute_notifications"
        ];

        foreach (string key in expectedAiKeys)
        {
            Assert.Contains(key, keys);
        }

        Assert.DoesNotContain(keys, k =>
            k.Contains("api_key", StringComparison.OrdinalIgnoreCase)
            || k.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || k.Contains("token", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(6 + expectedAiKeys.Length, keys.Count);
    }

    [Fact]
    public void AiSettingsRepository_SanitizesCorruptRowsOnLoad()
    {
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT OR REPLACE INTO settings (key, value) VALUES
                ('ai_provider', 'UnknownProvider'),
                ('ai_endpoint_url', 'http://example.com/v1/chat/completions'),
                ('ai_model_name', 'my-model'),
                ('character_display_name', '   '),
                ('character_system_prompt', '  '),
                ('character_greeting', ''),
                ('mute_notifications', 'not-a-bool');
                """;
            cmd.ExecuteNonQuery();
        }

        var defaults = AiSettings.CreateDefault();
        var loaded = new AiSettingsRepository(_db).Load();

        Assert.Equal(defaults.Provider, loaded.Provider);
        Assert.Equal(defaults.EndpointUrl, loaded.EndpointUrl);
        Assert.Equal("my-model", loaded.ModelName);
        Assert.Equal(defaults.CharacterDisplayName, loaded.CharacterDisplayName);
        Assert.Equal(defaults.SystemPrompt, loaded.SystemPrompt);
        Assert.Equal(defaults.Greeting, loaded.Greeting);
        Assert.False(loaded.MuteNotifications);
    }

    [Theory]
    [InlineData("http://example.com/v1/chat/completions")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///tmp")]
    [InlineData("")]
    public void AiSettingsRepository_SaveRejectsInvalidEndpoint(string invalidEndpoint)
    {
        var aiRepo = new AiSettingsRepository(_db);
        var invalid = AiSettings.CreateDefault() with { EndpointUrl = invalidEndpoint };

        Assert.Throws<ArgumentException>(() => aiRepo.Save(invalid));
    }

    [Theory]
    [InlineData("https://api.openai.com/v1/chat/completions")]
    [InlineData("https://generativelanguage.googleapis.com")]
    [InlineData("http://localhost:11434/v1/chat/completions")]
    [InlineData("http://127.0.0.1:8080/v1/chat/completions")]
    [InlineData("http://[::1]:11434/v1/chat/completions")]
    [InlineData("HTTP://LOCALHOST:8080")]
    [InlineData("HTTPS://api.example.com/v1")]
    public void AiSettings_IsValidEndpoint_AcceptsValidUrls(string url)
    {
        Assert.True(AiSettings.IsValidEndpoint(url));
    }

    [Theory]
    [InlineData("http://example.com/v1/chat/completions")]
    [InlineData("http://localhost.evil.com/v1")]
    [InlineData("http://127.0.0.1.evil.com/v1")]
    [InlineData("http://localhost@evil.com/v1")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///tmp")]
    [InlineData("ftp://example.com/file")]
    [InlineData("https://")]
    [InlineData("https:///path")]
    [InlineData("/v1/chat/completions")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void AiSettings_IsValidEndpoint_RejectsInvalidUrls(string? url)
    {
        Assert.False(AiSettings.IsValidEndpoint(url));
    }

    [Fact]
    public void ChatMessageRepository_AppendsListsRecentChronologicallyIsolatesAndDeletes()
    {
        var repo = new ChatMessageRepository(_db);
        var start = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.FromHours(7));
        var appendedStarterIds = new List<long>();

        for (int i = 1; i <= 15; i++)
        {
            string role = i % 2 == 1 ? "user" : "assistant";
            long id = repo.Append("starter", role, $"pesan-{i}", start.AddMinutes(i));
            appendedStarterIds.Add(id);
        }

        repo.Append("other", "user", "lain-1", start.AddMinutes(1));
        repo.Append("other", "assistant", "lain-2", start.AddMinutes(2));
        repo.Append("other", "user", "lain-3", start.AddMinutes(3));

        var recent = repo.ListRecent("starter", 12);
        Assert.Equal(12, recent.Count);
        for (int i = 0; i < 12; i++)
        {
            int expectedNumber = i + 4;
            string expectedRole = expectedNumber % 2 == 1 ? "user" : "assistant";
            Assert.Equal(appendedStarterIds[expectedNumber - 1], recent[i].Id);
            Assert.Equal("starter", recent[i].CharacterId);
            Assert.Equal(expectedRole, recent[i].Role);
            Assert.Equal($"pesan-{expectedNumber}", recent[i].Content);
            Assert.Equal(start.AddMinutes(expectedNumber), recent[i].CreatedAt);
        }

        var otherRecent = repo.ListRecent("other", 50);
        Assert.Equal(3, otherRecent.Count);
        Assert.Equal(["lain-1", "lain-2", "lain-3"], otherRecent.Select(m => m.Content));

        Assert.Empty(repo.ListRecent("starter", 0));
        Assert.Empty(repo.ListRecent("starter", -3));

        int deleted = repo.DeleteForCharacter("starter");
        Assert.Equal(15, deleted);
        Assert.Empty(repo.ListRecent("starter"));
        Assert.Equal(3, repo.ListRecent("other").Count);
        Assert.Equal(0, repo.DeleteForCharacter("starter"));
    }

    [Fact]
    public void CoinLedgerRepository_GetAwardedCoinsMap_SumsPositiveDeltasByNonNullRefId()
    {
        var ledger = new CoinLedgerRepository(_db);
        var now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.FromHours(7));

        ledger.AddEntry(80, CoinLedgerRepository.ReasonAiTask, "task-1", now);
        ledger.AddEntry(15, CoinLedgerRepository.ReasonAiTask, "task-1", now.AddMinutes(1));
        ledger.AddEntry(-10, CoinLedgerRepository.ReasonAiTask, "task-1", now.AddMinutes(2));
        ledger.AddEntry(20, CoinLedgerRepository.ReasonAiTask, "task-2", now.AddMinutes(3));
        ledger.AddEntry(0, CoinLedgerRepository.ReasonAiTask, "task-3", now.AddMinutes(4));
        ledger.AddEntry(50, CoinLedgerRepository.ReasonAiTask, null, now.AddMinutes(5));
        ledger.AddEntry(30, CoinLedgerRepository.ReasonStudyBonus, "study-1", now.AddMinutes(6));

        var aiMap = ledger.GetAwardedCoinsMap(CoinLedgerRepository.ReasonAiTask);
        Assert.Same(StringComparer.Ordinal, aiMap.Comparer);
        Assert.Equal(2, aiMap.Count);
        Assert.Equal(95, aiMap["task-1"]);
        Assert.Equal(20, aiMap["task-2"]);
        Assert.False(aiMap.ContainsKey("TASK-1"));
        Assert.False(aiMap.ContainsKey("task-3"));
        Assert.False(aiMap.ContainsKey("study-1"));

        var emptyMap = ledger.GetAwardedCoinsMap("   ");
        Assert.Same(StringComparer.Ordinal, emptyMap.Comparer);
        Assert.Empty(emptyMap);
    }

    [Fact]
    public void CoinLedgerRepository_GetAwardedCoinsMap_ReflectsDailyCapTruncation()
    {
        var tasks = new TaskRepository(_db);
        var ledger = new CoinLedgerRepository(_db);
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(7)));
        var economy = new EconomyAndTaskService(_db, tasks, ledger, clock);

        for (int i = 0; i < 4; i++)
        {
            var fullTask = economy.CreateAiTask($"Full {i}", "", "Kerja", TaskDifficulty.Hard, 100);
            Assert.Equal(100, economy.CompleteTask(fullTask.Id));
        }

        var nearCap = economy.CreateAiTask("Near cap", "", "Kerja", TaskDifficulty.Hard, 80);
        var partial = economy.CreateAiTask("Partial", "", "Kerja", TaskDifficulty.Hard, 60);
        var overCap = economy.CreateAiTask("Over cap", "", "Kerja", TaskDifficulty.Hard, 50);

        Assert.Equal(80, economy.CompleteTask(nearCap.Id));
        Assert.Equal(20, economy.CompleteTask(partial.Id));
        Assert.Equal(0, economy.CompleteTask(overCap.Id));

        var awarded = ledger.GetAwardedCoinsMap(CoinLedgerRepository.ReasonAiTask);
        Assert.Equal(6, awarded.Count);
        Assert.Equal(80, awarded[nearCap.Id]);
        Assert.Equal(20, awarded[partial.Id]);
        Assert.False(awarded.ContainsKey(overCap.Id));
    }

    [Fact]
    public void AiContracts_CanBeInstantiatedWithExpectedShapes()
    {
        var settings = AiSettings.CreateDefault();
        var now = DateTimeOffset.UtcNow;
        var context = new AiHouseContext(now, RoomId.Bedroom, CharacterFsmState.Idle, settings);
        var draft = new AiTaskDraft("Baca buku", "20 halaman", "Belajar", TaskDifficulty.Medium, 35);
        var result = new AiResult<AiTaskDraft>(true, draft, null);
        ISecretStore store = new InMemorySecretStore();

        Assert.Equal(RoomId.Bedroom, context.CurrentRoom);
        Assert.True(result.IsSuccess);
        Assert.Equal(35, result.Value?.ClampedCoins);
        Assert.False(store.HasSecret);
        store.Save("k");
        Assert.True(store.HasSecret);
        Assert.Equal("k", store.Load());
        store.Delete();
        Assert.False(store.HasSecret);
    }

    private HashSet<string> ReadAllSettingKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT key FROM settings;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (!reader.IsDBNull(0))
            {
                keys.Add(reader.GetString(0));
            }
        }

        return keys;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_tempDb)) File.Delete(_tempDb);
        if (File.Exists(_tempDb + "-wal")) File.Delete(_tempDb + "-wal");
        if (File.Exists(_tempDb + "-shm")) File.Delete(_tempDb + "-shm");
    }

    private sealed class FakeClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
    }

    private sealed class InMemorySecretStore : ISecretStore
    {
        private string? _secret;
        public bool HasSecret => !string.IsNullOrEmpty(_secret);
        public string? Load() => _secret;
        public void Save(string secret) => _secret = secret;
        public void Delete() => _secret = null;
    }
}
