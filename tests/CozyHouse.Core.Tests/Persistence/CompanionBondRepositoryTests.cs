using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Persistence;

public sealed class CompanionBondRepositoryTests : IDisposable
{
    private readonly string _tempDb = Path.Combine(Path.GetTempPath(), $"cozyhouse_bond_{Guid.NewGuid():N}.db");
    private readonly HouseDatabase _db;
    private readonly CompanionBondRepository _repo;

    public CompanionBondRepositoryTests()
    {
        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
        _repo = new CompanionBondRepository(_db);
    }

    [Fact]
    public void Load_ReturnsDefaultLevelOneState()
    {
        CompanionBondState state = _repo.Load();

        Assert.Equal(0, state.BondPoints);
        Assert.Equal(1, state.BondLevel);
        Assert.Equal("Kenalan Baru", state.BondTitle);
        Assert.Equal("Hangat", state.Mood);
        Assert.Equal(0, state.CurrentStreakDays);
        Assert.Null(state.LastActiveDate);
        Assert.Equal(0, state.TotalHeadpats);
        Assert.Equal(0, state.TotalChats);
    }

    [Fact]
    public void RecordInteraction_AwardsExpectedPointsCountersAndMoods()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.FromHours(7));

        CompanionBondState afterHeadpat = _repo.RecordInteraction(CompanionBondKind.Headpat, now);
        Assert.Equal(2, afterHeadpat.BondPoints);
        Assert.Equal(1, afterHeadpat.TotalHeadpats);
        Assert.Equal(0, afterHeadpat.TotalChats);
        Assert.Equal("Senang", afterHeadpat.Mood);

        CompanionBondState afterChat = _repo.RecordInteraction(CompanionBondKind.Chat, now);
        Assert.Equal(5, afterChat.BondPoints);
        Assert.Equal(1, afterChat.TotalHeadpats);
        Assert.Equal(1, afterChat.TotalChats);
        Assert.Equal("Ramah", afterChat.Mood);

        CompanionBondState afterFocus = _repo.RecordInteraction(CompanionBondKind.FocusCompleted, now);
        Assert.Equal(10, afterFocus.BondPoints);
        Assert.Equal("Bangga", afterFocus.Mood);

        CompanionBondState afterTask = _repo.RecordInteraction(CompanionBondKind.TaskCompleted, now);
        Assert.Equal(14, afterTask.BondPoints);
        Assert.Equal("Semangat", afterTask.Mood);

        CompanionBondState afterBook = _repo.RecordInteraction(CompanionBondKind.BookFinished, now);
        Assert.Equal(22, afterBook.BondPoints);
        Assert.Equal("Terinspirasi", afterBook.Mood);
        Assert.Equal(1, afterBook.BondLevel);

        // One more chat (+3) crosses 25 points -> Level 2
        CompanionBondState leveled = _repo.RecordInteraction(CompanionBondKind.Chat, now);
        Assert.Equal(25, leveled.BondPoints);
        Assert.Equal(2, leveled.BondLevel);
        Assert.Equal("Teman Hangat", leveled.BondTitle);
        Assert.Equal(2, leveled.TotalChats);

        // Persisted reload matches
        Assert.Equal(leveled, _repo.Load());
    }

    [Fact]
    public void DailyLogin_UpdatesStreakOncePerLocalDay_AndResetsAfterGap()
    {
        var day1 = new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.FromHours(7));

        CompanionBondState login1 = _repo.RecordInteraction(CompanionBondKind.DailyLogin, day1);
        Assert.Equal(3, login1.BondPoints);
        Assert.Equal(1, login1.CurrentStreakDays);
        Assert.Equal("2026-12-20", login1.LastActiveDate);

        // Headpat on day 1 before second login check must not break or duplicate daily login
        _repo.RecordInteraction(CompanionBondKind.Headpat, day1.AddHours(2));
        CompanionBondState login1Repeat = _repo.RecordInteraction(CompanionBondKind.DailyLogin, day1.AddHours(5));
        Assert.Equal(5, login1Repeat.BondPoints);
        Assert.Equal(1, login1Repeat.CurrentStreakDays);

        // Consecutive day 2
        var day2 = day1.AddDays(1);
        CompanionBondState login2 = _repo.RecordInteraction(CompanionBondKind.DailyLogin, day2);
        Assert.Equal(8, login2.BondPoints);
        Assert.Equal(2, login2.CurrentStreakDays);
        Assert.Equal("2026-12-21", login2.LastActiveDate);

        // Skip day 3 -> day 4 resets streak to 1
        var day4 = day1.AddDays(3);
        CompanionBondState login4 = _repo.RecordInteraction(CompanionBondKind.DailyLogin, day4);
        Assert.Equal(11, login4.BondPoints);
        Assert.Equal(1, login4.CurrentStreakDays);
        Assert.Equal("2026-12-23", login4.LastActiveDate);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(24, 1)]
    [InlineData(25, 2)]
    [InlineData(50, 3)]
    [InlineData(100, 5)]
    [InlineData(225, 10)]
    [InlineData(999, 10)]
    public void CalculateBondLevel_AndTitles_CoverRangeOneToTen(int points, int expectedLevel)
    {
        int level = CompanionBondRepository.CalculateBondLevel(points);
        Assert.Equal(expectedLevel, level);
        Assert.False(string.IsNullOrWhiteSpace(CompanionBondRepository.GetBondTitle(level)));
    }

    [Fact]
    public void DailyLogin_SevenDayStreakSetsCheerfulMood()
    {
        var start = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(7));
        CompanionBondState latest = _repo.Load();
        for (int i = 0; i < 7; i++)
        {
            latest = _repo.RecordInteraction(CompanionBondKind.DailyLogin, start.AddDays(i));
        }

        Assert.Equal(7, latest.CurrentStreakDays);
        Assert.Equal(21, latest.BondPoints);
        Assert.Equal("Ceria", latest.Mood);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_tempDb)) File.Delete(_tempDb);
        if (File.Exists(_tempDb + "-wal")) File.Delete(_tempDb + "-wal");
        if (File.Exists(_tempDb + "-shm")) File.Delete(_tempDb + "-shm");
    }
}
