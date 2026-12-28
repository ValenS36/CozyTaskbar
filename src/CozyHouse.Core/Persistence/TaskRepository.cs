using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and queries productivity tasks in the <c>tasks</c> table.
/// </summary>
public sealed class TaskRepository(HouseDatabase database)
{
    private const string CompletedStatus = "completed";
    private const string PendingStatus = "pending";
    private const string ManualSource = "manual";
    private const string DefaultCategory = "Umum";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public IReadOnlyList<TaskItem> ListAll(bool includeCompleted = true)
    {
        var items = new List<TaskItem>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = includeCompleted
            ? """
                SELECT id, title, description, category, difficulty, coin_reward, status, source, created_at, completed_at
                FROM tasks
                ORDER BY created_at DESC, rowid DESC;
                """
            : """
                SELECT id, title, description, category, difficulty, coin_reward, status, source, created_at, completed_at
                FROM tasks
                WHERE status != 'completed'
                ORDER BY created_at DESC, rowid DESC;
                """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            items.Add(MapTask(reader));
        }

        return items;
    }

    public TaskItem? GetById(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        using var connection = _database.OpenConnection();
        return GetById(connection, null, id);
    }

    public TaskItem? GetById(SqliteConnection connection, SqliteTransaction? transaction, string id)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT id, title, description, category, difficulty, coin_reward, status, source, created_at, completed_at
            FROM tasks
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapTask(reader) : null;
    }

    public void Insert(TaskItem task)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentException.ThrowIfNullOrWhiteSpace(task.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(task.Title);

        string difficulty = Enum.IsDefined(task.Difficulty)
            ? task.Difficulty.ToString()
            : nameof(TaskDifficulty.Easy);
        string category = string.IsNullOrWhiteSpace(task.Category) ? DefaultCategory : task.Category;
        string status = string.IsNullOrWhiteSpace(task.Status) ? PendingStatus : task.Status;
        string source = string.IsNullOrWhiteSpace(task.Source) ? ManualSource : task.Source;

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO tasks (id, title, description, category, difficulty, coin_reward, status, source, created_at, completed_at)
            VALUES ($id, $title, $description, $category, $difficulty, $coinReward, $status, $source, $createdAt, $completedAt);
            """;
        cmd.Parameters.AddWithValue("$id", task.Id);
        cmd.Parameters.AddWithValue("$title", task.Title);
        cmd.Parameters.AddWithValue("$description", task.Description ?? string.Empty);
        cmd.Parameters.AddWithValue("$category", category);
        cmd.Parameters.AddWithValue("$difficulty", difficulty);
        cmd.Parameters.AddWithValue("$coinReward", task.CoinReward);
        cmd.Parameters.AddWithValue("$status", status);
        cmd.Parameters.AddWithValue("$source", source);
        cmd.Parameters.AddWithValue("$createdAt", task.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue(
            "$completedAt",
            task.CompletedAt.HasValue
                ? task.CompletedAt.Value.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public bool TryMarkCompleted(string id, DateTimeOffset completedAt)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        using var connection = _database.OpenConnection();
        return TryMarkCompleted(connection, null, id, completedAt);
    }

    public bool TryMarkCompleted(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string id,
        DateTimeOffset completedAt)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            UPDATE tasks
            SET status = 'completed', completed_at = $completedAt
            WHERE id = $id AND status != 'completed';
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$completedAt", completedAt.ToString("O", CultureInfo.InvariantCulture));
        return cmd.ExecuteNonQuery() == 1;
    }

    public bool Delete(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM tasks WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    private static TaskItem MapTask(SqliteDataReader reader)
    {
        string id = reader.GetString(0);
        string title = reader.GetString(1);
        string description = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
        string category = reader.IsDBNull(3) ? DefaultCategory : reader.GetString(3);

        string? rawDifficulty = reader.IsDBNull(4) ? null : reader.GetString(4);
        TaskDifficulty difficulty = Enum.TryParse<TaskDifficulty>(rawDifficulty, ignoreCase: true, out var parsedDifficulty)
            && Enum.IsDefined(parsedDifficulty)
                ? parsedDifficulty
                : TaskDifficulty.Easy;

        int coinReward = reader.GetInt32(5);
        string status = reader.IsDBNull(6) ? PendingStatus : reader.GetString(6);
        string source = reader.IsDBNull(7) ? ManualSource : reader.GetString(7);

        string? rawCreatedAt = reader.IsDBNull(8) ? null : reader.GetString(8);
        DateTimeOffset createdAt = DateTimeOffset.TryParse(
            rawCreatedAt,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsedCreatedAt)
                ? parsedCreatedAt
                : DateTimeOffset.UtcNow;

        DateTimeOffset? completedAt = null;
        if (!reader.IsDBNull(9))
        {
            string rawCompletedAt = reader.GetString(9);
            if (DateTimeOffset.TryParse(
                    rawCompletedAt,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var parsedCompletedAt))
            {
                completedAt = parsedCompletedAt;
            }
        }

        return new TaskItem(id, title, description, category, difficulty, coinReward, status, source, createdAt, completedAt);
    }
}
