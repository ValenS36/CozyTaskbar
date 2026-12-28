using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Persistence;

public sealed class RepositoriesTests : IDisposable
{
    private readonly string _tempDb = Path.Combine(Path.GetTempPath(), $"cozyhouse_repo_{Guid.NewGuid():N}.db");
    private readonly HouseDatabase _db;

    public RepositoriesTests()
    {
        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
    }

    [Fact]
    public void SettingsRepository_ReturnsDefaultsWhenTableIsEmpty()
    {
        var loaded = new SettingsRepository(_db).Load();
        Assert.Equal(new OverlaySettings(0, 0, false, 2, RoomId.Bedroom, "starter"), loaded);
    }

    [Fact]
    public void SettingsRepository_RoundTripsValidSettings()
    {
        var repo = new SettingsRepository(_db);
        var expected = new OverlaySettings(120, 400, true, 3, RoomId.Kitchen, "starter");
        repo.Save(expected);
        Assert.Equal(expected, repo.Load());
    }

    [Fact]
    public void SettingsRepository_SanitizesCorruptScaleAndRoom()
    {
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT OR REPLACE INTO settings (key, value) VALUES
                ('window_scale', '99'),
                ('start_room', 'invalid_room'),
                ('window_x', 'not-a-number');
                """;
            cmd.ExecuteNonQuery();
        }

        var loaded = new SettingsRepository(_db).Load();
        Assert.Equal(2, loaded.Scale);
        Assert.Equal(RoomId.Bedroom, loaded.StartRoom);
        Assert.False(loaded.HasSavedPosition);
    }

    [Theory]
    [InlineData("NaN", "100")]
    [InlineData("Infinity", "100")]
    [InlineData("-Infinity", "100")]
    [InlineData("100", "NaN")]
    [InlineData("100", "Infinity")]
    [InlineData("100", "bad")]
    public void SettingsRepository_RejectsNonFiniteOrCorruptCoordinates(string rawX, string rawY)
    {
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT OR REPLACE INTO settings (key, value) VALUES
                ('has_saved_position', 'true'),
                ('window_x', $x),
                ('window_y', $y);
                """;
            cmd.Parameters.AddWithValue("$x", rawX);
            cmd.Parameters.AddWithValue("$y", rawY);
            cmd.ExecuteNonQuery();
        }

        var loaded = new SettingsRepository(_db).Load();
        Assert.False(loaded.HasSavedPosition);
        Assert.Equal(0, loaded.WindowX);
        Assert.Equal(0, loaded.WindowY);
    }

    [Fact]
    public void SettingsRepository_MissingCoordinateClearsHasSavedPosition()
    {
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT OR REPLACE INTO settings (key, value) VALUES
                ('has_saved_position', 'true'),
                ('window_x', '120');
                """;
            cmd.ExecuteNonQuery();
        }

        var loaded = new SettingsRepository(_db).Load();
        Assert.False(loaded.HasSavedPosition);
        Assert.Equal(0, loaded.WindowX);
        Assert.Equal(0, loaded.WindowY);
    }

    [Fact]
    public void CharacterStateRepository_RoundTripsValidState()
    {
        var repo = new CharacterStateRepository(_db);
        var timestamp = new DateTimeOffset(2026, 12, 27, 8, 15, 30, TimeSpan.FromHours(7));
        var expected = new CharacterState("raiden-mei", RoomId.Garden, CharacterFsmState.TendGarden, 210.5f, timestamp);
        repo.Save(expected);
        Assert.Equal(expected, repo.Load());
    }

    [Fact]
    public void CharacterStateRepository_ClampsOutOfRangePositionAndUnknownEnums()
    {
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                UPDATE character_state
                SET current_room_id = 'dungeon', fsm_state = 'Flying', pos_x = 9999.0
                WHERE id = 1;
                """;
            cmd.ExecuteNonQuery();
        }

        var state = new CharacterStateRepository(_db).Load();
        Assert.Equal(RoomId.Bedroom, state.CurrentRoomId);
        Assert.Equal(CharacterFsmState.Idle, state.FsmState);
        Assert.Equal(316f, state.PosX);
    }

    [Theory]
    [InlineData(-100.0, 24f)]
    [InlineData(0.0, 24f)]
    [InlineData("NaN", 170f)]
    [InlineData("Infinity", 170f)]
    [InlineData("-Infinity", 170f)]
    [InlineData(1e40, 316f)]
    [InlineData("corrupt", 170f)]
    public void CharacterStateRepository_SanitizesPositionAndNumericEnumValues(object rawPosX, float expectedPosX)
    {
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                UPDATE character_state
                SET fsm_state = '999', pos_x = $posX, active_character_id = '   '
                WHERE id = 1;
                """;
            cmd.Parameters.AddWithValue("$posX", rawPosX);
            cmd.ExecuteNonQuery();
        }

        var state = new CharacterStateRepository(_db).Load();
        Assert.Equal("starter", state.ActiveCharacterId);
        Assert.Equal(CharacterFsmState.Idle, state.FsmState);
        Assert.Equal(expectedPosX, state.PosX);
        Assert.InRange(state.PosX, 24f, 316f);
    }

    [Fact]
    public void SettingsRepository_SaveSanitizesNonFiniteCoordinates()
    {
        var repo = new SettingsRepository(_db);
        repo.Save(new OverlaySettings(double.NaN, double.PositiveInfinity, true, 99, RoomId.Living, "   "));

        var loaded = repo.Load();
        Assert.Equal(new OverlaySettings(0, 0, false, 2, RoomId.Living, "starter"), loaded);
    }

    [Fact]
    public void CharacterStateRepository_SaveSanitizesNonFinitePositionAndBlankCharacterId()
    {
        var repo = new CharacterStateRepository(_db);
        var timestamp = new DateTimeOffset(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
        repo.Save(new CharacterState("   ", RoomId.Kitchen, CharacterFsmState.Cook, float.NaN, timestamp));

        var loaded = repo.Load();
        Assert.Equal(new CharacterState("starter", RoomId.Kitchen, CharacterFsmState.Cook, 170f, timestamp), loaded);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_tempDb)) File.Delete(_tempDb);
        if (File.Exists(_tempDb + "-wal")) File.Delete(_tempDb + "-wal");
        if (File.Exists(_tempDb + "-shm")) File.Delete(_tempDb + "-shm");
    }
}
