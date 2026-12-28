namespace CozyHouse.Core.Domain;

/// <summary>
/// Autonomous behavior states for the chibi resident.
/// </summary>
public enum CharacterFsmState
{
    Idle,
    Walk,
    Cook,
    Eat,
    Study,
    Sleep,
    TendGarden,
    Talk
}
