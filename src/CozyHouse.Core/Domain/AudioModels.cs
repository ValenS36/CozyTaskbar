using System.Collections.ObjectModel;

namespace CozyHouse.Core.Domain;

/// <summary>
/// Canonical moments where character voice clips and cozy house SFX can play.
/// </summary>
public enum VoiceCueKind
{
    GreetMorning,
    GreetAfternoon,
    GreetEvening,
    GreetNight,
    Headpat,
    Cook,
    Eat,
    Study,
    Sleep,
    TendGarden,
    PomodoroDone,
    BreakDone,
    TaskReward,
    DecorPlaced,
    Click,
    IdleHum,
    IdleChat,
    AppStartup,
    AppGoodbye,
    PomodoroStart,
    ShopBuy,
    FriendVisitIn,
    FriendVisitOut
}

/// <summary>
/// Supported dynamic text-to-speech providers for AI chat replies.
/// </summary>
public enum TtsProviderKind
{
    Disabled,
    Gemini,
    CustomHttp
}

/// <summary>
/// Mapping helpers between <see cref="VoiceCueKind"/> and manifest/filename keys.
/// </summary>
public static class VoiceCueKeys
{
    private static readonly (VoiceCueKind Kind, string Key)[] Entries =
    [
        (VoiceCueKind.GreetMorning, "greet_morning"),
        (VoiceCueKind.GreetAfternoon, "greet_afternoon"),
        (VoiceCueKind.GreetEvening, "greet_evening"),
        (VoiceCueKind.GreetNight, "greet_night"),
        (VoiceCueKind.Headpat, "headpat"),
        (VoiceCueKind.Cook, "cook"),
        (VoiceCueKind.Eat, "eat"),
        (VoiceCueKind.Study, "study"),
        (VoiceCueKind.Sleep, "sleep"),
        (VoiceCueKind.TendGarden, "tend_garden"),
        (VoiceCueKind.PomodoroDone, "pomodoro_done"),
        (VoiceCueKind.BreakDone, "break_done"),
        (VoiceCueKind.TaskReward, "task_reward"),
        (VoiceCueKind.DecorPlaced, "decor_placed"),
        (VoiceCueKind.Click, "click"),
        (VoiceCueKind.IdleHum, "idle_hum"),
        (VoiceCueKind.IdleChat, "idle_chat"),
        (VoiceCueKind.AppStartup, "app_startup"),
        (VoiceCueKind.AppGoodbye, "app_goodbye"),
        (VoiceCueKind.PomodoroStart, "pomodoro_start"),
        (VoiceCueKind.ShopBuy, "shop_buy"),
        (VoiceCueKind.FriendVisitIn, "friend_visit_in"),
        (VoiceCueKind.FriendVisitOut, "friend_visit_out")
    ];

    private static readonly Dictionary<string, VoiceCueKind> KeyToKind =
        Entries.ToDictionary(entry => entry.Key, entry => entry.Kind, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<VoiceCueKind, string> KindToKey =
        Entries.ToDictionary(entry => entry.Kind, entry => entry.Key);

    public static IReadOnlyList<string> AllKeys { get; } =
        Array.AsReadOnly(Entries.Select(entry => entry.Key).ToArray());

    public static string ToKey(VoiceCueKind cue) =>
        KindToKey.TryGetValue(cue, out string? key) ? key : "click";

    public static bool TryParseCueKey(string? raw, out VoiceCueKind kind)
    {
        kind = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string normalized = raw.Trim().ToLowerInvariant();
        if (KeyToKind.TryGetValue(normalized, out kind))
        {
            return true;
        }

        // Recognize numbered clip variants such as "headpat_1" or "greet_morning_02".
        int lastUnderscore = normalized.LastIndexOf('_');
        if (lastUnderscore > 0 && lastUnderscore < normalized.Length - 1)
        {
            ReadOnlySpan<char> suffix = normalized.AsSpan(lastUnderscore + 1);
            bool allDigits = true;
            for (int i = 0; i < suffix.Length; i++)
            {
                if (!char.IsAsciiDigit(suffix[i]))
                {
                    allDigits = false;
                    break;
                }
            }

            if (allDigits)
            {
                string prefix = normalized[..lastUnderscore];
                return KeyToKind.TryGetValue(prefix, out kind);
            }
        }

        return false;
    }
}

/// <summary>
/// Optional voice metadata embedded in a custom character manifest.
/// </summary>
public sealed record CharacterVoiceDef(
    string LanguageCode,
    string GeminiVoice,
    string GeminiStyle,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Clips,
    IReadOnlyDictionary<string, string>? Subtitles = null)
{
    public static IReadOnlyDictionary<string, string> EmptySubtitles { get; } =
        new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    public IReadOnlyDictionary<string, string>? Subtitles { get; init; } = Subtitles ?? EmptySubtitles;

    public static CharacterVoiceDef Empty { get; } = new(
        LanguageCode: string.Empty,
        GeminiVoice: string.Empty,
        GeminiStyle: string.Empty,
        Clips: new ReadOnlyDictionary<string, IReadOnlyList<string>>(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)),
        Subtitles: EmptySubtitles);
}

