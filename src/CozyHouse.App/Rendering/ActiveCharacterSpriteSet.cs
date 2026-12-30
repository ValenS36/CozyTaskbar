using System.IO;
using CozyHouse.Core.Characters;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Simulation;
using SkiaSharp;

namespace CozyHouse.App.Rendering;

/// <summary>
/// Holds the deduplicated SkiaSharp sprite sheets for a single active custom character pack
/// and renders animated, procedurally posed frames into the virtual house scene.
/// </summary>
public sealed class ActiveCharacterSpriteSet : IDisposable
{
    public const int MaxSheetDimension = 4096;
    public const long MaxSheetPixels = 16_777_216L;

    private const int NativeFrameHeightThreshold = 32;
    private const float ScaledTargetHeight = 72f;
    private const float DefaultFps = 6f;
    private const int ShadowHalfWidth = 9;
    private const int ShadowHeight = 2;
    private const string IdleKey = "idle";

    private readonly SKBitmap[] _uniqueBitmaps;
    private readonly AnimationEntry _idleEntry;
    private readonly AnimationEntry[] _stateEntries;
    private readonly SKSamplingOptions _samplingOptions;
    private readonly SKRect _destRect;

    private bool _disposed;

    private ActiveCharacterSpriteSet(
        CharacterPackManifest manifest,
        SKBitmap[] uniqueBitmaps,
        AnimationEntry idleEntry,
        AnimationEntry[] stateEntries)
    {
        Manifest = manifest;
        _uniqueBitmaps = uniqueBitmaps;
        _idleEntry = idleEntry;
        _stateEntries = stateEntries;

        float scale = manifest.FrameHeight > NativeFrameHeightThreshold
            ? ScaledTargetHeight / manifest.FrameHeight
            : 1f;
        float drawWidth = manifest.FrameWidth * scale;
        float drawHeight = manifest.FrameHeight * scale;
        if (manifest.NearestNeighbor)
        {
            drawWidth = MathF.Round(drawWidth);
            drawHeight = MathF.Round(drawHeight);
        }

        float destLeft = -drawWidth / 2f;
        float destTop = -drawHeight * manifest.AnchorY;

        if (manifest.NearestNeighbor)
        {
            destLeft = MathF.Round(destLeft);
            destTop = MathF.Round(destTop);
        }

        _destRect = SKRect.Create(destLeft, destTop, drawWidth, drawHeight);
        _samplingOptions = manifest.NearestNeighbor
            ? new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None)
            : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
    }

    public CharacterPackManifest Manifest { get; }

    public int UniqueBitmapCount => _uniqueBitmaps.Length;

    public static ActiveCharacterSpriteSet? Load(LoadedCharacterPackInfo pack, out string? errorMessage)
    {
        errorMessage = null;
        if (pack is null)
        {
            errorMessage = "Metadata paket karakter tidak boleh kosong.";
            return null;
        }

        CharacterPackManifest manifest = pack.Manifest;
        if (manifest.FrameWidth <= 0 ||
            manifest.FrameHeight <= 0 ||
            manifest.FrameWidth > MaxSheetDimension ||
            manifest.FrameHeight > MaxSheetDimension)
        {
            errorMessage = $"Dimensi frame karakter ({manifest.FrameWidth}x{manifest.FrameHeight}) tidak valid.";
            return null;
        }

        if (pack.ResolvedAnimationFiles is null || pack.ResolvedAnimationFiles.Count == 0)
        {
            errorMessage = "Paket karakter tidak memiliki daftar file animasi yang valid.";
            return null;
        }

        var animationsByKey = new Dictionary<string, CharacterAnimationDef>(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, CharacterAnimationDef def) in manifest.Animations)
        {
            if (!string.IsNullOrWhiteSpace(key) && def is not null)
            {
                animationsByKey[key.Trim()] = def;
            }
        }

        var bitmapsByPath = new Dictionary<string, SKBitmap>(StringComparer.OrdinalIgnoreCase);
        var ownedBitmaps = new List<SKBitmap>();
        var entriesByKey = new Dictionary<string, AnimationEntry>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach ((string rawKey, string rawPath) in pack.ResolvedAnimationFiles)
            {
                if (string.IsNullOrWhiteSpace(rawKey) || string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                string animKey = rawKey.Trim();
                if (!animationsByKey.TryGetValue(animKey, out CharacterAnimationDef? animDef))
                {
                    continue;
                }

                string normalizedPath;
                try
                {
                    normalizedPath = Path.GetFullPath(rawPath);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    DisposeBitmaps(ownedBitmaps);
                    errorMessage = $"Jalur file animasi '{animKey}' tidak valid: {ex.Message}";
                    return null;
                }

                if (!bitmapsByPath.TryGetValue(normalizedPath, out SKBitmap? bitmap))
                {
                    if (!File.Exists(normalizedPath))
                    {
                        DisposeBitmaps(ownedBitmaps);
                        errorMessage = $"File sprite animasi '{animKey}' tidak ditemukan: {normalizedPath}";
                        return null;
                    }

                    if (!CharacterPackValidator.TryReadPngDimensions(normalizedPath, out int pngWidth, out int pngHeight))
                    {
                        DisposeBitmaps(ownedBitmaps);
                        errorMessage = $"Header PNG animasi '{animKey}' tidak valid atau rusak.";
                        return null;
                    }

                    if (!IsSheetSizeWithinLimit(pngWidth, pngHeight))
                    {
                        DisposeBitmaps(ownedBitmaps);
                        errorMessage = $"Ukuran sprite sheet animasi '{animKey}' ({pngWidth}x{pngHeight}) melebihi batas aman {MaxSheetDimension}x{MaxSheetDimension} px.";
                        return null;
                    }

                    try
                    {
                        bitmap = SKBitmap.Decode(normalizedPath);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        DisposeBitmaps(ownedBitmaps);
                        errorMessage = $"Gagal mendekode sprite sheet animasi '{animKey}': {ex.Message}";
                        return null;
                    }

                    if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0)
                    {
                        bitmap?.Dispose();
                        DisposeBitmaps(ownedBitmaps);
                        errorMessage = $"File sprite sheet animasi '{animKey}' gagal didekode sebagai gambar.";
                        return null;
                    }

                    if (!IsSheetSizeWithinLimit(bitmap.Width, bitmap.Height))
                    {
                        bitmap.Dispose();
                        DisposeBitmaps(ownedBitmaps);
                        errorMessage = $"Dimensi decoded sprite sheet '{animKey}' ({bitmap.Width}x{bitmap.Height}) melebihi batas aman.";
                        return null;
                    }

                    ownedBitmaps.Add(bitmap);
                    bitmapsByPath[normalizedPath] = bitmap;
                }

                long requiredWidth = (long)manifest.FrameWidth * Math.Max(1, animDef.Frames);
                if (bitmap.Width < requiredWidth || bitmap.Height < manifest.FrameHeight)
                {
                    DisposeBitmaps(ownedBitmaps);
                    errorMessage = $"Dimensi sprite sheet '{animKey}' ({bitmap.Width}x{bitmap.Height}) terlalu kecil; minimal {requiredWidth}x{manifest.FrameHeight} px.";
                    return null;
                }

                entriesByKey[animKey] = new AnimationEntry(bitmap, animDef);
            }

            if (!entriesByKey.TryGetValue(IdleKey, out AnimationEntry? idleEntry))
            {
                DisposeBitmaps(ownedBitmaps);
                errorMessage = "Animasi wajib 'idle' tidak ditemukan pada paket karakter.";
                return null;
            }

            int maxStateValue = 0;
            foreach (CharacterFsmState value in Enum.GetValues<CharacterFsmState>())
            {
                int intValue = (int)value;
                if (intValue > maxStateValue)
                {
                    maxStateValue = intValue;
                }
            }

            var stateEntries = new AnimationEntry[maxStateValue + 1];
            foreach (CharacterFsmState state in Enum.GetValues<CharacterFsmState>())
            {
                string key = MapStateToAnimationKey(state);
                stateEntries[(int)state] = entriesByKey.TryGetValue(key, out AnimationEntry? entry)
                    ? entry
                    : idleEntry;
            }

            return new ActiveCharacterSpriteSet(
                manifest,
                ownedBitmaps.ToArray(),
                idleEntry,
                stateEntries);
        }
        catch
        {
            DisposeBitmaps(ownedBitmaps);
            throw;
        }
    }

    public void DrawFrame(
        SKCanvas canvas,
        SKPaint paint,
        float posX,
        int floorY,
        CharacterFsmState state,
        ProceduralPose pose,
        double animTimeSeconds,
        bool showFloorShadow = true,
        bool suppressTilt = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(paint);

        if (!float.IsFinite(posX))
        {
            return;
        }

        int stateIndex = (int)state;
        AnimationEntry entry = (uint)stateIndex < (uint)_stateEntries.Length
            ? _stateEntries[stateIndex]
            : _idleEntry;

        int maxAvailableFrames = Math.Max(1, entry.Bitmap.Width / Manifest.FrameWidth);
        int declaredFrames = Math.Max(1, entry.Definition.Frames);
        int frameCount = Math.Min(declaredFrames, maxAvailableFrames);

        float fps = float.IsFinite(entry.Definition.Fps) && entry.Definition.Fps > 0f
            ? entry.Definition.Fps
            : DefaultFps;
        double safeTime = double.IsFinite(animTimeSeconds) && animTimeSeconds > 0.0
            ? animTimeSeconds
            : 0.0;

        double totalFrames = safeTime * fps;
        int frameIndex;
        if (entry.Definition.Loop)
        {
            double wrapped = totalFrames % frameCount;
            frameIndex = Math.Clamp((int)Math.Floor(wrapped), 0, frameCount - 1);
        }
        else
        {
            frameIndex = totalFrames >= frameCount - 1
                ? frameCount - 1
                : Math.Max(0, (int)Math.Floor(totalFrames));
        }

        var sourceRect = SKRect.Create(
            frameIndex * Manifest.FrameWidth,
            0,
            Manifest.FrameWidth,
            Manifest.FrameHeight);

        bool suppressBreathing = suppressTilt && state == CharacterFsmState.Sleep;
        bool flipX = pose.FacingRight != Manifest.FacingDefaultRight;

        float anchorX;
        float anchorY;
        float scaleX;
        float scaleY;
        bool applyTilt;

        if (Manifest.NearestNeighbor)
        {
            float rawSquash = float.IsFinite(pose.ScaleX) && float.IsFinite(pose.ScaleY)
                ? MathF.Max(MathF.Max(0f, pose.ScaleX - 1f), MathF.Max(0f, 1f - pose.ScaleY))
                : 0f;
            int clickHopOffsetY = !suppressBreathing && rawSquash >= 0.08f
                ? -Math.Clamp((int)MathF.Round((rawSquash - 0.07f) * 42f), 1, 3)
                : 0;
            anchorX = MathF.Round(posX);
            anchorY = floorY + clickHopOffsetY;
            scaleX = flipX ? -1f : 1f;
            scaleY = 1f;
            applyTilt = false;
        }
        else
        {
            anchorX = posX;
            anchorY = floorY;

            float breathScaleX = 1f;
            float breathScaleY = 1f;
            if (!suppressBreathing &&
                Manifest.ProceduralMotion.BreathingEnabled &&
                float.IsFinite(pose.OffsetY))
            {
                float normalizedBreath = Math.Clamp(pose.OffsetY / ProceduralAnimator.MaxOffsetYPx, -1f, 1f);
                float amp = Math.Clamp(Manifest.ProceduralMotion.BreathingAmplitude, 0f, 0.04f);
                breathScaleY = 1f + (normalizedBreath * amp);
                breathScaleX = 1f - (normalizedBreath * amp * 0.4f);
            }

            scaleX = (flipX ? -1f : 1f) * (float.IsFinite(pose.ScaleX) ? pose.ScaleX : 1f) * breathScaleX;
            scaleY = (float.IsFinite(pose.ScaleY) ? pose.ScaleY : 1f) * breathScaleY;
            applyTilt = !suppressTilt && float.IsFinite(pose.TiltDegrees) && MathF.Abs(pose.TiltDegrees) > 0.05f;
        }

        SKColor previousColor = paint.Color;
        bool previousAntialias = paint.IsAntialias;
        SKPaintStyle previousStyle = paint.Style;

        canvas.Save();
        canvas.ClipRect(new SKRect(
            HouseStateEngine.RoomLeftX,
            HouseStateEngine.RoofTopY,
            HouseStateEngine.RoomRightX,
            ScreenBoundsClamp.VirtualHeight));

        try
        {
            if (showFloorShadow)
            {
                // Keep ground contact shadow anchored directly on the floor plane.
                paint.IsAntialias = false;
                paint.Style = SKPaintStyle.Fill;
                paint.Color = MasterPalette.Outline.WithAlpha(110);
                canvas.DrawRect(
                    SKRect.Create((int)MathF.Round(posX) - ShadowHalfWidth, floorY - 1, ShadowHalfWidth * 2, ShadowHeight),
                    paint);
            }

            canvas.Translate(anchorX, anchorY);
            if (applyTilt)
            {
                canvas.RotateDegrees(pose.TiltDegrees);
            }

            canvas.Scale(scaleX, scaleY);

            // Reset paint color to opaque white so previous fill tint/alpha does not modulate the sprite.
            paint.Color = SKColors.White;
            canvas.DrawBitmap(entry.Bitmap, sourceRect, _destRect, _samplingOptions, paint);
        }
        finally
        {
            canvas.Restore();
            paint.Color = previousColor;
            paint.IsAntialias = previousAntialias;
            paint.Style = previousStyle;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (int i = 0; i < _uniqueBitmaps.Length; i++)
        {
            _uniqueBitmaps[i].Dispose();
        }
    }

    private static bool IsSheetSizeWithinLimit(int width, int height) =>
        width > 0 &&
        height > 0 &&
        width <= MaxSheetDimension &&
        height <= MaxSheetDimension &&
        (long)width * height <= MaxSheetPixels;

    private static string MapStateToAnimationKey(CharacterFsmState state) => state switch
    {
        CharacterFsmState.Idle => "idle",
        CharacterFsmState.Walk => "walk",
        CharacterFsmState.Cook => "cook",
        CharacterFsmState.Eat => "eat",
        CharacterFsmState.Study => "study",
        CharacterFsmState.Sleep => "sleep",
        CharacterFsmState.TendGarden => "tend_garden",
        CharacterFsmState.Talk => "talk",
        _ => "idle"
    };

    private static void DisposeBitmaps(List<SKBitmap> bitmaps)
    {
        for (int i = 0; i < bitmaps.Count; i++)
        {
            bitmaps[i].Dispose();
        }

        bitmaps.Clear();
    }

    private sealed record AnimationEntry(SKBitmap Bitmap, CharacterAnimationDef Definition);
}
