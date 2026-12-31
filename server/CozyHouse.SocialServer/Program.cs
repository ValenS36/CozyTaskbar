using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using CozyHouse.Core.Domain.Social;
using CozyHouse.Core.Social;
using CozyHouse.SocialServer;
using Microsoft.AspNetCore.HttpOverrides;

const long MaxGlobalRequestBodyBytes = 16 * 1024;
const string RatePolicyRegister = "register";
const string RatePolicyApi = "api";
const string RatePolicyUpload = "upload";

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = MaxGlobalRequestBodyBytes;
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = SocialValidation.JsonOptions.PropertyNamingPolicy;
    options.SerializerOptions.DefaultIgnoreCondition = SocialValidation.JsonOptions.DefaultIgnoreCondition;
    foreach (var converter in SocialValidation.JsonOptions.Converters)
    {
        options.SerializerOptions.Converters.Add(converter);
    }
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await context.HttpContext.Response.WriteAsync(
            """{"error":"Terlalu banyak permintaan. Coba lagi sebentar."}""",
            ct);
    };

    options.AddPolicy(RatePolicyRegister, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetClientPartitionKey(httpContext),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy(RatePolicyApi, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetClientPartitionKey(httpContext),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy(RatePolicyUpload, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetClientPartitionKey(httpContext),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 15,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

string dbPath = Environment.GetEnvironmentVariable("COZYHOUSE_DB_PATH")
    ?? Path.Combine(AppContext.BaseDirectory, "data", "social.db");

var db = new SocialServerDatabase(dbPath);
db.Initialize();
builder.Services.AddSingleton(db);

WebApplication app = builder.Build();

app.UseForwardedHeaders();

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});

app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/api/profile/register", async (HttpRequest request, SocialServerDatabase database, CancellationToken ct) =>
{
    var (ok, body, status, err) = await ReadJsonBodyAsync<RegisterRequest>(request, SocialValidation.MaxSnapshotBytes, ct);
    if (!ok || body is null)
    {
        return ErrorJson(status, err ?? "Permintaan tidak valid.");
    }

    if (!SocialValidation.TryNormalizeHandle(body.Handle, out string handle, out string? handleErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, handleErr!);
    }

    SocialUserRecord? existing = AuthenticateRequest(request, database);
    if (existing is not null)
    {
        SocialUserRecord updated = database.UpdateHandle(existing.UserId, handle);
        return Results.Ok(new
        {
            handle = updated.Handle,
            friendCode = updated.FriendCode
        });
    }

    var (created, rawToken) = database.CreateUser(handle);
    return Results.Json(
        new
        {
            handle = created.Handle,
            friendCode = created.FriendCode,
            token = rawToken
        },
        SocialValidation.JsonOptions,
        statusCode: StatusCodes.Status201Created);
}).RequireRateLimiting(RatePolicyRegister);

app.MapPost("/api/profile/rotate-code", (HttpRequest request, SocialServerDatabase database) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    string newCode = database.RotateFriendCode(user.UserId);
    return Results.Ok(new { friendCode = newCode });
}).RequireRateLimiting(RatePolicyApi);

app.MapGet("/api/friends", (HttpRequest request, SocialServerDatabase database) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    return Results.Ok(database.ListFriends(user.UserId));
}).RequireRateLimiting(RatePolicyApi);

app.MapPost("/api/friends/request", async (HttpRequest request, SocialServerDatabase database, CancellationToken ct) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    var (ok, body, status, err) = await ReadJsonBodyAsync<FriendCodeRequest>(request, 1024, ct);
    if (!ok || body is null)
    {
        return ErrorJson(status, err ?? "Permintaan tidak valid.");
    }

    if (!SocialValidation.TryNormalizeFriendCode(body.FriendCode, out string targetCode, out string? codeErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, codeErr!);
    }

    var result = database.SendFriendRequest(user.UserId, targetCode);
    if (!result.IsSuccess || result.Entry is null)
    {
        return ErrorJson(result.StatusCode, result.Error ?? "Permintaan pertemanan gagal.");
    }

    return Results.Json(result.Entry, SocialValidation.JsonOptions, statusCode: result.StatusCode);
}).RequireRateLimiting(RatePolicyApi);

