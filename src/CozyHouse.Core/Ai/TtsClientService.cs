using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CozyHouse.Core.Domain;

namespace CozyHouse.Core.Ai;

/// <summary>
/// Stateless HTTP client for dynamic text-to-speech synthesis (Gemini 3.8 TTS or custom HTTP)
/// and Gemini Voice Design, backed by a bounded local disk audio cache.
/// </summary>
public sealed partial class TtsClientService(
    HttpClient httpClient,
    ISecretStore secretStore,
    ISecretStore? customTtsSecretStore = null)
{
    public const int MaxAudioResponseBytes = 10 * 1024 * 1024;
    public const int MaxGeminiJsonResponseBytes = 16 * 1024 * 1024;
    public const int MaxErrorResponseBytes = 256 * 1024;
    public const int MaxVoiceIdFileNameLength = 64;
    public const int MaxCacheFiles = 25;
    public const int DefaultSampleRate = 24000;
    public const string DefaultGeminiBaseUrl = "https://generativelanguage.googleapis.com";

    private const int MaxErrorBodyLength = 240;
    private const string FallbackVoiceIdFileName = "custom";
    private const string GeminiApiKeyHeader = "x-goog-api-key";
    private const string RedactedPlaceholder = "[REDACTED]";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(35);

    private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    private readonly ISecretStore _secretStore = secretStore ?? throw new ArgumentNullException(nameof(secretStore));
    private readonly ISecretStore? _customTtsSecretStore = customTtsSecretStore;

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"(?m)^\s{0,3}#{1,6}\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownHeadingRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"(?:^|[;\s])rate\s*=\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MimeRateRegex();

    public static string SanitizeVoiceIdForFileName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return FallbackVoiceIdFileName;
        }

        var sb = new StringBuilder(Math.Min(raw.Length, MaxVoiceIdFileNameLength));
        foreach (char ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')
            {
                sb.Append(ch);
                if (sb.Length >= MaxVoiceIdFileNameLength)
                {
                    break;
                }
            }
        }

        return sb.Length > 0 ? sb.ToString() : FallbackVoiceIdFileName;
    }

    public static string GetDefaultAudioCacheDirectory()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "CozyTaskbarHouse", "data", "audio_cache");
    }

    public static string BuildGeminiInteractionsUrl(string? baseEndpointUrl) =>
        BuildGeminiRootUrl(baseEndpointUrl, "/v1beta/interactions");

    public static string BuildGeminiVoicesUrl(string? baseEndpointUrl) =>
        BuildGeminiRootUrl(baseEndpointUrl, "/v1beta/voices");

    public static string PrepareTextForSpeech(string? rawText, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        int safeLimit = Math.Clamp(maxChars, AudioSettings.MinMaxTtsChars, AudioSettings.MaxMaxTtsChars);
        string cleaned = UrlRegex().Replace(rawText, " ");
        cleaned = MarkdownHeadingRegex().Replace(cleaned, string.Empty);
        cleaned = cleaned
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("```", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Replace("*", string.Empty, StringComparison.Ordinal);
        cleaned = WhitespaceRegex().Replace(cleaned, " ").Trim();

        if (cleaned.Length <= safeLimit)
        {
            return cleaned;
        }

        // Prefer cutting at a sentence boundary or space so speech ends cleanly.
        int minPreferredCut = Math.Max(1, safeLimit / 2);
        int cutIndex = -1;
        for (int i = safeLimit - 1; i >= minPreferredCut; i--)
        {
            char ch = cleaned[i];
            if (ch is '.' or '!' or '?' or '。' or '！' or '？')
            {
                cutIndex = i + 1;
                break;
            }
        }

        if (cutIndex < 0)
        {
            cutIndex = cleaned.LastIndexOf(' ', safeLimit);
            if (cutIndex < minPreferredCut)
            {
                cutIndex = safeLimit;
            }
        }

        if (cutIndex > 0 && cutIndex < cleaned.Length && char.IsHighSurrogate(cleaned[cutIndex - 1]))
        {
            cutIndex--;
        }

        return cleaned[..cutIndex].Trim();
    }

    public static byte[] EnsureWavContainer(byte[] rawBytes, string? mimeType, int sampleRate = DefaultSampleRate)
    {
        ArgumentNullException.ThrowIfNull(rawBytes);

        if (HasWavHeader(rawBytes))
        {
            return rawBytes;
        }

        string normalizedMime = (mimeType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedMime.StartsWith("audio/l16", StringComparison.Ordinal) ||
            normalizedMime.StartsWith("audio/pcm", StringComparison.Ordinal))
        {
            int resolvedRate = sampleRate > 0 ? sampleRate : DefaultSampleRate;
            Match rateMatch = MimeRateRegex().Match(normalizedMime);
            if (rateMatch.Success &&
                int.TryParse(rateMatch.Groups[1].Value, out int parsedRate) &&
                parsedRate > 0)
            {
                resolvedRate = parsedRate;
            }

            return WrapPcm16MonoAsWav(rawBytes, resolvedRate);
        }

        return rawBytes;
    }

    public async Task<AiResult<string>> SynthesizeToCacheFileAsync(
        AudioSettings audioSettings,
        AiSettings aiSettings,
        string text,
        string? cacheDirectory = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audioSettings);
        ArgumentNullException.ThrowIfNull(aiSettings);

        if (audioSettings.TtsProvider == TtsProviderKind.Disabled)
        {
            return new AiResult<string>(false, null, "TTS dinonaktifkan di Pengaturan.");
        }

        string preparedText = PrepareTextForSpeech(text, audioSettings.MaxTtsChars);
        if (string.IsNullOrWhiteSpace(preparedText))
        {
            return new AiResult<string>(false, null, "Tidak ada teks yang dapat dibacakan.");
        }

        string targetDir = string.IsNullOrWhiteSpace(cacheDirectory)
            ? GetDefaultAudioCacheDirectory()
            : Path.GetFullPath(cacheDirectory);

        string model = string.IsNullOrWhiteSpace(audioSettings.TtsModel)
            ? AudioSettings.DefaultGeminiTtsModel
            : audioSettings.TtsModel.Trim();
        string voice = string.IsNullOrWhiteSpace(audioSettings.TtsVoice)
            ? AudioSettings.DefaultGeminiVoice
            : audioSettings.TtsVoice.Trim();
        string languageCode = string.IsNullOrWhiteSpace(audioSettings.TtsLanguageCode)
            ? AudioSettings.DefaultLanguageCode
            : audioSettings.TtsLanguageCode.Trim();
        string style = (audioSettings.TtsStyle ?? string.Empty).Trim();

        string hashKey = ComputeCacheKey(
            audioSettings.TtsProvider,
            model,
            voice,
            languageCode,
            style,
            preparedText);

        string existingWav = Path.Combine(targetDir, $"tts_{hashKey}.wav");
        if (File.Exists(existingWav))
        {
            TouchFileUtcSafe(existingWav);
            return new AiResult<string>(true, existingWav, null);
        }

        string existingMp3 = Path.Combine(targetDir, $"tts_{hashKey}.mp3");
        if (File.Exists(existingMp3))
        {
            TouchFileUtcSafe(existingMp3);
            return new AiResult<string>(true, existingMp3, null);
        }

        AiResult<(byte[] AudioBytes, string Extension)> synthResult =
            audioSettings.TtsProvider == TtsProviderKind.Gemini
                ? await SynthesizeGeminiAsync(aiSettings, model, voice, style, preparedText, ct).ConfigureAwait(false)
                : await SynthesizeCustomHttpAsync(audioSettings, model, voice, languageCode, preparedText, ct).ConfigureAwait(false);

        if (!synthResult.IsSuccess || synthResult.Value.AudioBytes is null || synthResult.Value.AudioBytes.Length == 0)
        {
            return new AiResult<string>(false, null, synthResult.ErrorMessage ?? "Gagal menghasilkan audio TTS.");
        }

        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(targetDir);
            string ext = synthResult.Value.Extension == ".mp3" ? ".mp3" : ".wav";
            string finalPath = Path.Combine(targetDir, $"tts_{hashKey}{ext}");
            tempPath = finalPath + $".{Guid.NewGuid():N}.tmp";

            await File.WriteAllBytesAsync(tempPath, synthResult.Value.AudioBytes, ct).ConfigureAwait(false);
            File.Move(tempPath, finalPath, overwrite: true);
            tempPath = null;
            PruneCacheDirectory(targetDir, MaxCacheFiles);

            return new AiResult<string>(true, finalPath, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteFileSafe(tempPath);
            return new AiResult<string>(false, null, $"Gagal menyimpan cache audio: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            TryDeleteFileSafe(tempPath);
            throw;
        }
    }

    public async Task<AiResult<DesignedVoiceResult>> CreateDesignedVoiceAsync(
        string? geminiBaseEndpointUrl,
        string ttsModel,
        string displayName,
        string gender,
        string languageCode,
        string voiceDescriptionPrompt,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(voiceDescriptionPrompt))
        {
            return new AiResult<DesignedVoiceResult>(false, null, "Deskripsi suara untuk Voice Design tidak boleh kosong.");
        }

        string? rawApiKey = _secretStore.Load();
        string? trimmedApiKey = rawApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedApiKey))
        {
            return Fail<DesignedVoiceResult>(
                "API key Gemini belum diatur. Simpan API key di Pengaturan terlebih dahulu.",
                rawApiKey);
        }

        if (!IsValidHeaderApiKey(trimmedApiKey))
        {
            return Fail<DesignedVoiceResult>(
                "Format API key tidak valid. Pastikan tidak ada spasi atau karakter tersembunyi.",
                rawApiKey);
        }

        string requestUrl;
        try
        {
            requestUrl = BuildGeminiVoicesUrl(geminiBaseEndpointUrl);
        }
        catch (ArgumentException ex)
        {
            return Fail<DesignedVoiceResult>(ex.Message, rawApiKey);
        }

        string resolvedModel = string.IsNullOrWhiteSpace(ttsModel)
            ? AudioSettings.DefaultGeminiTtsModel
            : ttsModel.Trim();
        string resolvedDisplayName = string.IsNullOrWhiteSpace(displayName)
            ? "Custom Companion Voice"
            : displayName.Trim();
        string resolvedGender = string.Equals(gender?.Trim(), "male", StringComparison.OrdinalIgnoreCase)
            ? "male"
            : "female";
        string resolvedLang = string.IsNullOrWhiteSpace(languageCode)
            ? AudioSettings.DefaultLanguageCode
            : languageCode.Trim();

        string requestJson = JsonSerializer.Serialize(new
        {
            store = true,
            voice = new
            {
                model = resolvedModel,
                type = "prompted",
                display_name = resolvedDisplayName,
                gender = resolvedGender,
                language_code = resolvedLang,
                prompted = new
                {
                    input = voiceDescriptionPrompt.Trim()
                }
            }
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl)
        {
            Content = new StringContent(requestJson, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation(GeminiApiKeyHeader, trimmedApiKey);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await ReadTextSafelyAsync(
                        response,
                        MaxErrorResponseBytes,
                        truncateOnLimit: true,
                        timeoutCts.Token)
                    .ConfigureAwait(false);
                return Fail<DesignedVoiceResult>(FormatHttpError(response.StatusCode, errorBody, rawApiKey), rawApiKey);
            }

            string responseBody = await ReadTextSafelyAsync(
                    response,
                    MaxGeminiJsonResponseBytes,
                    truncateOnLimit: false,
                    timeoutCts.Token)
                .ConfigureAwait(false);

            return ParseDesignedVoiceResponse(responseBody, resolvedDisplayName, rawApiKey);
        }
        catch (InvalidOperationException ex)
        {
            return Fail<DesignedVoiceResult>(ex.Message, rawApiKey);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Fail<DesignedVoiceResult>("Pembuatan suara dibatalkan.", rawApiKey);
        }
        catch (OperationCanceledException)
        {
            return Fail<DesignedVoiceResult>("Waktu tunggu pembuatan suara habis (35 detik).", rawApiKey);
        }
        catch (HttpRequestException ex)
        {
            return Fail<DesignedVoiceResult>(
                $"Tidak dapat terhubung ke layanan Gemini Voices: {RedactSecret(ex.Message, rawApiKey)}",
                rawApiKey);
        }
    }

    private async Task<AiResult<(byte[] AudioBytes, string Extension)>> SynthesizeGeminiAsync(
        AiSettings aiSettings,
        string model,
        string voice,
        string style,
        string preparedText,
        CancellationToken ct)
    {
        string? rawApiKey = _secretStore.Load();
        string? trimmedApiKey = rawApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedApiKey))
        {
            return Fail<(byte[], string)>(
                "API key Gemini belum diatur. Simpan API key di Pengaturan terlebih dahulu.",
                rawApiKey);
        }

        if (!IsValidHeaderApiKey(trimmedApiKey))
        {
            return Fail<(byte[], string)>(
                "Format API key tidak valid. Pastikan tidak ada spasi atau karakter tersembunyi.",
                rawApiKey);
        }

        string baseUrl = aiSettings.Provider == AiProviderKind.Gemini
            ? aiSettings.EndpointUrl
            : DefaultGeminiBaseUrl;

        string requestUrl;
        try
        {
            requestUrl = BuildGeminiInteractionsUrl(baseUrl);
        }
        catch (ArgumentException ex)
        {
            return Fail<(byte[], string)>(ex.Message, rawApiKey);
        }

        object contentBlock = string.IsNullOrWhiteSpace(style)
            ? new { type = "text", text = preparedText }
            : new
            {
                type = "text",
                text = preparedText,
                annotations = new[]
                {
                    new { type = "speech_metadata", style }
                }
            };

        string requestJson = JsonSerializer.Serialize(new
        {
            model,
            input = new[]
            {
                new
                {
                    type = "user_input",
                    content = new[] { contentBlock }
                }
            },
            response_format = new { type = "audio" },
            generation_config = new
            {
                speech_config = new[]
                {
                    new { voice }
                }
            }
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl)
        {
            Content = new StringContent(requestJson, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation(GeminiApiKeyHeader, trimmedApiKey);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await ReadTextSafelyAsync(
                        response,
                        MaxErrorResponseBytes,
                        truncateOnLimit: true,
                        timeoutCts.Token)
                    .ConfigureAwait(false);
                return Fail<(byte[], string)>(FormatHttpError(response.StatusCode, errorBody, rawApiKey), rawApiKey);
            }

            string responseBody = await ReadTextSafelyAsync(
                    response,
                    MaxGeminiJsonResponseBytes,
                    truncateOnLimit: false,
                    timeoutCts.Token)
                .ConfigureAwait(false);

            return ParseGeminiTtsAudio(responseBody, rawApiKey);
        }
        catch (InvalidOperationException ex)
        {
            return Fail<(byte[], string)>(ex.Message, rawApiKey);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Fail<(byte[], string)>("Permintaan suara TTS dibatalkan.", rawApiKey);
        }
        catch (OperationCanceledException)
        {
            return Fail<(byte[], string)>("Waktu tunggu TTS habis (35 detik).", rawApiKey);
        }
        catch (HttpRequestException ex)
        {
            return Fail<(byte[], string)>(
                $"Tidak dapat terhubung ke layanan Gemini TTS: {RedactSecret(ex.Message, rawApiKey)}",
                rawApiKey);
        }
    }

    private async Task<AiResult<(byte[] AudioBytes, string Extension)>> SynthesizeCustomHttpAsync(
        AudioSettings audioSettings,
        string model,
        string voice,
        string languageCode,
        string preparedText,
        CancellationToken ct)
    {
        if (!AiSettings.IsValidEndpoint(audioSettings.CustomTtsEndpointUrl))
        {
            return new AiResult<(byte[], string)>(
                false,
                default,
                "Endpoint TTS kustom tidak valid. Gunakan https:// (atau http:// untuk localhost/127.0.0.1/::1).");
        }

        string? rawApiKey = _customTtsSecretStore?.Load();
        string? trimmedApiKey = rawApiKey?.Trim();

        string requestJson = JsonSerializer.Serialize(new
        {
            model,
            input = preparedText,
            voice,
            language = languageCode,
            response_format = "wav"
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, audioSettings.CustomTtsEndpointUrl.Trim())
        {
            Content = new StringContent(requestJson, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(trimmedApiKey) && IsValidHeaderApiKey(trimmedApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", trimmedApiKey);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await ReadTextSafelyAsync(
                        response,
                        MaxErrorResponseBytes,
                        truncateOnLimit: true,
                        timeoutCts.Token)
                    .ConfigureAwait(false);
                return Fail<(byte[], string)>(FormatHttpError(response.StatusCode, errorBody, rawApiKey), rawApiKey);
            }

            byte[] audioBytes = await ReadBytesWithLimitAsync(response, MaxAudioResponseBytes, timeoutCts.Token)
                .ConfigureAwait(false);
            if (audioBytes.Length == 0)
            {
                return Fail<(byte[], string)>("Server TTS kustom mengembalikan respons kosong.", rawApiKey);
            }

            string? mediaType = response.Content.Headers.ContentType?.MediaType;
            bool isMp3 = string.Equals(mediaType, "audio/mpeg", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(mediaType, "audio/mp3", StringComparison.OrdinalIgnoreCase) ||
                         HasMp3Header(audioBytes);
            bool isWav = string.Equals(mediaType, "audio/wav", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(mediaType, "audio/x-wav", StringComparison.OrdinalIgnoreCase) ||
                         HasWavHeader(audioBytes);

            if (!isMp3 && !isWav)
            {
                return Fail<(byte[], string)>(
                    $"Respons server TTS kustom bukan audio WAV/MP3 yang valid ({mediaType ?? "unknown"}).",
                    rawApiKey);
            }

            return new AiResult<(byte[], string)>(true, (audioBytes, isMp3 ? ".mp3" : ".wav"), null);
        }
        catch (InvalidOperationException ex)
        {
            return Fail<(byte[], string)>(ex.Message, rawApiKey);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Fail<(byte[], string)>("Permintaan suara TTS dibatalkan.", rawApiKey);
        }
        catch (OperationCanceledException)
        {
            return Fail<(byte[], string)>("Waktu tunggu server TTS kustom habis (35 detik).", rawApiKey);
        }
        catch (HttpRequestException ex)
        {
            return Fail<(byte[], string)>(
                $"Tidak dapat terhubung ke server TTS kustom: {RedactSecret(ex.Message, rawApiKey)}",
                rawApiKey);
        }
    }

    private static AiResult<(byte[] AudioBytes, string Extension)> ParseGeminiTtsAudio(
        string responseBody,
        string? rawApiKey)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return Fail<(byte[], string)>("Respons Gemini TTS kosong.", rawApiKey);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(responseBody);
            JsonElement root = document.RootElement;
            string? base64Audio = null;
            string? mimeType = null;

            if (root.TryGetProperty("steps", out JsonElement steps) && steps.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement step in steps.EnumerateArray())
                {
                    if (!step.TryGetProperty("type", out JsonElement stepType) ||
                        !string.Equals(stepType.GetString(), "model_output", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!step.TryGetProperty("content", out JsonElement content) || content.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (JsonElement item in content.EnumerateArray())
                    {
                        if (!item.TryGetProperty("type", out JsonElement itemType) ||
                            !string.Equals(itemType.GetString(), "audio", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (item.TryGetProperty("data", out JsonElement dataProp) &&
                            dataProp.ValueKind == JsonValueKind.String)
                        {
                            base64Audio = dataProp.GetString();
                            mimeType = item.TryGetProperty("mime_type", out JsonElement mimeProp) &&
                                       mimeProp.ValueKind == JsonValueKind.String
                                ? mimeProp.GetString()
                                : "audio/wav";
                        }
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(base64Audio))
            {
                return Fail<(byte[], string)>("Respons Gemini TTS tidak berisi blok audio.", rawApiKey);
            }

            byte[] rawBytes = Convert.FromBase64String(base64Audio);
            if (rawBytes.Length == 0 || rawBytes.Length > MaxAudioResponseBytes)
            {
                return Fail<(byte[], string)>("Ukuran audio Gemini TTS di luar batas aman.", rawApiKey);
            }

            byte[] wavBytes = EnsureWavContainer(rawBytes, mimeType, DefaultSampleRate);
            return new AiResult<(byte[], string)>(true, (wavBytes, ".wav"), null);
        }
        catch (FormatException)
        {
            return Fail<(byte[], string)>("Data base64 audio dari Gemini TTS tidak valid.", rawApiKey);
        }
        catch (JsonException)
        {
            return Fail<(byte[], string)>("Format JSON respons Gemini TTS tidak valid.", rawApiKey);
        }
    }

    private static AiResult<DesignedVoiceResult> ParseDesignedVoiceResponse(
        string responseBody,
        string fallbackDisplayName,
        string? rawApiKey)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(responseBody);
            JsonElement root = document.RootElement;
            string? voiceId = root.TryGetProperty("id", out JsonElement idProp) && idProp.ValueKind == JsonValueKind.String
                ? idProp.GetString()?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(voiceId))
            {
                return Fail<DesignedVoiceResult>("Respons Voice Design tidak berisi voice ID.", rawApiKey);
            }

            string displayName = root.TryGetProperty("display_name", out JsonElement nameProp) &&
                                 nameProp.ValueKind == JsonValueKind.String &&
                                 !string.IsNullOrWhiteSpace(nameProp.GetString())
                ? nameProp.GetString()!.Trim()
                : fallbackDisplayName;

            byte[]? sampleWav = null;
            if (root.TryGetProperty("sample_audio", out JsonElement sampleProp) &&
                sampleProp.ValueKind == JsonValueKind.Object &&
                sampleProp.TryGetProperty("data", out JsonElement dataProp) &&
                dataProp.ValueKind == JsonValueKind.String)
            {
                string? b64 = dataProp.GetString();
                if (!string.IsNullOrWhiteSpace(b64))
                {
                    byte[] rawSample = Convert.FromBase64String(b64);
                    if (rawSample.Length > 0 && rawSample.Length <= MaxAudioResponseBytes)
                    {
                        string? mimeType = sampleProp.TryGetProperty("mime_type", out JsonElement mimeProp) &&
                                           mimeProp.ValueKind == JsonValueKind.String
                            ? mimeProp.GetString()
                            : "audio/wav";
                        sampleWav = EnsureWavContainer(rawSample, mimeType, DefaultSampleRate);
                    }
                }
            }

            return new AiResult<DesignedVoiceResult>(
                true,
                new DesignedVoiceResult(SanitizeVoiceIdForFileName(voiceId), displayName, sampleWav),
                null);
        }
        catch (FormatException)
        {
            return Fail<DesignedVoiceResult>("Sample audio base64 dari Voice Design tidak valid.", rawApiKey);
        }
        catch (JsonException)
        {
            return Fail<DesignedVoiceResult>("Format JSON respons Voice Design tidak valid.", rawApiKey);
        }
    }

    private static string BuildGeminiRootUrl(string? baseEndpointUrl, string targetPath)
    {
        string raw = string.IsNullOrWhiteSpace(baseEndpointUrl)
            ? DefaultGeminiBaseUrl
            : baseEndpointUrl.Trim();

        if (!AiSettings.IsValidEndpoint(raw))
        {
            throw new ArgumentException(
                "Endpoint Gemini tidak valid. Gunakan https:// (atau http:// untuk localhost/127.0.0.1/::1).",
                nameof(baseEndpointUrl));
        }

        var uri = new Uri(raw, UriKind.Absolute);
        if (HasKeyQueryParameter(uri.Query))
        {
            throw new ArgumentException(
                "Jangan menaruh API key (?key=) di URL endpoint Gemini. Kunci dikirim lewat header x-goog-api-key.",
                nameof(baseEndpointUrl));
        }

        var builder = new UriBuilder(uri.Scheme, uri.Host, uri.IsDefaultPort ? -1 : uri.Port, targetPath);
        return builder.Uri.AbsoluteUri;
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
            if (string.Equals(Uri.UnescapeDataString(rawName), "key", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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

    private static bool HasWavHeader(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 12 &&
        bytes[0] == (byte)'R' && bytes[1] == (byte)'I' &&
        bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
        bytes[8] == (byte)'W' && bytes[9] == (byte)'A' &&
        bytes[10] == (byte)'V' && bytes[11] == (byte)'E';

    private static bool HasMp3Header(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 3 &&
        ((bytes[0] == (byte)'I' && bytes[1] == (byte)'D' && bytes[2] == (byte)'3') ||
         (bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0));

    private static byte[] WrapPcm16MonoAsWav(byte[] pcmData, int sampleRate)
    {
        const short channels = 1;
        const short bitsPerSample = 16;
        int byteRate = sampleRate * channels * (bitsPerSample / 8);
        short blockAlign = (short)(channels * (bitsPerSample / 8));

        var wav = new byte[44 + pcmData.Length];
        Span<byte> h = wav.AsSpan(0, 44);
        "RIFF"u8.CopyTo(h[0..4]);
        BinaryPrimitives.WriteInt32LittleEndian(h[4..8], 36 + pcmData.Length);
        "WAVE"u8.CopyTo(h[8..12]);
        "fmt "u8.CopyTo(h[12..16]);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..20], 16);
        BinaryPrimitives.WriteInt16LittleEndian(h[20..22], 1);
        BinaryPrimitives.WriteInt16LittleEndian(h[22..24], channels);
        BinaryPrimitives.WriteInt32LittleEndian(h[24..28], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..32], byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(h[32..34], blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(h[34..36], bitsPerSample);
        "data"u8.CopyTo(h[36..40]);
        BinaryPrimitives.WriteInt32LittleEndian(h[40..44], pcmData.Length);
        Buffer.BlockCopy(pcmData, 0, wav, 44, pcmData.Length);
        return wav;
    }

    private static string ComputeCacheKey(
        TtsProviderKind provider,
        string model,
        string voice,
        string languageCode,
        string style,
        string preparedText)
    {
        string payload = $"{provider}\n{model}\n{voice}\n{languageCode}\n{style}\n{preparedText}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash)[..24].ToLowerInvariant();
    }

    private static void PruneCacheDirectory(string directory, int maxFiles)
    {
        try
        {
            var files = new DirectoryInfo(directory)
                .GetFiles()
                .Where(f =>
                    (f.Name.StartsWith("tts_", StringComparison.OrdinalIgnoreCase) ||
                     f.Name.StartsWith("voice_preview_", StringComparison.OrdinalIgnoreCase)) &&
                    (f.Extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                     f.Extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToArray();

            for (int i = maxFiles; i < files.Length; i++)
            {
                try
                {
                    files[i].Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteFileSafe(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TouchFileUtcSafe(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static async Task<string> ReadTextSafelyAsync(
        HttpResponseMessage response,
        int maxBytes,
        bool truncateOnLimit,
        CancellationToken ct)
    {
        if (!truncateOnLimit &&
            response.Content.Headers.ContentLength is long contentLength &&
            contentLength > maxBytes)
        {
            throw new InvalidOperationException(
                $"Ukuran respons teks dari layanan TTS melebihi batas aman ({maxBytes / (1024 * 1024)} MB).");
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
                        $"Ukuran respons teks dari layanan TTS melebihi batas aman ({maxBytes / (1024 * 1024)} MB).");
                }

                ms.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            return string.Empty;
        }
    }

    private static async Task<byte[]> ReadBytesWithLimitAsync(
        HttpResponseMessage response,
        int maxBytes,
        CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is long contentLength && contentLength > maxBytes)
        {
            throw new InvalidOperationException("Ukuran audio dari server TTS kustom melebihi batas 10 MB.");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        int totalRead = 0;

        while (true)
        {
            int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                throw new InvalidOperationException("Ukuran audio dari server TTS kustom melebihi batas 10 MB.");
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static string FormatHttpError(HttpStatusCode statusCode, string responseBody, string? rawApiKey)
    {
        string sanitized = RedactSecret(responseBody, rawApiKey);
        if (sanitized.Length > MaxErrorBodyLength)
        {
            sanitized = sanitized[..MaxErrorBodyLength] + "...";
        }

        return string.IsNullOrWhiteSpace(sanitized)
            ? $"Layanan TTS mengembalikan status HTTP {(int)statusCode}."
            : $"Layanan TTS mengembalikan HTTP {(int)statusCode}: {sanitized}";
    }

    private static string RedactSecret(string? text, string? rawApiKey)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string result = text;
        if (!string.IsNullOrWhiteSpace(rawApiKey))
        {
            string trimmed = rawApiKey.Trim();
            result = result.Replace(rawApiKey, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(trimmed, rawApiKey, StringComparison.OrdinalIgnoreCase) && trimmed.Length > 0)
            {
                result = result.Replace(trimmed, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);
            }

            string escaped = Uri.EscapeDataString(trimmed);
            if (!string.Equals(escaped, trimmed, StringComparison.OrdinalIgnoreCase) && escaped.Length > 0)
            {
                result = result.Replace(escaped, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);
            }
        }

        return result;
    }

    private static AiResult<T> Fail<T>(string message, string? rawApiKey) =>
        new(false, default, RedactSecret(message, rawApiKey));
}
