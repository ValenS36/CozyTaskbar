using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Productivity;

namespace CozyHouse.Core.Ai;

/// <summary>
/// Stateless HTTP adaptor for OpenAI-compatible and Gemini endpoints plus safe task JSON parsing.
/// </summary>
public sealed class AiClientService(HttpClient httpClient, ISecretStore secretStore)
{
    public const int MaxContextMessages = 12;
    public const int MaxResponseBytes = 4 * 1024 * 1024;
    public const int MaxErrorResponseBytes = 256 * 1024;

    private const string DefaultTaskCategory = "Umum";
    private const int DefaultSuggestedCoins = 20;
    private const int MaxErrorBodyLength = 240;
    private const string GeminiApiKeyHeader = "x-goog-api-key";
    private const string RedactedPlaceholder = "[REDACTED]";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    private readonly ISecretStore _secretStore = secretStore ?? throw new ArgumentNullException(nameof(secretStore));

    public Task<AiResult<string>> SendChatAsync(
        AiHouseContext context,
        IReadOnlyList<ChatMessageRecord> history,
        string userMessage,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Settings);
        ArgumentNullException.ThrowIfNull(history);

        if (string.IsNullOrWhiteSpace(userMessage))
        {
            return Task.FromResult(Fail<string>("Pesan tidak boleh kosong.", null));
        }