app.MapPost("/api/friends/respond", async (HttpRequest request, SocialServerDatabase database, CancellationToken ct) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    var (ok, body, status, err) = await ReadJsonBodyAsync<RespondFriendRequest>(request, 1024, ct);
    if (!ok || body is null)
    {
        return ErrorJson(status, err ?? "Permintaan tidak valid.");
    }

    if (!SocialValidation.TryNormalizeFriendCode(body.FriendCode, out string senderCode, out string? codeErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, codeErr!);
    }

    var result = database.RespondFriendRequest(user.UserId, senderCode, body.Accept);
    if (!result.IsSuccess || result.Entry is null)
    {
        return ErrorJson(result.StatusCode, result.Error ?? "Konfirmasi pertemanan gagal.");
    }

    return Results.Ok(result.Entry);
}).RequireRateLimiting(RatePolicyApi);

app.MapDelete("/api/friends/{friendCode}", (string friendCode, bool? block, HttpRequest request, SocialServerDatabase database) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    if (!SocialValidation.TryNormalizeFriendCode(friendCode, out string normalizedCode, out string? codeErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, codeErr!);
    }

    var result = database.RemoveOrBlockFriend(user.UserId, normalizedCode, block == true);
    if (!result.IsSuccess)
    {
        return ErrorJson(result.StatusCode, result.Error ?? "Operasi pertemanan gagal.");
    }

    return Results.Ok(new { ok = true });
}).RequireRateLimiting(RatePolicyApi);

app.MapPut("/api/rooms/me", async (HttpRequest request, SocialServerDatabase database, CancellationToken ct) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    var (ok, snapshot, status, err) = await ReadJsonBodyAsync<RoomSnapshot>(request, SocialValidation.MaxSnapshotBytes, ct);
    if (!ok || snapshot is null)
    {
        return ErrorJson(status, err ?? "Snapshot ruangan tidak valid.");
    }

    if (!SocialValidation.TryValidateAndSerializeSnapshot(
        snapshot,
        hideLiveActivity: false,
        out byte[] canonicalJsonBytes,
        out _,
        out string? valErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, valErr ?? "Snapshot ruangan tidak valid.");
    }

    string etag = SocialValidation.ComputeETag(canonicalJsonBytes);
    database.SaveRoomSnapshot(user.UserId, Encoding.UTF8.GetString(canonicalJsonBytes), etag);

    request.HttpContext.Response.Headers.ETag = etag;
    return Results.Ok(new { etag });
}).RequireRateLimiting(RatePolicyUpload);

app.MapGet("/api/rooms/{friendCode}", (string friendCode, HttpRequest request, HttpResponse response, SocialServerDatabase database) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    if (!SocialValidation.TryNormalizeFriendCode(friendCode, out string normalizedCode, out string? codeErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, codeErr!);
    }

    var (allowed, snapshot, statusCode, error) = database.GetFriendRoomSnapshot(user.UserId, normalizedCode);
    if (!allowed || snapshot is null)
    {
        return ErrorJson(statusCode, error ?? "Snapshot ruangan tidak tersedia.");
    }

    response.Headers.ETag = snapshot.ETag;
    response.Headers.CacheControl = "private, must-revalidate";

    string? ifNoneMatch = request.Headers.IfNoneMatch.ToString();
    if (SocialValidation.IsETagMatch(ifNoneMatch, snapshot.ETag))
    {
        return Results.StatusCode(StatusCodes.Status304NotModified);
    }

    return Results.Text(snapshot.SnapshotJson, "application/json; charset=utf-8", Encoding.UTF8);
}).RequireRateLimiting(RatePolicyApi);

app.MapPost("/api/visits", async (HttpRequest request, SocialServerDatabase database, CancellationToken ct) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    var (ok, body, status, err) = await ReadJsonBodyAsync<CreateVisitRequest>(request, 1024, ct);
    if (!ok || body is null)
    {
        return ErrorJson(status, err ?? "Data kunjungan tidak valid.");
    }

    if (!SocialValidation.TryNormalizeFriendCode(body.FriendCode, out string targetCode, out string? codeErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, codeErr!);
    }

    if (!SocialValidation.TryValidateCharacterId(body.CharacterId, out string charId, out string? charErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, charErr!);
    }

    if (!SocialValidation.TryValidateNote(body.Note, out string? note, out string? noteErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, noteErr!);
    }

    var result = database.CreateVisit(user, targetCode, charId, note);
    if (!result.IsSuccess || result.Notice is null)
    {
        return ErrorJson(result.StatusCode, result.Error ?? "Kunjungan gagal dikirim.");
    }

    return Results.Json(result.Notice, SocialValidation.JsonOptions, statusCode: result.StatusCode);
}).RequireRateLimiting(RatePolicyApi);