/// <summary>
/// Persisted non-secret audio, local voice pack, SFX, and dynamic TTS preferences.
/// </summary>
public sealed record AudioSettings(
    bool SoundEnabled,
    double Volume,
    bool SfxEnabled,
    bool VoiceClipsEnabled,
    bool AutoSpeakChat,
    TtsProviderKind TtsProvider,
    string TtsModel,
    string TtsVoice,
    string TtsLanguageCode,
    string TtsStyle,
    string CustomTtsEndpointUrl,
    int MaxTtsChars,
    string AmbientMode = AudioSettings.DefaultAmbientMode,
    double AmbientVolume = AudioSettings.DefaultAmbientVolume,
    double SfxVolume = AudioSettings.DefaultSfxVolume,
    bool AutonomousActivityVoiceEnabled = AudioSettings.DefaultAutonomousActivityVoiceEnabled)
{
    public const string DefaultGeminiTtsModel = "gemini-3.8-flash-lite-tts";
    public const string DefaultGeminiVoice = "Kore";
    public const string DefaultLanguageCode = "ja-JP";
    public const string DefaultTtsStyle = "calm, warm, gentle young Japanese female voice";
    public const double DefaultVolume = 0.8;
    public const int MinMaxTtsChars = 40;
    public const int MaxMaxTtsChars = 500;
    public const int DefaultMaxTtsChars = 220;
    public const string DefaultAmbientMode = "off";
    public const double DefaultAmbientVolume = 0.35;
    public const double DefaultSfxVolume = 0.60;
    public const bool DefaultAutonomousActivityVoiceEnabled = true;

    public static IReadOnlyList<string> AllowedAmbientModes { get; } =
        Array.AsReadOnly(["off", "rain", "fireplace"]);

    public static string NormalizeAmbientMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return DefaultAmbientMode;
        }

        string normalized = mode.Trim().ToLowerInvariant();
        return normalized is "off" or "rain" or "fireplace"
            ? normalized
            : DefaultAmbientMode;
    }

    public static AudioSettings CreateDefault() => new(
        SoundEnabled: true,
        Volume: DefaultVolume,
        SfxEnabled: true,
        VoiceClipsEnabled: true,
        AutoSpeakChat: false,
        TtsProvider: TtsProviderKind.Gemini,
        TtsModel: DefaultGeminiTtsModel,
        TtsVoice: DefaultGeminiVoice,
        TtsLanguageCode: DefaultLanguageCode,
        TtsStyle: DefaultTtsStyle,
        CustomTtsEndpointUrl: string.Empty,
        MaxTtsChars: DefaultMaxTtsChars,
        AmbientMode: DefaultAmbientMode,
        AmbientVolume: DefaultAmbientVolume,
        SfxVolume: DefaultSfxVolume,
        AutonomousActivityVoiceEnabled: DefaultAutonomousActivityVoiceEnabled);
}

/// <summary>
/// Result returned when creating a custom voice persona via Gemini Voice Design.
/// </summary>
public sealed record DesignedVoiceResult(
    string VoiceId,
    string DisplayName,
    byte[]? SampleWavBytes);
