using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists only non-secret <see cref="AiSettings"/> keys in the <c>settings</c> table.
/// </summary>
public sealed class AiSettingsRepository(HouseDatabase database)
{
    private const string KeyProvider = "ai_provider";
    private const string KeyEndpointUrl = "ai_endpoint_url";
    private const string KeyModelName = "ai_model_name";
    private const string KeyCharacterDisplayName = "character_display_name";
    private const string KeyCharacterSystemPrompt = "character_system_prompt";
    private const string KeyCharacterGreeting = "character_greeting";
    private const string KeyMuteNotifications = "mute_notifications";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public AiSettings Load()
    {
        var defaults = AiSettings.CreateDefault();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        using (var connection = _database.OpenConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT key, value
                FROM settings
                WHERE key IN (
                    'ai_provider',
                    'ai_endpoint_url',
                    'ai_model_name',
                    'character_display_name',
                    'character_system_prompt',
                    'character_greeting',
                    'mute_notifications'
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

        AiProviderKind provider = values.TryGetValue(KeyProvider, out var rawProvider)
            && Enum.TryParse<AiProviderKind>(rawProvider, ignoreCase: true, out var parsedProvider)
            && Enum.IsDefined(parsedProvider)
                ? parsedProvider
                : defaults.Provider;

        string endpointUrl = values.TryGetValue(KeyEndpointUrl, out var rawEndpoint)
            && AiSettings.IsValidEndpoint(rawEndpoint)
                ? rawEndpoint.Trim()
                : defaults.EndpointUrl;

        string modelName = values.TryGetValue(KeyModelName, out var rawModel)
            ? rawModel.Trim()
            : defaults.ModelName;

        string characterDisplayName = values.TryGetValue(KeyCharacterDisplayName, out var rawDisplayName)
            && !string.IsNullOrWhiteSpace(rawDisplayName)
                ? rawDisplayName.Trim()
                : defaults.CharacterDisplayName;

        string systemPrompt = values.TryGetValue(KeyCharacterSystemPrompt, out var rawPrompt)
            && !string.IsNullOrWhiteSpace(rawPrompt)
                ? rawPrompt.Trim()
                : defaults.SystemPrompt;

        string greeting = values.TryGetValue(KeyCharacterGreeting, out var rawGreeting)
            && !string.IsNullOrWhiteSpace(rawGreeting)
                ? rawGreeting.Trim()
                : defaults.Greeting;

        bool muteNotifications = values.TryGetValue(KeyMuteNotifications, out var rawMute)
            && bool.TryParse(rawMute, out bool parsedMute)
            && parsedMute;

        return new AiSettings(
            Provider: provider,
            EndpointUrl: endpointUrl,
            ModelName: modelName,
            CharacterDisplayName: characterDisplayName,
            SystemPrompt: systemPrompt,
            Greeting: greeting,
            MuteNotifications: muteNotifications);
    }

    public void Save(AiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!AiSettings.IsValidEndpoint(settings.EndpointUrl))
        {
            throw new ArgumentException(
                "AI endpoint URL must use https://, or http:// for loopback hosts only.",
                nameof(settings));
        }

        var defaults = AiSettings.CreateDefault();
        AiProviderKind provider = Enum.IsDefined(settings.Provider) ? settings.Provider : defaults.Provider;
        string endpointUrl = settings.EndpointUrl.Trim();
        string modelName = (settings.ModelName ?? string.Empty).Trim();
        string characterDisplayName = string.IsNullOrWhiteSpace(settings.CharacterDisplayName)
            ? defaults.CharacterDisplayName
            : settings.CharacterDisplayName.Trim();
        string systemPrompt = string.IsNullOrWhiteSpace(settings.SystemPrompt)
            ? defaults.SystemPrompt
            : settings.SystemPrompt.Trim();
        string greeting = string.IsNullOrWhiteSpace(settings.Greeting)
            ? defaults.Greeting
            : settings.Greeting.Trim();

        using var connection = _database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT OR REPLACE INTO settings (key, value) VALUES ($key, $value);";

        var keyParam = cmd.Parameters.Add("$key", SqliteType.Text);
        var valueParam = cmd.Parameters.Add("$value", SqliteType.Text);

        WriteSetting(cmd, keyParam, valueParam, KeyProvider, provider.ToString());
        WriteSetting(cmd, keyParam, valueParam, KeyEndpointUrl, endpointUrl);
        WriteSetting(cmd, keyParam, valueParam, KeyModelName, modelName);
        WriteSetting(cmd, keyParam, valueParam, KeyCharacterDisplayName, characterDisplayName);
        WriteSetting(cmd, keyParam, valueParam, KeyCharacterSystemPrompt, systemPrompt);
        WriteSetting(cmd, keyParam, valueParam, KeyCharacterGreeting, greeting);
        WriteSetting(cmd, keyParam, valueParam, KeyMuteNotifications, settings.MuteNotifications ? "true" : "false");

        transaction.Commit();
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