app.MapGet("/api/visits/incoming", (HttpRequest request, SocialServerDatabase database) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    return Results.Ok(database.ListIncomingVisits(user.UserId));
}).RequireRateLimiting(RatePolicyApi);

app.MapPost("/api/visits/{visitId}/ack", (string visitId, HttpRequest request, SocialServerDatabase database) =>
{
    SocialUserRecord? user = AuthenticateRequest(request, database);
    if (user is null)
    {
        return ErrorJson(StatusCodes.Status401Unauthorized, "Token tidak valid atau tidak ditemukan.");
    }

    if (!SocialValidation.TryValidateVisitId(visitId, out string normalizedVisitId, out string? visitErr))
    {
        return ErrorJson(StatusCodes.Status400BadRequest, visitErr!);
    }

    if (!database.AcknowledgeVisit(user.UserId, normalizedVisitId))
    {
        return ErrorJson(StatusCodes.Status404NotFound, "Kunjungan tidak ditemukan.");
    }

    return Results.Ok(new { ok = true });
}).RequireRateLimiting(RatePolicyApi);

app.Run();

static SocialUserRecord? AuthenticateRequest(HttpRequest request, SocialServerDatabase database)
{
    string authHeader = request.Headers.Authorization.ToString();
    if (!AuthenticationHeaderValue.TryParse(authHeader, out var parsed)
        || !string.Equals(parsed.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
        || string.IsNullOrWhiteSpace(parsed.Parameter))
    {
        return null;
    }

    return database.AuthenticateByToken(parsed.Parameter);
}

static string GetClientPartitionKey(HttpContext context)
{
    string? ip = context.Connection.RemoteIpAddress?.ToString();
    return string.IsNullOrWhiteSpace(ip) ? "unknown" : ip;
}

static IResult ErrorJson(int statusCode, string message) =>
    Results.Json(new { error = message }, SocialValidation.JsonOptions, statusCode: statusCode);

static async Task<(bool Ok, T? Value, int StatusCode, string? Error)> ReadJsonBodyAsync<T>(
    HttpRequest request,
    int maxBytes,
    CancellationToken ct)
{
    if (string.IsNullOrWhiteSpace(request.ContentType)
        || !MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
        || !string.Equals(mediaType.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
    {
        return (false, default, StatusCodes.Status415UnsupportedMediaType, "Hanya payload application/json yang diizinkan.");
    }

    if (request.ContentLength is long contentLength && contentLength > maxBytes)
    {
        return (false, default, StatusCodes.Status413PayloadTooLarge, $"Ukuran body melebihi batas {maxBytes} byte.");
    }

    using var ms = new MemoryStream();
    byte[] buffer = new byte[2048];
    int total = 0;

    while (true)
    {
        int read = await request.Body.ReadAsync(buffer, ct);
        if (read == 0)
        {
            break;
        }

        total += read;
        if (total > maxBytes)
        {
            return (false, default, StatusCodes.Status413PayloadTooLarge, $"Ukuran body melebihi batas {maxBytes} byte.");
        }

        ms.Write(buffer, 0, read);
    }

    if (total == 0)
    {
        return (false, default, StatusCodes.Status400BadRequest, "Body JSON tidak boleh kosong.");
    }

    try
    {
        T? value = JsonSerializer.Deserialize<T>(ms.ToArray(), SocialValidation.JsonOptions);
        return value is null
            ? (false, default, StatusCodes.Status400BadRequest, "Format JSON tidak valid.")
            : (true, value, StatusCodes.Status200OK, null);
    }
    catch (JsonException)
    {
        return (false, default, StatusCodes.Status400BadRequest, "Format JSON tidak valid.");
    }
}

sealed record RegisterRequest(string Handle);
sealed record FriendCodeRequest(string FriendCode);
sealed record RespondFriendRequest(string FriendCode, bool Accept);
sealed record CreateVisitRequest(string FriendCode, string CharacterId, string? Note);