        string systemPrompt = BuildChatSystemPrompt(context);
        IReadOnlyList<ChatMessageRecord> trimmedHistory = TakeLastConversationMessages(history, MaxContextMessages);
        return SendTextPromptAsync(context.Settings, systemPrompt, trimmedHistory, userMessage.Trim(), ct);
    }

    public async Task<AiResult<AiTaskDraft>> GenerateTaskAsync(
        AiHouseContext context,
        string userGoal,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Settings);

        if (string.IsNullOrWhiteSpace(userGoal))
        {
            return Fail<AiTaskDraft>("Tujuan task tidak boleh kosong.", null);
        }

        string systemPrompt = BuildTaskSystemPrompt(context);
        AiResult<string> reply = await SendTextPromptAsync(
            context.Settings,
            systemPrompt,
            [],
            userGoal.Trim(),
            ct).ConfigureAwait(false);

        if (!reply.IsSuccess || reply.Value is null)
        {
            return new AiResult<AiTaskDraft>(false, null, reply.ErrorMessage);
        }

        return ParseTaskDraft(reply.Value);
    }

    public Task<AiResult<string>> TestConnectionAsync(
        AiSettings settings,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        const string systemPrompt = "Kamu sedang diuji koneksinya. Jawab sangat singkat dalam bahasa Indonesia.";
        const string pingMessage = "Balas singkat: OK";
        return SendTextPromptAsync(settings, systemPrompt, [], pingMessage, ct);
    }

    public static string BuildOpenAiRequestUrl(string endpointUrl)
    {
        if (!AiSettings.IsValidEndpoint(endpointUrl))
        {
            throw new ArgumentException(
                "Endpoint AI tidak valid. Gunakan https:// (atau http:// hanya untuk localhost/127.0.0.1/::1).",
                nameof(endpointUrl));
        }

        var uri = new Uri(endpointUrl.Trim(), UriKind.Absolute);
        string path = uri.AbsolutePath.TrimEnd('/');
        string resolvedPath;

        if (path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            resolvedPath = path;
        }
        else if (path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            resolvedPath = path + "/chat/completions";
        }
        else
        {
            resolvedPath = path + "/v1/chat/completions";
        }

        var builder = new UriBuilder(uri)
        {
            Path = resolvedPath,
            Fragment = string.Empty
        };

        return builder.Uri.AbsoluteUri;
    }

    public static string BuildGeminiRequestUrl(string endpointUrl, string modelName)
    {
        if (!AiSettings.IsValidEndpoint(endpointUrl))
        {
            throw new ArgumentException(
                "Endpoint AI tidak valid. Gunakan https:// (atau http:// hanya untuk localhost/127.0.0.1/::1).",
                nameof(endpointUrl));
        }

        var uri = new Uri(endpointUrl.Trim(), UriKind.Absolute);
        if (HasKeyQueryParameter(uri.Query))
        {
            throw new ArgumentException(
                "Jangan menaruh API key (?key=) di URL endpoint Gemini. Hapus parameter key dari URL; kunci dikirim lewat header x-goog-api-key.",
                nameof(endpointUrl));
        }

        string path = uri.AbsolutePath.TrimEnd('/');
        string resolvedPath;

        if (path.EndsWith(":generateContent", StringComparison.OrdinalIgnoreCase))
        {
            resolvedPath = path;
        }
        else
        {
            string normalizedModel = NormalizeGeminiModelName(modelName);
            if (string.IsNullOrEmpty(normalizedModel))
            {
                throw new ArgumentException("Nama model Gemini belum diisi.", nameof(modelName));
            }

            string escapedModel = Uri.EscapeDataString(normalizedModel);
            if (path.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
            {
                resolvedPath = $"{path}/{escapedModel}:generateContent";
            }
            else if (path.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            {
                resolvedPath = $"{path}/models/{escapedModel}:generateContent";
            }
            else
            {
                resolvedPath = $"{path}/v1beta/models/{escapedModel}:generateContent";
            }
        }

        var builder = new UriBuilder(uri)
        {
            Path = resolvedPath,
            Fragment = string.Empty
        };

        return builder.Uri.AbsoluteUri;
    }

    public static AiResult<AiTaskDraft> ParseTaskDraft(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new AiResult<AiTaskDraft>(false, null, "Respons AI kosong sehingga draft task tidak dapat dibaca.");
        }

        string? jsonObject = ExtractJsonObject(rawText);
        if (jsonObject is null)
        {
            return new AiResult<AiTaskDraft>(false, null, "AI tidak mengembalikan objek JSON task yang valid.");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(jsonObject);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new AiResult<AiTaskDraft>(false, null, "Format draft task harus berupa objek JSON.");
            }

            if (!TryGetPropertyIgnoreCase(root, "title", out JsonElement titleElement)
                || titleElement.ValueKind != JsonValueKind.String)
            {
                return new AiResult<AiTaskDraft>(false, null, "Draft task dari AI tidak memiliki judul (title) yang valid.");
            }

            string title = titleElement.GetString()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(title))
            {
                return new AiResult<AiTaskDraft>(false, null, "Draft task dari AI tidak memiliki judul (title) yang valid.");
            }

            string description = string.Empty;
            if (TryGetPropertyIgnoreCase(root, "description", out JsonElement descElement)
                && descElement.ValueKind == JsonValueKind.String)
            {
                description = descElement.GetString()?.Trim() ?? string.Empty;
            }

            string category = DefaultTaskCategory;
            if (TryGetPropertyIgnoreCase(root, "category", out JsonElement categoryElement)
                && categoryElement.ValueKind == JsonValueKind.String)
            {
                string? rawCategory = categoryElement.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(rawCategory))
                {
                    category = rawCategory;
                }
            }

            TaskDifficulty difficulty = TaskDifficulty.Easy;
            if (TryGetPropertyIgnoreCase(root, "difficulty", out JsonElement difficultyElement)
                && difficultyElement.ValueKind == JsonValueKind.String)
            {
                difficulty = ParseDifficulty(difficultyElement.GetString());
            }

            int suggestedCoins = DefaultSuggestedCoins;
            if (TryGetPropertyIgnoreCase(root, "suggested_coins", out JsonElement coinsElement)
                && coinsElement.ValueKind == JsonValueKind.Number)
            {
                suggestedCoins = ReadClampedInt32(coinsElement, DefaultSuggestedCoins);
            }

            int clampedCoins = EconomyAndTaskService.ClampAiCoinReward(difficulty, suggestedCoins);
            var draft = new AiTaskDraft(title, description, category, difficulty, clampedCoins);
            return new AiResult<AiTaskDraft>(true, draft, null);
        }
        catch (JsonException)
        {
            return new AiResult<AiTaskDraft>(false, null, "Format JSON draft task dari AI tidak valid atau terpotong.");
        }
    }

    private async Task<AiResult<string>> SendTextPromptAsync(
        AiSettings settings,
        string systemPrompt,
        IReadOnlyList<ChatMessageRecord> trimmedHistory,
        string userMessage,
        CancellationToken ct)
    {
        string? rawApiKey = _secretStore.Load();
        string? trimmedApiKey = rawApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedApiKey))
        {
            return Fail<string>(
                "API key belum diatur. Silakan simpan API key di pengaturan AI terlebih dahulu.",
                rawApiKey);
        }

        if (!IsValidHeaderApiKey(trimmedApiKey))
        {
            return Fail<string>(
                "Format API key tidak valid. Pastikan tidak ada spasi atau karakter tersembunyi.",
                rawApiKey);
        }

        if (!AiSettings.IsValidEndpoint(settings.EndpointUrl))
        {
            return Fail<string>(
                "Endpoint AI tidak valid. Gunakan https:// (atau http:// hanya untuk localhost/127.0.0.1/::1).",
                rawApiKey);
        }

        if (settings.Provider == AiProviderKind.Gemini)
        {
            var endpointUri = new Uri(settings.EndpointUrl.Trim(), UriKind.Absolute);
            if (HasKeyQueryParameter(endpointUri.Query))
            {
                return Fail<string>(
                    "Jangan menaruh API key (?key=) di URL endpoint Gemini. Hapus parameter key dari URL; kunci dikirim aman lewat header x-goog-api-key.",
                    rawApiKey);
            }
        }

        string requestUrl;
        string requestJson;
        try
        {
            if (settings.Provider == AiProviderKind.Gemini)
            {
                requestUrl = BuildGeminiRequestUrl(settings.EndpointUrl, settings.ModelName);
                requestJson = BuildGeminiRequestJson(systemPrompt, trimmedHistory, userMessage);
            }
            else if (settings.Provider == AiProviderKind.OpenAiCompatible)
            {
                if (string.IsNullOrWhiteSpace(settings.ModelName))
                {
                    return Fail<string>("Nama model AI belum diisi. Silakan isi nama model di pengaturan AI.", rawApiKey);
                }

                requestUrl = BuildOpenAiRequestUrl(settings.EndpointUrl);
                requestJson = BuildOpenAiRequestJson(settings.ModelName.Trim(), systemPrompt, trimmedHistory, userMessage);
            }
            else
            {
                return Fail<string>("Penyedia AI tidak dikenali.", rawApiKey);
            }
        }
        catch (ArgumentException ex)
        {
            return Fail<string>(ex.Message, rawApiKey);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl)
        {
            Content = new StringContent(requestJson, Encoding.UTF8, "application/json")
        };

        try
        {
            if (settings.Provider == AiProviderKind.Gemini)
            {
                request.Headers.TryAddWithoutValidation(GeminiApiKeyHeader, trimmedApiKey);
            }
            else
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", trimmedApiKey);
            }
        }
        catch (FormatException)
        {
            return Fail<string>(
                "Format API key tidak valid. Pastikan tidak ada spasi atau karakter tersembunyi.",
                rawApiKey);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            string responseBody = await ReadResponseBodySafelyAsync(response, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Fail<string>(FormatHttpError(response.StatusCode, responseBody, rawApiKey), rawApiKey);
            }

            return settings.Provider == AiProviderKind.Gemini
                ? ParseGeminiResponse(responseBody, rawApiKey)
                : ParseOpenAiResponse(responseBody, rawApiKey);
        }
        catch (InvalidOperationException ex)
        {
            return Fail<string>(ex.Message, rawApiKey);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Fail<string>("Permintaan ke AI dibatalkan.", rawApiKey);
        }
        catch (OperationCanceledException)
        {
            return Fail<string>("Waktu tunggu permintaan ke AI habis (30 detik). Silakan coba lagi.", rawApiKey);
        }
        catch (HttpRequestException ex)
        {
            return Fail<string>(
                $"Tidak dapat terhubung ke layanan AI. Periksa koneksi internet atau alamat endpoint: {ex.Message}",
                rawApiKey);
        }
    }

    private static string BuildChatSystemPrompt(AiHouseContext context)
    {
        AiSettings defaults = AiSettings.CreateDefault();
        string persona = string.IsNullOrWhiteSpace(context.Settings.SystemPrompt)
            ? defaults.SystemPrompt
            : context.Settings.SystemPrompt.Trim();
        string displayName = string.IsNullOrWhiteSpace(context.Settings.CharacterDisplayName)
            ? defaults.CharacterDisplayName
            : context.Settings.CharacterDisplayName.Trim();
        string localTime = context.LocalNow.ToString("yyyy-MM-dd HH:mm (zzz)", CultureInfo.InvariantCulture);
        string roomName = context.CurrentRoom.ToDisplayName();
        int focusMinutes = Math.Max(0, context.TodayFocusMinutes);
        int coinBalance = Math.Max(0, context.CoinBalance);
        int bondLevel = Math.Clamp(context.BondLevel, 1, 10);
        int streakDays = Math.Max(0, context.StreakDays);

        var lines = new List<string>
        {
            persona,
            string.Empty,
            "Konteks rumah saat ini:",
            $"- Nama karakter: {displayName}",
            $"- Waktu lokal: {localTime}",
            $"- Ruangan aktif: {roomName}",
            $"- Status aktivitas: {context.FsmState}",
            $"- Fokus hari ini: {focusMinutes} menit",
            $"- Saldo koin: {coinBalance}",
            $"- Level keakraban: {bondLevel}",
            $"- Streak harian: {streakDays} hari"
        };

        if (!string.IsNullOrWhiteSpace(context.PendingTasksSummary))
        {
            lines.Add($"- Task tertunda: {context.PendingTasksSummary.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(context.RecentBooksSummary))
        {
            lines.Add($"- Buku terbaru: {context.RecentBooksSummary.Trim()}");
        }

        return string.Join('\n', lines);
    }

    private static string BuildTaskSystemPrompt(AiHouseContext context)
    {
        string localTime = context.LocalNow.ToString("yyyy-MM-dd HH:mm (zzz)", CultureInfo.InvariantCulture);
        string roomName = context.CurrentRoom.ToDisplayName();
        string pendingLine = string.IsNullOrWhiteSpace(context.PendingTasksSummary)
            ? string.Empty
            : $"\nHindari membuat task duplikat dengan daftar yang sudah tertunda berikut: {context.PendingTasksSummary.Trim()}";

        return $$"""
            Kamu membantu mengubah tujuan pengguna menjadi satu task produktif dalam bahasa Indonesia.
            Balas hanya dengan satu objek JSON valid tanpa teks lain:
            {"title":"judul singkat","description":"langkah singkat","category":"Umum","difficulty":"easy|medium|hard","suggested_coins":20}
            Aturan: title wajib terisi, difficulty harus easy/medium/hard, suggested_coins bilangan bulat 10-100.
            Konteks: waktu lokal {{localTime}}, ruangan aktif {{roomName}}.{{pendingLine}}
            """;
    }

    private static IReadOnlyList<ChatMessageRecord> TakeLastConversationMessages(
        IReadOnlyList<ChatMessageRecord> history,
        int maxCount)
    {
        if (history.Count == 0 || maxCount <= 0)
        {
            return [];
        }

        var filtered = new List<ChatMessageRecord>(Math.Min(history.Count, maxCount * 2));
        foreach (ChatMessageRecord? message in history)
        {
            if (message is null || string.IsNullOrWhiteSpace(message.Content))
            {
                continue;
            }

            if (string.Equals(message.Role, "user", StringComparison.OrdinalIgnoreCase)
                || string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase))
            {
                filtered.Add(message);
            }
        }

        if (filtered.Count <= maxCount)
        {
            return filtered;
        }

        return filtered.GetRange(filtered.Count - maxCount, maxCount);
    }

    private static string BuildOpenAiRequestJson(
        string modelName,
        string systemPrompt,
        IReadOnlyList<ChatMessageRecord> trimmedHistory,
        string userMessage)
    {
        var messages = new List<object>(trimmedHistory.Count + 2)
        {
            new { role = "system", content = systemPrompt }
        };

        foreach (ChatMessageRecord item in trimmedHistory)
        {
            string role = string.Equals(item.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "assistant"
                : "user";
            messages.Add(new { role, content = item.Content });
        }

        messages.Add(new { role = "user", content = userMessage });
        return JsonSerializer.Serialize(new { model = modelName, messages });
    }

    private static string BuildGeminiRequestJson(
        string systemPrompt,
        IReadOnlyList<ChatMessageRecord> trimmedHistory,
        string userMessage)
    {
        var turns = new List<(string Role, string Text)>(trimmedHistory.Count + 1);

        void AddTurn(string role, string text)
        {
            if (turns.Count == 0 && role == "model")
            {
                return;
            }

            if (turns.Count > 0 && turns[^1].Role == role)
            {
                turns[^1] = (role, $"{turns[^1].Text}\n\n{text}");
            }
            else
            {
                turns.Add((role, text));
            }
        }

        foreach (ChatMessageRecord item in trimmedHistory)
        {
            string role = string.Equals(item.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "model"
                : "user";
            AddTurn(role, item.Content);
        }

        AddTurn("user", userMessage);

        var contents = new List<object>(turns.Count);
        foreach ((string role, string text) in turns)
        {
            contents.Add(new { role, parts = new[] { new { text } } });
        }

        return JsonSerializer.Serialize(new
        {
            systemInstruction = new { parts = new[] { new { text = systemPrompt } } },
            contents
        });
    }

    private static AiResult<string> ParseOpenAiResponse(string responseBody, string? rawApiKey)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return Fail<string>("Respons dari layanan AI kosong.", rawApiKey);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("choices", out JsonElement choices)
                || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                return Fail<string>("Respons OpenAI-compatible tidak memiliki choices.", rawApiKey);
            }

            JsonElement firstChoice = choices[0];
            if (firstChoice.ValueKind != JsonValueKind.Object
                || !firstChoice.TryGetProperty("message", out JsonElement message)
                || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out JsonElement content)
                || content.ValueKind != JsonValueKind.String)
            {
                return Fail<string>("Format isi pesan pada respons OpenAI-compatible tidak sesuai.", rawApiKey);
            }

            string text = content.GetString()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                return Fail<string>("AI mengembalikan jawaban kosong.", rawApiKey);
            }

            return new AiResult<string>(true, text, null);
        }
        catch (JsonException)
        {
            return Fail<string>("Format JSON respons dari layanan AI tidak valid.", rawApiKey);
        }
    }

    private static AiResult<string> ParseGeminiResponse(string responseBody, string? rawApiKey)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return Fail<string>("Respons dari layanan Gemini kosong.", rawApiKey);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Fail<string>("Respons Gemini tidak memiliki kandidat jawaban.", rawApiKey);
            }

            if (!doc.RootElement.TryGetProperty("candidates", out JsonElement candidates)
                || candidates.ValueKind != JsonValueKind.Array
                || candidates.GetArrayLength() == 0)
            {
                if (doc.RootElement.TryGetProperty("promptFeedback", out JsonElement feedback)
                    && feedback.ValueKind == JsonValueKind.Object
                    && feedback.TryGetProperty("blockReason", out JsonElement blockReason)
                    && blockReason.ValueKind == JsonValueKind.String)
                {
                    return Fail<string>($"Permintaan diblokir oleh Gemini ({blockReason.GetString()}).", rawApiKey);
                }

                return Fail<string>("Respons Gemini tidak memiliki kandidat jawaban.", rawApiKey);
            }

            JsonElement firstCandidate = candidates[0];
            if (firstCandidate.ValueKind != JsonValueKind.Object
                || !firstCandidate.TryGetProperty("content", out JsonElement content)
                || content.ValueKind != JsonValueKind.Object
                || !content.TryGetProperty("parts", out JsonElement parts)
                || parts.ValueKind != JsonValueKind.Array)
            {
                return Fail<string>("Format isi pesan pada respons Gemini tidak sesuai.", rawApiKey);
            }

            var sb = new StringBuilder();
            foreach (JsonElement part in parts.EnumerateArray())
            {
                if (part.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (part.TryGetProperty("thought", out JsonElement isThought)
                    && isThought.ValueKind == JsonValueKind.True)
                {
                    continue;
                }

                if (part.TryGetProperty("text", out JsonElement textElement)
                    && textElement.ValueKind == JsonValueKind.String)
                {
                    string? chunk = textElement.GetString();
                    if (!string.IsNullOrEmpty(chunk))
                    {
                        sb.Append(chunk);
                    }
                }
            }

            string text = sb.ToString().Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                return Fail<string>("Gemini mengembalikan jawaban kosong.", rawApiKey);
            }

            return new AiResult<string>(true, text, null);
        }
        catch (JsonException)
        {
            return Fail<string>("Format JSON respons dari layanan Gemini tidak valid.", rawApiKey);
        }
    }

    private static async Task<string> ReadResponseBodySafelyAsync(
        HttpResponseMessage response,
        CancellationToken ct)
    {
        bool truncateOnLimit = !response.IsSuccessStatusCode;
        int maxBytes = truncateOnLimit ? MaxErrorResponseBytes : MaxResponseBytes;

        if (!truncateOnLimit &&
            response.Content.Headers.ContentLength is long contentLength &&
            contentLength > maxBytes)
        {
            throw new InvalidOperationException(
                $"Ukuran respons dari layanan AI melebihi batas aman ({maxBytes / (1024 * 1024)} MB).");
        }

        try
        {
            await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            byte[] buffer = new byte[16 * 1024];
            int totalRead = 0;

            while (true)
            {
                int remaining = truncateOnLimit ? maxBytes - totalRead : buffer.Length;
                if (remaining <= 0)
                {
                    break;
                }

                int toRead = Math.Min(buffer.Length, remaining);
                int read = await stream.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (!truncateOnLimit && totalRead > maxBytes)
                {
                    throw new InvalidOperationException(
                        $"Ukuran respons dari layanan AI melebihi batas aman ({maxBytes / (1024 * 1024)} MB).");
                }

                ms.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private static string FormatHttpError(HttpStatusCode statusCode, string rawBody, string? rawApiKey)
    {
        int code = (int)statusCode;
        string summary = statusCode switch
        {
            HttpStatusCode.Unauthorized => $"API key tidak valid atau tidak memiliki izin (HTTP {code}).",
            HttpStatusCode.Forbidden => $"Akses ditolak oleh layanan AI (HTTP {code}).",
            HttpStatusCode.NotFound => $"Endpoint atau nama model AI tidak ditemukan (HTTP {code}).",
            HttpStatusCode.TooManyRequests => $"Batas permintaan AI tercapai (HTTP {code}). Silakan coba beberapa saat lagi.",
            _ when code >= 500 => $"Layanan AI sedang mengalami gangguan (HTTP {code}).",
            _ => $"Permintaan ke AI gagal (HTTP {code})."
        };

        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return summary;
        }

        // Redact before parsing or truncating so keys straddling the truncation cut are never leaked.
        string sanitizedBody = SanitizeError(rawBody, rawApiKey);
        string detail = ExtractErrorDetail(sanitizedBody, rawApiKey);
        if (string.IsNullOrWhiteSpace(detail))
        {
            return summary;
        }

        if (detail.Length > MaxErrorBodyLength)
        {
            detail = detail[..MaxErrorBodyLength] + "...";
        }

        return $"{summary} Detail: {detail}";
    }

    private static string ExtractErrorDetail(string sanitizedBody, string? rawApiKey)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(sanitizedBody);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out JsonElement errorElement))
            {
                if (errorElement.ValueKind == JsonValueKind.Object
                    && errorElement.TryGetProperty("message", out JsonElement messageElement)
                    && messageElement.ValueKind == JsonValueKind.String)
                {
                    return CollapseWhitespace(SanitizeError(messageElement.GetString() ?? string.Empty, rawApiKey));
                }

                if (errorElement.ValueKind == JsonValueKind.String)
                {
                    return CollapseWhitespace(SanitizeError(errorElement.GetString() ?? string.Empty, rawApiKey));
                }
            }
        }
        catch (JsonException)
        {
            // Fall through to plain text body snippet.
        }

        return CollapseWhitespace(sanitizedBody);
    }

    private static string CollapseWhitespace(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool previousWasSpace = false;
        foreach (char ch in text.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace)
                {
                    sb.Append(' ');
                    previousWasSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                previousWasSpace = false;
            }
        }

        return sb.ToString();
    }

    private static AiResult<T> Fail<T>(string message, string? rawApiKey) =>
        new(false, default, SanitizeError(message, rawApiKey));

    private static string SanitizeError(string message, string? rawApiKey)
    {
        if (string.IsNullOrEmpty(message))
        {
            return "Terjadi kesalahan saat menghubungi layanan AI.";
        }

        string sanitized = message;
        if (!string.IsNullOrWhiteSpace(rawApiKey))
        {
            string trimmed = rawApiKey.Trim();
            sanitized = sanitized.Replace(rawApiKey, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);

            if (!string.Equals(trimmed, rawApiKey, StringComparison.OrdinalIgnoreCase))
            {
                sanitized = sanitized.Replace(trimmed, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);
            }

            string escaped = Uri.EscapeDataString(trimmed);
            if (!string.Equals(escaped, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                sanitized = sanitized.Replace(escaped, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);
            }
        }

        return sanitized;
    }

    private static bool IsValidHeaderApiKey(string key)
    {
        if (key.Length == 0)
        {
            return false;
        }

        foreach (char ch in key)
        {
            if (ch <= ' ' || ch > '~')
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasKeyQueryParameter(string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return false;
        }

        string trimmed = query.TrimStart('?');
        foreach (string pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eqIndex = pair.IndexOf('=');
            string rawName = eqIndex >= 0 ? pair[..eqIndex] : pair;
            string decodedName = Uri.UnescapeDataString(rawName);
            if (string.Equals(decodedName, "key", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeGeminiModelName(string? modelName)
    {
        if (string.IsNullOrWhiteSpace(modelName))
        {
            return string.Empty;
        }

        string trimmed = modelName.Trim().Trim('/');
        if (trimmed.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["models/".Length..].Trim('/');
        }

        return trimmed;
    }

    private static string? ExtractJsonObject(string rawText)
    {
        string candidate = StripMarkdownCodeFence(rawText.Trim());
        if (candidate.StartsWith('['))
        {
            return null;
        }

        int start = candidate.IndexOf('{');
        if (start < 0)
        {
            return null;
        }

        int depth = 0;
        bool inString = false;
        bool escaped = false;

        for (int i = start; i < candidate.Length; i++)
        {
            char ch = candidate[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (ch == '\\')
                {
                    escaped = true;
                }
                else if (ch == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (ch == '"')
            {
                inString = true;
            }
            else if (ch == '{')
            {
                depth++;
            }
            else if (ch == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return candidate[start..(i + 1)];
                }
            }
        }

        return null;
    }

    private static string StripMarkdownCodeFence(string text)
    {
        int openIndex = text.IndexOf("```", StringComparison.Ordinal);
        int firstBrace = text.IndexOf('{');
        if (openIndex < 0 || (firstBrace >= 0 && firstBrace < openIndex))
        {
            return text;
        }

        int lineEnd = text.IndexOf('\n', openIndex + 3);
        if (lineEnd < 0)
        {
            return text;
        }

        int contentStart = lineEnd + 1;
        int closeIndex = text.IndexOf("```", contentStart, StringComparison.Ordinal);
        return closeIndex >= 0
            ? text[contentStart..closeIndex].Trim()
            : text[contentStart..].Trim();
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static TaskDifficulty ParseDifficulty(string? raw) =>
        raw?.Trim().ToLowerInvariant() switch
        {
            "medium" => TaskDifficulty.Medium,
            "hard" => TaskDifficulty.Hard,
            _ => TaskDifficulty.Easy
        };

    private static int ReadClampedInt32(JsonElement numberElement, int fallback)
    {
        if (numberElement.TryGetInt32(out int intValue))
        {
            return intValue;
        }

        if (numberElement.TryGetInt64(out long longValue))
        {
            return (int)Math.Clamp(longValue, int.MinValue, int.MaxValue);
        }

        if (numberElement.TryGetDouble(out double doubleValue)
            && !double.IsNaN(doubleValue)
            && !double.IsInfinity(doubleValue))
        {
            double rounded = Math.Round(doubleValue);
            return (int)Math.Clamp(rounded, int.MinValue, int.MaxValue);
        }

        return fallback;
    }
}
