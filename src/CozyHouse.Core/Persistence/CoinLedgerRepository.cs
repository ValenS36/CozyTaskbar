using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and queries coin transactions in the <c>coin_ledger</c> table.
/// </summary>
public sealed class CoinLedgerRepository(HouseDatabase database)
{
    public const string ReasonAiTask = "task_ai";
    public const string ReasonStudyBonus = "study_bonus";
    public const string ReasonShopPurchase = "shop_purchase";
    public const string ReasonShopRefund = "shop_refund";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public int GetBalance()
    {
        using var connection = _database.OpenConnection();
        return GetBalance(connection, null);
    }

    public int GetBalance(SqliteConnection connection, SqliteTransaction? transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT COALESCE(SUM(delta), 0) FROM coin_ledger;";
        object? result = cmd.ExecuteScalar();
        return result is null or DBNull
            ? 0
            : Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    public int GetDailyAiCoinsEarned(DateTimeOffset localDay)
    {
        using var connection = _database.OpenConnection();
        return GetDailyAiCoinsEarned(connection, null, localDay);
    }

    public int GetDailyAiCoinsEarned(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        DateTimeOffset localDay)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT delta, created_at
            FROM coin_ledger
            WHERE reason = $reason AND delta > 0;
            """;
        cmd.Parameters.AddWithValue("$reason", ReasonAiTask);

        long total = 0;
        DateTime targetDate = localDay.Date;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(1))
            {
                continue;
            }

            string rawCreatedAt = reader.GetString(1);
            if (!DateTimeOffset.TryParse(
                    rawCreatedAt,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var createdAt))
            {
                continue;
            }

            if (createdAt.ToOffset(localDay.Offset).Date == targetDate)
            {
                total += reader.GetInt64(0);
            }
        }

        return checked((int)total);
    }

    public void AddEntry(int delta, string reason, string? refId, DateTimeOffset createdAt)
    {
        using var connection = _database.OpenConnection();
        AddEntry(connection, null, delta, reason, refId, createdAt);
    }

    public void AddEntry(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        int delta,
        string reason,
        string? refId,
        DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO coin_ledger (delta, reason, ref_id, created_at)
            VALUES ($delta, $reason, $refId, $createdAt);
            """;
        cmd.Parameters.AddWithValue("$delta", delta);
        cmd.Parameters.AddWithValue("$reason", reason);
        cmd.Parameters.AddWithValue("$refId", (object?)refId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$createdAt", createdAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public Dictionary<string, int> GetAwardedCoinsMap(string reason)
    {
        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return totals;
        }

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT ref_id, SUM(delta)
            FROM coin_ledger
            WHERE reason = $reason AND delta > 0 AND ref_id IS NOT NULL
            GROUP BY ref_id;
            """;
        cmd.Parameters.AddWithValue("$reason", reason);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string refId = reader.GetString(0);
            int total = checked((int)reader.GetInt64(1));
            totals[refId] = total;
        }

        return totals;
    }

    public IReadOnlyList<CoinLedgerEntry> ListRecent(int limit = 20)
    {
        if (limit <= 0)
        {
            return [];
        }

        var entries = new List<CoinLedgerEntry>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, delta, reason, ref_id, created_at
            FROM coin_ledger
            ORDER BY id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            long id = reader.GetInt64(0);
            int delta = reader.GetInt32(1);
            string reason = reader.GetString(2);
            string? refId = reader.IsDBNull(3) ? null : reader.GetString(3);
            string? rawCreatedAt = reader.IsDBNull(4) ? null : reader.GetString(4);

            DateTimeOffset createdAt = DateTimeOffset.TryParse(
                rawCreatedAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsedCreatedAt)
                    ? parsedCreatedAt
                    : DateTimeOffset.UtcNow;

            entries.Add(new CoinLedgerEntry(id, delta, reason, refId, createdAt));
        }

        return entries;
    }
}
