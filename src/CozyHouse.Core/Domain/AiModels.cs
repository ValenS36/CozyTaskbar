namespace CozyHouse.Core.Domain;

/// <summary>
/// Supported remote or local loopback AI provider protocols.
/// </summary>
public enum AiProviderKind
{
    OpenAiCompatible,
    Gemini
}

/// <summary>
/// Non-secret configuration for the AI companion and chat window.
/// </summary>
public sealed record AiSettings(
    AiProviderKind Provider,
    string EndpointUrl,
    string ModelName,
    string CharacterDisplayName,
    string SystemPrompt,
    string Greeting,
    bool MuteNotifications)
{
    private const string DefaultEndpointUrl = "https://api.openai.com/v1/chat/completions";
    private const string DefaultCharacterDisplayName = "Penghuni";
    private const string DefaultSystemPrompt =
        "Kamu adalah teman kecil yang hangat, santai, dan suportif di rumah taskbar. Jawab singkat dan ramah dalam bahasa Indonesia.";
    private const string DefaultGreeting =
        "Hai! Ada yang mau dikerjakan atau diceritakan hari ini?";

    public static AiSettings CreateDefault() => new(
        Provider: AiProviderKind.OpenAiCompatible,
        EndpointUrl: DefaultEndpointUrl,
        ModelName: string.Empty,
        CharacterDisplayName: DefaultCharacterDisplayName,
        SystemPrompt: DefaultSystemPrompt,
        Greeting: DefaultGreeting,
        MuteNotifications: false);

    public static bool IsValidEndpoint(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            if (uri.IsLoopback)
            {
                return true;
            }

            string normalizedHost = uri.DnsSafeHost.Trim('[', ']');
            return string.Equals(normalizedHost, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedHost, "127.0.0.1", StringComparison.Ordinal)
                || string.Equals(normalizedHost, "::1", StringComparison.Ordinal);
        }

        return false;
    }
}

public sealed record ChatMessageRecord(
    long Id,
    string CharacterId,
    string Role,
    string Content,
    DateTimeOffset CreatedAt);

public sealed record AiHouseContext(
    DateTimeOffset LocalNow,
    RoomId CurrentRoom,
    CharacterFsmState FsmState,
    AiSettings Settings,
    int TodayFocusMinutes = 0,
    int CoinBalance = 0,
    string? PendingTasksSummary = null,
    int BondLevel = 1,
    int StreakDays = 0,
    string? RecentBooksSummary = null);

public sealed record AiTaskDraft(
    string Title,
    string Description,
    string Category,
    TaskDifficulty Difficulty,
    int ClampedCoins);

public sealed record AiResult<T>(
    bool IsSuccess,
    T? Value,
    string? ErrorMessage);
