using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Domain.Social;

namespace CozyHouse.Core.Social;

/// <summary>
/// Opt-in HTTPS-only HTTP client for CozyHouse.SocialServer using a dedicated
/// ISecretStore (social_token.bin, never ai_key.bin).
/// </summary>
public sealed class HttpSocialSyncService : ISocialSyncService
{
    public const string DefaultTokenFileName = "social_token.bin";

    private const int MaxErrorBodyLength = 200;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _httpClient;
    private readonly ISecretStore _tokenStore;
    private readonly Func<SocialSettings> _settingsProvider;

    public HttpSocialSyncService(
        HttpClient httpClient,
        ISecretStore tokenStore,
        Func<SocialSettings> settingsProvider)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _tokenStore = tokenStore ?? throw new ArgumentNullException(nameof(tokenStore));
        _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
    }

    public async Task<RoomSnapshot?> FetchFriendRoomAsync(string friendCode, CancellationToken ct = default)
    {
        SocialResult<SocialRoomFetchResult> result = await FetchFriendRoomWithETagAsync(friendCode, null, ct)
            .ConfigureAwait(false);
        return result.IsSuccess ? result.Value?.Snapshot : null;
    }

    public Task<bool> SendVisitAsync(string friendCode, string characterId, CancellationToken ct = default) =>
        SendVisitAsync(friendCode, characterId, null, ct);

    public async Task<bool> SendVisitAsync(
        string friendCode,
        string characterId,
        string? note,
        CancellationToken ct = default)
    {
        SocialResult<FriendVisitNotice> result = await SendVisitWithResultAsync(friendCode, characterId, note, ct)
            .ConfigureAwait(false);
        return result.IsSuccess;
    }

    public async Task<SocialResult<FriendVisitNotice>> SendVisitWithResultAsync(
        string friendCode,
        string characterId,
        string? note,
        CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<FriendVisitNotice>(ctxError!, token);
        }

        if (!SocialValidation.TryNormalizeFriendCode(friendCode, out string normalizedCode, out string? codeError))
        {
            return Fail<FriendVisitNotice>(codeError!, token);
        }

        if (!SocialValidation.TryValidateCharacterId(characterId, out string normalizedCharId, out string? charError))
        {
            return Fail<FriendVisitNotice>(charError!, token);
        }

        if (!SocialValidation.TryValidateNote(note, out string? normalizedNote, out string? noteError))
        {
            return Fail<FriendVisitNotice>(noteError!, token);
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
            new SendVisitPayload(normalizedCode, normalizedCharId, normalizedNote),
            SocialValidation.JsonOptions);

        using var request = CreateJsonRequest(HttpMethod.Post, BuildUrl(baseUrl, "/api/visits"), payload, token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<FriendVisitNotice>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        FriendVisitNotice? notice = DeserializeSafe<FriendVisitNotice>(outcome.Body);
        return notice is not null
            ? new SocialResult<FriendVisitNotice>(true, notice, null, outcome.StatusCode)
            : Fail<FriendVisitNotice>("Respons kunjungan dari server tidak valid.", token, outcome.StatusCode);
    }

    public async Task<SocialResult<SocialProfileResult>> RegisterProfileAsync(
        string handle,
        CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: false, out string baseUrl, out string? existingToken, out _, out string? ctxError))
        {
            return Fail<SocialProfileResult>(ctxError!, existingToken);
        }

        if (!SocialValidation.TryNormalizeHandle(handle, out string normalizedHandle, out string? handleError))
        {
            return Fail<SocialProfileResult>(handleError!, existingToken);
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
            new RegisterProfilePayload(normalizedHandle),
            SocialValidation.JsonOptions);

        using var request = CreateJsonRequest(
            HttpMethod.Post,
            BuildUrl(baseUrl, "/api/profile/register"),
            payload,
            token: existingToken);

        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            existingToken,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<SocialProfileResult>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        RegisterProfileResponse? parsed = DeserializeSafe<RegisterProfileResponse>(outcome.Body);
        if (parsed is null
            || string.IsNullOrWhiteSpace(parsed.Handle)
            || string.IsNullOrWhiteSpace(parsed.FriendCode))
        {
            return Fail<SocialProfileResult>("Respons registrasi profil dari server tidak valid.", existingToken, outcome.StatusCode);
        }

        if (!string.IsNullOrWhiteSpace(parsed.Token))
        {
            if (!SocialValidation.IsValidHeaderToken(parsed.Token.Trim()))
            {
                return Fail<SocialProfileResult>("Token autentikasi dari server tidak valid.", parsed.Token, outcome.StatusCode);
            }

            _tokenStore.Save(parsed.Token.Trim());
        }

        return new SocialResult<SocialProfileResult>(
            true,
            new SocialProfileResult(parsed.Handle.Trim(), parsed.FriendCode.Trim().ToUpperInvariant()),
            null,
            outcome.StatusCode);
    }

    public async Task<SocialResult<string>> RotateFriendCodeAsync(CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<string>(ctxError!, token);
        }

        using var request = CreateRequest(HttpMethod.Post, BuildUrl(baseUrl, "/api/profile/rotate-code"), token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<string>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        RotateCodeResponse? parsed = DeserializeSafe<RotateCodeResponse>(outcome.Body);
        if (parsed is null || !SocialValidation.TryNormalizeFriendCode(parsed.FriendCode, out string code, out _))
        {
            return Fail<string>("Respons rotasi kode teman tidak valid.", token, outcome.StatusCode);
        }

        return new SocialResult<string>(true, code, null, outcome.StatusCode);
    }

    public async Task<SocialResult<IReadOnlyList<FriendEntry>>> ListFriendsAsync(CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<IReadOnlyList<FriendEntry>>(ctxError!, token);
        }

        using var request = CreateRequest(HttpMethod.Get, BuildUrl(baseUrl, "/api/friends"), token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<IReadOnlyList<FriendEntry>>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        List<FriendEntry>? parsed = DeserializeSafe<List<FriendEntry>>(outcome.Body);
        if (parsed is null)
        {
            return Fail<IReadOnlyList<FriendEntry>>("Daftar teman dari server tidak valid.", token, outcome.StatusCode);
        }

        return new SocialResult<IReadOnlyList<FriendEntry>>(true, parsed, null, outcome.StatusCode);
    }

    public async Task<SocialResult<FriendEntry>> SendFriendRequestAsync(
        string friendCode,
        CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<FriendEntry>(ctxError!, token);
        }

        if (!SocialValidation.TryNormalizeFriendCode(friendCode, out string normalizedCode, out string? codeError))
        {
            return Fail<FriendEntry>(codeError!, token);
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
            new FriendCodePayload(normalizedCode),
            SocialValidation.JsonOptions);

        using var request = CreateJsonRequest(HttpMethod.Post, BuildUrl(baseUrl, "/api/friends/request"), payload, token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<FriendEntry>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        FriendEntry? entry = DeserializeSafe<FriendEntry>(outcome.Body);
        return entry is not null
            ? new SocialResult<FriendEntry>(true, entry, null, outcome.StatusCode)
            : Fail<FriendEntry>("Respons permintaan pertemanan tidak valid.", token, outcome.StatusCode);
    }

    public async Task<SocialResult<FriendEntry>> RespondFriendRequestAsync(
        string friendCode,
        bool accept,
        CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<FriendEntry>(ctxError!, token);
        }

        if (!SocialValidation.TryNormalizeFriendCode(friendCode, out string normalizedCode, out string? codeError))
        {
            return Fail<FriendEntry>(codeError!, token);
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
            new RespondFriendPayload(normalizedCode, accept),
            SocialValidation.JsonOptions);

        using var request = CreateJsonRequest(HttpMethod.Post, BuildUrl(baseUrl, "/api/friends/respond"), payload, token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<FriendEntry>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        FriendEntry? entry = DeserializeSafe<FriendEntry>(outcome.Body);
        return entry is not null
            ? new SocialResult<FriendEntry>(true, entry, null, outcome.StatusCode)
            : Fail<FriendEntry>("Respons konfirmasi teman tidak valid.", token, outcome.StatusCode);
    }

    public async Task<SocialResult<bool>> RemoveOrBlockFriendAsync(
        string friendCode,
        bool block,
        CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<bool>(ctxError!, token);
        }

        if (!SocialValidation.TryNormalizeFriendCode(friendCode, out string normalizedCode, out string? codeError))
        {
            return Fail<bool>(codeError!, token);
        }

        string path = $"/api/friends/{Uri.EscapeDataString(normalizedCode)}?block={(block ? "true" : "false")}";
        using var request = CreateRequest(HttpMethod.Delete, BuildUrl(baseUrl, path), token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<bool>(false, false, outcome.ErrorMessage, outcome.StatusCode);
        }

        return new SocialResult<bool>(true, true, null, outcome.StatusCode);
    }

    public async Task<SocialResult<string?>> UploadRoomSnapshotAsync(
        RoomSnapshot snapshot,
        bool hideLiveActivity,
        CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out SocialSettings settings, out string? ctxError))
        {
            return Fail<string?>(ctxError!, token);
        }

        bool stripActivity = hideLiveActivity || settings.HideLiveActivity;
        if (!SocialValidation.TryValidateAndSerializeSnapshot(
            snapshot,
            stripActivity,
            out byte[] utf8Json,
            out _,
            out string? validationError))
        {
            return Fail<string?>(validationError!, token);
        }

        using var request = CreateJsonRequest(HttpMethod.Put, BuildUrl(baseUrl, "/api/rooms/me"), utf8Json, token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<string?>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        string? etag = outcome.ETag;
        if (string.IsNullOrWhiteSpace(etag) && !string.IsNullOrWhiteSpace(outcome.Body))
        {
            ETagResponse? parsed = DeserializeSafe<ETagResponse>(outcome.Body);
            etag = parsed?.ETag;
        }

        return new SocialResult<string?>(true, etag, null, outcome.StatusCode);
    }

    public async Task<SocialResult<SocialRoomFetchResult>> FetchFriendRoomWithETagAsync(
        string friendCode,
        string? ifNoneMatchETag = null,
        CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<SocialRoomFetchResult>(ctxError!, token);
        }

        if (!SocialValidation.TryNormalizeFriendCode(friendCode, out string normalizedCode, out string? codeError))
        {
            return Fail<SocialRoomFetchResult>(codeError!, token);
        }

        string path = $"/api/rooms/{Uri.EscapeDataString(normalizedCode)}";
        using var request = CreateRequest(HttpMethod.Get, BuildUrl(baseUrl, path), token);
        if (!string.IsNullOrWhiteSpace(ifNoneMatchETag))
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatchETag.Trim());
        }

        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxSnapshotBytes,
            allowNotModified: true,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<SocialRoomFetchResult>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        if (outcome.NotModified)
        {
            return new SocialResult<SocialRoomFetchResult>(
                true,
                new SocialRoomFetchResult(null, outcome.ETag ?? ifNoneMatchETag, NotModified: true),
                null,
                outcome.StatusCode);
        }

        RoomSnapshot? parsed = DeserializeSafe<RoomSnapshot>(outcome.Body);
        if (parsed is null)
        {
            return Fail<SocialRoomFetchResult>("Snapshot ruangan dari server tidak valid.", token, outcome.StatusCode);
        }

        if (!SocialValidation.TryValidateAndSerializeSnapshot(
            parsed,
            hideLiveActivity: false,
            out _,
            out RoomSnapshot sanitized,
            out string? snapError))
        {
            return Fail<SocialRoomFetchResult>($"Snapshot ruangan ditolak: {snapError}", token, outcome.StatusCode);
        }

        return new SocialResult<SocialRoomFetchResult>(
            true,
            new SocialRoomFetchResult(sanitized, outcome.ETag, NotModified: false),
            null,
            outcome.StatusCode);
    }

    public async Task<SocialResult<IReadOnlyList<FriendVisitNotice>>> PollIncomingVisitsAsync(
        CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<IReadOnlyList<FriendVisitNotice>>(ctxError!, token);
        }

        using var request = CreateRequest(HttpMethod.Get, BuildUrl(baseUrl, "/api/visits/incoming"), token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<IReadOnlyList<FriendVisitNotice>>(false, null, outcome.ErrorMessage, outcome.StatusCode);
        }

        List<FriendVisitNotice>? parsed = DeserializeSafe<List<FriendVisitNotice>>(outcome.Body);
        if (parsed is null)
        {
            return Fail<IReadOnlyList<FriendVisitNotice>>("Daftar kunjungan masuk tidak valid.", token, outcome.StatusCode);
        }

        return new SocialResult<IReadOnlyList<FriendVisitNotice>>(true, parsed, null, outcome.StatusCode);
    }

    public async Task<SocialResult<bool>> AcknowledgeVisitAsync(string visitId, CancellationToken ct = default)
    {
        if (!TryGetValidatedContext(requireToken: true, out string baseUrl, out string? token, out _, out string? ctxError))
        {
            return Fail<bool>(ctxError!, token);
        }

        if (!SocialValidation.TryValidateVisitId(visitId, out string normalizedVisitId, out string? visitError))
        {
            return Fail<bool>(visitError!, token);
        }

        string path = $"/api/visits/{Uri.EscapeDataString(normalizedVisitId)}/ack";
        using var request = CreateRequest(HttpMethod.Post, BuildUrl(baseUrl, path), token);
        HttpCallOutcome outcome = await SendBoundedAsync(
            request,
            SocialValidation.MaxResponseBytes,
            allowNotModified: false,
            token,
            ct).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return new SocialResult<bool>(false, false, outcome.ErrorMessage, outcome.StatusCode);
        }

        return new SocialResult<bool>(true, true, null, outcome.StatusCode);
    }

    private bool TryGetValidatedContext(
        bool requireToken,
        out string baseUrl,
        out string? token,
        out SocialSettings settings,
        out string? error)
    {
        settings = _settingsProvider() ?? SocialSettings.CreateDefault();
        baseUrl = string.Empty;
        token = _tokenStore.Load()?.Trim();

        if (!settings.OnlineEnabled)
        {
            error = "Mode online belum diaktifkan.";
            return false;
        }

        if (!SocialSettings.IsValidServerUrl(settings.ServerUrl))
        {
            error = "URL server sosial tidak valid. Gunakan https:// (atau http:// hanya untuk localhost/127.0.0.1/::1).";
            return false;
        }

        baseUrl = settings.ServerUrl.Trim().TrimEnd('/');

        if (requireToken && string.IsNullOrWhiteSpace(token))
        {
            error = "Token sosial belum tersedia. Daftarkan profil terlebih dahulu.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(token) && !SocialValidation.IsValidHeaderToken(token))
        {
            error = "Format token sosial tidak valid.";
            return false;
        }

        error = null;
        return true;
    }

    private static string BuildUrl(string baseUrl, string relativePath) =>
        $"{baseUrl}{relativePath}";

    private static HttpRequestMessage CreateRequest(HttpMethod method, string url, string? token)
    {
        var request = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string url, byte[] utf8Json, string? token)
    {
        var request = CreateRequest(method, url, token);
        request.Content = new ByteArrayContent(utf8Json);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8"
        };
        return request;
    }

    private async Task<HttpCallOutcome> SendBoundedAsync(
        HttpRequestMessage request,
        int maxResponseBytes,
        bool allowNotModified,
        string? rawToken,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            int statusCode = (int)response.StatusCode;
            string? etag = response.Headers.ETag?.ToString();

            if (allowNotModified && response.StatusCode == HttpStatusCode.NotModified)
            {
                return new HttpCallOutcome(true, NotModified: true, string.Empty, etag, statusCode, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await ReadBodyBoundedAsync(
                    response,
                    SocialValidation.MaxErrorResponseBytes,
                    truncateOnLimit: true,
                    timeoutCts.Token).ConfigureAwait(false);
                string formatted = FormatHttpError(response.StatusCode, errorBody, rawToken);
                return new HttpCallOutcome(false, false, string.Empty, etag, statusCode, formatted);
            }

            string body = await ReadBodyBoundedAsync(
                response,
                maxResponseBytes,
                truncateOnLimit: false,
                timeoutCts.Token).ConfigureAwait(false);

            return new HttpCallOutcome(true, false, body, etag, statusCode, null);
        }
        catch (InvalidOperationException ex)
        {
            return new HttpCallOutcome(false, false, string.Empty, null, null, SocialValidation.SanitizeError(ex.Message, rawToken));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new HttpCallOutcome(false, false, string.Empty, null, null, "Permintaan sosial dibatalkan.");
        }
        catch (OperationCanceledException)
        {
            return new HttpCallOutcome(false, false, string.Empty, null, null, "Waktu tunggu server sosial habis (15 detik).");
        }
        catch (HttpRequestException ex)
        {
            string msg = $"Tidak dapat terhubung ke server sosial: {ex.Message}";
            return new HttpCallOutcome(false, false, string.Empty, null, null, SocialValidation.SanitizeError(msg, rawToken));
        }
    }

    private static async Task<string> ReadBodyBoundedAsync(
        HttpResponseMessage response,
        int maxBytes,
        bool truncateOnLimit,
        CancellationToken ct)
    {
        if (!truncateOnLimit
            && response.Content.Headers.ContentLength is long contentLength
            && contentLength > maxBytes)
        {
            throw new InvalidOperationException($"Ukuran respons server melebihi batas aman ({maxBytes} byte).");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[4096];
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
                throw new InvalidOperationException($"Ukuran respons server melebihi batas aman ({maxBytes} byte).");
            }

            ms.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string FormatHttpError(HttpStatusCode statusCode, string rawBody, string? rawToken)
    {
        int code = (int)statusCode;
        string summary = statusCode switch
        {
            HttpStatusCode.Unauthorized => $"Autentikasi sosial gagal atau token tidak valid (HTTP {code}).",
            HttpStatusCode.Forbidden => $"Akses ditolak (HTTP {code}). Pastikan kalian saling berteman.",
            HttpStatusCode.NotFound => $"Data atau kode teman tidak ditemukan (HTTP {code}).",
            HttpStatusCode.TooManyRequests => $"Terlalu banyak permintaan (HTTP {code}). Coba lagi sebentar.",
            HttpStatusCode.RequestEntityTooLarge => $"Ukuran payload melebihi batas server (HTTP {code}).",
            _ when code >= 500 => $"Server sosial sedang bermasalah (HTTP {code}).",
            _ => $"Permintaan sosial gagal (HTTP {code})."
        };

        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return summary;
        }

        string sanitized = SocialValidation.SanitizeError(rawBody, rawToken);
        string detail = ExtractErrorDetail(sanitized, rawToken);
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

    private static string ExtractErrorDetail(string sanitizedBody, string? rawToken)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(sanitizedBody);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out JsonElement errEl)
                && errEl.ValueKind == JsonValueKind.String)
            {
                return CollapseWhitespace(SocialValidation.SanitizeError(errEl.GetString(), rawToken));
            }
        }
        catch (JsonException)
        {
            // Fall through to plain text.
        }

        return CollapseWhitespace(sanitizedBody);
    }

    private static string CollapseWhitespace(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool prevSpace = false;
        foreach (char ch in text.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }

        return sb.ToString();
    }

    private static T? DeserializeSafe<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, SocialValidation.JsonOptions);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static SocialResult<T> Fail<T>(string message, string? rawToken, int? statusCode = null) =>
        new(false, default, SocialValidation.SanitizeError(message, rawToken), statusCode);

    private sealed record HttpCallOutcome(
        bool IsSuccess,
        bool NotModified,
        string Body,
        string? ETag,
        int? StatusCode,
        string? ErrorMessage);

    private sealed record RegisterProfilePayload(string Handle);
    private sealed record RegisterProfileResponse(string Handle, string FriendCode, string? Token);
    private sealed record RotateCodeResponse(string FriendCode);
    private sealed record FriendCodePayload(string FriendCode);
    private sealed record RespondFriendPayload(string FriendCode, bool Accept);
    private sealed record SendVisitPayload(string FriendCode, string CharacterId, string? Note);
    private sealed record ETagResponse(string? ETag);
}
