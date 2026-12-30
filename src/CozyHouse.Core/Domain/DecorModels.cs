namespace CozyHouse.Core.Domain;

/// <summary>
/// Render depth layer for room decor items.
/// </summary>
public enum DecorLayer
{
    Wall,
    Floor,
    Tabletop
}

/// <summary>
/// Conversion helpers for <see cref="DecorLayer"/> database keys.
/// </summary>
public static class DecorLayerExtensions
{
    public static string ToDbKey(this DecorLayer layer) => layer switch
    {
        DecorLayer.Wall => "wall",
        DecorLayer.Floor => "floor",
        DecorLayer.Tabletop => "tabletop",
        _ => throw new ArgumentOutOfRangeException(nameof(layer), layer, "Unknown decor layer.")
    };

    public static bool TryFromDbKey(string? raw, out DecorLayer layer)
    {
        switch (raw?.Trim().ToLowerInvariant())
        {
            case "wall":
                layer = DecorLayer.Wall;
                return true;
            case "floor":
                layer = DecorLayer.Floor;
                return true;
            case "tabletop":
                layer = DecorLayer.Tabletop;
                return true;
            default:
                layer = DecorLayer.Floor;
                return false;
        }
    }
}

/// <summary>
/// Evaluates catalog <c>room_scope</c> expressions (<c>"all"</c>, single key, or comma-separated room keys).
/// </summary>
public static class DecorRoomScope
{
    public static bool RoomScopeMatches(string? roomScope, RoomId room)
    {
        if (string.IsNullOrWhiteSpace(roomScope) || !Enum.IsDefined(room))
        {
            return false;
        }

        string trimmed = roomScope.Trim();
        if (string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string targetKey = room.ToDbKey();
        string[] tokens = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string token in tokens)
        {
            if (string.Equals(token, "all", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, targetKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

public sealed record ShopItem(
    string ItemId,
    string Name,
    string RoomScope,
    DecorLayer Layer,
    int PriceCoins,
    string SpriteKey,
    bool IsDefault);

public sealed record InventoryItem(
    string ItemId,
    int Quantity,
    DateTimeOffset AcquiredAt);

public sealed record PlacedItem(
    long Id,
    RoomId RoomId,
    string ItemId,
    string SlotId,
    DecorLayer Layer,
    float PosX,
    float PosY,
    int ZIndex);

public sealed record DecorSlot(
    string SlotId,
    string Label,
    RoomId RoomId,
    DecorLayer Layer,
    VirtualRect Bounds,
    int ZIndex);

public sealed record DecorOperationResult(bool IsSuccess, string? ErrorMessage);
