using System.Text.Json.Serialization;

namespace CozyHouse.Core.Domain.Social;

/// <summary>
/// Placed decor item included in a shared room snapshot.
/// </summary>
public sealed record SocialPlacedItem(
    string ItemId,
    string SlotId,
    DecorLayer Layer,
    float PosX,
    float PosY,
    int ZIndex);

/// <summary>
/// Snapshot of a room state used for opt-in Phase 2 friend visits and sync.
/// </summary>
public sealed record RoomSnapshot
{
    public string OwnerName { get; init; }
    public string CharacterId { get; init; }
    public string CharacterDisplayName { get; init; }
    public RoomId RoomId { get; init; }
    public IReadOnlyList<SocialPlacedItem> PlacedItems { get; init; }
    public string? ActivityState { get; init; }
    public int SchemaVersion { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    [JsonIgnore]
    public IReadOnlyList<string> PlacedItemIds =>
        PlacedItems.Select(item => item.ItemId).ToArray();

    [JsonConstructor]
    public RoomSnapshot(
        string ownerName,
        string characterId,
        string characterDisplayName,
        RoomId roomId,
        IReadOnlyList<SocialPlacedItem>? placedItems,
        string? activityState = null,
        int schemaVersion = 1,
        DateTimeOffset updatedAt = default)
    {
        OwnerName = ownerName;
        CharacterId = characterId;
        CharacterDisplayName = characterDisplayName;
        RoomId = roomId;
        PlacedItems = placedItems ?? [];
        ActivityState = activityState;
        SchemaVersion = schemaVersion;
        UpdatedAt = updatedAt;
    }

    /// <summary>
    /// Backward-compatible constructor matching Milestone 1 snapshot shape.
    /// </summary>
    public RoomSnapshot(
        string ownerName,
        string characterId,
        RoomId roomId,
        IReadOnlyList<string>? placedItemIds)
        : this(
            ownerName,
            characterId,
            characterId,
            roomId,
            (placedItemIds ?? [])
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select((id, index) => new SocialPlacedItem(id, string.Empty, DecorLayer.Floor, 0f, 0f, index))
                .ToArray(),
            null,
            1,
            DateTimeOffset.UtcNow)
    {
    }
}

/// <summary>
/// Non-secret opt-in settings for Phase 2 friend sync.
/// </summary>
public sealed record SocialSettings(
    bool OnlineEnabled,
    string ServerUrl,
    string Handle,
    string FriendCode,
    bool HideLiveActivity)
{
    public static SocialSettings CreateDefault() => new(
        OnlineEnabled: false,
        ServerUrl: string.Empty,
        Handle: string.Empty,
        FriendCode: string.Empty,
        HideLiveActivity: false);

    public static bool IsValidServerUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        string trimmed = url.Trim();
        foreach (char ch in trimmed)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                return false;
            }
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            if (uri.IsLoopback)
            {
                return true;
            }

            string normalizedHost = uri.DnsSafeHost.Trim('[', ']');
            return string.Equals(normalizedHost, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedHost, "127.0.0.1", StringComparison.Ordinal)
                || string.Equals(normalizedHost, "::1", StringComparison.Ordinal);
        }

        return false;
    }
}

/// <summary>
/// Mutual-consent friendship relationship status.
/// </summary>
public enum FriendStatus
{
    PendingIncoming,
    PendingOutgoing,
    Accepted,
    Blocked
}

/// <summary>
/// Friend entry returned by the server and cached locally.
/// </summary>
public sealed record FriendEntry(
    string Handle,
    string FriendCode,
    FriendStatus Status,
    DateTimeOffset UpdatedAt,
    string? LastETag = null,
    DateTimeOffset? LastVisitedAt = null);

/// <summary>
/// Incoming visit notification from an accepted friend.
/// </summary>
public sealed record FriendVisitNotice(
    string VisitId,
    string FromHandle,
    string FromFriendCode,
    string CharacterId,
    string? Note,
    DateTimeOffset CreatedAt,
    bool Acknowledged = false);

/// <summary>
/// Result of a conditional room fetch using HTTP ETag / If-None-Match.
/// </summary>
public sealed record SocialRoomFetchResult(
    RoomSnapshot? Snapshot,
    string? ETag,
    bool NotModified);

/// <summary>
/// Non-secret profile metadata returned after registration or profile lookup.
/// </summary>
public sealed record SocialProfileResult(
    string Handle,
    string FriendCode);

