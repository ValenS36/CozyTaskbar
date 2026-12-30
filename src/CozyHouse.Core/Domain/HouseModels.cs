namespace CozyHouse.Core.Domain;

public enum HitTargetKind
{
    None,
    Character,
    Furniture
}

public enum ParticleKind
{
    Zzz,
    Steam,
    Heart,
    Sparkle,
    WaterDrop
}

/// <summary>
/// Axis-aligned rectangle in virtual canvas coordinates (340x110).
/// </summary>
public sealed record VirtualRect(int X, int Y, int Width, int Height)
{
    public bool Contains(double vx, double vy) =>
        vx >= X && vx < X + Width && vy >= Y && vy < Y + Height;
}

public sealed record FurnitureHotspot(
    string Id,
    string Label,
    RoomId Room,
    VirtualRect Bounds,
    string PlaceholderMessage);

public sealed record RoomDefinition(
    RoomId Id,
    string DisplayName,
    int FloorLeftX,
    int FloorRightX,
    int FloorY,
    IReadOnlyList<FurnitureHotspot> Hotspots);

public sealed record CharacterState(
    string ActiveCharacterId,
    RoomId CurrentRoomId,
    CharacterFsmState FsmState,
    float PosX,
    DateTimeOffset UpdatedAt);

public sealed record OverlaySettings(
    double WindowX,
    double WindowY,
    bool HasSavedPosition,
    int Scale,
    RoomId StartRoom,
    string ActiveCharacterId);

public sealed record ParticleSnapshot(
    ParticleKind Kind,
    float OffsetX,
    float OffsetY,
    float LifeRatio);

public sealed record ProceduralPose(
    float OffsetY,
    float TiltDegrees,
    float ScaleX,
    float ScaleY,
    bool FacingRight,
    IReadOnlyList<ParticleSnapshot> Particles);

public sealed record HitTestResult(
    HitTargetKind Kind,
    string? TargetId,
    string? Label,
    string? PlaceholderMessage);
