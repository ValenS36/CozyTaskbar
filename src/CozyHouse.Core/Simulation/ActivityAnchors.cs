using CozyHouse.Core.Domain;

namespace CozyHouse.Core.Simulation;

/// <summary>
/// Per-activity furniture anchor used to align character position, vertical seat/bed offset,
/// facing direction, ground contact shadow, and procedural tilt with the active room art.
/// </summary>
public readonly record struct ActivityPoseAnchor(
    float PosX,
    float OffsetY,
    bool FacingRight,
    bool ShowFloorShadow,
    bool SuppressTilt);

/// <summary>
/// Canonical furniture anchors matching the Opsi A 322x96 room plates on FloorY = 103.
/// </summary>
public static class ActivityAnchors
{
    public static ActivityPoseAnchor? TryGetAnchor(RoomId room, CharacterFsmState state) =>
        (room, state) switch
        {
            (RoomId.Kitchen, CharacterFsmState.Cook) =>
                new ActivityPoseAnchor(98f, 0f, FacingRight: false, ShowFloorShadow: true, SuppressTilt: false),
            (RoomId.Kitchen, CharacterFsmState.Eat) =>
                new ActivityPoseAnchor(186f, 0f, FacingRight: true, ShowFloorShadow: false, SuppressTilt: true),
            (RoomId.Living, CharacterFsmState.Eat) =>
                new ActivityPoseAnchor(112f, 0f, FacingRight: true, ShowFloorShadow: false, SuppressTilt: true),
            (RoomId.Bedroom, CharacterFsmState.Study) =>
                new ActivityPoseAnchor(165f, 0f, FacingRight: true, ShowFloorShadow: false, SuppressTilt: true),
            (RoomId.Bedroom, CharacterFsmState.Sleep) =>
                new ActivityPoseAnchor(265f, -14f, FacingRight: true, ShowFloorShadow: false, SuppressTilt: true),
            (RoomId.Garden, CharacterFsmState.TendGarden) =>
                new ActivityPoseAnchor(142f, 0f, FacingRight: false, ShowFloorShadow: true, SuppressTilt: false),
            _ => null
        };
}
