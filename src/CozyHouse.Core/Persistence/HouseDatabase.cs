using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Manages local SQLite database initialization, WAL mode, schema creation, and connections.
/// </summary>
public sealed class HouseDatabase(string dbPath)
{
    public const int CurrentSchemaVersion = 2;

    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS settings (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS rooms (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            theme_id TEXT NOT NULL,
            sort_order INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS shop_catalog (
            item_id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            room_scope TEXT NOT NULL,
            layer TEXT NOT NULL,
            price_coins INTEGER NOT NULL,
            sprite_key TEXT NOT NULL,
            is_default INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS inventory_items (
            item_id TEXT PRIMARY KEY,
            quantity INTEGER NOT NULL,
            acquired_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS placed_items (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            room_id TEXT NOT NULL,
            item_id TEXT NOT NULL,
            slot_id TEXT NOT NULL,
            layer TEXT NOT NULL,
            pos_x REAL NOT NULL,
            pos_y REAL NOT NULL,
            z_index INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS character_state (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            active_character_id TEXT NOT NULL,
            current_room_id TEXT NOT NULL,
            fsm_state TEXT NOT NULL,
            pos_x REAL NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS tasks (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            description TEXT NOT NULL,
            category TEXT NOT NULL,
            difficulty TEXT NOT NULL,
            coin_reward INTEGER NOT NULL,
            status TEXT NOT NULL,
            source TEXT NOT NULL,
            created_at TEXT NOT NULL,
            completed_at TEXT
        );

        CREATE TABLE IF NOT EXISTS coin_ledger (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            delta INTEGER NOT NULL,
            reason TEXT NOT NULL,
            ref_id TEXT,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS study_sessions (
            id TEXT PRIMARY KEY,
            technique TEXT NOT NULL,
            planned_minutes INTEGER NOT NULL,
            actual_minutes INTEGER NOT NULL,
            coins_earned INTEGER NOT NULL,
            started_at TEXT NOT NULL,
            ended_at TEXT
        );

        CREATE TABLE IF NOT EXISTS notes (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            folder TEXT NOT NULL,
            tags_json TEXT NOT NULL,
            file_path TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS books (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            author TEXT NOT NULL,
            category TEXT NOT NULL,
            target_path TEXT NOT NULL,
            is_url INTEGER NOT NULL DEFAULT 0,
            cover_path TEXT,
            status TEXT NOT NULL,
            current_page INTEGER NOT NULL DEFAULT 0,
            total_pages INTEGER NOT NULL DEFAULT 0,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS chat_messages (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            character_id TEXT NOT NULL,
            role TEXT NOT NULL,
            content TEXT NOT NULL,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS companion_bond (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            bond_points INTEGER NOT NULL DEFAULT 0,
            current_streak_days INTEGER NOT NULL DEFAULT 0,
            last_active_date TEXT,
            total_headpats INTEGER NOT NULL DEFAULT 0,
            total_chats INTEGER NOT NULL DEFAULT 0,
            mood TEXT NOT NULL DEFAULT 'Hangat',
            updated_at TEXT NOT NULL
        );
        """;

    private const string CompanionBondTableSql = """
        CREATE TABLE IF NOT EXISTS companion_bond (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            bond_points INTEGER NOT NULL DEFAULT 0,
            current_streak_days INTEGER NOT NULL DEFAULT 0,
            last_active_date TEXT,
            total_headpats INTEGER NOT NULL DEFAULT 0,
            total_chats INTEGER NOT NULL DEFAULT 0,
            mood TEXT NOT NULL DEFAULT 'Hangat',
            updated_at TEXT NOT NULL
        );
        """;

    private static readonly RoomId[] SeedRoomOrder =
    [
        RoomId.Kitchen,
        RoomId.Living,
        RoomId.Bedroom,
        RoomId.Garden
    ];

    public string DbPath { get; } = string.IsNullOrWhiteSpace(dbPath)
        ? throw new ArgumentException("Database path must not be empty.", nameof(dbPath))
        : dbPath;

    public static string GetDefaultDbPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozyTaskbarHouse",
            "data",
            "cozyhouse.db");

    public SqliteConnection OpenConnection()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DbPath
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        connection.Open();

        using (var pragmaCmd = connection.CreateCommand())
        {
            pragmaCmd.CommandText = "PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON;";
            pragmaCmd.ExecuteNonQuery();
        }

        return connection;
    }

    public void Initialize()
    {
        string? parentDir = Path.GetDirectoryName(Path.GetFullPath(DbPath));
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        using var connection = OpenConnection();

        using (var pragmaCmd = connection.CreateCommand())
        {
            pragmaCmd.CommandText = "PRAGMA journal_mode=WAL;";
            pragmaCmd.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();

        using (var schemaCmd = connection.CreateCommand())
        {
            schemaCmd.Transaction = transaction;
            schemaCmd.CommandText = SchemaSql;
            schemaCmd.ExecuteNonQuery();
        }

        SeedRooms(connection, transaction);
        SeedInitialCharacterState(connection, transaction);

        long userVersion = 0;
        using (var versionCmd = connection.CreateCommand())
        {
            versionCmd.Transaction = transaction;
            versionCmd.CommandText = "PRAGMA user_version;";
            object? scalar = versionCmd.ExecuteScalar();
            if (scalar is long versionLong)
            {
                userVersion = versionLong;
            }
        }

        if (userVersion < 2)
        {
            using (var migrateCmd = connection.CreateCommand())
            {
                migrateCmd.Transaction = transaction;
                migrateCmd.CommandText = CompanionBondTableSql;
                migrateCmd.ExecuteNonQuery();
            }

            SeedInitialCompanionBond(connection, transaction);

            using var setVersionCmd = connection.CreateCommand();
            setVersionCmd.Transaction = transaction;
            setVersionCmd.CommandText = $"PRAGMA user_version = {CurrentSchemaVersion};";
            setVersionCmd.ExecuteNonQuery();
        }
        else
        {
            SeedInitialCompanionBond(connection, transaction);
        }

        transaction.Commit();
    }

    private static void SeedRooms(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT OR IGNORE INTO rooms (id, name, theme_id, sort_order)
            VALUES ($id, $name, $themeId, $sortOrder);
            """;

        var idParam = cmd.Parameters.Add("$id", SqliteType.Text);
        var nameParam = cmd.Parameters.Add("$name", SqliteType.Text);
        var themeParam = cmd.Parameters.Add("$themeId", SqliteType.Text);
        var orderParam = cmd.Parameters.Add("$sortOrder", SqliteType.Integer);

        for (int i = 0; i < SeedRoomOrder.Length; i++)
        {
            var room = SeedRoomOrder[i];
            idParam.Value = room.ToDbKey();
            nameParam.Value = room.ToDisplayName();
            themeParam.Value = "warm_cozy";
            orderParam.Value = i;
            cmd.ExecuteNonQuery();
        }
    }

    private static void SeedInitialCharacterState(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT OR IGNORE INTO character_state (id, active_character_id, current_room_id, fsm_state, pos_x, updated_at)
            VALUES (1, $charId, $roomId, $fsmState, $posX, $updatedAt);
            """;
        cmd.Parameters.AddWithValue("$charId", CharacterStateRepository.DefaultCharacterId);
        cmd.Parameters.AddWithValue("$roomId", RoomId.Bedroom.ToDbKey());
        cmd.Parameters.AddWithValue("$fsmState", nameof(CharacterFsmState.Idle));
        cmd.Parameters.AddWithValue("$posX", CharacterStateRepository.DefaultPosX);
        cmd.Parameters.AddWithValue("$updatedAt", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void SeedInitialCompanionBond(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT OR IGNORE INTO companion_bond (
                id, bond_points, current_streak_days, last_active_date, total_headpats, total_chats, mood, updated_at
            )
            VALUES (1, 0, 0, NULL, 0, 0, 'Hangat', $updatedAt);
            """;
        cmd.Parameters.AddWithValue("$updatedAt", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
