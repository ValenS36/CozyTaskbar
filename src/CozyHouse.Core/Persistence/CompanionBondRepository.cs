using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists companion bond points, relationship level, mood, interaction counts, and daily login streak.
/// </summary>
public sealed class CompanionBondRepository(HouseDatabase database)
{
    public const int PointsPerLevel = 25;
    public const int MinLevel = 1;
    public const int MaxLevel = 10;
    public const int DailyLoginPoints = 3;
    public const int HeadpatPoints = 2;
    public const int ChatPoints = 3;
    public const int FocusCompletedPoints = 5;
    public const int TaskCompletedPoints = 4;
    public const int BookFinishedPoints = 8;
    public const string DefaultMood = "Hangat";

    private static readonly string[] BondTitles =
    [
        "Kenalan Baru",
        "Teman Hangat",
        "Sahabat Santai",
        "Rekan Belajar",
        "Teman Dekat",
        "Sahabat Karib",
        "Partner Produktif",
        "Penghuni Sejati",
        "Teman Jiwa",
        "Sahabat Abadi"
    ];

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public static int CalculateBondLevel(int bondPoints) =>
        Math.Clamp(MinLevel + (Math.Max(0, bondPoints) / PointsPerLevel), MinLevel, MaxLevel);

    public static string GetBondTitle(int bondLevel)
    {
        int index = Math.Clamp(bondLevel, MinLevel, MaxLevel) - MinLevel;
        return BondTitles[index];
    }

    public CompanionBondState Load()
    {
        using var connection = _database.OpenConnection();
        return LoadInternal(connection, null);
    }

    public CompanionBondState RecordInteraction(CompanionBondKind kind, DateTimeOffset localNow)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown companion bond interaction kind.");
        }

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        CompanionBondState current = LoadInternal(connection, transaction);
        int bondPoints = current.BondPoints;
        int streakDays = current.CurrentStreakDays;
        string? lastActiveDate = current.LastActiveDate;
        int totalHeadpats = current.TotalHeadpats;
        int totalChats = current.TotalChats;
        string mood = current.Mood;
        bool changed = false;

        switch (kind)
        {
            case CompanionBondKind.DailyLogin:
            {
                DateOnly today = DateOnly.FromDateTime(localNow.Date);
                string todayKey = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!string.Equals(lastActiveDate, todayKey, StringComparison.Ordinal))
                {
                    if (DateOnly.TryParseExact(
                            lastActiveDate,
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out DateOnly previousDate) &&
                        today == previousDate.AddDays(1))
                    {
                        streakDays += 1;
                    }
                    else
                    {
                        streakDays = 1;
                    }

                    lastActiveDate = todayKey;
                    bondPoints += DailyLoginPoints;
                    mood = streakDays >= 7 ? "Ceria" : DefaultMood;
                    changed = true;
                }

                break;
            }

            case CompanionBondKind.Headpat:
                bondPoints += HeadpatPoints;
                totalHeadpats += 1;
                mood = "Senang";
                changed = true;
                break;

            case CompanionBondKind.Chat:
                bondPoints += ChatPoints;
                totalChats += 1;
                mood = "Ramah";
                changed = true;
                break;

            case CompanionBondKind.FocusCompleted:
                bondPoints += FocusCompletedPoints;
                mood = "Bangga";
                changed = true;
                break;

            case CompanionBondKind.TaskCompleted:
                bondPoints += TaskCompletedPoints;
                mood = "Semangat";
                changed = true;
                break;

            case CompanionBondKind.BookFinished:
                bondPoints += BookFinishedPoints;
                mood = "Terinspirasi";
                changed = true;
                break;
        }

        if (!changed)
        {
            transaction.Commit();
            return current;
        }

        using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.Transaction = transaction;
            updateCmd.CommandText = """
                INSERT INTO companion_bond (
                    id, bond_points, current_streak_days, last_active_date, total_headpats, total_chats, mood, updated_at
                )
                VALUES (1, $bondPoints, $streakDays, $lastActiveDate, $totalHeadpats, $totalChats, $mood, $updatedAt)
                ON CONFLICT(id) DO UPDATE SET
                    bond_points = excluded.bond_points,
                    current_streak_days = excluded.current_streak_days,
                    last_active_date = excluded.last_active_date,
                    total_headpats = excluded.total_headpats,
                    total_chats = excluded.total_chats,
                    mood = excluded.mood,
                    updated_at = excluded.updated_at;
                """;
            updateCmd.Parameters.AddWithValue("$bondPoints", bondPoints);
            updateCmd.Parameters.AddWithValue("$streakDays", streakDays);
            updateCmd.Parameters.AddWithValue("$lastActiveDate", (object?)lastActiveDate ?? DBNull.Value);
            updateCmd.Parameters.AddWithValue("$totalHeadpats", totalHeadpats);
            updateCmd.Parameters.AddWithValue("$totalChats", totalChats);
            updateCmd.Parameters.AddWithValue("$mood", mood);
            updateCmd.Parameters.AddWithValue("$updatedAt", localNow.ToString("O", CultureInfo.InvariantCulture));
            updateCmd.ExecuteNonQuery();
        }

        transaction.Commit();

        int bondLevel = CalculateBondLevel(bondPoints);
        return new CompanionBondState(
            BondPoints: bondPoints,
            BondLevel: bondLevel,
            BondTitle: GetBondTitle(bondLevel),
            Mood: mood,
            CurrentStreakDays: streakDays,
            LastActiveDate: lastActiveDate,
            TotalHeadpats: totalHeadpats,
            TotalChats: totalChats);
    }

    private static CompanionBondState LoadInternal(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT bond_points, current_streak_days, last_active_date, total_headpats, total_chats, mood
            FROM companion_bond
            WHERE id = 1;
            """;

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return new CompanionBondState(
                BondPoints: 0,
                BondLevel: MinLevel,
                BondTitle: GetBondTitle(MinLevel),
                Mood: DefaultMood,
                CurrentStreakDays: 0,
                LastActiveDate: null,
                TotalHeadpats: 0,
                TotalChats: 0);
        }

        int bondPoints = Math.Max(0, reader.GetInt32(0));
        int streakDays = Math.Max(0, reader.GetInt32(1));
        string? lastActiveDate = reader.IsDBNull(2) ? null : reader.GetString(2);
        int totalHeadpats = Math.Max(0, reader.GetInt32(3));
        int totalChats = Math.Max(0, reader.GetInt32(4));
        string mood = reader.IsDBNull(5) || string.IsNullOrWhiteSpace(reader.GetString(5))
            ? DefaultMood
            : reader.GetString(5);

        int bondLevel = CalculateBondLevel(bondPoints);
        return new CompanionBondState(
            BondPoints: bondPoints,
            BondLevel: bondLevel,
            BondTitle: GetBondTitle(bondLevel),
            Mood: mood,
            CurrentStreakDays: streakDays,
            LastActiveDate: lastActiveDate,
            TotalHeadpats: totalHeadpats,
            TotalChats: totalChats);
    }
}
