using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Productivity;

public sealed class EconomyAndTaskServiceTests : IDisposable
{
    private readonly string _tempDb = Path.Combine(Path.GetTempPath(), $"cozyhouse_econ_{Guid.NewGuid():N}.db");
    private readonly HouseDatabase _db;
    private readonly TaskRepository _tasks;
    private readonly CoinLedgerRepository _ledger;
    private readonly FakeClock _clock;
    private readonly EconomyAndTaskService _service;

    public EconomyAndTaskServiceTests()
    {
        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
        _tasks = new TaskRepository(_db);
        _ledger = new CoinLedgerRepository(_db);
        _clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(7)));
        _service = new EconomyAndTaskService(_db, _tasks, _ledger, _clock);
    }

    [Fact]
    public void CreateManualTask_AlwaysZeroCoins_AndCompleteTaskDoesNotWriteLedger()
    {
        var task = _service.CreateManualTask("Rapikan meja", "Bersihkan kabel", "Rumah", TaskDifficulty.Hard);

        Assert.Equal(0, task.CoinReward);
        Assert.Equal(EconomyAndTaskService.SourceManual, task.Source);
        Assert.Equal(EconomyAndTaskService.StatusPending, task.Status);
        Assert.Null(task.CompletedAt);

        int earned = _service.CompleteTask(task.Id);

        Assert.Equal(0, earned);
        Assert.Equal(0, _service.GetCoinBalance());
        Assert.Empty(_ledger.ListRecent());

        var reloaded = _tasks.GetById(task.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(EconomyAndTaskService.StatusCompleted, reloaded.Status);
        Assert.Equal(_clock.Now, reloaded.CompletedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateTasks_RejectNullOrWhitespaceTitle(string? invalidTitle)
    {
        Assert.ThrowsAny<ArgumentException>(() => _service.CreateManualTask(invalidTitle!));
        Assert.ThrowsAny<ArgumentException>(() =>
            _service.CreateAiTask(invalidTitle!, "desc", "Kerja", TaskDifficulty.Medium, 30));
    }

    [Theory]
    [InlineData(TaskDifficulty.Easy, -5, 10)]
    [InlineData(TaskDifficulty.Easy, 0, 10)]
    [InlineData(TaskDifficulty.Easy, 10, 10)]
    [InlineData(TaskDifficulty.Easy, 24, 24)]
    [InlineData(TaskDifficulty.Easy, 50, 30)]
    [InlineData(TaskDifficulty.Easy, 999, 30)]
    [InlineData(TaskDifficulty.Medium, 0, 25)]
    [InlineData(TaskDifficulty.Medium, 40, 40)]
    [InlineData(TaskDifficulty.Medium, 100, 60)]
    [InlineData(TaskDifficulty.Hard, 0, 50)]
    [InlineData(TaskDifficulty.Hard, 75, 75)]
    [InlineData(TaskDifficulty.Hard, 999, 100)]
    [InlineData((TaskDifficulty)999, -5, 10)]
    [InlineData((TaskDifficulty)999, 999, 100)]
    [InlineData((TaskDifficulty)999, 42, 42)]
    public void ClampAiCoinReward_RespectsDifficultyAndGlobalBounds(
        TaskDifficulty difficulty,
        int suggestedCoins,
        int expectedCoins)
    {
        Assert.Equal(expectedCoins, EconomyAndTaskService.ClampAiCoinReward(difficulty, suggestedCoins));
    }

    [Fact]
    public void CompleteTask_CalledTwiceOnSameAiTask_CreditsOnlyOnce()
    {
        var task = _service.CreateAiTask("Selesaikan modul", "Tulis tes unit", "Kerja", TaskDifficulty.Hard, 80);
        Assert.Equal(EconomyAndTaskService.SourceAi, task.Source);
        Assert.Equal(80, task.CoinReward);

        int firstClaim = _service.CompleteTask(task.Id);
        int secondClaim = _service.CompleteTask(task.Id);

        Assert.Equal(80, firstClaim);
        Assert.Equal(0, secondClaim);
        Assert.Equal(80, _service.GetCoinBalance());

        var entries = _ledger.ListRecent();
        Assert.Single(entries);
        Assert.Equal(80, entries[0].Delta);
        Assert.Equal(CoinLedgerRepository.ReasonAiTask, entries[0].Reason);
        Assert.Equal(task.Id, entries[0].RefId);
    }

    [Fact]
    public void CompleteTask_ReturnsZeroForMissingOrBlankId()
    {
        Assert.Equal(0, _service.CompleteTask("missing-id"));
        Assert.Equal(0, _service.CompleteTask("   "));
        Assert.Equal(0, _service.GetCoinBalance());
        Assert.Empty(_ledger.ListRecent());
    }

    [Fact]
    public void CompleteTask_EnforcesDailyAiCoinCapWithPartialAndZeroRemainder()
    {
        for (int i = 0; i < 4; i++)
        {
            var fullTask = _service.CreateAiTask($"Task {i}", "", "Fokus", TaskDifficulty.Hard, 100);
            Assert.Equal(100, _service.CompleteTask(fullTask.Id));
        }

        var almostCap = _service.CreateAiTask("Task 4", "", "Fokus", TaskDifficulty.Hard, 80);
        Assert.Equal(80, _service.CompleteTask(almostCap.Id));

        var partialCap = _service.CreateAiTask("Task 5", "", "Fokus", TaskDifficulty.Hard, 60);
        Assert.Equal(20, _service.CompleteTask(partialCap.Id));

        var overCap = _service.CreateAiTask("Task 6", "", "Fokus", TaskDifficulty.Hard, 50);
        Assert.Equal(0, _service.CompleteTask(overCap.Id));

        Assert.Equal(EconomyAndTaskService.DailyAiCoinCap, _service.GetCoinBalance());
        Assert.Equal(EconomyAndTaskService.StatusCompleted, _tasks.GetById(overCap.Id)?.Status);
        Assert.Equal(6, _ledger.ListRecent(20).Count);

        _clock.Now = _clock.Now.AddDays(1);
        var nextDayTask = _service.CreateAiTask("Next day task", "", "Fokus", TaskDifficulty.Hard, 50);
        Assert.Equal(50, _service.CompleteTask(nextDayTask.Id));
        Assert.Equal(550, _service.GetCoinBalance());
    }

    [Fact]
    public void GetDailyAiCoinsEarned_RespectsLocalOffsetFiltersReasonAndPositiveDelta()
    {
        var localDay = new DateTimeOffset(2026, 12, 28, 1, 0, 0, TimeSpan.FromHours(7));

        // 2026-12-27T16:59:59Z == 2026-12-27T23:59:59+07:00 (previous local day)
        _ledger.AddEntry(50, CoinLedgerRepository.ReasonAiTask, "prev", new DateTimeOffset(2026, 12, 27, 16, 59, 59, TimeSpan.Zero));
        // 2026-12-27T17:30:00Z == 2026-12-28T00:30:00+07:00 (same local day)
        _ledger.AddEntry(60, CoinLedgerRepository.ReasonAiTask, "curr-1", new DateTimeOffset(2026, 12, 27, 17, 30, 0, TimeSpan.Zero));
        // 2026-12-28T16:59:59Z == 2026-12-28T23:59:59+07:00 (same local day)
        _ledger.AddEntry(40, CoinLedgerRepository.ReasonAiTask, "curr-2", new DateTimeOffset(2026, 12, 28, 16, 59, 59, TimeSpan.Zero));
        // 2026-12-28T17:00:00Z == 2026-12-29T00:00:00+07:00 (next local day)
        _ledger.AddEntry(30, CoinLedgerRepository.ReasonAiTask, "next", new DateTimeOffset(2026, 12, 28, 17, 0, 0, TimeSpan.Zero));
        // Different reason & negative delta should be excluded from daily AI cap sum.
        _ledger.AddEntry(90, CoinLedgerRepository.ReasonStudyBonus, "study", localDay);
        _ledger.AddEntry(-25, CoinLedgerRepository.ReasonAiTask, "reversal", localDay);

        Assert.Equal(100, _ledger.GetDailyAiCoinsEarned(localDay));
        Assert.Equal(245, _ledger.GetBalance());
    }

    [Fact]
    public void DeleteTask_AndListTasks_WorkCorrectly()
    {
        var pending = _service.CreateManualTask("Tugas aktif");
        var completed = _service.CreateManualTask("Tugas selesai");
        _service.CompleteTask(completed.Id);

        var onlyPending = _service.ListTasks(includeCompleted: false);
        Assert.Single(onlyPending);
        Assert.Equal(pending.Id, onlyPending[0].Id);

        Assert.Equal(2, _service.ListTasks(includeCompleted: true).Count);
        Assert.True(_service.DeleteTask(pending.Id));
        Assert.False(_service.DeleteTask(pending.Id));

        var remaining = _service.ListTasks();
        Assert.Single(remaining);
        Assert.Equal(completed.Id, remaining[0].Id);
    }

    [Fact]
    public void TransactionalOverloads_RollBackAtomicallyWhenUncommitted()
    {
        var task = _service.CreateAiTask("Transaksi", "", "Uji", TaskDifficulty.Hard, 70);

        using (var conn = _db.OpenConnection())
        using (var tx = conn.BeginTransaction())
        {
            var fetched = _tasks.GetById(conn, tx, task.Id);
            Assert.NotNull(fetched);
            Assert.True(_tasks.TryMarkCompleted(conn, tx, task.Id, _clock.Now));
            Assert.False(_tasks.TryMarkCompleted(conn, tx, task.Id, _clock.Now));

            _ledger.AddEntry(conn, tx, 70, CoinLedgerRepository.ReasonAiTask, task.Id, _clock.Now);
            Assert.Equal(70, _ledger.GetDailyAiCoinsEarned(conn, tx, _clock.Now));

            tx.Rollback();
        }

        Assert.Equal(EconomyAndTaskService.StatusPending, _tasks.GetById(task.Id)?.Status);
        Assert.Equal(0, _ledger.GetDailyAiCoinsEarned(_clock.Now));
        Assert.Equal(0, _ledger.GetBalance());
    }

    [Fact]
    public async Task CompleteTask_ConcurrentCallsOnSameTask_CreditOnce()
    {
        var task = _service.CreateAiTask("Balapan", "", "Uji", TaskDifficulty.Hard, 100);

        int[] results = await Task.WhenAll(
            Task.Run(() => _service.CompleteTask(task.Id)),
            Task.Run(() => _service.CompleteTask(task.Id)));

        Assert.Equal(100, results.Sum());
        Assert.Equal(1, results.Count(r => r == 100));
        Assert.Equal(1, results.Count(r => r == 0));
        Assert.Equal(100, _service.GetCoinBalance());
        Assert.Single(_ledger.ListRecent());
    }

    [Fact]
    public void CompleteTask_RaisesCoinsAwardedOnlyWhenPositiveCoinsCommitted()
    {
        var awarded = new List<int>();
        _service.CoinsAwarded += (_, coins) => awarded.Add(coins);

        var manual = _service.CreateManualTask("Manual");
        Assert.Equal(0, _service.CompleteTask(manual.Id));
        Assert.Empty(awarded);

        var ai = _service.CreateAiTask("AI", "", "Kerja", TaskDifficulty.Easy, 25);
        Assert.Equal(25, _service.CompleteTask(ai.Id));
        Assert.Equal(0, _service.CompleteTask(ai.Id));
        Assert.Equal([25], awarded);
        Assert.Equal(25, _service.GetCoinBalance());

        for (int i = 0; i < 4; i++)
        {
            var t = _service.CreateAiTask($"Cap {i}", "", "Kerja", TaskDifficulty.Hard, 100);
            _service.CompleteTask(t.Id);
        }

        var partial = _service.CreateAiTask("Partial", "", "Kerja", TaskDifficulty.Hard, 100);
        Assert.Equal(75, _service.CompleteTask(partial.Id));

        var zeroOverCap = _service.CreateAiTask("OverCap", "", "Kerja", TaskDifficulty.Hard, 50);
        Assert.Equal(0, _service.CompleteTask(zeroOverCap.Id));

        Assert.Equal([25, 100, 100, 100, 100, 75], awarded);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_tempDb)) File.Delete(_tempDb);
        if (File.Exists(_tempDb + "-wal")) File.Delete(_tempDb + "-wal");
        if (File.Exists(_tempDb + "-shm")) File.Delete(_tempDb + "-shm");
    }

    private sealed class FakeClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
    }
}
