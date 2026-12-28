using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and queries per-character chat history in the <c>chat_messages</c> table.
/// </summary>
public sealed class ChatMessageRepository(HouseDatabase database)
{
    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public long Append(string characterId, string role, string content, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(characterId);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentNullException.ThrowIfNull(content);

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO chat_messages (character_id, role, content, created_at)
            VALUES ($characterId, $role, $content, $createdAt);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$characterId", characterId.Trim());
        cmd.Parameters.AddWithValue("$role", role.Trim());
        cmd.Parameters.AddWithValue("$content", content);
        cmd.Parameters.AddWithValue("$createdAt", createdAt.ToString("O", CultureInfo.InvariantCulture));

        object? result = cmd.ExecuteScalar();
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<ChatMessageRecord> ListRecent(string characterId, int limit = 50)
    {
        if (limit <= 0 || string.IsNullOrWhiteSpace(characterId))
        {
            return [];
        }

        var items = new List<ChatMessageRecord>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, character_id, role, content, created_at
            FROM chat_messages
            WHERE character_id = $characterId
            ORDER BY id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$characterId", characterId.Trim());
        cmd.Parameters.AddWithValue("$limit", limit);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            long id = reader.GetInt64(0);
            string rowCharacterId = reader.GetString(1);
            string role = reader.GetString(2);
            string content = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
            string? rawCreatedAt = reader.IsDBNull(4) ? null : reader.GetString(4);

            DateTimeOffset createdAt = DateTimeOffset.TryParse(
                rawCreatedAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsedCreatedAt)
                    ? parsedCreatedAt
                    : DateTimeOffset.UtcNow;

            items.Add(new ChatMessageRecord(id, rowCharacterId, role, content, createdAt));
        }

        items.Reverse();
        return items;
    }

    public int DeleteForCharacter(string characterId)
    {
        if (string.IsNullOrWhiteSpace(characterId))
        {
            return 0;
        }

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM chat_messages WHERE character_id = $characterId;";
        cmd.Parameters.AddWithValue("$characterId", characterId.Trim());
        return cmd.ExecuteNonQuery();
    }
}
