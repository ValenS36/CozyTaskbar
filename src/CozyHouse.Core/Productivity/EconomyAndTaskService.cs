using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;

namespace CozyHouse.Core.Productivity;

/// <summary>
/// Manages task creation, atomic task completion, coin rewards, and daily AI coin caps.
/// </summary>
public sealed class EconomyAndTaskService(
    HouseDatabase database,
    TaskRepository tasks,
    CoinLedgerRepository ledger,
    IClock clock)
{
    public const int MinAiCoinReward = 10;
    public const int MaxAiCoinReward = 100;
    public const int DailyAiCoinCap = 500;
    public const string SourceManual = "manual";
    public const string SourceAi = "ai";
    public const string StatusPending = "pending";
    public const string StatusCompleted = "completed";

    private const string DefaultCategory = "Umum";
    private const string ReasonManualTask = "task_manual";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));
    private readonly TaskRepository _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));
    private readonly CoinLedgerRepository _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
    private readonly IClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public event EventHandler<int>? CoinsAwarded;

    public static int ClampAiCoinReward(TaskDifficulty difficulty, int suggestedCoins)
    {
        (int min, int max) = difficulty switch
        {
            TaskDifficulty.Easy => (10, 30),
            TaskDifficulty.Medium => (25, 60),
            TaskDifficulty.Hard => (50, 100),
            _ => (MinAiCoinReward, MaxAiCoinReward)
        };

        return Math.Clamp(Math.Clamp(suggestedCoins, min, max), MinAiCoinReward, MaxAiCoinReward);
    }

    public int GetCoinBalance() => _ledger.GetBalance();

    public TaskItem CreateManualTask(
        string title,
        string description = "",
        string category = DefaultCategory,
        TaskDifficulty difficulty = TaskDifficulty.Easy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        TaskDifficulty safeDifficulty = Enum.IsDefined(difficulty) ? difficulty : TaskDifficulty.Easy;
        string safeCategory = string.IsNullOrWhiteSpace(category) ? DefaultCategory : category.Trim();
        var task = new TaskItem(
            Id: Guid.NewGuid().ToString("N"),
            Title: title.Trim(),
            Description: description ?? string.Empty,
            Category: safeCategory,
            Difficulty: safeDifficulty,
            CoinReward: 0,
            Status: StatusPending,
            Source: SourceManual,
            CreatedAt: _clock.Now,
            CompletedAt: null);

        _tasks.Insert(task);
        return task;
    }

    public TaskItem CreateAiTask(
        string title,
        string description,
        string category,
        TaskDifficulty difficulty,
        int suggestedCoins)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        TaskDifficulty safeDifficulty = Enum.IsDefined(difficulty) ? difficulty : TaskDifficulty.Easy;
        string safeCategory = string.IsNullOrWhiteSpace(category) ? DefaultCategory : category.Trim();
        int coinReward = ClampAiCoinReward(safeDifficulty, suggestedCoins);
        var task = new TaskItem(
            Id: Guid.NewGuid().ToString("N"),
            Title: title.Trim(),
            Description: description ?? string.Empty,
            Category: safeCategory,
            Difficulty: safeDifficulty,
            CoinReward: coinReward,
            Status: StatusPending,
            Source: SourceAi,
            CreatedAt: _clock.Now,
            CompletedAt: null);

        _tasks.Insert(task);
        return task;
    }

    public int CompleteTask(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return 0;
        }

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        TaskItem? task = _tasks.GetById(connection, transaction, taskId);
        if (task is null || string.Equals(task.Status, StatusCompleted, StringComparison.Ordinal))
        {
            return 0;
        }

        DateTimeOffset now = _clock.Now;
        if (!_tasks.TryMarkCompleted(connection, transaction, taskId, now))
        {
            return 0;
        }

        int coinsToAward = Math.Max(0, task.CoinReward);
        bool isAiTask = string.Equals(task.Source, SourceAi, StringComparison.OrdinalIgnoreCase);
        if (coinsToAward > 0 && isAiTask)
        {
            int alreadyEarned = _ledger.GetDailyAiCoinsEarned(connection, transaction, now);
            int remainingQuota = Math.Max(0, DailyAiCoinCap - alreadyEarned);
            coinsToAward = Math.Min(coinsToAward, remainingQuota);
        }

        if (coinsToAward > 0)
        {
            string reason = isAiTask ? CoinLedgerRepository.ReasonAiTask : ReasonManualTask;
            _ledger.AddEntry(connection, transaction, coinsToAward, reason, task.Id, now);
        }

        transaction.Commit();
        if (coinsToAward > 0)
        {
            CoinsAwarded?.Invoke(this, coinsToAward);
        }

        return coinsToAward;
    }

    public IReadOnlyList<TaskItem> ListTasks(bool includeCompleted = true) =>
        _tasks.ListAll(includeCompleted);

    public bool DeleteTask(string taskId) =>
        _tasks.Delete(taskId);
}
