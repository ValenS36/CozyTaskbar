using System.Globalization;
using CozyHouse.Core.Domain.Social;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists opt-in social_* keys inside the existing settings table and maintains
/// a self-initializing social_friends cache table without altering HouseDatabase.
/// </summary>
public sealed class SocialRepository(HouseDatabase database)
{
    private const string KeyOnlineEnabled = "social_online_enabled";
    private const string KeyServerUrl = "social_server_url";
    private const string KeyHandle = "social_handle";
    private const string KeyFriendCode = "social_friend_code";
    private const string KeyHideLiveActivity = "social_hide_live_activity";

    private const string FriendsTableSql = """
        CREATE TABLE IF NOT EXISTS social_friends (
            friend_code TEXT PRIMARY KEY,
            handle TEXT NOT NULL,
            status TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            last_etag TEXT,
            last_visited_at TEXT
        );
        """;

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public SocialSettings LoadSettings()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        using (var connection = _database.OpenConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT key, value
                FROM settings
                WHERE key IN (
                    'social_online_enabled',
                    'social_server_url',
                    'social_handle',
                    'social_friend_code',
                    'social_hide_live_activity'
                );
                """;

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0) && !reader.IsDBNull(1))
                {
                    values[reader.GetString(0)] = reader.GetString(1);
                }
            }
        }

        bool onlineEnabled = values.TryGetValue(KeyOnlineEnabled, out var rawOnline)
            && bool.TryParse(rawOnline, out bool parsedOnline)
            && parsedOnline;

        string serverUrl = values.TryGetValue(KeyServerUrl, out var rawUrl)
            && SocialSettings.IsValidServerUrl(rawUrl)
                ? rawUrl.Trim()
                : string.Empty;

        string handle = values.TryGetValue(KeyHandle, out var rawHandle)
            ? rawHandle.Trim()
            : string.Empty;

        string friendCode = values.TryGetValue(KeyFriendCode, out var rawCode)
            ? rawCode.Trim().ToUpperInvariant()
            : string.Empty;

        bool hideLiveActivity = values.TryGetValue(KeyHideLiveActivity, out var rawHide)
            && bool.TryParse(rawHide, out bool parsedHide)
            && parsedHide;

        return new SocialSettings(
            OnlineEnabled: onlineEnabled,
            ServerUrl: serverUrl,
            Handle: handle,
            FriendCode: friendCode,
            HideLiveActivity: hideLiveActivity);
    }

    public void SaveSettings(SocialSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string serverUrl = (settings.ServerUrl ?? string.Empty).Trim();
        if (serverUrl.Length > 0 && !SocialSettings.IsValidServerUrl(serverUrl))
        {
            throw new ArgumentException(
                "URL server sosial harus memakai https:// (atau http:// hanya untuk localhost/127.0.0.1/::1).",
                nameof(settings));
        }

        string handle = (settings.Handle ?? string.Empty).Trim();
        string friendCode = (settings.FriendCode ?? string.Empty).Trim().ToUpperInvariant();

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT OR REPLACE INTO settings (key, value) VALUES ($key, $value);";

        var keyParam = cmd.Parameters.Add("$key", SqliteType.Text);
        var valueParam = cmd.Parameters.Add("$value", SqliteType.Text);

        WriteSetting(cmd, keyParam, valueParam, KeyOnlineEnabled, settings.OnlineEnabled ? "true" : "false");
        WriteSetting(cmd, keyParam, valueParam, KeyServerUrl, serverUrl);
        WriteSetting(cmd, keyParam, valueParam, KeyHandle, handle);
        WriteSetting(cmd, keyParam, valueParam, KeyFriendCode, friendCode);
        WriteSetting(cmd, keyParam, valueParam, KeyHideLiveActivity, settings.HideLiveActivity ? "true" : "false");

        transaction.Commit();
    }

    public IReadOnlyList<FriendEntry> ListFriends()
    {
        var friends = new List<FriendEntry>();

        using var connection = _database.OpenConnection();
        EnsureFriendsTable(connection);

        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT friend_code, handle, status, updated_at, last_etag, last_visited_at
            FROM social_friends
            ORDER BY status ASC, handle COLLATE NOCASE ASC, friend_code ASC;
            """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            friends.Add(ReadFriendEntry(reader));
        }

