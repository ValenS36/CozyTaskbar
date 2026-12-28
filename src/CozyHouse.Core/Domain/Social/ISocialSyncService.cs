namespace CozyHouse.Core.Domain.Social;

/// <summary>
/// Snapshot of a friend's room state reserved for Phase 2 online social sync.
/// </summary>
public sealed record RoomSnapshot(
    string OwnerName,
    string CharacterId,
    RoomId RoomId,
    IReadOnlyList<string> PlacedItemIds);

/// <summary>
/// Contract for Phase 2 friend-room synchronization; Milestone 1 runs fully offline.
/// </summary>
public interface ISocialSyncService
{
    Task<RoomSnapshot?> FetchFriendRoomAsync(string friendCode, CancellationToken ct = default);
    Task<bool> SendVisitAsync(string friendCode, string characterId, CancellationToken ct = default);
}

/// <summary>
/// Offline-only Milestone 1 implementation that performs no network requests.
/// </summary>
public sealed class OfflineSocialSyncService : ISocialSyncService
{
    public Task<RoomSnapshot?> FetchFriendRoomAsync(string friendCode, CancellationToken ct = default) =>
        Task.FromResult<RoomSnapshot?>(null);

    public Task<bool> SendVisitAsync(string friendCode, string characterId, CancellationToken ct = default) =>
        Task.FromResult(false);
}
