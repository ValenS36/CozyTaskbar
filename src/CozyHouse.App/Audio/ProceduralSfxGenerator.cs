using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using CozyHouse.Core.Domain;

namespace CozyHouse.App.Audio;

/// <summary>
/// Generates tiny, warm wooden/chime 16-bit 22050 Hz mono PCM WAV sound effects locally
/// and lazily extracts or synthesizes looping ambient tracks (rain, fireplace).
/// </summary>
public static class ProceduralSfxGenerator
{
    public const int SampleRate = 22050;
    public const string AmbientRainFileName = "ambient_rain.wav";
    public const string AmbientFireplaceFileName = "ambient_fireplace.wav";
    public const string EmbeddedRainResourceName = "CozyHouse.App.Assets.Audio.ambient_rain.wav";
    public const int MaxAmbientWavBytes = 600 * 1024;

    public static string GetDefaultSfxDirectory()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "CozyTaskbarHouse", "data", "sfx");
    }

    public static string GetSfxFileName(VoiceCueKind cue) => cue switch
    {
        VoiceCueKind.Headpat or VoiceCueKind.AppStartup or VoiceCueKind.AppGoodbye or VoiceCueKind.FriendVisitIn or VoiceCueKind.FriendVisitOut
            => "sfx_headpat.wav",
        VoiceCueKind.TaskReward or VoiceCueKind.ShopBuy => "sfx_coin.wav",
        VoiceCueKind.PomodoroDone => "sfx_pomodoro_done.wav",
        VoiceCueKind.BreakDone => "sfx_break_done.wav",
        VoiceCueKind.DecorPlaced => "sfx_decor.wav",
        VoiceCueKind.Cook or VoiceCueKind.Eat or VoiceCueKind.Study or VoiceCueKind.Sleep or VoiceCueKind.TendGarden or VoiceCueKind.PomodoroStart
            => "sfx_activity.wav",
        _ => "sfx_click.wav"
    };

    public static IReadOnlyDictionary<string, string> EnsureDefaultSfxFiles(string? directory = null)
    {
        string targetDir = string.IsNullOrWhiteSpace(directory)
            ? GetDefaultSfxDirectory()
            : Path.GetFullPath(directory);
        Directory.CreateDirectory(targetDir);

        var definitions = new (string FileName, Func<byte[]> Generator)[]
        {
            ("sfx_click.wav", GenerateClickWav),
            ("sfx_headpat.wav", GenerateHeadpatWav),
            ("sfx_coin.wav", GenerateCoinWav),
            ("sfx_pomodoro_done.wav", GeneratePomodoroDoneWav),
            ("sfx_break_done.wav", GenerateBreakDoneWav),
            ("sfx_decor.wav", GenerateDecorWav),
            ("sfx_activity.wav", GenerateActivityWav)
        };

        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string fileName, Func<byte[]> generator) in definitions)
        {
            string path = Path.Combine(targetDir, fileName);
            if (!File.Exists(path) || new FileInfo(path).Length < 44)
            {
                WriteFileAtomically(path, generator());
            }

            paths[fileName] = path;
        }

        return paths;
    }

    public static string? EnsureAmbientFile(string? ambientMode, string? directory = null)
    {
        string normalized = AudioSettings.NormalizeAmbientMode(ambientMode);
        if (string.Equals(normalized, AudioSettings.DefaultAmbientMode, StringComparison.Ordinal))
        {
            return null;
        }

        string targetDir = string.IsNullOrWhiteSpace(directory)
            ? GetDefaultSfxDirectory()
            : Path.GetFullPath(directory);
        Directory.CreateDirectory(targetDir);

        string fileName = normalized == "fireplace" ? AmbientFireplaceFileName : AmbientRainFileName;
        string path = Path.Combine(targetDir, fileName);
        if (File.Exists(path) && new FileInfo(path).Length >= 44)
        {
            return path;
        }

        byte[] wav = normalized == "fireplace"
            ? GenerateFireplaceWav()
            : LoadEmbeddedRainOrFallbackWav();

        WriteFileAtomically(path, wav);
        return path;
    }

    private static byte[] LoadEmbeddedRainOrFallbackWav()
    {
        try
        {
            Assembly assembly = typeof(ProceduralSfxGenerator).Assembly;
            using Stream? stream = assembly.GetManifestResourceStream(EmbeddedRainResourceName);
            if (stream is not null)
            {
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                byte[] bytes = ms.ToArray();
                if (bytes.Length >= 44 && bytes.Length <= MaxAmbientWavBytes)
                {
                    return bytes;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
        }

        return GenerateRainFallbackWav();
    }

    private static void WriteFileAtomically(string path, byte[] data)
    {
        string tempPath = path + '.' + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tempPath, data);
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }

    public static byte[] GenerateFireplaceWav()
    {
        // 10-second loop at 22050 Hz 16-bit mono (~441 KB, strictly <= 600 KB).
        const int durationSeconds = 10;
        int totalSamples = SampleRate * durationSeconds;
        int crossfadeSamples = SampleRate / 2;
        var raw = new float[totalSamples + crossfadeSamples];
        var rng = new Random(192837);

        float brown = 0f;
        float rumble = 0f;
        float crackleEnv = 0f;
        float crackleTonePhase = 0f;
        float crackleFreq = 1800f;

        for (int i = 0; i < raw.Length; i++)
        {
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            // Warm brownian hearth roar
            brown = Math.Clamp((brown + (0.045f * white)) / 1.045f, -1f, 1f);
            rumble = (rumble * 0.992f) + (white * 0.008f);

            // Slow breathing flame swell
            float t = i / (float)SampleRate;
            float swell = 0.72f + (0.28f * MathF.Sin(2f * MathF.PI * 0.2f * t + 0.5f * MathF.Sin(2f * MathF.PI * 0.1f * t)));

            // Occasional gentle wood crackle / pop
            if (rng.NextDouble() < 0.00055)
            {
                crackleEnv = 0.22f + (float)(rng.NextDouble() * 0.34);
                crackleFreq = 1200f + (float)(rng.NextDouble() * 2200.0);
            }

            float crackle = 0f;
            if (crackleEnv > 0.001f)
            {
                crackleTonePhase += (2f * MathF.PI * crackleFreq) / SampleRate;
                crackle = (white * 0.55f + MathF.Sin(crackleTonePhase) * 0.45f) * crackleEnv;
                crackleEnv *= 0.965f;
            }

            float sample = ((brown * 0.55f) + (rumble * 2.2f)) * swell + (crackle * 0.42f);
            raw[i] = Math.Clamp(sample * 0.65f, -0.95f, 0.95f);
        }

        // Crossfade tail into head for a seamless loop.
        var looped = new float[totalSamples];
        Array.Copy(raw, looped, totalSamples);
        for (int i = 0; i < crossfadeSamples; i++)
        {
            float mix = i / (float)crossfadeSamples;
            float smooth = 0.5f - (0.5f * MathF.Cos(MathF.PI * mix));
            looped[i] = (raw[totalSamples + i] * (1f - smooth)) + (raw[i] * smooth);
        }

        return BuildWavBytes(looped);
    }

    public static byte[] GenerateRainFallbackWav()
    {
        // 10-second gentle pink-ish rain loop (~441 KB, strictly <= 600 KB).
        const int durationSeconds = 10;
        int totalSamples = SampleRate * durationSeconds;
        int crossfadeSamples = SampleRate / 2;
        var raw = new float[totalSamples + crossfadeSamples];
        var rng = new Random(918273);

        float lp1 = 0f;
        float lp2 = 0f;
        for (int i = 0; i < raw.Length; i++)
        {
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp1 = (lp1 * 0.88f) + (white * 0.12f);
            lp2 = (lp2 * 0.97f) + (white * 0.03f);
            float sample = ((lp1 * 0.55f) + (lp2 * 0.45f)) * 0.55f;
            raw[i] = Math.Clamp(sample, -0.85f, 0.85f);
        }

        var looped = new float[totalSamples];
        Array.Copy(raw, looped, totalSamples);
        for (int i = 0; i < crossfadeSamples; i++)
        {
            float mix = i / (float)crossfadeSamples;
            looped[i] = (raw[totalSamples + i] * (1f - mix)) + (raw[i] * mix);
        }

        return BuildWavBytes(looped);
    }

    public static byte[] BuildWavBytes(float[] samples, int sampleRate = SampleRate)
    {
        ArgumentNullException.ThrowIfNull(samples);

        int dataLength = samples.Length * 2;
        var wav = new byte[44 + dataLength];
        Span<byte> h = wav.AsSpan(0, 44);

        "RIFF"u8.CopyTo(h[0..4]);
        BinaryPrimitives.WriteInt32LittleEndian(h[4..8], 36 + dataLength);
        "WAVE"u8.CopyTo(h[8..12]);
        "fmt "u8.CopyTo(h[12..16]);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..20], 16);
        BinaryPrimitives.WriteInt16LittleEndian(h[20..22], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(h[22..24], 1); // Mono
        BinaryPrimitives.WriteInt32LittleEndian(h[24..28], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..32], sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(h[32..34], 2);
        BinaryPrimitives.WriteInt16LittleEndian(h[34..36], 16);
        "data"u8.CopyTo(h[36..40]);
        BinaryPrimitives.WriteInt32LittleEndian(h[40..44], dataLength);

        for (int i = 0; i < samples.Length; i++)
        {
            float clamped = Math.Clamp(samples[i], -1f, 1f);
            short pcm = (short)MathF.Round(clamped * 32767f);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + (i * 2), 2), pcm);
        }

        return wav;
    }

    private static byte[] GenerateClickWav()
    {
        int count = (int)(SampleRate * 0.035f);
        var samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float env = MathF.Exp(-t * 95f) * MathF.Min(1f, t * 400f);
            float freq = 520f - (240f * (i / (float)count));
            samples[i] = MathF.Sin(2f * MathF.PI * freq * t) * env * 0.28f;
        }

        return BuildWavBytes(samples);
    }

    private static byte[] GenerateHeadpatWav() =>
        BuildNotesWav(
        [
            (523.25f, 0.00f, 0.14f, 0.22f), // C5
            (659.25f, 0.06f, 0.18f, 0.20f)  // E5
        ], 0.22f);

    private static byte[] GenerateCoinWav() =>
        BuildNotesWav(
        [
            (659.25f, 0.00f, 0.13f, 0.24f), // E5
            (987.77f, 0.07f, 0.20f, 0.22f)  // B5
        ], 0.25f);

    private static byte[] GeneratePomodoroDoneWav() =>
        BuildNotesWav(
        [
            (523.25f, 0.00f, 0.28f, 0.26f), // C5
            (659.25f, 0.11f, 0.30f, 0.25f), // E5
            (783.99f, 0.22f, 0.38f, 0.28f)  // G5
        ], 0.56f);

    private static byte[] GenerateBreakDoneWav() =>
        BuildNotesWav(
        [
            (392.00f, 0.00f, 0.18f, 0.22f), // G4
            (523.25f, 0.10f, 0.24f, 0.22f)  // C5
        ], 0.32f);

    private static byte[] GenerateDecorWav()
    {
        int count = (int)(SampleRate * 0.09f);
        var samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float env = MathF.Exp(-t * 36f) * MathF.Min(1f, t * 260f);
            float freq = 340f + (160f * MathF.Min(1f, t * 18f));
            samples[i] = (MathF.Sin(2f * MathF.PI * freq * t) + 0.2f * MathF.Sin(4f * MathF.PI * freq * t)) * env * 0.24f;
        }

        return BuildWavBytes(samples);
    }

    private static byte[] GenerateActivityWav() =>
        BuildNotesWav(
        [
            (440.00f, 0.00f, 0.12f, 0.18f), // A4
            (587.33f, 0.045f, 0.12f, 0.15f) // D5
        ], 0.15f);

    private static byte[] BuildNotesWav(
        (float FreqHz, float StartSec, float DurationSec, float Gain)[] notes,
        float totalDurationSec)
    {
        int totalSamples = (int)(SampleRate * totalDurationSec);
        var samples = new float[totalSamples];

        foreach ((float freq, float startSec, float durationSec, float gain) in notes)
        {
            int startIdx = Math.Max(0, (int)(startSec * SampleRate));
            int len = Math.Max(1, (int)(durationSec * SampleRate));
            int endIdx = Math.Min(totalSamples, startIdx + len);

            for (int i = startIdx; i < endIdx; i++)
            {
                float localT = (i - startIdx) / (float)SampleRate;
                float attack = MathF.Min(1f, localT / 0.008f);
                float decay = MathF.Exp(-localT * (4.5f / MathF.Max(0.05f, durationSec)));
                float wave =
                    MathF.Sin(2f * MathF.PI * freq * localT) +
                    (0.18f * MathF.Sin(4f * MathF.PI * freq * localT));
                samples[i] += wave * attack * decay * gain;
            }
        }

        return BuildWavBytes(samples);
    }
}
