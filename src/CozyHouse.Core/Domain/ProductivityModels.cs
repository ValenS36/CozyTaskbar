namespace CozyHouse.Core.Domain;

public enum StudyTechnique
{
    Pomodoro,
    Rule5217,
    DeepWork,
    Flowtime
}

public enum StudyPhase
{
    Idle,
    Focus,
    Paused,
    Break,
    Completed
}

public enum BookStatus
{
    WantToRead,
    Reading,
    Finished
}

public enum TaskDifficulty
{
    Easy,
    Medium,
    Hard
}

public sealed record StudySessionRecord(
    string Id,
    StudyTechnique Technique,
    int PlannedMinutes,
    int ActualMinutes,
    int CoinsEarned,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt);

public sealed record StudyTimerSnapshot(
    StudyTechnique Technique,
    StudyPhase Phase,
    TimeSpan Elapsed,
    TimeSpan Remaining,
    int PlannedFocusMinutes,
    int PlannedBreakMinutes,
    bool IsCountUp);

public sealed record TaskItem(
    string Id,
    string Title,
    string Description,
    string Category,
    TaskDifficulty Difficulty,
    int CoinReward,
    string Status,
    string Source,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record CoinLedgerEntry(
    long Id,
    int Delta,
    string Reason,
    string? RefId,
    DateTimeOffset CreatedAt);

public sealed record NoteRecord(
    string Id,
    string Title,
    string Folder,
    IReadOnlyList<string> Tags,
    string FilePath,
    DateTimeOffset UpdatedAt);

public sealed record BookRecord(
    string Id,
    string Title,
    string Author,
    string Category,
    string TargetPath,
    bool IsUrl,
    string? CoverPath,
    BookStatus Status,
    int CurrentPage,
    int TotalPages,
    DateTimeOffset UpdatedAt);
