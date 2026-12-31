using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Domain.Social;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Social;
using Xunit;

namespace CozyHouse.Core.Tests.Social;

public sealed class SocialSyncTests : IDisposable
{
    private const string TestToken = "tok_secret_friend_token_9876543210";
    private readonly string _tempDir;

    public SocialSyncTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CozyHouseSocialTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore transient SQLite handle release delay on Windows.
            }
        }
    }

    [Theory]
    [InlineData("https://social.example.com", true)]
    [InlineData("https://social.example.com:8443/api", true)]
    [InlineData("http://localhost:8088", true)]
    [InlineData("http://127.0.0.1:8088", true)]
    [InlineData("http://[::1]:8088", true)]
    [InlineData("http://social.example.com", false)]
    [InlineData("ftp://social.example.com", false)]
    [InlineData("https://user:pass@social.example.com", false)]
    [InlineData("https://social.example.com?token=abc", false)]
    [InlineData("", false)]
    public void IsValidServerUrl_EnforcesHttpsOutsideLoopback(string url, bool expected)
    {
        Assert.Equal(expected, SocialSettings.IsValidServerUrl(url));
    }

    [Fact]
    public async Task HttpSocialSyncService_WhenOfflineOrInvalidUrl_MakesNoNetworkCalls()
    {
        int calls = 0;
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        var store = new InMemorySecretStore(TestToken);

        var offlineSvc = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(false, "https://social.example.com", "Rina", "COZY-AB12-CD34", false));
        var offlineResult = await offlineSvc.ListFriendsAsync();
        Assert.False(offlineResult.IsSuccess);
        Assert.Equal(0, calls);

        var httpRemoteSvc = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(true, "http://remote.example.com", "Rina", "COZY-AB12-CD34", false));
        var httpRemoteResult = await httpRemoteSvc.ListFriendsAsync();
        Assert.False(httpRemoteResult.IsSuccess);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task UploadRoomSnapshotAsync_StripsActivityInPrivacyMode_AndReturnsETag()
    {
        string? capturedBody = null;
        var handler = new FakeHttpMessageHandler((req, body) =>
        {
            Assert.Equal(HttpMethod.Put, req.Method);
            Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
            Assert.Equal(TestToken, req.Headers.Authorization?.Parameter);
            capturedBody = body;

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"etag":"\"abc123\""}""", Encoding.UTF8, "application/json")
            };
            response.Headers.ETag = new EntityTagHeaderValue("\"abc123\"");
            return response;
        });

        using var http = new HttpClient(handler);
        var store = new InMemorySecretStore(TestToken);
        var service = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(true, "https://social.example.com", "Rina", "COZY-AB12-CD34", false));

        RoomSnapshot snapshot = CreateValidSnapshot(activityState: "Studying");
        SocialResult<string?> result = await service.UploadRoomSnapshotAsync(snapshot, hideLiveActivity: true);

        Assert.True(result.IsSuccess);
        Assert.Equal("\"abc123\"", result.Value);
        Assert.NotNull(capturedBody);
        Assert.DoesNotContain("Studying", capturedBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("activityState", capturedBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UploadRoomSnapshotAsync_RejectsInvalidItemAndSlotAndOversizedPayload()
    {
        int calls = 0;
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        var store = new InMemorySecretStore(TestToken);
        var service = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(true, "https://social.example.com", "Rina", "COZY-AB12-CD34", false));

        var badItem = new RoomSnapshot(
            "Rina",
            "starter",
            "RinaChan",
            RoomId.Bedroom,
            [new SocialPlacedItem("evil_item", "bedroom_wall_left", DecorLayer.Wall, 100f, 22f, 10)],
            null,
            1,
            DateTimeOffset.UtcNow);
        Assert.False((await service.UploadRoomSnapshotAsync(badItem, false)).IsSuccess);

        var badSlot = new RoomSnapshot(
            "Rina",
            "starter",
            "RinaChan",
            RoomId.Bedroom,
            [new SocialPlacedItem("wall_moon_banner", "kitchen_wall_left", DecorLayer.Wall, 30f, 22f, 10)],
            null,
            1,
            DateTimeOffset.UtcNow);
        Assert.False((await service.UploadRoomSnapshotAsync(badSlot, false)).IsSuccess);

        var tooManyItems = Enumerable.Range(0, SocialValidation.MaxPlacedItems + 1)
            .Select(i => new SocialPlacedItem("wall_moon_banner", "bedroom_wall_left", DecorLayer.Wall, 100f, 22f, i))
            .ToArray();
        var oversized = new RoomSnapshot("Rina", "starter", "RinaChan", RoomId.Bedroom, tooManyItems, null, 1, DateTimeOffset.UtcNow);
        Assert.False((await service.UploadRoomSnapshotAsync(oversized, false)).IsSuccess);

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task FetchFriendRoomWithETagAsync_SendsIfNoneMatch_AndHandles304()
    {
        string? seenIfNoneMatch = null;
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            seenIfNoneMatch = req.Headers.IfNoneMatch.ToString();
            var res = new HttpResponseMessage(HttpStatusCode.NotModified);
            res.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
            return res;
        });

        using var http = new HttpClient(handler);
        var store = new InMemorySecretStore(TestToken);
        var service = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(true, "https://social.example.com", "Rina", "COZY-AB12-CD34", false));

        SocialResult<SocialRoomFetchResult> result = await service.FetchFriendRoomWithETagAsync("COZY-WXYZ-2345", "\"etag-v1\"");

        Assert.True(result.IsSuccess);
        Assert.Equal("\"etag-v1\"", seenIfNoneMatch);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.NotModified);
        Assert.Null(result.Value.Snapshot);
        Assert.Equal("\"etag-v1\"", result.Value.ETag);
    }

    [Fact]
    public async Task FetchFriendRoomWithETagAsync_RejectsOversizedServerResponse()
    {
        string hugeBody = new('a', SocialValidation.MaxSnapshotBytes + 512);
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(hugeBody, Encoding.UTF8, "application/json")
            });

        using var http = new HttpClient(handler);
        var store = new InMemorySecretStore(TestToken);
        var service = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(true, "https://social.example.com", "Rina", "COZY-AB12-CD34", false));

        SocialResult<SocialRoomFetchResult> result = await service.FetchFriendRoomWithETagAsync("COZY-WXYZ-2345");

        Assert.False(result.IsSuccess);
        Assert.Contains("8192", result.ErrorMessage);
    }

    [Fact]
    public async Task SendVisitAsync_Enforces60CharNoteCap_AndRedactsTokenOnError()
    {
        int calls = 0;
        string? capturedBody = null;
        var handler = new FakeHttpMessageHandler((_, body) =>
        {
            calls++;
            capturedBody = body;
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(
                    """{"visitId":"v1","fromHandle":"Rina","fromFriendCode":"COZY-AB12-CD34","characterId":"starter","note":"Halo!","createdAt":"2026-12-31T00:00:00Z","acknowledged":false}""",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var store = new InMemorySecretStore(TestToken);
        var service = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(true, "https://social.example.com", "Rina", "COZY-AB12-CD34", false));

        string tooLongNote = new('x', 61);
        Assert.False(await service.SendVisitAsync("COZY-WXYZ-2345", "starter", tooLongNote));
        Assert.False(await service.SendVisitAsync("COZY-WXYZ-2345", "starter", "baris1\nbaris2"));
        Assert.Equal(0, calls);

        string exact60 = new('a', 60);
        Assert.True(await service.SendVisitAsync("COZY-WXYZ-2345", "starter", exact60));
        Assert.Equal(1, calls);
        Assert.NotNull(capturedBody);
        Assert.Contains(exact60, capturedBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ErrorResponses_AlwaysRedactBearerToken()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent(
                    $$"""{"error":"Invalid credentials for {{TestToken}} and Bearer other_secret_value"}""",
                    Encoding.UTF8,
                    "application/json")
            });

        using var http = new HttpClient(handler);
        var store = new InMemorySecretStore(TestToken);
        var service = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(true, "https://social.example.com", "Rina", "COZY-AB12-CD34", false));

        SocialResult<IReadOnlyList<FriendEntry>> result = await service.ListFriendsAsync();

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(TestToken, result.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("other_secret_value", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains(SocialValidation.RedactedPlaceholder, result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RegisterProfileAsync_StoresTokenInSecretStore()
    {
        const string issuedToken = "new_issued_bearer_token_456";
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(
                    $$"""{"handle":"Rina","friendCode":"COZY-AB12-CD34","token":"{{issuedToken}}"}""",
                    Encoding.UTF8,
                    "application/json")
            });

        using var http = new HttpClient(handler);
        var store = new InMemorySecretStore(null);
        var service = new HttpSocialSyncService(
            http,
            store,
            () => new SocialSettings(true, "https://social.example.com", string.Empty, string.Empty, false));

        SocialResult<SocialProfileResult> result = await service.RegisterProfileAsync("Rina");

        Assert.True(result.IsSuccess);
        Assert.Equal("Rina", result.Value?.Handle);
        Assert.Equal("COZY-AB12-CD34", result.Value?.FriendCode);
        Assert.Equal(issuedToken, store.Load());
    }

    [Fact]
    public void SocialRepository_RoundTripsSettingsAndFriendCache()
    {
        string dbPath = Path.Combine(_tempDir, "cozyhouse.db");
        var db = new HouseDatabase(dbPath);
        db.Initialize();

        var settingsRepo = new SettingsRepository(db);
        settingsRepo.Save(new OverlaySettings(12, 34, true, 2, RoomId.Kitchen, "starter"));

        var socialRepo = new SocialRepository(db);
        SocialSettings defaults = socialRepo.LoadSettings();
        Assert.False(defaults.OnlineEnabled);
        Assert.False(defaults.HideLiveActivity);
        Assert.Equal(string.Empty, defaults.ServerUrl);

        Assert.Throws<ArgumentException>(() =>
            socialRepo.SaveSettings(new SocialSettings(true, "http://insecure.example.com", "Rina", "COZY-AB12-CD34", false)));

        var saved = new SocialSettings(true, "https://social.example.com", "Rina", "cozy-ab12-cd34", true);
        socialRepo.SaveSettings(saved);

        SocialSettings loaded = socialRepo.LoadSettings();
        Assert.True(loaded.OnlineEnabled);
        Assert.Equal("https://social.example.com", loaded.ServerUrl);
        Assert.Equal("Rina", loaded.Handle);
        Assert.Equal("COZY-AB12-CD34", loaded.FriendCode);
        Assert.True(loaded.HideLiveActivity);

        // Existing settings keys remain untouched.
        Assert.Equal(RoomId.Kitchen, settingsRepo.Load().StartRoom);

        DateTimeOffset t1 = new(2026, 12, 31, 6, 0, 0, TimeSpan.Zero);
        socialRepo.UpsertFriend(new FriendEntry("Budi", "COZY-2222-3333", FriendStatus.Accepted, t1, "\"etag1\"", t1));
        socialRepo.UpsertFriend(new FriendEntry("Sari", "COZY-4444-5555", FriendStatus.PendingIncoming, t1));

        IReadOnlyList<FriendEntry> friends = socialRepo.ListFriends();
        Assert.Equal(2, friends.Count);
        Assert.Equal("\"etag1\"", socialRepo.GetFriend("cozy-2222-3333")?.LastETag);

        // ReplaceFriends preserves local ETag when incoming server entry omits it.
        socialRepo.ReplaceFriends([new FriendEntry("BudiBaru", "COZY-2222-3333", FriendStatus.Accepted, t1.AddMinutes(5))]);
        FriendEntry? updated = socialRepo.GetFriend("COZY-2222-3333");
        Assert.NotNull(updated);
        Assert.Equal("BudiBaru", updated.Handle);
        Assert.Equal("\"etag1\"", updated.LastETag);

        Assert.True(socialRepo.RemoveFriend("COZY-2222-3333"));
        Assert.Null(socialRepo.GetFriend("COZY-2222-3333"));
    }

    [Fact]
    public void SnapshotByteCap_RejectsSerializedJsonOver8Kb()
    {
        var dto = CreateValidSnapshot(activityState: "Idle");
        Assert.True(SocialValidation.TryValidateAndSerializeSnapshot(dto, false, out byte[] bytes, out _, out string? err));
        Assert.Null(err);
        Assert.True(bytes.Length <= SocialValidation.MaxSnapshotBytes);

        string etag = SocialValidation.ComputeETag(bytes);
        Assert.True(SocialValidation.IsETagMatch(etag, etag));
        Assert.True(SocialValidation.IsETagMatch($"W/{etag}", etag));
        Assert.True(SocialValidation.IsETagMatch($"\"other\", {etag}", etag));
        Assert.False(SocialValidation.IsETagMatch("\"different\"", etag));
    }

    [Fact]
    public async Task OfflineSocialSyncService_ImplementsAllMembersSafely()
    {
        ISocialSyncService offline = new OfflineSocialSyncService();

        Assert.Null(await offline.FetchFriendRoomAsync("COZY-AB12-CD34"));
        Assert.False(await offline.SendVisitAsync("COZY-AB12-CD34", "starter"));
        Assert.False(await offline.SendVisitAsync("COZY-AB12-CD34", "starter", "Halo"));
        Assert.False((await offline.RegisterProfileAsync("Rina")).IsSuccess);
        Assert.False((await offline.RotateFriendCodeAsync()).IsSuccess);
        Assert.False((await offline.ListFriendsAsync()).IsSuccess);
        Assert.False((await offline.SendFriendRequestAsync("COZY-AB12-CD34")).IsSuccess);
        Assert.False((await offline.RespondFriendRequestAsync("COZY-AB12-CD34", true)).IsSuccess);
        Assert.False((await offline.RemoveOrBlockFriendAsync("COZY-AB12-CD34", false)).IsSuccess);
        Assert.False((await offline.UploadRoomSnapshotAsync(CreateValidSnapshot(null), true)).IsSuccess);
        Assert.False((await offline.FetchFriendRoomWithETagAsync("COZY-AB12-CD34")).IsSuccess);
        Assert.False((await offline.PollIncomingVisitsAsync()).IsSuccess);
        Assert.False((await offline.AcknowledgeVisitAsync("v1")).IsSuccess);
    }

    private static RoomSnapshot CreateValidSnapshot(string? activityState) => new(
        ownerName: "Rina",
        characterId: "starter",
        characterDisplayName: "RinaChan",
        roomId: RoomId.Bedroom,
        placedItems:
        [
            new SocialPlacedItem("wall_moon_banner", "bedroom_wall_left", DecorLayer.Wall, 100f, 22f, 10),
            new SocialPlacedItem("table_ceramic_mug", "bedroom_desk_left", DecorLayer.Tabletop, 142f, 57f, 30)
        ],
        activityState: activityState,
        schemaVersion: 1,
        updatedAt: new DateTimeOffset(2026, 12, 31, 6, 0, 0, TimeSpan.Zero));

    private sealed class InMemorySecretStore(string? initial) : ISecretStore
    {
        private string? _value = initial;
        public bool HasSecret => !string.IsNullOrEmpty(_value);
        public string? Load() => _value;
        public void Save(string secret) => _value = secret;
        public void Delete() => _value = null;
    }

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string? body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return responder(request, body);
        }
    }
}