        return friends;
    }

    public FriendEntry? GetFriend(string friendCode)
    {
        if (string.IsNullOrWhiteSpace(friendCode))
        {
            return null;
        }

        using var connection = _database.OpenConnection();
        EnsureFriendsTable(connection);

        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT friend_code, handle, status, updated_at, last_etag, last_visited_at
            FROM social_friends
            WHERE friend_code = $code;
            """;
        cmd.Parameters.AddWithValue("$code", friendCode.Trim().ToUpperInvariant());

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadFriendEntry(reader) : null;
    }

    public void UpsertFriend(FriendEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.FriendCode);

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        EnsureFriendsTable(connection, transaction);

        UpsertFriendCore(connection, transaction, entry);
        transaction.Commit();
    }

    public void ReplaceFriends(IEnumerable<FriendEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        EnsureFriendsTable(connection, transaction);

        var existingMeta = new Dictionary<string, (string? ETag, string? VisitedAt)>(StringComparer.Ordinal);
        using (var readCmd = connection.CreateCommand())
        {
            readCmd.Transaction = transaction;
            readCmd.CommandText = "SELECT friend_code, last_etag, last_visited_at FROM social_friends;";
            using var reader = readCmd.ExecuteReader();
            while (reader.Read())
            {
                string code = reader.GetString(0);
                string? etag = reader.IsDBNull(1) ? null : reader.GetString(1);
                string? visited = reader.IsDBNull(2) ? null : reader.GetString(2);
                existingMeta[code] = (etag, visited);
            }
        }

        using (var clearCmd = connection.CreateCommand())
        {
            clearCmd.Transaction = transaction;
            clearCmd.CommandText = "DELETE FROM social_friends;";
            clearCmd.ExecuteNonQuery();
        }

        foreach (FriendEntry entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.FriendCode))
            {
                continue;
            }

            string normalizedCode = entry.FriendCode.Trim().ToUpperInvariant();
            string? etag = entry.LastETag;
            DateTimeOffset? visitedAt = entry.LastVisitedAt;

            if (existingMeta.TryGetValue(normalizedCode, out var prev))
            {
                etag ??= prev.ETag;
                if (!visitedAt.HasValue && prev.VisitedAt is not null
                    && DateTimeOffset.TryParse(prev.VisitedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedVisited))
                {
                    visitedAt = parsedVisited;
                }
            }

            UpsertFriendCore(
                connection,
                transaction,
                entry with
                {
                    FriendCode = normalizedCode,
                    LastETag = etag,
                    LastVisitedAt = visitedAt
                });
        }

        transaction.Commit();
    }

    public void UpdateFriendETag(string friendCode, string? etag, DateTimeOffset? visitedAt = null)
    {
        if (string.IsNullOrWhiteSpace(friendCode))
        {
            return;
        }

        using var connection = _database.OpenConnection();
        EnsureFriendsTable(connection);

        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE social_friends
            SET last_etag = $etag,
                last_visited_at = COALESCE($visitedAt, last_visited_at)
            WHERE friend_code = $code;
            """;
        cmd.Parameters.AddWithValue("$code", friendCode.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("$etag", (object?)etag ?? DBNull.Value);
        cmd.Parameters.AddWithValue(
            "$visitedAt",
            visitedAt.HasValue
                ? visitedAt.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public bool RemoveFriend(string friendCode)
    {
        if (string.IsNullOrWhiteSpace(friendCode))
        {
            return false;
        }

        using var connection = _database.OpenConnection();
        EnsureFriendsTable(connection);

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM social_friends WHERE friend_code = $code;";
        cmd.Parameters.AddWithValue("$code", friendCode.Trim().ToUpperInvariant());
        return cmd.ExecuteNonQuery() > 0;
    }

    private static void EnsureFriendsTable(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = FriendsTableSql;
        cmd.ExecuteNonQuery();
    }

    private static void UpsertFriendCore(
        SqliteConnection connection,
        SqliteTransaction transaction,
        FriendEntry entry)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO social_friends (friend_code, handle, status, updated_at, last_etag, last_visited_at)
            VALUES ($code, $handle, $status, $updatedAt, $etag, $visitedAt)
            ON CONFLICT(friend_code) DO UPDATE SET
                handle = excluded.handle,
                status = excluded.status,
                updated_at = excluded.updated_at,
                last_etag = COALESCE(excluded.last_etag, social_friends.last_etag),
                last_visited_at = COALESCE(excluded.last_visited_at, social_friends.last_visited_at);
            """;

        DateTimeOffset updatedAt = entry.UpdatedAt == default
            ? DateTimeOffset.UtcNow
            : entry.UpdatedAt.ToUniversalTime();

        cmd.Parameters.AddWithValue("$code", entry.FriendCode.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("$handle", (entry.Handle ?? string.Empty).Trim());
        cmd.Parameters.AddWithValue("$status", entry.Status.ToString());
        cmd.Parameters.AddWithValue("$updatedAt", updatedAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$etag", (object?)entry.LastETag ?? DBNull.Value);
        cmd.Parameters.AddWithValue(
            "$visitedAt",
            entry.LastVisitedAt.HasValue
                ? entry.LastVisitedAt.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static FriendEntry ReadFriendEntry(SqliteDataReader reader)
    {
        string code = reader.GetString(0);
        string handle = reader.GetString(1);
        string rawStatus = reader.GetString(2);
        FriendStatus status = Enum.TryParse<FriendStatus>(rawStatus, ignoreCase: true, out var parsedStatus)
            && Enum.IsDefined(parsedStatus)
                ? parsedStatus
                : FriendStatus.PendingIncoming;

        DateTimeOffset updatedAt = DateTimeOffset.TryParse(
            reader.GetString(3),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsedUpdated)
                ? parsedUpdated
                : DateTimeOffset.UtcNow;

        string? lastETag = reader.IsDBNull(4) ? null : reader.GetString(4);
        DateTimeOffset? lastVisitedAt = !reader.IsDBNull(5)
            && DateTimeOffset.TryParse(
                reader.GetString(5),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsedVisited)
                ? parsedVisited
                : null;

        return new FriendEntry(handle, code, status, updatedAt, lastETag, lastVisitedAt);
    }

    private static void WriteSetting(
        SqliteCommand cmd,
        SqliteParameter keyParam,
        SqliteParameter valueParam,
        string key,
        string value)
    {
        keyParam.Value = key;
        valueParam.Value = value;
        cmd.ExecuteNonQuery();
    }
}
