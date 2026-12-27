namespace CozyHouse.Core.Domain;

/// <summary>
/// Identifies one of the four rooms in the cozy taskbar house.
/// </summary>
public enum RoomId
{
    Kitchen,
    Living,
    Bedroom,
    Garden
}

/// <summary>
/// Conversion helpers for <see cref="RoomId"/> database keys and Indonesian display labels.
/// </summary>
public static class RoomIdExtensions
{
    public static string ToDbKey(this RoomId room) => room switch
    {
        RoomId.Kitchen => "kitchen",
        RoomId.Living => "living",
        RoomId.Bedroom => "bedroom",
        RoomId.Garden => "garden",
        _ => throw new ArgumentOutOfRangeException(nameof(room), room, "Unknown room identifier.")
    };

    public static RoomId FromDbKey(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "kitchen" => RoomId.Kitchen,
        "living" => RoomId.Living,
        "bedroom" => RoomId.Bedroom,
        "garden" => RoomId.Garden,
        _ => RoomId.Bedroom
    };

    public static string ToDisplayName(this RoomId room) => room switch
    {
        RoomId.Kitchen => "Dapur",
        RoomId.Living => "Ruang Utama",
        RoomId.Bedroom => "Kamar",
        RoomId.Garden => "Taman",
        _ => throw new ArgumentOutOfRangeException(nameof(room), room, "Unknown room identifier.")
    };
}
