namespace CozyHouse.Core.Domain;

/// <summary>
/// Interaction types that increase companion bond points, mood, and streaks.
/// </summary>
public enum CompanionBondKind
{
    DailyLogin,
    Headpat,
    Chat,
    FocusCompleted,
    TaskCompleted,
    BookFinished
}

/// <summary>
/// Snapshot of the user's relationship progression and daily streak with the companion.
/// </summary>
public sealed record CompanionBondState(
    int BondPoints,
    int BondLevel,
    string BondTitle,
    string Mood,
    int CurrentStreakDays,
    string? LastActiveDate,
    int TotalHeadpats,
    int TotalChats);
