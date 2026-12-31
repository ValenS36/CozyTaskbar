using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Productivity;

public sealed class StudyTimerServiceTests : IDisposable
{
    private readonly string _tempDb = Path.Combine(Path.GetTempPath(), $"cozyhouse_study_{Guid.NewGuid():N}.db");
    private readonly HouseDatabase _db;
    private readonly StudySessionRepository _sessions;
    private readonly CoinLedgerRepository _ledger;
    private readonly FakeClock _clock;
    private readonly List<bool> _focusModeCalls = [];
    private readonly StudyTimerService _service;

    public StudyTimerServiceTests()
    {
        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
        _sessions = new StudySessionRepository(_db);
        _ledger = new CoinLedgerRepository(_db);
        _clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(7)));
        _service = new StudyTimerService(_clock, _sessions, _ledger, _focusModeCalls.Add);
    }

    [Fact]
    public void Presets_MatchSpecValues()
    {
        Assert.Equal(4, StudyTimerService.Presets.Count);

        var pomodoro = StudyTimerService.Presets.Single(p => p.Technique == StudyTechnique.Pomodoro);
        Assert.Equal("Pomodoro", pomodoro.DisplayName);
        Assert.Equal(25, pomodoro.FocusMinutes);
        Assert.Equal(5, pomodoro.BreakMinutes);
        Assert.False(pomodoro.IsCountUp);

        var rule5217 = StudyTimerService.Presets.Single(p => p.Technique == StudyTechnique.Rule5217);
        Assert.Equal("52/17", rule5217.DisplayName);
        Assert.Equal(52, rule5217.FocusMinutes);
        Assert.Equal(17, rule5217.BreakMinutes);
        Assert.False(rule5217.IsCountUp);

        var deepWork = StudyTimerService.Presets.Single(p => p.Technique == StudyTechnique.DeepWork);
        Assert.Equal("Deep Work", deepWork.DisplayName);
        Assert.Equal(50, deepWork.FocusMinutes);
        Assert.Equal(10, deepWork.BreakMinutes);
        Assert.False(deepWork.IsCountUp);

        var flowtime = StudyTimerService.Presets.Single(p => p.Technique == StudyTechnique.Flowtime);
        Assert.Equal("Flowtime", flowtime.DisplayName);
        Assert.Equal(0, flowtime.FocusMinutes);
        Assert.Equal(0, flowtime.BreakMinutes);
        Assert.True(flowtime.IsCountUp);
    }

    [Theory]
    [InlineData(-10, 0, 1)]
    [InlineData(0, 0, 1)]
    [InlineData(4, 0, 1)]
    [InlineData(5, 1, 1)]
    [InlineData(9, 1, 1)]
    [InlineData(25, 5, 5)]
    [InlineData(33, 6, 6)]
    [InlineData(50, 10, 10)]
    public void StaticCalculators_FloorCoinsAndClampFlowtimeBreak(
        int actualMinutes,
        int expectedCoins,
        int expectedBreakMinutes)
    {
        Assert.Equal(expectedCoins, StudyTimerService.CalculateFocusCoins(actualMinutes));
        Assert.Equal(expectedBreakMinutes, StudyTimerService.CalculateFlowtimeBreakMinutes(actualMinutes));
    }

    [Fact]
    public void StartFocus_Pomodoro_CompletesAt25Minutes_PersistsSessionAndCreditsCoins()
    {
        var completedRecords = new List<StudySessionRecord>();
        _service.FocusCompleted += (_, record) => completedRecords.Add(record);

        var startedAt = _clock.Now;
        _service.StartFocus(StudyTechnique.Pomodoro);
        Assert.Equal([true], _focusModeCalls);

        _clock.Now = startedAt.AddMinutes(10);
        var midSnapshot = _service.Tick();
        Assert.Equal(StudyPhase.Focus, midSnapshot.Phase);
        Assert.Equal(TimeSpan.FromMinutes(10), midSnapshot.Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(15), midSnapshot.Remaining);
        Assert.Empty(completedRecords);

        _clock.Now = startedAt.AddMinutes(25);
        var doneSnapshot = _service.Tick();
        Assert.Equal(StudyPhase.Completed, doneSnapshot.Phase);
        Assert.Equal(TimeSpan.FromMinutes(25), doneSnapshot.Elapsed);
        Assert.Equal(TimeSpan.Zero, doneSnapshot.Remaining);
        Assert.Equal([true, false], _focusModeCalls);

        var completed = Assert.Single(completedRecords);
        Assert.Equal(StudyTechnique.Pomodoro, completed.Technique);
        Assert.Equal(25, completed.PlannedMinutes);
        Assert.Equal(25, completed.ActualMinutes);
        Assert.Equal(5, completed.CoinsEarned);
        Assert.Equal(startedAt, completed.StartedAt);
        Assert.Equal(_clock.Now, completed.EndedAt);

        var savedSessions = _sessions.ListRecent();
        Assert.Single(savedSessions);
        Assert.Equal(completed, savedSessions[0]);

        var ledgerEntries = _ledger.ListRecent();
        Assert.Single(ledgerEntries);
        Assert.Equal(5, ledgerEntries[0].Delta);
        Assert.Equal(CoinLedgerRepository.ReasonStudyBonus, ledgerEntries[0].Reason);
        Assert.Equal(completed.Id, ledgerEntries[0].RefId);

        // Subsequent ticks must not emit duplicate events or rows.
        _clock.Now = _clock.Now.AddMinutes(5);
        var repeated = _service.Tick();
        Assert.Equal(StudyPhase.Completed, repeated.Phase);
        Assert.Single(completedRecords);
        Assert.Single(_sessions.ListRecent());
        Assert.Single(_ledger.ListRecent());
    }

    [Fact]
    public void StartFocus_Pomodoro_OvershootAfterSleep_CapsActualMinutesToPlanned()
    {
        var startedAt = _clock.Now;
        _service.StartFocus(StudyTechnique.Pomodoro);

        _clock.Now = startedAt.AddMinutes(40);
        var snapshot = _service.Tick();

        Assert.Equal(StudyPhase.Completed, snapshot.Phase);
        Assert.Equal(TimeSpan.FromMinutes(25), snapshot.Elapsed);
        Assert.Equal(TimeSpan.Zero, snapshot.Remaining);

        var saved = Assert.Single(_sessions.ListRecent());
        Assert.Equal(25, saved.PlannedMinutes);
        Assert.Equal(25, saved.ActualMinutes);
        Assert.Equal(5, saved.CoinsEarned);
        Assert.Equal(5, _ledger.GetBalance());
    }

    [Fact]
    public void PauseAndResume_DoesNotAccumulatePausedTime()
    {
        var startedAt = _clock.Now;
        _service.StartFocus(StudyTechnique.Pomodoro);

        _clock.Now = startedAt.AddMinutes(10);
        _service.Pause();

        _clock.Now = _clock.Now.AddMinutes(10);
        var pausedSnapshot = _service.Tick();
        Assert.Equal(StudyPhase.Paused, pausedSnapshot.Phase);
        Assert.Equal(TimeSpan.FromMinutes(10), pausedSnapshot.Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(15), pausedSnapshot.Remaining);

        _service.Resume();
        _clock.Now = _clock.Now.AddMinutes(14);
        var resumedSnapshot = _service.Tick();
        Assert.Equal(StudyPhase.Focus, resumedSnapshot.Phase);
        Assert.Equal(TimeSpan.FromMinutes(24), resumedSnapshot.Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(1), resumedSnapshot.Remaining);

        _clock.Now = _clock.Now.AddMinutes(1);
        var doneSnapshot = _service.Tick();
        Assert.Equal(StudyPhase.Completed, doneSnapshot.Phase);

        var saved = Assert.Single(_sessions.ListRecent());
        Assert.Equal(25, saved.PlannedMinutes);
        Assert.Equal(25, saved.ActualMinutes);
        Assert.Equal(5, saved.CoinsEarned);
    }

    [Fact]
    public void Flowtime_CountsUp_AndStopAndSaveFocusPersistsCoinsAndBreakMinutes()
    {
        StudySessionRecord? eventRecord = null;
        _service.FocusCompleted += (_, record) => eventRecord = record;

        var startedAt = _clock.Now;
        _service.StartFocus(StudyTechnique.Flowtime);

        _clock.Now = startedAt.AddMinutes(33);
        var runningSnapshot = _service.Tick();
        Assert.Equal(StudyPhase.Focus, runningSnapshot.Phase);
        Assert.True(runningSnapshot.IsCountUp);
        Assert.Equal(TimeSpan.FromMinutes(33), runningSnapshot.Elapsed);
        Assert.Equal(TimeSpan.Zero, runningSnapshot.Remaining);
        Assert.Empty(_sessions.ListRecent());

        var saved = _service.StopAndSaveFocus();
        Assert.NotNull(saved);
        Assert.Equal(saved, eventRecord);
        Assert.Equal(StudyTechnique.Flowtime, saved.Technique);
        Assert.Equal(0, saved.PlannedMinutes);
        Assert.Equal(33, saved.ActualMinutes);
        Assert.Equal(6, saved.CoinsEarned);
        Assert.Equal([true, false], _focusModeCalls);

        var afterSnapshot = _service.GetSnapshot();
        Assert.Equal(StudyPhase.Completed, afterSnapshot.Phase);
        Assert.Equal(6, afterSnapshot.PlannedBreakMinutes);

        var ledgerEntry = Assert.Single(_ledger.ListRecent());
        Assert.Equal(6, ledgerEntry.Delta);
        Assert.Equal(CoinLedgerRepository.ReasonStudyBonus, ledgerEntry.Reason);
        Assert.Equal(saved.Id, ledgerEntry.RefId);
    }

    [Fact]
    public void StopAndSaveFocus_UnderFiveMinutes_SavesZeroCoinsAndSkipsLedger()
    {
        _service.StartFocus(StudyTechnique.Flowtime);
        _clock.Now = _clock.Now.AddMinutes(3);

        var saved = _service.StopAndSaveFocus();

        Assert.NotNull(saved);
        Assert.Equal(3, saved.ActualMinutes);
        Assert.Equal(0, saved.CoinsEarned);
        Assert.Equal(1, _service.GetSnapshot().PlannedBreakMinutes);
        Assert.Equal([true, false], _focusModeCalls);

        var stored = Assert.Single(_sessions.ListRecent());
        Assert.Equal(0, stored.CoinsEarned);
        Assert.Empty(_ledger.ListRecent());
    }

    [Fact]
    public void StopAndSaveFocus_WhenPaused_SavesAccumulatedFocus()
    {
        _service.StartFocus(StudyTechnique.DeepWork);
        _clock.Now = _clock.Now.AddMinutes(12);
        _service.Pause();
        _clock.Now = _clock.Now.AddMinutes(20);

        var saved = _service.StopAndSaveFocus();

        Assert.NotNull(saved);
        Assert.Equal(50, saved.PlannedMinutes);
        Assert.Equal(12, saved.ActualMinutes);
        Assert.Equal(2, saved.CoinsEarned);
        Assert.Equal([true, false], _focusModeCalls);
        Assert.Equal(2, _ledger.GetBalance());
    }

    [Fact]
    public void StopAndSaveFocus_ReturnsNullWhenIdleCompletedOrBreak()
    {
        Assert.Null(_service.StopAndSaveFocus());

        _service.StartFocus(StudyTechnique.Pomodoro);
        _clock.Now = _clock.Now.AddMinutes(25);
        _service.Tick();
        Assert.Equal(StudyPhase.Completed, _service.GetSnapshot().Phase);
        Assert.Null(_service.StopAndSaveFocus());

        _service.StartBreak();
        Assert.Equal(StudyPhase.Break, _service.GetSnapshot().Phase);
        // Pause during break must be ignored so break cannot masquerade as paused focus.
        _service.Pause();
        Assert.Equal(StudyPhase.Break, _service.GetSnapshot().Phase);
        Assert.Null(_service.StopAndSaveFocus());
    }

    [Fact]
    public void BackwardClockSkew_ClampsNegativeSegmentDeltaToZero()
    {
        var startedAt = _clock.Now;
        _service.StartFocus(StudyTechnique.Pomodoro);

        _clock.Now = startedAt.AddMinutes(-5);
        var skewedSnapshot = _service.Tick();
        Assert.Equal(StudyPhase.Focus, skewedSnapshot.Phase);
        Assert.Equal(TimeSpan.Zero, skewedSnapshot.Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(25), skewedSnapshot.Remaining);

        _clock.Now = startedAt.AddMinutes(10);
        _service.Pause();
        Assert.Equal(TimeSpan.FromMinutes(10), _service.GetSnapshot().Elapsed);

        _service.Resume();
        _clock.Now = _clock.Now.AddMinutes(-3);
        var skewedAfterResume = _service.Tick();
        Assert.Equal(TimeSpan.FromMinutes(10), skewedAfterResume.Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(15), skewedAfterResume.Remaining);
    }

    [Fact]
    public void StartBreak_UsesPlannedOrOverride_AndFiresBreakCompletedOnce()
    {
        int breakCompletedCount = 0;
        _service.BreakCompleted += (_, _) => breakCompletedCount++;

        // Calling StartBreak while in Focus turns off character focus mode.
        _service.StartFocus(StudyTechnique.Pomodoro);
        _service.StartBreak(overrideMinutes: 7);
        Assert.Equal([true, false], _focusModeCalls);

        var startSnapshot = _service.GetSnapshot();
        Assert.Equal(StudyPhase.Break, startSnapshot.Phase);
        Assert.Equal(7, startSnapshot.PlannedBreakMinutes);
        Assert.Equal(TimeSpan.FromMinutes(7), startSnapshot.Remaining);
        Assert.False(startSnapshot.IsCountUp);

        _clock.Now = _clock.Now.AddMinutes(7);
        var doneSnapshot = _service.Tick();
        Assert.Equal(StudyPhase.Completed, doneSnapshot.Phase);
        Assert.Equal(TimeSpan.Zero, doneSnapshot.Remaining);
        Assert.Equal(1, breakCompletedCount);

        _clock.Now = _clock.Now.AddMinutes(2);
        _service.Tick();
        Assert.Equal(1, breakCompletedCount);
    }

    [Fact]
    public void StartBreak_DuringFocusWithAtLeastOneMinute_PersistsSessionBeforeBreakAndClearsFocusModeOnce()
    {
        var completed = new List<StudySessionRecord>();
        _service.FocusCompleted += (_, rec) => completed.Add(rec);

        _service.StartFocus(StudyTechnique.Pomodoro);
        _clock.Now = _clock.Now.AddMinutes(10);

        _service.StartBreak();

        Assert.Equal([true, false], _focusModeCalls);
        var rec = Assert.Single(completed);
        Assert.Equal(10, rec.ActualMinutes);
        Assert.Equal(2, rec.CoinsEarned);
        Assert.Single(_sessions.ListRecent());
        Assert.Equal(2, _ledger.GetBalance());

        StudyTimerSnapshot snap = _service.GetSnapshot();
        Assert.Equal(StudyPhase.Break, snap.Phase);
        Assert.Equal(5, snap.PlannedBreakMinutes);
    }

    [Fact]
    public void StartBreak_DuringPausedFlowtime_PersistsElapsedAndUsesComputedBreakMinutes()
    {
        var completed = new List<StudySessionRecord>();
        _service.FocusCompleted += (_, rec) => completed.Add(rec);

        _service.StartFocus(StudyTechnique.Flowtime);
        _clock.Now = _clock.Now.AddMinutes(12);
        _service.Pause();
        _clock.Now = _clock.Now.AddMinutes(5);

        _service.StartBreak();

        Assert.Equal([true, false], _focusModeCalls);
        var rec = Assert.Single(completed);
        Assert.Equal(12, rec.ActualMinutes);
        Assert.Equal(2, rec.CoinsEarned);
        Assert.Equal(StudyPhase.Break, _service.GetSnapshot().Phase);
        Assert.Equal(2, _service.GetSnapshot().PlannedBreakMinutes);
    }

    [Fact]
    public void StartBreak_DuringFocusUnderOneMinute_SkipsSessionPersistButClearsFocusModeOnce()
    {
        int completedCount = 0;
        _service.FocusCompleted += (_, _) => completedCount++;

        _service.StartFocus(StudyTechnique.Pomodoro);
        _clock.Now = _clock.Now.AddSeconds(45);

        _service.StartBreak(overrideMinutes: 3);

        Assert.Equal([true, false], _focusModeCalls);
        Assert.Equal(0, completedCount);
        Assert.Empty(_sessions.ListRecent());
        Assert.Empty(_ledger.ListRecent());
        Assert.Equal(StudyPhase.Break, _service.GetSnapshot().Phase);
        Assert.Equal(3, _service.GetSnapshot().PlannedBreakMinutes);
    }

    [Fact]
    public void GetTotalFocusMinutesToday_SumsOnlyMatchingLocalDay_AndListRecentHonorsLimit()
    {
        var localDay = new DateTimeOffset(2026, 12, 28, 1, 0, 0, TimeSpan.FromHours(7));

        // 2026-12-27T16:59:59Z == 2026-12-27T23:59:59+07:00 (previous local day)
        _sessions.Insert(new StudySessionRecord(
            "prev",
            StudyTechnique.Pomodoro,
            25,
            25,
            5,
            new DateTimeOffset(2026, 12, 27, 16, 59, 59, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 27, 17, 24, 59, TimeSpan.Zero)));

        // 2026-12-27T17:30:00Z == 2026-12-28T00:30:00+07:00 (same local day)
        _sessions.Insert(new StudySessionRecord(
            "curr-1",
            StudyTechnique.Flowtime,
            0,
            33,
            6,
            new DateTimeOffset(2026, 12, 27, 17, 30, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 27, 18, 3, 0, TimeSpan.Zero)));

        // 2026-12-28T16:59:59Z == 2026-12-28T23:59:59+07:00 (same local day)
        _sessions.Insert(new StudySessionRecord(
            "curr-2",
            StudyTechnique.DeepWork,
            50,
            50,
            10,
            new DateTimeOffset(2026, 12, 28, 16, 59, 59, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 28, 17, 49, 59, TimeSpan.Zero)));

        // 2026-12-28T17:00:00Z == 2026-12-29T00:00:00+07:00 (next local day)
        _sessions.Insert(new StudySessionRecord(
            "next",
            StudyTechnique.Rule5217,
            52,
            52,
            10,
            new DateTimeOffset(2026, 12, 28, 17, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 28, 17, 52, 0, TimeSpan.Zero)));

        Assert.Equal(83, _sessions.GetTotalFocusMinutesToday(localDay));
        Assert.Empty(_sessions.ListRecent(0));

        var recent = _sessions.ListRecent(2);
        Assert.Equal(2, recent.Count);
        Assert.Equal("next", recent[0].Id);
        Assert.Equal("curr-2", recent[1].Id);
    }

    [Fact]
    public void CompleteFocus_RollsBackSessionWhenCoinLedgerInsertFails_AndRecoversWithoutDuplicate()
    {
        using (var connection = _db.OpenConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TRIGGER fail_coin_ledger_insert
                BEFORE INSERT ON coin_ledger
                BEGIN
                    SELECT RAISE(ABORT, 'simulated ledger failure');
                END;
                """;
            cmd.ExecuteNonQuery();
        }

        int focusCompletedCount = 0;
        _service.FocusCompleted += (_, _) => focusCompletedCount++;

        var startedAt = _clock.Now;
        _service.StartFocus(StudyTechnique.Pomodoro);
        _clock.Now = startedAt.AddMinutes(25);

        Assert.Throws<SqliteException>(() => _service.Tick());

        Assert.Empty(_sessions.ListRecent());
        Assert.Empty(_ledger.ListRecent());
        Assert.Equal(StudyPhase.Focus, _service.GetSnapshot().Phase);
        Assert.Equal([true], _focusModeCalls);
        Assert.Equal(0, focusCompletedCount);

        using (var connection = _db.OpenConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "DROP TRIGGER fail_coin_ledger_insert;";
            cmd.ExecuteNonQuery();
        }

        var recovered = _service.Tick();
        Assert.Equal(StudyPhase.Completed, recovered.Phase);
        Assert.Equal([true, false], _focusModeCalls);
        Assert.Equal(1, focusCompletedCount);

        var saved = Assert.Single(_sessions.ListRecent());
        var ledgerEntry = Assert.Single(_ledger.ListRecent());
        Assert.Equal(5, ledgerEntry.Delta);
        Assert.Equal(CoinLedgerRepository.ReasonStudyBonus, ledgerEntry.Reason);
        Assert.Equal(saved.Id, ledgerEntry.RefId);
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(45, 10, 45, 10)]
    [InlineData(999, 999, 180, 60)]
    public void StartCustomFocus_ClampsDurationsAndRaisesFocusStarted(
        int inputFocus,
        int inputBreak,
        int expectedFocus,
        int expectedBreak)
    {
        StudyTechnique? fired = null;
        _service.FocusStarted += (_, t) => fired = t;

        _service.StartCustomFocus(inputFocus, inputBreak);

        Assert.NotNull(fired);
        Assert.Equal([true], _focusModeCalls);

        StudyTimerSnapshot snap = _service.GetSnapshot();
        Assert.Equal(StudyPhase.Focus, snap.Phase);
        Assert.Equal(expectedFocus, snap.PlannedFocusMinutes);
        Assert.Equal(expectedBreak, snap.PlannedBreakMinutes);
        Assert.False(snap.IsCountUp);
    }

    [Fact]
    public void GetWeeklyFocusStats_ComputesLast7DaysMinutesAndConsecutiveStreak()
    {
        var now = new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.FromHours(7));

        void AddSession(string id, int daysAgo, int minutes) =>
            _sessions.Insert(new StudySessionRecord(
                id,
                StudyTechnique.Pomodoro,
                minutes,
                minutes,
                minutes / 5,
                now.AddDays(-daysAgo),
                now.AddDays(-daysAgo).AddMinutes(minutes)));

        // Outside 7-day window (7 days ago = day 8 including today)
        AddSession("old", 7, 100);
        // Inside 7-day window, gap at daysAgo=3
        AddSession("d6", 6, 20);
        AddSession("d2", 2, 25);
        AddSession("d1", 1, 30);
        AddSession("d0", 0, 40);

        (int last7DaysMinutes, int studyStreakDays) = _sessions.GetWeeklyFocusStats(now);
        Assert.Equal(115, last7DaysMinutes); // 20 + 25 + 30 + 40
        Assert.Equal(3, studyStreakDays); // d0, d1, d2

        // If queried with no session today (now = tomorrow morning), streak stays 3 from yesterday.
        (int tomorrowMinutes, int tomorrowStreak) = _sessions.GetWeeklyFocusStats(now.AddDays(1));
        Assert.Equal(95, tomorrowMinutes); // d2(25) + d1(30) + d0(40)
        Assert.Equal(3, tomorrowStreak);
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