/// <summary>
/// Uniform result envelope for social sync operations.
/// </summary>
public sealed record SocialResult<T>(
    bool IsSuccess,
    T? Value,
    string? ErrorMessage,
    int? StatusCode = null);

/// <summary>
/// Contract for opt-in Phase 2 friend-room synchronization and visits.
/// </summary>
public interface ISocialSyncService
{
    Task<RoomSnapshot?> FetchFriendRoomAsync(string friendCode, CancellationToken ct = default);
    Task<bool> SendVisitAsync(string friendCode, string characterId, CancellationToken ct = default);
    Task<bool> SendVisitAsync(string friendCode, string characterId, string? note, CancellationToken ct = default);

    Task<SocialResult<SocialProfileResult>> RegisterProfileAsync(string handle, CancellationToken ct = default);
    Task<SocialResult<string>> RotateFriendCodeAsync(CancellationToken ct = default);
    Task<SocialResult<IReadOnlyList<FriendEntry>>> ListFriendsAsync(CancellationToken ct = default);
    Task<SocialResult<FriendEntry>> SendFriendRequestAsync(string friendCode, CancellationToken ct = default);
    Task<SocialResult<FriendEntry>> RespondFriendRequestAsync(string friendCode, bool accept, CancellationToken ct = default);
    Task<SocialResult<bool>> RemoveOrBlockFriendAsync(string friendCode, bool block, CancellationToken ct = default);
    Task<SocialResult<string?>> UploadRoomSnapshotAsync(RoomSnapshot snapshot, bool hideLiveActivity, CancellationToken ct = default);
    Task<SocialResult<SocialRoomFetchResult>> FetchFriendRoomWithETagAsync(string friendCode, string? ifNoneMatchETag = null, CancellationToken ct = default);
    Task<SocialResult<IReadOnlyList<FriendVisitNotice>>> PollIncomingVisitsAsync(CancellationToken ct = default);
    Task<SocialResult<bool>> AcknowledgeVisitAsync(string visitId, CancellationToken ct = default);
}

/// <summary>
/// Offline-only implementation that performs no network requests.
/// </summary>
public sealed class OfflineSocialSyncService : ISocialSyncService
{
    private const string OfflineMessage = "Mode online belum diaktifkan.";

    public Task<RoomSnapshot?> FetchFriendRoomAsync(string friendCode, CancellationToken ct = default) =>
        Task.FromResult<RoomSnapshot?>(null);

    public Task<bool> SendVisitAsync(string friendCode, string characterId, CancellationToken ct = default) =>
        Task.FromResult(false);

    public Task<bool> SendVisitAsync(string friendCode, string characterId, string? note, CancellationToken ct = default) =>
        Task.FromResult(false);

    public Task<SocialResult<SocialProfileResult>> RegisterProfileAsync(string handle, CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<SocialProfileResult>(false, null, OfflineMessage));

    public Task<SocialResult<string>> RotateFriendCodeAsync(CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<string>(false, null, OfflineMessage));

    public Task<SocialResult<IReadOnlyList<FriendEntry>>> ListFriendsAsync(CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<IReadOnlyList<FriendEntry>>(false, [], OfflineMessage));

    public Task<SocialResult<FriendEntry>> SendFriendRequestAsync(string friendCode, CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<FriendEntry>(false, null, OfflineMessage));

    public Task<SocialResult<FriendEntry>> RespondFriendRequestAsync(string friendCode, bool accept, CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<FriendEntry>(false, null, OfflineMessage));

    public Task<SocialResult<bool>> RemoveOrBlockFriendAsync(string friendCode, bool block, CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<bool>(false, false, OfflineMessage));

    public Task<SocialResult<string?>> UploadRoomSnapshotAsync(RoomSnapshot snapshot, bool hideLiveActivity, CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<string?>(false, null, OfflineMessage));

    public Task<SocialResult<SocialRoomFetchResult>> FetchFriendRoomWithETagAsync(
        string friendCode,
        string? ifNoneMatchETag = null,
        CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<SocialRoomFetchResult>(false, null, OfflineMessage));

    public Task<SocialResult<IReadOnlyList<FriendVisitNotice>>> PollIncomingVisitsAsync(CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<IReadOnlyList<FriendVisitNotice>>(false, [], OfflineMessage));

    public Task<SocialResult<bool>> AcknowledgeVisitAsync(string visitId, CancellationToken ct = default) =>
        Task.FromResult(new SocialResult<bool>(false, false, OfflineMessage));
}
