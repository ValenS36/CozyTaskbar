using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and queries completed focus sessions in the <c>study_sessions</c> table.
/// </summary>
public sealed class StudySessionRepository(HouseDatabase database)
{
    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    internal HouseDatabase Database => _database;

    public void Insert(StudySessionRecord record)
    {
        using var connection = _database.OpenConnection();
        Insert(connection, null, record);
    }

    internal void Insert(SqliteConnection connection, SqliteTransaction? transaction, StudySessionRecord record)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.Id);

        string technique = Enum.IsDefined(record.Technique)
            ? record.Technique.ToString()
            : nameof(StudyTechnique.Pomodoro);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO study_sessions (id, technique, planned_minutes, actual_minutes, coins_earned, started_at, ended_at)
            VALUES ($id, $technique, $plannedMinutes, $actualMinutes, $coinsEarned, $startedAt, $endedAt);
            """;
        cmd.Parameters.AddWithValue("$id", record.Id);
        cmd.Parameters.AddWithValue("$technique", technique);
        cmd.Parameters.AddWithValue("$plannedMinutes", record.PlannedMinutes);
        cmd.Parameters.AddWithValue("$actualMinutes", record.ActualMinutes);
        cmd.Parameters.AddWithValue("$coinsEarned", record.CoinsEarned);
        cmd.Parameters.AddWithValue("$startedAt", record.StartedAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue(
            "$endedAt",
            record.EndedAt.HasValue
                ? record.EndedAt.Value.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<StudySessionRecord> ListRecent(int limit = 20)
    {
        if (limit <= 0)
        {
            return [];
        }

        var records = new List<StudySessionRecord>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, technique, planned_minutes, actual_minutes, coins_earned, started_at, ended_at
            FROM study_sessions
            ORDER BY started_at DESC, rowid DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            records.Add(MapRecord(reader));
        }

        return records;
    }

    public int GetTotalFocusMinutesToday(DateTimeOffset localDay)
    {
        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT actual_minutes, started_at
            FROM study_sessions
            WHERE actual_minutes > 0;
            """;

        long total = 0;
        DateTime targetDate = localDay.Date;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(1))
            {
                continue;
            }

            string rawStartedAt = reader.GetString(1);
            if (!DateTimeOffset.TryParse(
                    rawStartedAt,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var startedAt))
            {
                continue;
            }

            if (startedAt.ToOffset(localDay.Offset).Date == targetDate)
            {
                total += reader.GetInt64(0);
            }
        }

        return checked((int)total);
    }

    public (int Last7DaysMinutes, int StudyStreakDays) GetWeeklyFocusStats(DateTimeOffset localNow)
    {
        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT actual_minutes, started_at
            FROM study_sessions
            WHERE actual_minutes > 0;
            """;

        DateOnly today = DateOnly.FromDateTime(localNow.Date);
        DateOnly windowStart = today.AddDays(-6);
        long last7DaysTotal = 0;
        var activeDays = new HashSet<DateOnly>();

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(1))
            {
                continue;
            }

            string rawStartedAt = reader.GetString(1);
            if (!DateTimeOffset.TryParse(
                    rawStartedAt,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var startedAt))
            {
                continue;
            }

            DateOnly sessionDay = DateOnly.FromDateTime(startedAt.ToOffset(localNow.Offset).Date);
            activeDays.Add(sessionDay);

            if (sessionDay >= windowStart && sessionDay <= today)
            {
                last7DaysTotal += reader.GetInt64(0);
            }
        }

        int streakDays = 0;
        DateOnly cursor = activeDays.Contains(today)
            ? today
            : activeDays.Contains(today.AddDays(-1))
                ? today.AddDays(-1)
                : default;

        if (cursor != default)
        {
            while (activeDays.Contains(cursor))
            {
                streakDays++;
                cursor = cursor.AddDays(-1);
            }
        }

        return (checked((int)last7DaysTotal), streakDays);
    }

    private static StudySessionRecord MapRecord(SqliteDataReader reader)
    {
        string id = reader.GetString(0);

        string? rawTechnique = reader.IsDBNull(1) ? null : reader.GetString(1);
        StudyTechnique technique = Enum.TryParse<StudyTechnique>(rawTechnique, ignoreCase: true, out var parsedTechnique)
            && Enum.IsDefined(parsedTechnique)
                ? parsedTechnique
                : StudyTechnique.Pomodoro;

        int plannedMinutes = reader.GetInt32(2);
        int actualMinutes = reader.GetInt32(3);
        int coinsEarned = reader.GetInt32(4);

        string? rawStartedAt = reader.IsDBNull(5) ? null : reader.GetString(5);
        DateTimeOffset startedAt = DateTimeOffset.TryParse(
            rawStartedAt,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsedStartedAt)
                ? parsedStartedAt
                : DateTimeOffset.UtcNow;

        DateTimeOffset? endedAt = null;
        if (!reader.IsDBNull(6))
        {
            string rawEndedAt = reader.GetString(6);
            if (DateTimeOffset.TryParse(
                    rawEndedAt,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var parsedEndedAt))
            {
                endedAt = parsedEndedAt;
            }
        }

        return new StudySessionRecord(id, technique, plannedMinutes, actualMinutes, coinsEarned, startedAt, endedAt);
    }
}
