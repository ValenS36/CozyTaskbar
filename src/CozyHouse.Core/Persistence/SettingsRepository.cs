using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and sanitizes <see cref="OverlaySettings"/> in the key-value <c>settings</c> table.
/// </summary>
public sealed class SettingsRepository(HouseDatabase database)
{
    private const string KeyWindowX = "window_x";
    private const string KeyWindowY = "window_y";
    private const string KeyHasSavedPosition = "has_saved_position";
    private const string KeyWindowScale = "window_scale";
    private const string KeyStartRoom = "start_room";
    private const string KeyActiveCharacterId = "active_character_id";
    private const string DefaultCharacterId = "starter";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public OverlaySettings Load()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        using (var connection = _database.OpenConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT key, value FROM settings;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0) && !reader.IsDBNull(1))
                {
                    values[reader.GetString(0)] = reader.GetString(1);
                }
            }
        }

        bool xValid = TryParseFiniteDouble(values, KeyWindowX, out double windowX);
        bool yValid = TryParseFiniteDouble(values, KeyWindowY, out double windowY);
        bool hasSavedPosition = xValid
            && yValid
            && values.TryGetValue(KeyHasSavedPosition, out var rawHasSaved)
            && bool.TryParse(rawHasSaved, out bool parsedHasSaved)
            && parsedHasSaved;

        if (!xValid || !yValid)
        {
            windowX = 0;
            windowY = 0;
            hasSavedPosition = false;
        }

        int scale = values.TryGetValue(KeyWindowScale, out var rawScale)
            && int.TryParse(rawScale, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedScale)
                ? ScreenBoundsClamp.NormalizeScale(parsedScale)
                : ScreenBoundsClamp.DefaultScale;

        RoomId startRoom = values.TryGetValue(KeyStartRoom, out var rawRoom)
            ? RoomIdExtensions.FromDbKey(rawRoom)
            : RoomId.Bedroom;

        string activeCharacterId = values.TryGetValue(KeyActiveCharacterId, out var rawCharId)
            && !string.IsNullOrWhiteSpace(rawCharId)
                ? rawCharId.Trim()
                : DefaultCharacterId;

        return new OverlaySettings(windowX, windowY, hasSavedPosition, scale, startRoom, activeCharacterId);
    }

    public void Save(OverlaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        bool finitePosition = double.IsFinite(settings.WindowX) && double.IsFinite(settings.WindowY);
        double windowX = finitePosition ? settings.WindowX : 0;
        double windowY = finitePosition ? settings.WindowY : 0;
        bool hasSavedPosition = finitePosition && settings.HasSavedPosition;
        int scale = ScreenBoundsClamp.NormalizeScale(settings.Scale);
        string activeCharacterId = string.IsNullOrWhiteSpace(settings.ActiveCharacterId)
            ? DefaultCharacterId
            : settings.ActiveCharacterId.Trim();

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT OR REPLACE INTO settings (key, value) VALUES ($key, $value);";

        var keyParam = cmd.Parameters.Add("$key", SqliteType.Text);
        var valueParam = cmd.Parameters.Add("$value", SqliteType.Text);

        WriteSetting(cmd, keyParam, valueParam, KeyWindowX, windowX.ToString("R", CultureInfo.InvariantCulture));
        WriteSetting(cmd, keyParam, valueParam, KeyWindowY, windowY.ToString("R", CultureInfo.InvariantCulture));
        WriteSetting(cmd, keyParam, valueParam, KeyHasSavedPosition, hasSavedPosition ? "true" : "false");
        WriteSetting(cmd, keyParam, valueParam, KeyWindowScale, scale.ToString(CultureInfo.InvariantCulture));
        WriteSetting(cmd, keyParam, valueParam, KeyStartRoom, settings.StartRoom.ToDbKey());
        WriteSetting(cmd, keyParam, valueParam, KeyActiveCharacterId, activeCharacterId);

        transaction.Commit();
    }

    private static bool TryParseFiniteDouble(
        Dictionary<string, string> values,
        string key,
        out double result)
    {
        if (values.TryGetValue(key, out var raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            && double.IsFinite(parsed))
        {
            result = parsed;
            return true;
        }

        result = 0;
        return false;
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
