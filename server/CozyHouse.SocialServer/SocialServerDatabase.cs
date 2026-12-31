using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CozyHouse.Core.Domain.Social;
using Microsoft.Data.Sqlite;

namespace CozyHouse.SocialServer;

public sealed record SocialUserRecord(
    string UserId,
    string Handle,
    string FriendCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record StoredSnapshotRecord(
    string SnapshotJson,
    string ETag,
    DateTimeOffset UpdatedAt);

/// <summary>
/// SQLite WAL persistence layer for CozyHouse.SocialServer.
/// Bearer tokens are stored exclusively as SHA-256 hex digests.
/// </summary>
public sealed class SocialServerDatabase(string dbPath)
{
    private const string FriendCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS users (
            id TEXT PRIMARY KEY,
            handle TEXT NOT NULL,
            friend_code TEXT NOT NULL UNIQUE,
            token_hash TEXT NOT NULL UNIQUE,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS friendships (
            user_a_id TEXT NOT NULL,
            user_b_id TEXT NOT NULL,
            initiator_id TEXT NOT NULL,
            status TEXT NOT NULL,
            blocked_by_id TEXT,
            updated_at TEXT NOT NULL,
            PRIMARY KEY (user_a_id, user_b_id),
            CHECK (user_a_id < user_b_id),
            FOREIGN KEY (user_a_id) REFERENCES users(id) ON DELETE CASCADE,
            FOREIGN KEY (user_b_id) REFERENCES users(id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS room_snapshots (
            user_id TEXT PRIMARY KEY,
            snapshot_json TEXT NOT NULL,
            etag TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS visits (
            id TEXT PRIMARY KEY,
            from_user_id TEXT NOT NULL,
            to_user_id TEXT NOT NULL,
            character_id TEXT NOT NULL,
            note TEXT,
            created_at TEXT NOT NULL,
            acknowledged INTEGER NOT NULL DEFAULT 0,
            FOREIGN KEY (from_user_id) REFERENCES users(id) ON DELETE CASCADE,
            FOREIGN KEY (to_user_id) REFERENCES users(id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS idx_visits_recipient ON visits (to_user_id, acknowledged, created_at DESC);
        """;

    public string DbPath { get; } = string.IsNullOrWhiteSpace(dbPath)
        ? throw new ArgumentException("Database path must not be empty.", nameof(dbPath))
        : dbPath;

    public void Initialize()
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(DbPath));
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var connection = OpenConnection();
        using (var pragmaCmd = connection.CreateCommand())
        {
            pragmaCmd.CommandText = "PRAGMA journal_mode = WAL;";
            pragmaCmd.ExecuteNonQuery();
        }

        using var schemaCmd = connection.CreateCommand();
        schemaCmd.CommandText = SchemaSql;
        schemaCmd.ExecuteNonQuery();
    }

    public SqliteConnection OpenConnection()
    {
        var connString = new SqliteConnectionStringBuilder
        {
            DataSource = DbPath
        }.ToString();

        var connection = new SqliteConnection(connString);
        connection.Open();

        using var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = "PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON;";
        pragmaCmd.ExecuteNonQuery();

        return connection;
    }

    public static string GenerateBearerToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string ComputeTokenHash(string rawToken)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexStringLower(digest);
    }

    public static string GenerateFriendCode()
    {
        Span<char> chars = stackalloc char[14];
        "COZY-".CopyTo(chars);
        for (int i = 0; i < 4; i++)
        {
            chars[5 + i] = FriendCodeAlphabet[RandomNumberGenerator.GetInt32(FriendCodeAlphabet.Length)];
        }

        chars[9] = '-';
        for (int i = 0; i < 4; i++)
        {
            chars[10 + i] = FriendCodeAlphabet[RandomNumberGenerator.GetInt32(FriendCodeAlphabet.Length)];
        }

        return new string(chars);
    }

    public (SocialUserRecord User, string RawToken) CreateUser(string handle)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowIso = now.ToString("O", CultureInfo.InvariantCulture);
        string userId = Guid.NewGuid().ToString("N");
        string rawToken = GenerateBearerToken();
        string tokenHash = ComputeTokenHash(rawToken);

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        string friendCode = AllocateUniqueFriendCode(connection, transaction);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO users (id, handle, friend_code, token_hash, created_at, updated_at)
            VALUES ($id, $handle, $code, $tokenHash, $createdAt, $updatedAt);
            """;
        cmd.Parameters.AddWithValue("$id", userId);
        cmd.Parameters.AddWithValue("$handle", handle);
        cmd.Parameters.AddWithValue("$code", friendCode);
        cmd.Parameters.AddWithValue("$tokenHash", tokenHash);
        cmd.Parameters.AddWithValue("$createdAt", nowIso);
        cmd.Parameters.AddWithValue("$updatedAt", nowIso);
        cmd.ExecuteNonQuery();

        transaction.Commit();
        return (new SocialUserRecord(userId, handle, friendCode, now, now), rawToken);
    }

    public SocialUserRecord UpdateHandle(string userId, string newHandle)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        using var connection = OpenConnection();
        using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.CommandText = """
                UPDATE users
                SET handle = $handle, updated_at = $updatedAt
                WHERE id = $id;
                """;
            updateCmd.Parameters.AddWithValue("$handle", newHandle);
            updateCmd.Parameters.AddWithValue("$updatedAt", nowIso);
            updateCmd.Parameters.AddWithValue("$id", userId);
            updateCmd.ExecuteNonQuery();
        }

        return GetUserById(connection, null, userId)
            ?? throw new InvalidOperationException("User record disappeared during handle update.");
    }

    public SocialUserRecord? AuthenticateByToken(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        string candidateHash = ComputeTokenHash(rawToken.Trim());
        byte[] candidateBytes = Encoding.ASCII.GetBytes(candidateHash);

        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, handle, friend_code, token_hash, created_at, updated_at
            FROM users
            WHERE token_hash = $hash;
            """;
        cmd.Parameters.AddWithValue("$hash", candidateHash);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        string storedHash = reader.GetString(3);
        byte[] storedBytes = Encoding.ASCII.GetBytes(storedHash);
        if (!CryptographicOperations.FixedTimeEquals(candidateBytes, storedBytes))
        {
            return null;
        }

        return new SocialUserRecord(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            ParseTimestamp(reader.GetString(4)),
            ParseTimestamp(reader.GetString(5)));
    }

    public string RotateFriendCode(string userId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        string newCode = AllocateUniqueFriendCode(connection, transaction);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            UPDATE users
            SET friend_code = $code, updated_at = $updatedAt
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$code", newCode);
        cmd.Parameters.AddWithValue("$updatedAt", nowIso);
        cmd.Parameters.AddWithValue("$id", userId);
        cmd.ExecuteNonQuery();

        transaction.Commit();
        return newCode;
    }

    public SocialUserRecord? FindUserByFriendCode(string friendCode)
    {
        using var connection = OpenConnection();
        return FindUserByFriendCode(connection, null, friendCode);
    }

    public IReadOnlyList<FriendEntry> ListFriends(string userId)
    {
        var results = new List<FriendEntry>();

        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT
                u.handle,
                u.friend_code,
                f.initiator_id,
                f.status,
                f.blocked_by_id,
                f.updated_at
            FROM friendships f
            INNER JOIN users u
                ON u.id = CASE WHEN f.user_a_id = $me THEN f.user_b_id ELSE f.user_a_id END
            WHERE f.user_a_id = $me OR f.user_b_id = $me
            ORDER BY f.updated_at DESC;
            """;
        cmd.Parameters.AddWithValue("$me", userId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string handle = reader.GetString(0);
            string code = reader.GetString(1);
            string initiatorId = reader.GetString(2);
            string rawStatus = reader.GetString(3);
            string? blockedBy = reader.IsDBNull(4) ? null : reader.GetString(4);
            DateTimeOffset updatedAt = ParseTimestamp(reader.GetString(5));

            // Do not disclose that the other user blocked us.
            if (rawStatus == "blocked" && !string.Equals(blockedBy, userId, StringComparison.Ordinal))
            {
                continue;
            }

            FriendStatus mapped = MapFriendStatus(rawStatus, initiatorId, userId);
            results.Add(new FriendEntry(handle, code, mapped, updatedAt));
        }

        return results;
    }

    public (bool IsSuccess, FriendEntry? Entry, int StatusCode, string? Error) SendFriendRequest(
        string requesterId,
        string targetFriendCode)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        SocialUserRecord? target = FindUserByFriendCode(connection, transaction, targetFriendCode);
        if (target is null)
        {
            return (false, null, StatusCodes.Status404NotFound, "Kode teman tidak ditemukan.");
        }

        if (string.Equals(target.UserId, requesterId, StringComparison.Ordinal))
        {
            return (false, null, StatusCodes.Status400BadRequest, "Tidak bisa menambahkan diri sendiri sebagai teman.");
        }

        (string a, string b) = OrderPair(requesterId, target.UserId);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        (string? status, string? initiatorId, string? blockedBy) = GetFriendshipRow(connection, transaction, a, b);
        if (status is not null)
        {
            if (status == "blocked")
            {
                return string.Equals(blockedBy, requesterId, StringComparison.Ordinal)
                    ? (false, null, StatusCodes.Status409Conflict, "Pengguna ini sedang diblokir.")
                    : (false, null, StatusCodes.Status403Forbidden, "Permintaan pertemanan tidak dapat dikirim.");
            }

            if (status == "accepted")
            {
                return (true, new FriendEntry(target.Handle, target.FriendCode, FriendStatus.Accepted, now), StatusCodes.Status200OK, null);
            }

            if (status == "pending" && !string.Equals(initiatorId, requesterId, StringComparison.Ordinal))
            {
                // Mutual request automatically upgrades to accepted.
                using var acceptCmd = connection.CreateCommand();
                acceptCmd.Transaction = transaction;
                acceptCmd.CommandText = """
                    UPDATE friendships
                    SET status = 'accepted', updated_at = $updatedAt
                    WHERE user_a_id = $a AND user_b_id = $b;
                    """;
                acceptCmd.Parameters.AddWithValue("$a", a);
                acceptCmd.Parameters.AddWithValue("$b", b);
                acceptCmd.Parameters.AddWithValue("$updatedAt", nowIso);
                acceptCmd.ExecuteNonQuery();

                transaction.Commit();
                return (true, new FriendEntry(target.Handle, target.FriendCode, FriendStatus.Accepted, now), StatusCodes.Status200OK, null);
            }

            return (true, new FriendEntry(target.Handle, target.FriendCode, FriendStatus.PendingOutgoing, now), StatusCodes.Status200OK, null);
        }

        using (var insertCmd = connection.CreateCommand())
        {
            insertCmd.Transaction = transaction;
            insertCmd.CommandText = """
                INSERT INTO friendships (user_a_id, user_b_id, initiator_id, status, blocked_by_id, updated_at)
                VALUES ($a, $b, $initiator, 'pending', NULL, $updatedAt);
                """;
            insertCmd.Parameters.AddWithValue("$a", a);
            insertCmd.Parameters.AddWithValue("$b", b);
            insertCmd.Parameters.AddWithValue("$initiator", requesterId);
            insertCmd.Parameters.AddWithValue("$updatedAt", nowIso);
            insertCmd.ExecuteNonQuery();
        }

        transaction.Commit();
        return (true, new FriendEntry(target.Handle, target.FriendCode, FriendStatus.PendingOutgoing, now), StatusCodes.Status201Created, null);
    }

    public (bool IsSuccess, FriendEntry? Entry, int StatusCode, string? Error) RespondFriendRequest(
        string responderId,
        string senderFriendCode,
        bool accept)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        SocialUserRecord? sender = FindUserByFriendCode(connection, transaction, senderFriendCode);
        if (sender is null)
        {
            return (false, null, StatusCodes.Status404NotFound, "Permintaan teman tidak ditemukan.");
        }

        (string a, string b) = OrderPair(responderId, sender.UserId);
        (string? status, string? initiatorId, _) = GetFriendshipRow(connection, transaction, a, b);

        if (status != "pending" || string.Equals(initiatorId, responderId, StringComparison.Ordinal))
        {
            return (false, null, StatusCodes.Status404NotFound, "Tidak ada permintaan pertemanan masuk dari kode tersebut.");
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        if (!accept)
        {
            using var delCmd = connection.CreateCommand();
            delCmd.Transaction = transaction;
            delCmd.CommandText = "DELETE FROM friendships WHERE user_a_id = $a AND user_b_id = $b;";
            delCmd.Parameters.AddWithValue("$a", a);
            delCmd.Parameters.AddWithValue("$b", b);
            delCmd.ExecuteNonQuery();

            transaction.Commit();
            return (true, new FriendEntry(sender.Handle, sender.FriendCode, FriendStatus.Blocked, now), StatusCodes.Status200OK, null);
        }

        using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.Transaction = transaction;
            updateCmd.CommandText = """
                UPDATE friendships
                SET status = 'accepted', blocked_by_id = NULL, updated_at = $updatedAt
                WHERE user_a_id = $a AND user_b_id = $b;
                """;
            updateCmd.Parameters.AddWithValue("$a", a);
            updateCmd.Parameters.AddWithValue("$b", b);
            updateCmd.Parameters.AddWithValue("$updatedAt", nowIso);
            updateCmd.ExecuteNonQuery();
        }

        transaction.Commit();
        return (true, new FriendEntry(sender.Handle, sender.FriendCode, FriendStatus.Accepted, now), StatusCodes.Status200OK, null);
    }

    public (bool IsSuccess, int StatusCode, string? Error) RemoveOrBlockFriend(
        string actorId,
        string targetFriendCode,
        bool block)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        SocialUserRecord? target = FindUserByFriendCode(connection, transaction, targetFriendCode);
        if (target is null)
        {
            return (false, StatusCodes.Status404NotFound, "Kode teman tidak ditemukan.");
        }

        if (string.Equals(target.UserId, actorId, StringComparison.Ordinal))
        {
            return (false, StatusCodes.Status400BadRequest, "Operasi tidak valid.");
        }

        (string a, string b) = OrderPair(actorId, target.UserId);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        if (block)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT INTO friendships (user_a_id, user_b_id, initiator_id, status, blocked_by_id, updated_at)
                VALUES ($a, $b, $actor, 'blocked', $actor, $updatedAt)
                ON CONFLICT(user_a_id, user_b_id) DO UPDATE SET
                    status = 'blocked',
                    blocked_by_id = $actor,
                    updated_at = excluded.updated_at;
                """;
            cmd.Parameters.AddWithValue("$a", a);
            cmd.Parameters.AddWithValue("$b", b);
            cmd.Parameters.AddWithValue("$actor", actorId);
            cmd.Parameters.AddWithValue("$updatedAt", nowIso);
            cmd.ExecuteNonQuery();
        }
        else
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                DELETE FROM friendships
                WHERE user_a_id = $a AND user_b_id = $b
                  AND (status != 'blocked' OR blocked_by_id = $actor);
                """;
            cmd.Parameters.AddWithValue("$a", a);
            cmd.Parameters.AddWithValue("$b", b);
            cmd.Parameters.AddWithValue("$actor", actorId);
            cmd.ExecuteNonQuery();
        }

        transaction.Commit();
        return (true, StatusCodes.Status200OK, null);
    }

    public bool AreAcceptedFriends(string userId1, string userId2)
    {
        if (string.Equals(userId1, userId2, StringComparison.Ordinal))
        {
            return true;
        }

        (string a, string b) = OrderPair(userId1, userId2);
        using var connection = OpenConnection();
        (string? status, _, _) = GetFriendshipRow(connection, null, a, b);
        return string.Equals(status, "accepted", StringComparison.Ordinal);
    }

    public void SaveRoomSnapshot(string userId, string snapshotJson, string etag)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO room_snapshots (user_id, snapshot_json, etag, updated_at)
            VALUES ($userId, $json, $etag, $updatedAt)
            ON CONFLICT(user_id) DO UPDATE SET
                snapshot_json = excluded.snapshot_json,
                etag = excluded.etag,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$userId", userId);
        cmd.Parameters.AddWithValue("$json", snapshotJson);
        cmd.Parameters.AddWithValue("$etag", etag);
        cmd.Parameters.AddWithValue("$updatedAt", nowIso);
        cmd.ExecuteNonQuery();
    }

    public (bool Allowed, StoredSnapshotRecord? Snapshot, int StatusCode, string? Error) GetFriendRoomSnapshot(
        string requesterId,
        string targetFriendCode)
    {
        using var connection = OpenConnection();
        SocialUserRecord? target = FindUserByFriendCode(connection, null, targetFriendCode);
        if (target is null)
        {
            return (false, null, StatusCodes.Status404NotFound, "Snapshot ruangan tidak ditemukan.");
        }

        if (!string.Equals(requesterId, target.UserId, StringComparison.Ordinal))
        {
            (string a, string b) = OrderPair(requesterId, target.UserId);
            (string? status, _, _) = GetFriendshipRow(connection, null, a, b);
            if (!string.Equals(status, "accepted", StringComparison.Ordinal))
            {
                return (false, null, StatusCodes.Status403Forbidden, "Akses ditolak. Hanya teman yang sudah diterima yang dapat melihat ruangan.");
            }
        }

        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT snapshot_json, etag, updated_at
            FROM room_snapshots
            WHERE user_id = $userId;
            """;
        cmd.Parameters.AddWithValue("$userId", target.UserId);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return (false, null, StatusCodes.Status404NotFound, "Teman belum membagikan snapshot ruangan.");
        }

        var record = new StoredSnapshotRecord(
            reader.GetString(0),
            reader.GetString(1),
            ParseTimestamp(reader.GetString(2)));
        return (true, record, StatusCodes.Status200OK, null);
    }

    public (bool IsSuccess, FriendVisitNotice? Notice, int StatusCode, string? Error) CreateVisit(
        SocialUserRecord sender,
        string targetFriendCode,
        string characterId,
        string? note)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        SocialUserRecord? target = FindUserByFriendCode(connection, transaction, targetFriendCode);
        if (target is null)
        {
            return (false, null, StatusCodes.Status404NotFound, "Kode teman tidak ditemukan.");
        }

        if (string.Equals(sender.UserId, target.UserId, StringComparison.Ordinal))
        {
            return (false, null, StatusCodes.Status400BadRequest, "Tidak bisa mengirim kunjungan ke diri sendiri.");
        }

        (string a, string b) = OrderPair(sender.UserId, target.UserId);
        (string? status, _, _) = GetFriendshipRow(connection, transaction, a, b);
        if (!string.Equals(status, "accepted", StringComparison.Ordinal))
        {
            return (false, null, StatusCodes.Status403Forbidden, "Kunjungan hanya diizinkan antar teman yang sudah diterima.");
        }

        string visitId = Guid.NewGuid().ToString("N");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT INTO visits (id, from_user_id, to_user_id, character_id, note, created_at, acknowledged)
                VALUES ($id, $fromId, $toId, $charId, $note, $createdAt, 0);
                """;
            cmd.Parameters.AddWithValue("$id", visitId);
            cmd.Parameters.AddWithValue("$fromId", sender.UserId);
            cmd.Parameters.AddWithValue("$toId", target.UserId);
            cmd.Parameters.AddWithValue("$charId", characterId);
            cmd.Parameters.AddWithValue("$note", (object?)note ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$createdAt", nowIso);
            cmd.ExecuteNonQuery();
        }

        transaction.Commit();
        var notice = new FriendVisitNotice(
            visitId,
            sender.Handle,
            sender.FriendCode,
            characterId,
            note,
            now,
            Acknowledged: false);
        return (true, notice, StatusCodes.Status201Created, null);
    }

    public IReadOnlyList<FriendVisitNotice> ListIncomingVisits(string recipientUserId, int limit = 50)
    {
        var visits = new List<FriendVisitNotice>();
        int clampedLimit = Math.Clamp(limit, 1, 100);

        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT
                v.id,
                u.handle,
                u.friend_code,
                v.character_id,
                v.note,
                v.created_at,
                v.acknowledged
            FROM visits v
            INNER JOIN users u ON u.id = v.from_user_id
            WHERE v.to_user_id = $recipient
              AND v.acknowledged = 0
            ORDER BY v.created_at DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$recipient", recipientUserId);
        cmd.Parameters.AddWithValue("$limit", clampedLimit);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            visits.Add(new FriendVisitNotice(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                ParseTimestamp(reader.GetString(5)),
                reader.GetInt64(6) != 0));
        }

        return visits;
    }

    public bool AcknowledgeVisit(string recipientUserId, string visitId)
    {
        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE visits
            SET acknowledged = 1
            WHERE id = $id AND to_user_id = $recipient;
            """;
        cmd.Parameters.AddWithValue("$id", visitId);
        cmd.Parameters.AddWithValue("$recipient", recipientUserId);
        return cmd.ExecuteNonQuery() > 0;
    }

    private static string AllocateUniqueFriendCode(SqliteConnection connection, SqliteTransaction transaction)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            string candidate = GenerateFriendCode();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = "SELECT 1 FROM users WHERE friend_code = $code LIMIT 1;";
            cmd.Parameters.AddWithValue("$code", candidate);
            if (cmd.ExecuteScalar() is null)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Failed to allocate unique friend code.");
    }

    private static SocialUserRecord? GetUserById(SqliteConnection connection, SqliteTransaction? transaction, string userId)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT id, handle, friend_code, created_at, updated_at
            FROM users
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", userId);

        using var reader = cmd.ExecuteReader();
        return reader.Read()
            ? new SocialUserRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                ParseTimestamp(reader.GetString(3)),
                ParseTimestamp(reader.GetString(4)))
            : null;
    }

    private static SocialUserRecord? FindUserByFriendCode(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string friendCode)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT id, handle, friend_code, created_at, updated_at
            FROM users
            WHERE friend_code = $code;
            """;
        cmd.Parameters.AddWithValue("$code", friendCode.Trim().ToUpperInvariant());

        using var reader = cmd.ExecuteReader();
        return reader.Read()
            ? new SocialUserRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                ParseTimestamp(reader.GetString(3)),
                ParseTimestamp(reader.GetString(4)))
            : null;
    }

    private static (string? Status, string? InitiatorId, string? BlockedById) GetFriendshipRow(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string userAId,
        string userBId)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT status, initiator_id, blocked_by_id
            FROM friendships
            WHERE user_a_id = $a AND user_b_id = $b;
            """;
        cmd.Parameters.AddWithValue("$a", userAId);
        cmd.Parameters.AddWithValue("$b", userBId);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return (null, null, null);
        }

        return (
            reader.GetString(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private static (string A, string B) OrderPair(string id1, string id2) =>
        string.CompareOrdinal(id1, id2) < 0 ? (id1, id2) : (id2, id1);

    private static FriendStatus MapFriendStatus(string rawStatus, string initiatorId, string currentUserId) =>
        rawStatus switch
        {
            "accepted" => FriendStatus.Accepted,
            "blocked" => FriendStatus.Blocked,
            "pending" => string.Equals(initiatorId, currentUserId, StringComparison.Ordinal)
                ? FriendStatus.PendingOutgoing
                : FriendStatus.PendingIncoming,
            _ => FriendStatus.PendingIncoming
        };

    private static DateTimeOffset ParseTimestamp(string raw) =>
        DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : DateTimeOffset.UtcNow;
}
