using CozyHouse.Core.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Persistence;

public sealed class HouseDatabaseTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cozyhouse_test_{Guid.NewGuid():N}");
    private readonly string _tempDb;

    public HouseDatabaseTests()
    {
        _tempDb = Path.Combine(_tempDir, "nested", "cozyhouse.db");
    }

    [Fact]
    public void Initialize_CreatesAllThirteenSpecTablesAndIsIdempotent()
    {
        var db = new HouseDatabase(_tempDb);
        db.Initialize();
        db.Initialize();

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';";
        var tables = new HashSet<string>();
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read()) tables.Add(reader.GetString(0));
        }

        string[] expected =
        [
            "settings", "rooms", "shop_catalog", "inventory_items",
            "placed_items", "character_state", "tasks", "coin_ledger",
            "study_sessions", "notes", "books", "chat_messages", "companion_bond"
        ];
        foreach (var table in expected) Assert.Contains(table, tables);
        Assert.Equal(13, tables.Count);

        cmd.CommandText = "SELECT COUNT(*) FROM rooms;";
        Assert.Equal(4L, (long)cmd.ExecuteScalar()!);

        cmd.CommandText = "SELECT COUNT(*) FROM character_state;";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);

        cmd.CommandText = "SELECT COUNT(*) FROM companion_bond;";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
    }

    [Fact]
    public void Initialize_EnablesWalModeAndMatchesSpecColumns()
    {
        var db = new HouseDatabase(_tempDb);
        db.Initialize();

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", (string)cmd.ExecuteScalar()!, ignoreCase: true);

        var expectedColumns = new Dictionary<string, string[]>
        {
            ["settings"] = ["key", "value"],
            ["rooms"] = ["id", "name", "theme_id", "sort_order"],
            ["shop_catalog"] = ["item_id", "name", "room_scope", "layer", "price_coins", "sprite_key", "is_default"],
            ["inventory_items"] = ["item_id", "quantity", "acquired_at"],
            ["placed_items"] = ["id", "room_id", "item_id", "slot_id", "layer", "pos_x", "pos_y", "z_index"],
            ["character_state"] = ["id", "active_character_id", "current_room_id", "fsm_state", "pos_x", "updated_at"],
            ["tasks"] = ["id", "title", "description", "category", "difficulty", "coin_reward", "status", "source", "created_at", "completed_at"],
            ["coin_ledger"] = ["id", "delta", "reason", "ref_id", "created_at"],
            ["study_sessions"] = ["id", "technique", "planned_minutes", "actual_minutes", "coins_earned", "started_at", "ended_at"],
            ["notes"] = ["id", "title", "folder", "tags_json", "file_path", "updated_at"],
            ["books"] = ["id", "title", "author", "category", "target_path", "is_url", "cover_path", "status", "current_page", "total_pages", "updated_at"],
            ["chat_messages"] = ["id", "character_id", "role", "content", "created_at"],
            ["companion_bond"] = ["id", "bond_points", "current_streak_days", "last_active_date", "total_headpats", "total_chats", "mood", "updated_at"]
        };

        foreach (var (table, cols) in expectedColumns)
        {
            cmd.CommandText = $"PRAGMA table_info({table});";
            var actualCols = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) actualCols.Add(reader.GetString(1));
            Assert.Equal(cols, actualCols);
        }
    }

    [Fact]
    public void GetDefaultDbPath_UsesAppDataCozyTaskbarHouseDataDirectory()
    {
        string expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozyTaskbarHouse",
            "data",
            "cozyhouse.db");
        Assert.Equal(expected, HouseDatabase.GetDefaultDbPath());
    }

    [Fact]
    public void OpenConnection_EnablesBusyTimeoutAndForeignKeys()
    {
        var db = new HouseDatabase(_tempDb);
        db.Initialize();

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout;";
        Assert.Equal(5000L, (long)cmd.ExecuteScalar()!);

        cmd.CommandText = "PRAGMA foreign_keys;";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
    }

    [Fact]
    public void Initialize_SetsUserVersionToTwoMigratesV1AndDoesNotDowngrade()
    {
        var db = new HouseDatabase(_tempDb);
        db.Initialize();

        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(2L, (long)cmd.ExecuteScalar()!);

            // Simulate a v1 database without companion_bond table
            cmd.CommandText = "DROP TABLE companion_bond; PRAGMA user_version = 1; INSERT INTO settings (key, value) VALUES ('keep_me', 'yes');";
            cmd.ExecuteNonQuery();
        }

        // Re-initializing migrates v1 -> v2 idempotently while keeping existing data
        db.Initialize();

        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(2L, (long)cmd.ExecuteScalar()!);

            cmd.CommandText = "SELECT COUNT(*) FROM companion_bond;";
            Assert.Equal(1L, (long)cmd.ExecuteScalar()!);

            cmd.CommandText = "SELECT value FROM settings WHERE key = 'keep_me';";
            Assert.Equal("yes", (string)cmd.ExecuteScalar()!);

            cmd.CommandText = "PRAGMA user_version = 3;";
            cmd.ExecuteNonQuery();
        }

        // Re-initializing must not downgrade an existing higher schema version.
        db.Initialize();

        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(3L, (long)cmd.ExecuteScalar()!);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }
}
