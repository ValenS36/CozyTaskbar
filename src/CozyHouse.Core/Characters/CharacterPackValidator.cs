using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CozyHouse.Core.Domain;

namespace CozyHouse.Core.Characters;

/// <summary>
/// Validates custom character pack directories, <c>character.json</c> manifests, and PNG sprite-sheet headers.
/// </summary>
public static partial class CharacterPackValidator
{
    public const int MinFrameSize = 32;
    public const int MaxFrameSize = 512;
    public const string StarterCharacterId = "starter";

    private const int SupportedSchemaVersion = 1;
    private const int MaxManifestBytes = 256 * 1024;
    private const int MaxSubtitleLength = 120;
    private const long MaxAudioClipBytes = 5L * 1024 * 1024;
    private const int MinAudioClipBytes = 12;
    private const int PngHeaderLength = 24;
    private const int PngIhdrChunkLength = 13;
    private const string ManifestFileName = "character.json";
    private const string VoicesDirectoryName = "voices";
    private const string IdleAnimationKey = "idle";
    private const string DefaultArtStyle = "pixel_art";
    private const string DefaultRigMode = "sprite_sheet";
    private const float DefaultAnchorY = 0.96f;
    private const float MaxAnchorY = 1.5f;
    private const float DefaultBreathingAmplitude = 0.02f;
    private const float DefaultWalkTiltDegrees = 3.0f;
    private const float DefaultSquashStretchStrength = 0.08f;
    private const float DefaultAnimationFps = 6.0f;

