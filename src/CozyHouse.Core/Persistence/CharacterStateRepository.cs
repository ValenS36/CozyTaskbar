using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and sanitizes the singleton <see cref="CharacterState"/> row (<c>id = 1</c>).
/// </summary>
public sealed class CharacterStateRepository(HouseDatabase database)
{
    public const float MinPosX = 24f;
    public const float MaxPosX = 316f;
    public const float DefaultPosX = 170f;
    public const string DefaultCharacterId = "starter";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public CharacterState Load()
    {
        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT active_character_id, current_room_id, fsm_state, pos_x, updated_at
            FROM character_state
            WHERE id = 1;
            """;

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return new CharacterState(
                DefaultCharacterId,
                RoomId.Bedroom,
                CharacterFsmState.Idle,
                DefaultPosX,
                DateTimeOffset.UtcNow);
        }

        string? rawCharId = reader.IsDBNull(0) ? null : reader.GetString(0);
        string activeCharacterId = string.IsNullOrWhiteSpace(rawCharId)
            ? DefaultCharacterId
            : rawCharId.Trim();

        string? rawRoom = reader.IsDBNull(1) ? null : reader.GetString(1);
        RoomId currentRoom = RoomIdExtensions.FromDbKey(rawRoom);

        string? rawFsm = reader.IsDBNull(2) ? null : reader.GetString(2);
        CharacterFsmState fsmState = Enum.TryParse<CharacterFsmState>(rawFsm, ignoreCase: true, out var parsedFsm)
            && Enum.IsDefined(parsedFsm)
                ? parsedFsm
                : CharacterFsmState.Idle;

        float posX = ParseAndClampPosX(reader, 3);

        string? rawUpdatedAt = reader.IsDBNull(4) ? null : reader.GetString(4);
        DateTimeOffset updatedAt = DateTimeOffset.TryParse(
            rawUpdatedAt,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsedUpdatedAt)
                ? parsedUpdatedAt
                : DateTimeOffset.UtcNow;

        return new CharacterState(activeCharacterId, currentRoom, fsmState, posX, updatedAt);
    }

    public void Save(CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        string activeCharacterId = string.IsNullOrWhiteSpace(state.ActiveCharacterId)
            ? DefaultCharacterId
            : state.ActiveCharacterId.Trim();
        string fsmState = Enum.IsDefined(state.FsmState)
            ? state.FsmState.ToString()
            : nameof(CharacterFsmState.Idle);
        float posX = float.IsFinite(state.PosX)
            ? Math.Clamp(state.PosX, MinPosX, MaxPosX)
            : DefaultPosX;

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO character_state (id, active_character_id, current_room_id, fsm_state, pos_x, updated_at)
            VALUES (1, $charId, $roomId, $fsmState, $posX, $updatedAt);
            """;
        cmd.Parameters.AddWithValue("$charId", activeCharacterId);
        cmd.Parameters.AddWithValue("$roomId", state.CurrentRoomId.ToDbKey());
        cmd.Parameters.AddWithValue("$fsmState", fsmState);
        cmd.Parameters.AddWithValue("$posX", posX);
        cmd.Parameters.AddWithValue("$updatedAt", state.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static float ParseAndClampPosX(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return DefaultPosX;
        }

        double parsed = reader.GetValue(ordinal) switch
        {
            double d => d,
            float f => f,
            long l => l,
            int i => i,
            string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) => value,
            _ => double.NaN
        };

        if (!double.IsFinite(parsed))
        {
            return DefaultPosX;
        }

        return (float)Math.Clamp(parsed, MinPosX, MaxPosX);
    }
}
