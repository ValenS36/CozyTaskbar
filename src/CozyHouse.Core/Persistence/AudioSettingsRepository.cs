using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists non-secret <see cref="AudioSettings"/> keys in the existing SQLite <c>settings</c> table.
/// </summary>
public sealed class AudioSettingsRepository(HouseDatabase database)
{
    private const string KeySoundEnabled = "audio_sound_enabled";
    private const string KeyVolume = "audio_volume";
    private const string KeySfxEnabled = "audio_sfx_enabled";
    private const string KeyVoiceClipsEnabled = "audio_voice_clips_enabled";
    private const string KeyAutoSpeakChat = "audio_auto_speak_chat";
    private const string KeyTtsProvider = "audio_tts_provider";
    private const string KeyTtsModel = "audio_tts_model";
    private const string KeyTtsVoice = "audio_tts_voice";
    private const string KeyTtsLanguageCode = "audio_tts_language_code";
    private const string KeyTtsStyle = "audio_tts_style";
    private const string KeyCustomTtsEndpoint = "audio_custom_tts_endpoint";
    private const string KeyMaxTtsChars = "audio_max_tts_chars";
    private const string KeyAmbientMode = "audio_ambient_mode";
    private const string KeyAmbientVolume = "audio_ambient_volume";
    private const string KeySfxVolume = "audio_sfx_volume";
    private const string KeyAutonomousActivityVoice = "audio_autonomous_voice";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public AudioSettings Load()
    {
        AudioSettings defaults = AudioSettings.CreateDefault();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        using (SqliteConnection connection = _database.OpenConnection())
        using (SqliteCommand cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT key, value
                FROM settings
                WHERE key IN (
                    'audio_sound_enabled',
                    'audio_volume',
                    'audio_sfx_enabled',
                    'audio_voice_clips_enabled',
                    'audio_auto_speak_chat',
                    'audio_tts_provider',
                    'audio_tts_model',
                    'audio_tts_voice',
                    'audio_tts_language_code',
                    'audio_tts_style',
                    'audio_custom_tts_endpoint',
                    'audio_max_tts_chars',
                    'audio_ambient_mode',
                    'audio_ambient_volume',
                    'audio_sfx_volume',
                    'audio_autonomous_voice'
                );
                """;
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0) && !reader.IsDBNull(1))
                {
                    values[reader.GetString(0)] = reader.GetString(1);
                }
            }
        }

        bool soundEnabled = ReadBool(values, KeySoundEnabled, defaults.SoundEnabled);
        double volume = ReadClampedDouble(values, KeyVolume, 0.0, 1.0, defaults.Volume);
        bool sfxEnabled = ReadBool(values, KeySfxEnabled, defaults.SfxEnabled);
        bool voiceClipsEnabled = ReadBool(values, KeyVoiceClipsEnabled, defaults.VoiceClipsEnabled);
        bool autoSpeakChat = ReadBool(values, KeyAutoSpeakChat, defaults.AutoSpeakChat);

        TtsProviderKind ttsProvider = values.TryGetValue(KeyTtsProvider, out string? rawProvider) &&
                                      Enum.TryParse<TtsProviderKind>(rawProvider, ignoreCase: true, out TtsProviderKind parsedProvider) &&
                                      Enum.IsDefined(parsedProvider)
            ? parsedProvider
            : defaults.TtsProvider;

        string ttsModel = values.TryGetValue(KeyTtsModel, out string? rawModel) && !string.IsNullOrWhiteSpace(rawModel)
            ? rawModel.Trim()
            : defaults.TtsModel;

        string ttsVoice = values.TryGetValue(KeyTtsVoice, out string? rawVoice) && !string.IsNullOrWhiteSpace(rawVoice)
            ? rawVoice.Trim()
            : defaults.TtsVoice;

        string ttsLanguageCode = values.TryGetValue(KeyTtsLanguageCode, out string? rawLang) && !string.IsNullOrWhiteSpace(rawLang)
            ? rawLang.Trim()
            : defaults.TtsLanguageCode;

        string ttsStyle = values.TryGetValue(KeyTtsStyle, out string? rawStyle)
            ? rawStyle.Trim()
            : defaults.TtsStyle;

        string customEndpoint = values.TryGetValue(KeyCustomTtsEndpoint, out string? rawEndpoint) &&
                                !string.IsNullOrWhiteSpace(rawEndpoint) &&
                                AiSettings.IsValidEndpoint(rawEndpoint)
            ? rawEndpoint.Trim()
            : string.Empty;

        int maxTtsChars = ReadClampedInt(
            values,
            KeyMaxTtsChars,
            AudioSettings.MinMaxTtsChars,
            AudioSettings.MaxMaxTtsChars,
            defaults.MaxTtsChars);

        string ambientMode = AudioSettings.NormalizeAmbientMode(
            values.TryGetValue(KeyAmbientMode, out string? rawAmbientMode) ? rawAmbientMode : defaults.AmbientMode);
        double ambientVolume = ReadClampedDouble(values, KeyAmbientVolume, 0.0, 1.0, defaults.AmbientVolume);
        double sfxVolume = ReadClampedDouble(values, KeySfxVolume, 0.0, 1.0, defaults.SfxVolume);
        bool autonomousActivityVoiceEnabled = ReadBool(
            values,
            KeyAutonomousActivityVoice,
            defaults.AutonomousActivityVoiceEnabled);

        return new AudioSettings(
            SoundEnabled: soundEnabled,
            Volume: volume,
            SfxEnabled: sfxEnabled,
            VoiceClipsEnabled: voiceClipsEnabled,
            AutoSpeakChat: autoSpeakChat,
            TtsProvider: ttsProvider,
            TtsModel: ttsModel,
            TtsVoice: ttsVoice,
            TtsLanguageCode: ttsLanguageCode,
            TtsStyle: ttsStyle,
            CustomTtsEndpointUrl: customEndpoint,
            MaxTtsChars: maxTtsChars,
            AmbientMode: ambientMode,
            AmbientVolume: ambientVolume,
            SfxVolume: sfxVolume,
            AutonomousActivityVoiceEnabled: autonomousActivityVoiceEnabled);
    }

    public void Save(AudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string customEndpoint = (settings.CustomTtsEndpointUrl ?? string.Empty).Trim();
        if (settings.TtsProvider == TtsProviderKind.CustomHttp && !AiSettings.IsValidEndpoint(customEndpoint))
        {
            throw new ArgumentException(
                "Endpoint TTS kustom wajib memakai https://, atau http:// hanya untuk localhost/127.0.0.1/::1.",
                nameof(settings));
        }

        if (!string.IsNullOrEmpty(customEndpoint) && !AiSettings.IsValidEndpoint(customEndpoint))
        {
            throw new ArgumentException(
                "Endpoint TTS kustom tidak valid. Gunakan https:// (atau http:// untuk loopback saja).",
                nameof(settings));
        }

        AudioSettings defaults = AudioSettings.CreateDefault();
        double volume = double.IsFinite(settings.Volume)
            ? Math.Clamp(settings.Volume, 0.0, 1.0)
            : defaults.Volume;
        TtsProviderKind ttsProvider = Enum.IsDefined(settings.TtsProvider)
            ? settings.TtsProvider
            : defaults.TtsProvider;
        string ttsModel = string.IsNullOrWhiteSpace(settings.TtsModel)
            ? defaults.TtsModel
            : settings.TtsModel.Trim();
        string ttsVoice = string.IsNullOrWhiteSpace(settings.TtsVoice)
            ? defaults.TtsVoice
            : settings.TtsVoice.Trim();
        string ttsLanguageCode = string.IsNullOrWhiteSpace(settings.TtsLanguageCode)
            ? defaults.TtsLanguageCode
            : settings.TtsLanguageCode.Trim();
        string ttsStyle = (settings.TtsStyle ?? string.Empty).Trim();
        int maxTtsChars = Math.Clamp(
            settings.MaxTtsChars,
            AudioSettings.MinMaxTtsChars,
            AudioSettings.MaxMaxTtsChars);
        string ambientMode = AudioSettings.NormalizeAmbientMode(settings.AmbientMode);
        double ambientVolume = double.IsFinite(settings.AmbientVolume)
            ? Math.Clamp(settings.AmbientVolume, 0.0, 1.0)
            : defaults.AmbientVolume;
        double sfxVolume = double.IsFinite(settings.SfxVolume)
            ? Math.Clamp(settings.SfxVolume, 0.0, 1.0)
            : defaults.SfxVolume;

        using SqliteConnection connection = _database.OpenConnection();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT OR REPLACE INTO settings (key, value) VALUES ($key, $value);";

        SqliteParameter keyParam = cmd.Parameters.Add("$key", SqliteType.Text);
        SqliteParameter valueParam = cmd.Parameters.Add("$value", SqliteType.Text);

        WriteSetting(cmd, keyParam, valueParam, KeySoundEnabled, settings.SoundEnabled ? "true" : "false");
        WriteSetting(cmd, keyParam, valueParam, KeyVolume, volume.ToString("R", CultureInfo.InvariantCulture));
        WriteSetting(cmd, keyParam, valueParam, KeySfxEnabled, settings.SfxEnabled ? "true" : "false");
        WriteSetting(cmd, keyParam, valueParam, KeyVoiceClipsEnabled, settings.VoiceClipsEnabled ? "true" : "false");
        WriteSetting(cmd, keyParam, valueParam, KeyAutoSpeakChat, settings.AutoSpeakChat ? "true" : "false");
        WriteSetting(cmd, keyParam, valueParam, KeyTtsProvider, ttsProvider.ToString());
        WriteSetting(cmd, keyParam, valueParam, KeyTtsModel, ttsModel);
        WriteSetting(cmd, keyParam, valueParam, KeyTtsVoice, ttsVoice);
        WriteSetting(cmd, keyParam, valueParam, KeyTtsLanguageCode, ttsLanguageCode);
        WriteSetting(cmd, keyParam, valueParam, KeyTtsStyle, ttsStyle);
        WriteSetting(cmd, keyParam, valueParam, KeyCustomTtsEndpoint, customEndpoint);
        WriteSetting(cmd, keyParam, valueParam, KeyMaxTtsChars, maxTtsChars.ToString(CultureInfo.InvariantCulture));
        WriteSetting(cmd, keyParam, valueParam, KeyAmbientMode, ambientMode);
        WriteSetting(cmd, keyParam, valueParam, KeyAmbientVolume, ambientVolume.ToString("R", CultureInfo.InvariantCulture));
        WriteSetting(cmd, keyParam, valueParam, KeySfxVolume, sfxVolume.ToString("R", CultureInfo.InvariantCulture));
        WriteSetting(cmd, keyParam, valueParam, KeyAutonomousActivityVoice, settings.AutonomousActivityVoiceEnabled ? "true" : "false");

        transaction.Commit();
    }

    private static bool ReadBool(Dictionary<string, string> values, string key, bool fallback) =>
        values.TryGetValue(key, out string? raw) && bool.TryParse(raw, out bool parsed)
            ? parsed
            : fallback;

    private static double ReadClampedDouble(
        Dictionary<string, string> values,
        string key,
        double min,
        double max,
        double fallback)
    {
        if (values.TryGetValue(key, out string? raw) &&
            double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
            double.IsFinite(parsed))
        {
            return Math.Clamp(parsed, min, max);
        }

        return fallback;
    }

    private static int ReadClampedInt(
        Dictionary<string, string> values,
        string key,
        int min,
        int max,
        int fallback)
    {
        if (values.TryGetValue(key, out string? raw) &&
            int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            return Math.Clamp(parsed, min, max);
        }

        return fallback;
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
