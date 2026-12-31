using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CozyHouse.Core.Decor;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Domain.Social;

namespace CozyHouse.Core.Social;

/// <summary>
/// Shared validation rules, strict allowlists, JSON options, and ETag helpers
/// for both the CozyHouse client and CozyHouse.SocialServer.
/// </summary>
public static partial class SocialValidation
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxSnapshotBytes = 8 * 1024;
    public const int MaxResponseBytes = 64 * 1024;
    public const int MaxErrorResponseBytes = 16 * 1024;
    public const int MaxPlacedItems = 64;
    public const int MaxNoteLength = 60;
    public const int MinHandleLength = 2;
    public const int MaxHandleLength = 24;
    public const int MaxOwnerNameLength = 40;
    public const int MaxCharacterIdLength = 40;
    public const int MaxCharacterDisplayNameLength = 40;
    public const int MaxActivityStateLength = 32;
    public const float MaxPosX = 340f;
    public const float MaxPosY = 120f;
    public const int MaxZIndex = 1000;
    public const string RedactedPlaceholder = "[REDACTED]";

    public static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public static readonly IReadOnlySet<string> AllowedItemIds = new HashSet<string>(StringComparer.Ordinal)
    {
        "wall_painting_cafe",
        "wall_garland_lights",
        "wall_herb_rack",
        "wall_moon_banner",
        "wall_botanical_frame",
        "wall_vintage_clock",
        "wall_hanging_ivy",
        "wall_fairy_wreath",
        "floor_woven_rug",
        "floor_monstera_pot",
        "floor_cushion",
        "floor_garden_lantern",
        "floor_books_stack",
        "floor_cat_bed",
        "floor_standing_lamp",
        "floor_wood_planter",
        "table_ceramic_mug",
        "table_candle_jar",
        "table_mini_succulent",
        "table_tea_set",
        "table_music_box",
        "table_coffee_press",
        "table_snow_globe",
        "table_desk_lamp"
    };

    public static readonly IReadOnlySet<string> AllowedSlotIds = BuildAllowedSlotIds();

    public static bool TryNormalizeHandle(string? rawHandle, out string normalized, out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawHandle))
        {
            error = "Handle tidak boleh kosong.";
            return false;
        }

        string trimmed = rawHandle.Trim();
        if (trimmed.Length < MinHandleLength || trimmed.Length > MaxHandleLength)
        {
            error = $"Handle harus terdiri dari {MinHandleLength}-{MaxHandleLength} karakter.";
            return false;
        }

        if (!HandleRegex().IsMatch(trimmed))
        {
            error = "Handle hanya boleh berisi huruf, angka, tanda hubung (-), atau garis bawah (_).";
            return false;
        }

        normalized = trimmed;
        error = null;
        return true;
    }

    public static bool TryNormalizeFriendCode(string? rawCode, out string normalized, out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            error = "Kode teman tidak boleh kosong.";
            return false;
        }

        string upper = rawCode.Trim().ToUpperInvariant();
        if (!FriendCodeRegex().IsMatch(upper))
        {
            error = "Format kode teman tidak valid.";
            return false;
        }

        normalized = upper;
        error = null;
        return true;
    }

    public static bool TryValidateCharacterId(string? characterId, out string normalized, out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(characterId))
        {
            error = "ID karakter tidak boleh kosong.";
            return false;
        }

        string trimmed = characterId.Trim();
        if (trimmed.Length > MaxCharacterIdLength || !CharacterIdRegex().IsMatch(trimmed))
        {
            error = "ID karakter tidak valid.";
            return false;
        }

        normalized = trimmed;
        error = null;
        return true;
    }

    public static bool TryValidateVisitId(string? visitId, out string normalized, out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(visitId))
        {
            error = "ID kunjungan tidak boleh kosong.";
            return false;
        }

        string trimmed = visitId.Trim();
        if (trimmed.Length > 64 || !VisitIdRegex().IsMatch(trimmed))
        {
            error = "ID kunjungan tidak valid.";
            return false;
        }

        normalized = trimmed;
        error = null;
        return true;
    }

    public static bool TryValidateNote(string? rawNote, out string? normalized, out string? error)
    {
        if (rawNote is null)
        {
            normalized = null;
            error = null;
            return true;
        }

        if (HasControlChars(rawNote))
        {
            normalized = null;
            error = "Catatan kunjungan harus berupa teks satu baris tanpa karakter kontrol.";
            return false;
        }

        string trimmed = rawNote.Trim();
        if (trimmed.Length == 0)
        {
            normalized = null;
            error = null;
            return true;
        }

        if (trimmed.Length > MaxNoteLength)
        {
            normalized = null;
            error = $"Catatan kunjungan maksimal {MaxNoteLength} karakter.";
            return false;
        }

        normalized = trimmed;
        error = null;
        return true;
    }

    public static bool TryValidateAndSerializeSnapshot(
        RoomSnapshot snapshot,
        bool hideLiveActivity,
        out byte[] utf8Json,
        out RoomSnapshot sanitizedSnapshot,
        out string? error)
    {
        utf8Json = [];
        sanitizedSnapshot = snapshot;

        if (snapshot is null)
        {
            error = "Snapshot ruangan tidak boleh kosong.";
            return false;
        }

        if (!TryValidatePlainLabel(snapshot.OwnerName, MaxOwnerNameLength, "Nama pemilik", out string ownerName, out error))
        {
            return false;
        }

        if (!TryValidateCharacterId(snapshot.CharacterId, out string characterId, out error))
        {
            return false;
        }

        if (!TryValidatePlainLabel(
            string.IsNullOrWhiteSpace(snapshot.CharacterDisplayName) ? characterId : snapshot.CharacterDisplayName,
            MaxCharacterDisplayNameLength,
            "Nama tampilan karakter",
            out string characterDisplayName,
            out error))
        {
            return false;
        }

        if (!Enum.IsDefined(snapshot.RoomId))
        {
            error = "ID ruangan tidak dikenali.";
            return false;
        }

        if (snapshot.SchemaVersion != CurrentSchemaVersion)
        {
            error = $"Versi skema snapshot harus {CurrentSchemaVersion}.";
            return false;
        }

        string? activityState = null;
        if (!hideLiveActivity && !string.IsNullOrWhiteSpace(snapshot.ActivityState))
        {
            string trimmedActivity = snapshot.ActivityState.Trim();
            if (trimmedActivity.Length > MaxActivityStateLength || HasControlChars(trimmedActivity))
            {
                error = "Status aktivitas tidak valid.";
                return false;
            }

            activityState = trimmedActivity;
        }

        IReadOnlyList<SocialPlacedItem> sourceItems = snapshot.PlacedItems ?? [];
        if (sourceItems.Count > MaxPlacedItems)
        {
            error = $"Jumlah item dekorasi melebihi batas ({MaxPlacedItems}).";
            return false;
        }

        var validatedItems = new List<SocialPlacedItem>(sourceItems.Count);
        var seenSlots = new HashSet<string>(StringComparer.Ordinal);
        foreach (SocialPlacedItem? item in sourceItems)
        {
            if (item is null)
            {
                error = "Daftar item dekorasi mengandung elemen kosong.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(item.ItemId) || !AllowedItemIds.Contains(item.ItemId))
            {
                error = $"Item dekorasi tidak ada dalam daftar yang diizinkan: {item.ItemId}.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(item.SlotId) || !AllowedSlotIds.Contains(item.SlotId))
            {
                error = $"Slot dekorasi tidak ada dalam daftar yang diizinkan: {item.SlotId}.";
                return false;
            }

            DecorSlot? slot = DecorSlots.FindSlot(snapshot.RoomId, item.SlotId);
            if (slot is null)
            {
                error = $"Slot {item.SlotId} tidak sesuai dengan ruangan {snapshot.RoomId}.";
                return false;
            }

            if (!Enum.IsDefined(item.Layer) || item.Layer != slot.Layer)
            {
                error = $"Lapisan dekorasi tidak sesuai dengan slot {item.SlotId}.";
                return false;
            }

            if (!seenSlots.Add(item.SlotId))
            {
                error = $"Slot dekorasi duplikat terdeteksi: {item.SlotId}.";
                return false;
            }

            if (!float.IsFinite(item.PosX) || !float.IsFinite(item.PosY)
                || item.PosX < 0f || item.PosX > MaxPosX
                || item.PosY < 0f || item.PosY > MaxPosY)
            {
                error = $"Koordinat item di luar batas untuk slot {item.SlotId}.";
                return false;
            }

            if (item.ZIndex < 0 || item.ZIndex > MaxZIndex)
            {
                error = $"Nilai z-index tidak valid untuk slot {item.SlotId}.";
                return false;
            }

            validatedItems.Add(item);
        }

        DateTimeOffset updatedAt = snapshot.UpdatedAt == default
            ? DateTimeOffset.UtcNow
            : snapshot.UpdatedAt.ToUniversalTime();

        sanitizedSnapshot = new RoomSnapshot(
            ownerName,
            characterId,
            characterDisplayName,
            snapshot.RoomId,
            validatedItems,
            activityState,
            CurrentSchemaVersion,
            updatedAt);

        utf8Json = JsonSerializer.SerializeToUtf8Bytes(sanitizedSnapshot, JsonOptions);
        if (utf8Json.Length > MaxSnapshotBytes)
        {
            utf8Json = [];
            error = $"Ukuran snapshot ruangan melebihi batas {MaxSnapshotBytes} byte (8 KB).";
            return false;
        }

        error = null;
        return true;
    }

    public static string ComputeETag(byte[] utf8Bytes)
    {
        ArgumentNullException.ThrowIfNull(utf8Bytes);
        byte[] hash = SHA256.HashData(utf8Bytes);
        return $"\"{Convert.ToHexStringLower(hash)}\"";
    }

    public static bool IsETagMatch(string? ifNoneMatchHeader, string currentETag)
    {
        if (string.IsNullOrWhiteSpace(ifNoneMatchHeader) || string.IsNullOrWhiteSpace(currentETag))
        {
            return false;
        }

        string normalizedCurrent = NormalizeETagToken(currentETag);
        foreach (string rawPart in ifNoneMatchHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(rawPart, "*", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(NormalizeETagToken(rawPart), normalizedCurrent, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsValidHeaderToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        foreach (char ch in token)
        {
            if (ch <= ' ' || ch > '~')
            {
                return false;
            }
        }

        return true;
    }

    public static string SanitizeError(string? message, string? rawToken)
    {
        if (string.IsNullOrEmpty(message))
        {
            return "Terjadi kesalahan saat menghubungi server sosial.";
        }

        string sanitized = message;
        if (!string.IsNullOrWhiteSpace(rawToken))
        {
            string trimmed = rawToken.Trim();
            sanitized = sanitized.Replace(rawToken, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);

            if (!string.Equals(trimmed, rawToken, StringComparison.OrdinalIgnoreCase))
            {
                sanitized = sanitized.Replace(trimmed, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);
            }

            string escaped = Uri.EscapeDataString(trimmed);
            if (!string.Equals(escaped, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                sanitized = sanitized.Replace(escaped, RedactedPlaceholder, StringComparison.OrdinalIgnoreCase);
            }
        }

        sanitized = BearerHeaderRegex().Replace(sanitized, $"Bearer {RedactedPlaceholder}");
        return sanitized;
    }

    private static bool TryValidatePlainLabel(
        string? raw,
        int maxLength,
        string fieldLabel,
        out string normalized,
        out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = $"{fieldLabel} tidak boleh kosong.";
            return false;
        }

        if (HasControlChars(raw))
        {
            error = $"{fieldLabel} tidak boleh mengandung karakter kontrol.";
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Length > maxLength)
        {
            error = $"{fieldLabel} maksimal {maxLength} karakter.";
            return false;
        }

        normalized = trimmed;
        error = null;
        return true;
    }

    private static bool HasControlChars(string value)
    {
        foreach (char ch in value)
        {
            if (char.IsControl(ch))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeETagToken(string token)
    {
        string trimmed = token.Trim();
        if (trimmed.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[2..].Trim();
        }

        return trimmed.Trim('"');
    }

    private static HashSet<string> BuildAllowedSlotIds()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (RoomId room in Enum.GetValues<RoomId>())
        {
            foreach (DecorSlot slot in DecorSlots.GetSlotsForRoom(room))
            {
                set.Add(slot.SlotId);
            }
        }

        return set;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{1,23}$", RegexOptions.CultureInvariant)]
    private static partial Regex HandleRegex();

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9-]{3,23}$", RegexOptions.CultureInvariant)]
    private static partial Regex FriendCodeRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex CharacterIdRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex VisitIdRegex();

    [GeneratedRegex(@"Bearer\s+[^\s""',;]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerHeaderRegex();
}