    private static readonly string[] OptionalAnimationKeys =
    [
        "walk",
        "cook",
        "eat",
        "study",
        "sleep",
        "talk"
    ];

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();
    private static readonly char[] InvalidPathChars = Path.GetInvalidPathChars();

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        MaxDepth = 16
    };

    [GeneratedRegex(@"\A[a-z0-9-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex ValidIdRegex();

    public static (bool IsSuccess, LoadedCharacterPackInfo? Pack, string? ErrorMessage) ValidatePackDirectory(string packDirectory)
    {
        if (string.IsNullOrWhiteSpace(packDirectory))
        {
            return (false, null, "Jalur folder paket karakter tidak boleh kosong.");
        }

        string packRoot;
        try
        {
            packRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(packDirectory));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return (false, null, $"Jalur folder paket karakter tidak valid: {ex.Message}");
        }

        if (!Directory.Exists(packRoot))
        {
            return (false, null, "Folder paket karakter tidak ditemukan.");
        }

        try
        {
            FileAttributes rootAttrs = File.GetAttributes(packRoot);
            if ((rootAttrs & FileAttributes.ReparsePoint) != 0)
            {
                return (false, null, "Folder paket karakter tidak boleh berupa symlink atau reparse point.");
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return (false, null, $"Folder paket karakter tidak dapat diakses: {ex.Message}");
        }

        string packRootWithSeparator = Path.EndsInDirectorySeparator(packRoot)
            ? packRoot
            : packRoot + Path.DirectorySeparatorChar;

        if (!TryResolveSafePackFile(packRoot, packRootWithSeparator, ManifestFileName, out string manifestPath, out string? manifestPathError))
        {
            return (false, null, manifestPathError);
        }

        if (!File.Exists(manifestPath))
        {
            return (false, null, "File character.json tidak ditemukan di dalam folder paket karakter.");
        }

        CharacterManifestDto? dto;
        try
        {
            string jsonText = ReadManifestTextWithLimit(manifestPath, out string? readError);
            if (readError is not null)
            {
                return (false, null, readError);
            }

            dto = JsonSerializer.Deserialize<CharacterManifestDto>(jsonText, ManifestJsonOptions);
        }
        catch (JsonException)
        {
            return (false, null, "Format JSON pada character.json rusak atau tidak valid.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return (false, null, $"File character.json tidak dapat dibaca: {ex.Message}");
        }

        if (dto is null)
        {
            return (false, null, "Isi character.json kosong atau tidak valid.");
        }

        int schemaVersion = dto.SchemaVersion ?? SupportedSchemaVersion;
        if (schemaVersion != SupportedSchemaVersion)
        {
            return (false, null, $"Nilai schema_version '{schemaVersion}' tidak didukung (harus {SupportedSchemaVersion}).");
        }

        if (string.IsNullOrEmpty(dto.Id) || !ValidIdRegex().IsMatch(dto.Id))
        {
            return (false, null, "Field 'id' pada character.json hanya boleh berisi huruf kecil, angka, dan tanda hubung (a-z, 0-9, -).");
        }

        if (string.Equals(dto.Id, StarterCharacterId, StringComparison.Ordinal))
        {
            return (false, null, $"ID karakter '{StarterCharacterId}' dicadangkan untuk karakter bawaan dan tidak dapat ditimpa.");
        }

        int frameWidth = dto.FrameWidth ?? 0;
        int frameHeight = dto.FrameHeight ?? 0;
        if (frameWidth < MinFrameSize || frameWidth > MaxFrameSize ||
            frameHeight < MinFrameSize || frameHeight > MaxFrameSize)
        {
            return (false, null, $"Ukuran frame_width dan frame_height harus berada dalam rentang {MinFrameSize}..{MaxFrameSize} px.");
        }

        float anchorY = dto.AnchorY ?? DefaultAnchorY;
        if (!float.IsFinite(anchorY) || anchorY <= 0f || anchorY > MaxAnchorY)
        {
            return (false, null, $"Nilai anchor_y harus berupa angka hingga dalam rentang (0, {MaxAnchorY}].");
        }

        if (!TryParseFacingDefault(dto.FacingDefault, out bool facingDefaultRight, out string? facingError))
        {
            return (false, null, facingError);
        }

        if (!TryBuildProceduralMotion(dto.ProceduralMotion, out CharacterProceduralMotionDef proceduralMotion, out string? motionError))
        {
            return (false, null, motionError);
        }

        if (dto.Animations is null)
        {
            return (false, null, "Bagian 'animations' dengan entri wajib 'idle' tidak ditemukan di character.json.");
        }

        var normalizedAnimations = new Dictionary<string, CharacterAnimationDto?>(StringComparer.Ordinal);
        foreach ((string rawKey, CharacterAnimationDto? value) in dto.Animations)
        {
            string key = rawKey?.Trim().ToLowerInvariant() ?? string.Empty;
            if (string.IsNullOrEmpty(key))
            {
                return (false, null, "Nama animasi di character.json tidak boleh kosong.");
            }

            if (!normalizedAnimations.TryAdd(key, value))
            {
                return (false, null, $"Kunci animasi '{key}' terduplikasi di character.json.");
            }
        }

        if (!normalizedAnimations.TryGetValue(IdleAnimationKey, out CharacterAnimationDto? idleDto) || idleDto is null)
        {
            return (false, null, "Animasi wajib 'idle' tidak ditemukan di character.json.");
        }

        if (string.IsNullOrWhiteSpace(idleDto.File))
        {
            return (false, null, "Nama file untuk animasi wajib 'idle' (misalnya idle.png) tidak boleh kosong.");
        }

        if (!TryResolveSafePackFile(packRoot, packRootWithSeparator, idleDto.File, out string idleResolvedPath, out string? idlePathError))
        {
            return (false, null, $"Jalur file animasi 'idle' tidak aman: {idlePathError}");
        }

        int idleFrames = idleDto.Frames ?? 0;
        if (idleFrames < 1 || (long)frameWidth * idleFrames > int.MaxValue)
        {
            return (false, null, "Nilai 'frames' pada animasi 'idle' harus minimal 1 dan tidak melebihi batas dimensi gambar.");
        }

        float idleFps = idleDto.Fps ?? DefaultAnimationFps;
        if (!float.IsFinite(idleFps) || idleFps <= 0f)
        {
            return (false, null, "Nilai 'fps' pada animasi 'idle' harus berupa angka lebih besar dari 0.");
        }

        if (!File.Exists(idleResolvedPath))
        {
            return (false, null, $"File animasi wajib '{idleDto.File}' (idle.png) tidak ditemukan di folder paket karakter.");
        }

        if (!TryReadPngDimensions(idleResolvedPath, out int idleWidth, out int idleHeight))
        {
            return (false, null, $"File animasi wajib '{idleDto.File}' bukan file PNG yang valid.");
        }

        long requiredIdleWidth = (long)frameWidth * idleFrames;
        if (idleWidth < requiredIdleWidth || idleHeight < frameHeight)
        {
            return (false, null, $"Dimensi PNG animasi 'idle' ({idleWidth}x{idleHeight}) terlalu kecil; minimal {requiredIdleWidth}x{frameHeight} px untuk {idleFrames} frame.");
        }

        var idleDef = new CharacterAnimationDef(
            File: idleDto.File,
            Frames: idleFrames,
            Fps: idleFps,
            Loop: idleDto.Loop ?? true);

        var resolvedAnimations = new Dictionary<string, CharacterAnimationDef>(StringComparer.Ordinal)
        {
            [IdleAnimationKey] = idleDef
        };
        var resolvedFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [IdleAnimationKey] = idleResolvedPath
        };
        var warnings = new List<string>();

        string rigMode = string.IsNullOrWhiteSpace(dto.RigMode)
            ? DefaultRigMode
            : dto.RigMode.Trim().ToLowerInvariant();
        if (!string.Equals(rigMode, DefaultRigMode, StringComparison.Ordinal))
        {
            warnings.Add($"Mode rig '{rigMode}' belum didukung penuh; karakter tetap dimuat sebagai '{DefaultRigMode}'.");
        }

        var allOptionalKeys = new List<string>(OptionalAnimationKeys);
        foreach (string key in normalizedAnimations.Keys)
        {
            if (!string.Equals(key, IdleAnimationKey, StringComparison.Ordinal) &&
                !OptionalAnimationKeys.Contains(key, StringComparer.Ordinal))
            {
                allOptionalKeys.Add(key);
            }
        }

        foreach (string key in allOptionalKeys)
        {
            if (!normalizedAnimations.TryGetValue(key, out CharacterAnimationDto? animDto) || animDto is null)
            {
                resolvedAnimations[key] = idleDef;
                resolvedFiles[key] = idleResolvedPath;
                warnings.Add($"Animasi opsional '{key}' tidak tercantum; menggunakan fallback {idleDef.File}.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(animDto.File))
            {
                resolvedAnimations[key] = idleDef;
                resolvedFiles[key] = idleResolvedPath;
                warnings.Add($"Nama file animasi opsional '{key}' kosong; menggunakan fallback {idleDef.File}.");
                continue;
            }

            if (!TryResolveSafePackFile(packRoot, packRootWithSeparator, animDto.File, out string animPath, out string? animPathError))
            {
                return (false, null, $"Jalur file animasi '{key}' tidak aman: {animPathError}");
            }

            if (!File.Exists(animPath))
            {
                resolvedAnimations[key] = idleDef;
                resolvedFiles[key] = idleResolvedPath;
                warnings.Add($"File '{animDto.File}' untuk animasi '{key}' tidak ditemukan; menggunakan fallback {idleDef.File}.");
                continue;
            }

            int frames = animDto.Frames ?? 0;
            float fps = animDto.Fps ?? DefaultAnimationFps;
            if (frames < 1 || (long)frameWidth * frames > int.MaxValue || !float.IsFinite(fps) || fps <= 0f)
            {
                resolvedAnimations[key] = idleDef;
                resolvedFiles[key] = idleResolvedPath;
                warnings.Add($"Metadata frames/fps animasi '{key}' tidak valid; menggunakan fallback {idleDef.File}.");
                continue;
            }

            if (!TryReadPngDimensions(animPath, out int pngWidth, out int pngHeight))
            {
                resolvedAnimations[key] = idleDef;
                resolvedFiles[key] = idleResolvedPath;
                warnings.Add($"Header PNG animasi '{key}' ({animDto.File}) tidak valid; menggunakan fallback {idleDef.File}.");
                continue;
            }

            long requiredWidth = (long)frameWidth * frames;
            if (pngWidth < requiredWidth || pngHeight < frameHeight)
            {
                resolvedAnimations[key] = idleDef;
                resolvedFiles[key] = idleResolvedPath;
                warnings.Add($"Dimensi PNG animasi '{key}' ({pngWidth}x{pngHeight}) kurang dari {requiredWidth}x{frameHeight} px; menggunakan fallback {idleDef.File}.");
                continue;
            }

            resolvedAnimations[key] = new CharacterAnimationDef(
                File: animDto.File,
                Frames: frames,
                Fps: fps,
                Loop: animDto.Loop ?? true);
            resolvedFiles[key] = animPath;
        }

        string displayName = string.IsNullOrWhiteSpace(dto.DisplayName) ? dto.Id : dto.DisplayName.Trim();
        string artStyle = string.IsNullOrWhiteSpace(dto.ArtStyle) ? DefaultArtStyle : dto.ArtStyle.Trim();
        bool nearestNeighbor = dto.NearestNeighbor ?? true;
        var persona = new CharacterPersonaDef(
            SystemPrompt: dto.Persona?.SystemPrompt ?? string.Empty,
            Greeting: dto.Persona?.Greeting ?? string.Empty);

        if (!TryBuildVoiceConfig(
                packRoot,
                packRootWithSeparator,
                dto.Voice,
                warnings,
                out CharacterVoiceDef voiceConfig,
                out IReadOnlyDictionary<string, IReadOnlyList<string>> resolvedVoiceFiles,
                out string? voiceError))
        {
            return (false, null, voiceError);
        }

        var manifest = new CharacterPackManifest(
            SchemaVersion: schemaVersion,
            Id: dto.Id,
            DisplayName: displayName,
            ArtStyle: artStyle,
            NearestNeighbor: nearestNeighbor,
            RigMode: rigMode,
            FrameWidth: frameWidth,
            FrameHeight: frameHeight,
            AnchorY: anchorY,
            FacingDefaultRight: facingDefaultRight,
            Persona: persona,
            ProceduralMotion: proceduralMotion,
            Animations: resolvedAnimations,
            Voice: voiceConfig);

        var packInfo = new LoadedCharacterPackInfo(
            DirectoryPath: packRoot,
            Manifest: manifest,
            ResolvedAnimationFiles: resolvedFiles,
            Warnings: warnings,
            ResolvedVoiceFiles: resolvedVoiceFiles);

        return (true, packInfo, null);
    }

    /// <summary>
    /// Reads PNG width and height directly from the 24-byte header (signature + IHDR chunk) without decoding image pixels.
    /// </summary>
    public static bool TryReadPngDimensions(string filePath, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> header = stackalloc byte[PngHeaderLength];
            int totalRead = 0;
            while (totalRead < PngHeaderLength)
            {
                int read = stream.Read(header[totalRead..]);
                if (read == 0)
                {
                    return false;
                }

                totalRead += read;
            }

            if (!header[..PngSignature.Length].SequenceEqual(PngSignature))
            {
                return false;
            }

            uint ihdrLength = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(8, 4));
            if (ihdrLength != PngIhdrChunkLength)
            {
                return false;
            }

            if (header[12] != (byte)'I' ||
                header[13] != (byte)'H' ||
                header[14] != (byte)'D' ||
                header[15] != (byte)'R')
            {
                return false;
            }

            uint rawWidth = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(16, 4));
            uint rawHeight = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(20, 4));
            if (rawWidth == 0 || rawHeight == 0 || rawWidth > int.MaxValue || rawHeight > int.MaxValue)
            {
                return false;
            }

            width = (int)rawWidth;
            height = (int)rawHeight;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            width = 0;
            height = 0;
            return false;
        }
    }

    private static string ReadManifestTextWithLimit(string manifestPath, out string? errorMessage)
    {
        errorMessage = null;
        using var stream = new FileStream(manifestPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxManifestBytes)
        {
            errorMessage = $"Ukuran file character.json melebihi batas maksimum {MaxManifestBytes / 1024} KB.";
            return string.Empty;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static bool TryParseFacingDefault(string? raw, out bool facingRight, out string? errorMessage)
    {
        errorMessage = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            facingRight = true;
            return true;
        }

        switch (raw.Trim().ToLowerInvariant())
        {
            case "right":
                facingRight = true;
                return true;
            case "left":
                facingRight = false;
                return true;
            default:
                facingRight = true;
                errorMessage = $"Nilai facing_default '{raw}' tidak valid (harus 'right' atau 'left').";
                return false;
        }
    }

    private static bool TryBuildProceduralMotion(
        CharacterProceduralMotionDto? dto,
        out CharacterProceduralMotionDef motion,
        out string? errorMessage)
    {
        errorMessage = null;
        if (dto is null)
        {
            motion = new CharacterProceduralMotionDef(
                BreathingEnabled: true,
                BreathingAmplitude: DefaultBreathingAmplitude,
                WalkTiltDegrees: DefaultWalkTiltDegrees,
                SquashStretchStrength: DefaultSquashStretchStrength);
            return true;
        }

        float breathingAmplitude = dto.BreathingAmplitude ?? DefaultBreathingAmplitude;
        float walkTiltDegrees = dto.WalkTiltDegrees ?? DefaultWalkTiltDegrees;
        float squashStretchStrength = dto.SquashStretchStrength ?? DefaultSquashStretchStrength;

        if (!float.IsFinite(breathingAmplitude) || breathingAmplitude < 0f ||
            !float.IsFinite(walkTiltDegrees) || walkTiltDegrees < 0f ||
            !float.IsFinite(squashStretchStrength) || squashStretchStrength < 0f)
        {
            motion = new CharacterProceduralMotionDef(true, DefaultBreathingAmplitude, DefaultWalkTiltDegrees, DefaultSquashStretchStrength);
            errorMessage = "Nilai pada procedural_motion harus berupa angka hingga dan tidak negatif.";
            return false;
        }

        motion = new CharacterProceduralMotionDef(
            BreathingEnabled: dto.BreathingEnabled ?? true,
            BreathingAmplitude: breathingAmplitude,
            WalkTiltDegrees: walkTiltDegrees,
            SquashStretchStrength: squashStretchStrength);
        return true;
    }

    private static bool TryResolveSafePackFile(
        string packRoot,
        string packRootWithSeparator,
        string relativeFile,
        out string resolvedPath,
        out string? errorMessage)
    {
        resolvedPath = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(relativeFile))
        {
            errorMessage = "Nama file tidak boleh kosong.";
            return false;
        }

        if (relativeFile.IndexOf(':') >= 0 ||
            relativeFile.IndexOfAny(InvalidPathChars) >= 0 ||
            ContainsControlChar(relativeFile))
        {
            errorMessage = $"Nama file '{relativeFile}' mengandung karakter tidak diizinkan.";
            return false;
        }

        if (Path.IsPathRooted(relativeFile) || Path.IsPathFullyQualified(relativeFile))
        {
            errorMessage = $"Nama file '{relativeFile}' tidak boleh berupa path absolut.";
            return false;
        }

        string[] segments = relativeFile.Split(['/', '\\'], StringSplitOptions.None);
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (string.IsNullOrEmpty(segment) ||
                segment == "." ||
                segment == ".." ||
                segment.EndsWith('.') ||
                segment.EndsWith(' ') ||
                segment.IndexOfAny(InvalidFileNameChars) >= 0)
            {
                errorMessage = $"Nama file '{relativeFile}' mencoba keluar dari folder paket atau tidak valid.";
                return false;
            }

            string baseName = segment.Split('.', 2)[0];
            if (WindowsReservedNames.Contains(baseName))
            {
                errorMessage = $"Nama file '{relativeFile}' memakai nama perangkat Windows yang dicadangkan.";
                return false;
            }
        }

        string candidate;
        try
        {
            string combined = Path.Combine(packRoot, string.Join(Path.DirectorySeparatorChar, segments));
            candidate = Path.GetFullPath(combined);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            errorMessage = $"Nama file '{relativeFile}' tidak valid.";
            return false;
        }

        string trimmedCandidate = Path.TrimEndingDirectorySeparator(candidate);
        if (string.Equals(trimmedCandidate, packRoot, PathComparison) ||
            !candidate.StartsWith(packRootWithSeparator, PathComparison))
        {
            errorMessage = $"Jalur file '{relativeFile}' keluar dari batas folder paket karakter.";
            return false;
        }

        if (!ValidateNoReparsePointTopDown(packRoot, trimmedCandidate, relativeFile, out errorMessage))
        {
            return false;
        }

        resolvedPath = candidate;
        return true;
    }

    private static bool ValidateNoReparsePointTopDown(
        string packRoot,
        string trimmedResolvedPath,
        string originalRelativeFile,
        out string? errorMessage)
    {
        errorMessage = null;
        string relative = Path.GetRelativePath(packRoot, trimmedResolvedPath);
        if (string.IsNullOrEmpty(relative) || relative == ".")
        {
            return true;
        }

        string[] segments = relative.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        string current = packRoot;
        for (int i = 0; i < segments.Length; i++)
        {
            current = Path.Combine(current, segments[i]);

            FileAttributes attrs;
            try
            {
                attrs = File.GetAttributes(current);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                errorMessage = $"File '{originalRelativeFile}' tidak dapat diverifikasi secara aman.";
                return false;
            }

            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                errorMessage = $"File '{originalRelativeFile}' melewati symlink atau reparse point yang tidak diizinkan.";
                return false;
            }
        }

        return true;
    }

    private static bool ContainsControlChar(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i]))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryValidateAudioClipFile(string filePath, out string? errorMessage)
    {
        errorMessage = null;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            errorMessage = "Jalur file audio kosong.";
            return false;
        }

        string ext = Path.GetExtension(filePath);
        bool isWav = string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase);
        bool isMp3 = string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase);
        if (!isWav && !isMp3)
        {
            errorMessage = $"Format audio '{ext}' belum didukung (gunakan .wav atau .mp3).";
            return false;
        }

        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists)
            {
                errorMessage = "File audio tidak ditemukan.";
                return false;
            }

            if (info.Length < MinAudioClipBytes || info.Length > MaxAudioClipBytes)
            {
                errorMessage = $"Ukuran file audio ({info.Length} byte) di luar batas aman (12 byte..5 MB).";
                return false;
            }

            Span<byte> header = stackalloc byte[MinAudioClipBytes];
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            int readTotal = 0;
            while (readTotal < MinAudioClipBytes)
            {
                int read = stream.Read(header[readTotal..]);
                if (read == 0)
                {
                    break;
                }

                readTotal += read;
            }

            if (readTotal < MinAudioClipBytes)
            {
                errorMessage = "Header file audio terlalu pendek.";
                return false;
            }

            if (isWav)
            {
                bool validWav =
                    header[0] == (byte)'R' && header[1] == (byte)'I' &&
                    header[2] == (byte)'F' && header[3] == (byte)'F' &&
                    header[8] == (byte)'W' && header[9] == (byte)'A' &&
                    header[10] == (byte)'V' && header[11] == (byte)'E';
                if (!validWav)
                {
                    errorMessage = "File .wav tidak memiliki header RIFF/WAVE yang valid.";
                    return false;
                }

                return true;
            }

            bool hasId3 = header[0] == (byte)'I' && header[1] == (byte)'D' && header[2] == (byte)'3';
            bool hasMpegSync = header[0] == 0xFF && (header[1] & 0xE0) == 0xE0;
            if (!hasId3 && !hasMpegSync)
            {
                errorMessage = "File .mp3 tidak memiliki header ID3 atau sinkronisasi MPEG yang valid.";
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            errorMessage = $"File audio tidak dapat dibaca: {ex.Message}";
            return false;
        }
    }

    private static bool TryBuildVoiceConfig(
        string packRoot,
        string packRootWithSeparator,
        CharacterVoiceDto? dto,
        List<string> warnings,
        out CharacterVoiceDef voiceConfig,
        out IReadOnlyDictionary<string, IReadOnlyList<string>> resolvedVoiceFiles,
        out string? errorMessage)
    {
        errorMessage = null;
        string languageCode = (dto?.LanguageCode ?? string.Empty).Trim();
        string geminiVoice = (dto?.GeminiVoice ?? string.Empty).Trim();
        string geminiStyle = (dto?.GeminiStyle ?? string.Empty).Trim();

        var manifestClips = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var resolvedByCue = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var seenByCue = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        void AddResolvedFile(string cueKey, string fullPath)
        {
            if (!resolvedByCue.TryGetValue(cueKey, out List<string>? list))
            {
                list = [];
                resolvedByCue[cueKey] = list;
                seenByCue[cueKey] = new HashSet<string>(PathComparison == StringComparison.OrdinalIgnoreCase
                    ? StringComparer.OrdinalIgnoreCase
                    : StringComparer.Ordinal);
            }

            if (seenByCue[cueKey].Add(fullPath))
            {
                list.Add(fullPath);
            }
        }

        if (dto?.Clips is not null)
        {
            foreach ((string rawCueKey, JsonElement element) in dto.Clips)
            {
                string cueKey = rawCueKey?.Trim().ToLowerInvariant() ?? string.Empty;
                if (string.IsNullOrEmpty(cueKey))
                {
                    continue;
                }

                List<string> relativeEntries = [];
                if (element.ValueKind == JsonValueKind.String)
                {
                    string? single = element.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(single))
                    {
                        relativeEntries.Add(single);
                    }
                }
                else if (element.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            string? entry = item.GetString()?.Trim();
                            if (!string.IsNullOrEmpty(entry))
                            {
                                relativeEntries.Add(entry);
                            }
                        }
                    }
                }
                else
                {
                    warnings.Add($"Entri voice.clips '{cueKey}' bukan string atau array string; dilewati.");
                    continue;
                }

                if (relativeEntries.Count == 0)
                {
                    continue;
                }

                manifestClips[cueKey] = relativeEntries.AsReadOnly();

                foreach (string relativeFile in relativeEntries)
                {
                    if (!TryResolveSafePackFile(
                            packRoot,
                            packRootWithSeparator,
                            relativeFile,
                            out string resolvedPath,
                            out string? pathError))
                    {
                        voiceConfig = CharacterVoiceDef.Empty;
                        resolvedVoiceFiles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
                        errorMessage = $"Jalur file suara '{cueKey}' tidak aman: {pathError}";
                        return false;
                    }

                    if (!File.Exists(resolvedPath))
                    {
                        warnings.Add($"File suara '{relativeFile}' untuk '{cueKey}' tidak ditemukan; dilewati.");
                        continue;
                    }

                    if (!TryValidateAudioClipFile(resolvedPath, out string? audioError))
                    {
                        warnings.Add($"File suara '{relativeFile}' untuk '{cueKey}' tidak valid ({audioError}); dilewati.");
                        continue;
                    }

                    AddResolvedFile(cueKey, resolvedPath);
                }
            }
        }

        // Auto-discover valid .wav/.mp3 files in <packRoot>/voices/ matching known cue keys.
        string voicesDir = Path.Combine(packRoot, VoicesDirectoryName);
        if (Directory.Exists(voicesDir))
        {
            bool isSafeVoicesDir = false;
            try
            {
                FileAttributes dirAttrs = File.GetAttributes(voicesDir);
                isSafeVoicesDir = (dirAttrs & FileAttributes.ReparsePoint) == 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                isSafeVoicesDir = false;
            }

            if (isSafeVoicesDir)
            {
                try
                {
                    string[] discoveredFiles = Directory.GetFiles(voicesDir);
                    Array.Sort(discoveredFiles, StringComparer.OrdinalIgnoreCase);
                    foreach (string filePath in discoveredFiles)
                    {
                        string ext = Path.GetExtension(filePath);
                        if (!string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string stem = Path.GetFileNameWithoutExtension(filePath);
                        if (!VoiceCueKeys.TryParseCueKey(stem, out VoiceCueKind cueKind))
                        {
                            continue;
                        }

                        try
                        {
                            FileAttributes fileAttrs = File.GetAttributes(filePath);
                            if ((fileAttrs & FileAttributes.ReparsePoint) != 0)
                            {
                                continue;
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            continue;
                        }

                        string fullPath = Path.GetFullPath(filePath);
                        if (!fullPath.StartsWith(packRootWithSeparator, PathComparison))
                        {
                            continue;
                        }

                        if (!TryValidateAudioClipFile(fullPath, out string? audioError))
                        {
                            warnings.Add($"File suara '{Path.GetFileName(fullPath)}' di folder voices/ tidak valid ({audioError}); dilewati.");
                            continue;
                        }

                        AddResolvedFile(VoiceCueKeys.ToKey(cueKind), fullPath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"Folder voices/ tidak dapat dipindai: {ex.Message}");
                }
            }
            else
            {
                warnings.Add("Folder voices/ tidak dipindai karena berupa symlink atau tidak dapat diakses.");
            }
        }

        var frozenResolved = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach ((string cueKey, List<string> files) in resolvedByCue)
        {
            files.Sort(StringComparer.OrdinalIgnoreCase);
            frozenResolved[cueKey] = files.AsReadOnly();
        }

        var frozenSubtitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (dto?.Subtitles is not null)
        {
            foreach ((string rawKey, JsonElement element) in dto.Subtitles)
            {
                string key = rawKey?.Trim().ToLowerInvariant() ?? string.Empty;
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                if (element.ValueKind != JsonValueKind.String)
                {
                    warnings.Add($"Entri voice.subtitles '{key}' bukan string; dilewati.");
                    continue;
                }

                string trimmed = (element.GetString() ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(trimmed))
                {
                    continue;
                }

                if (trimmed.Length > MaxSubtitleLength)
                {
                    int cut = MaxSubtitleLength;
                    if (char.IsHighSurrogate(trimmed[cut - 1]))
                    {
                        cut--;
                    }

                    trimmed = trimmed[..cut].TrimEnd();
                    warnings.Add($"Subtitle '{key}' melebihi {MaxSubtitleLength} karakter dan dipotong otomatis.");
                }

                frozenSubtitles[key] = trimmed;
            }
        }

        voiceConfig = new CharacterVoiceDef(
            LanguageCode: languageCode,
            GeminiVoice: geminiVoice,
            GeminiStyle: geminiStyle,
            Clips: manifestClips,
            Subtitles: new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(frozenSubtitles));
        resolvedVoiceFiles = frozenResolved;
        return true;
    }

    private sealed class CharacterManifestDto
    {
        [JsonPropertyName("schema_version")]
        public int? SchemaVersion { get; set; }

        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("display_name")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("art_style")]
        public string? ArtStyle { get; set; }

        [JsonPropertyName("nearest_neighbor")]
        public bool? NearestNeighbor { get; set; }

        [JsonPropertyName("rig_mode")]
        public string? RigMode { get; set; }

        [JsonPropertyName("frame_width")]
        public int? FrameWidth { get; set; }

        [JsonPropertyName("frame_height")]
        public int? FrameHeight { get; set; }

        [JsonPropertyName("anchor_y")]
        public float? AnchorY { get; set; }

        [JsonPropertyName("facing_default")]
        public string? FacingDefault { get; set; }

        [JsonPropertyName("persona")]
        public CharacterPersonaDto? Persona { get; set; }

        [JsonPropertyName("procedural_motion")]
        public CharacterProceduralMotionDto? ProceduralMotion { get; set; }

        [JsonPropertyName("animations")]
        public Dictionary<string, CharacterAnimationDto?>? Animations { get; set; }

        [JsonPropertyName("voice")]
        public CharacterVoiceDto? Voice { get; set; }
    }

    private sealed class CharacterVoiceDto
    {
        [JsonPropertyName("language_code")]
        public string? LanguageCode { get; set; }

        [JsonPropertyName("gemini_voice")]
        public string? GeminiVoice { get; set; }

        [JsonPropertyName("gemini_style")]
        public string? GeminiStyle { get; set; }

        [JsonPropertyName("clips")]
        public Dictionary<string, JsonElement>? Clips { get; set; }

        [JsonPropertyName("subtitles")]
        public Dictionary<string, JsonElement>? Subtitles { get; set; }
    }

    private sealed class CharacterPersonaDto
    {
        [JsonPropertyName("system_prompt")]
        public string? SystemPrompt { get; set; }

        [JsonPropertyName("greeting")]
        public string? Greeting { get; set; }
    }

    private sealed class CharacterProceduralMotionDto
    {
        [JsonPropertyName("breathing_enabled")]
        public bool? BreathingEnabled { get; set; }

        [JsonPropertyName("breathing_amplitude")]
        public float? BreathingAmplitude { get; set; }

        [JsonPropertyName("walk_tilt_degrees")]
        public float? WalkTiltDegrees { get; set; }

        [JsonPropertyName("squash_stretch_strength")]
        public float? SquashStretchStrength { get; set; }
    }

    private sealed class CharacterAnimationDto
    {
        [JsonPropertyName("file")]
        public string? File { get; set; }

        [JsonPropertyName("frames")]
        public int? Frames { get; set; }

        [JsonPropertyName("fps")]
        public float? Fps { get; set; }

        [JsonPropertyName("loop")]
        public bool? Loop { get; set; }
    }
}
