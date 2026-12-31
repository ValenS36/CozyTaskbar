using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Domain;

namespace CozyHouse.App.Audio;

/// <summary>
/// Lightweight WPF <see cref="MediaPlayer"/>-backed audio service handling
/// offline character voice clips, cozy house SFX, and dynamic TTS playback.
/// </summary>
public sealed class HouseAudioService : IDisposable
{
    public static readonly TimeSpan ClickCooldown = TimeSpan.FromMilliseconds(1200);

    private static readonly TimeSpan DefaultVoiceActiveWindow = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan MinVoiceActiveWindow = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxVoiceActiveWindow = TimeSpan.FromSeconds(15);

    private sealed record SettingsSnapshot(AudioSettings Audio, AiSettings Ai);

    private readonly Dispatcher _dispatcher;
    private readonly TtsClientService _ttsClient;
    private readonly string _sfxDirectory;
    private readonly string _audioCacheDirectory;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly object _playbackLock = new();
    private readonly Dictionary<string, string> _sfxFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> _voiceClips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _voiceSubtitles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _roundRobinIndex = new(StringComparer.OrdinalIgnoreCase);

    private MediaPlayer? _voicePlayer;
    private MediaPlayer? _sfxPlayer;
    private MediaPlayer? _ambientPlayer;
    private EventHandler? _ambientEndedHandler;
    private string _activeAmbientMode = AudioSettings.DefaultAmbientMode;
    private Action? _detachVoiceCallback;
    private CancellationTokenSource? _activeTtsCts;
    private volatile SettingsSnapshot _settings;
    private volatile bool _disposed;

    private long _voicePlaybackGeneration;
    private bool _isVoiceClipPlaying;
    private bool _isHighPriorityVoicePlaying;
    private DateTimeOffset _voicePlaybackExpiresAtUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastClickCueAtUtc = DateTimeOffset.MinValue;

    public HouseAudioService(
        Dispatcher dispatcher,
        TtsClientService ttsClient,
        AudioSettings initialAudioSettings,
        AiSettings initialAiSettings,
        string? sfxDirectory = null,
        string? audioCacheDirectory = null,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _ttsClient = ttsClient ?? throw new ArgumentNullException(nameof(ttsClient));
        _settings = new SettingsSnapshot(
            initialAudioSettings ?? AudioSettings.CreateDefault(),
            initialAiSettings ?? AiSettings.CreateDefault());
        _sfxDirectory = string.IsNullOrWhiteSpace(sfxDirectory)
            ? ProceduralSfxGenerator.GetDefaultSfxDirectory()
            : Path.GetFullPath(sfxDirectory);
        _audioCacheDirectory = string.IsNullOrWhiteSpace(audioCacheDirectory)
            ? TtsClientService.GetDefaultAudioCacheDirectory()
            : Path.GetFullPath(audioCacheDirectory);
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

        try
        {
            IReadOnlyDictionary<string, string> generated = ProceduralSfxGenerator.EnsureDefaultSfxFiles(_sfxDirectory);
            foreach ((string name, string path) in generated)
            {
                _sfxFiles[name] = path;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Failed to initialize procedural SFX files: {ex.Message}");
        }

        ApplyAmbientState(_settings.Audio);
    }

    public AudioSettings CurrentSettings => _settings.Audio;

    public string ActiveAmbientMode => _activeAmbientMode;

    public bool IsHighPriorityVoiceActive => IsVoiceActive(requireHighPriority: true, _utcNowProvider());

    public bool IsVoiceClipActive => IsVoiceActive(requireHighPriority: false, _utcNowProvider());

    public static bool IsHighPriorityCue(VoiceCueKind cue) => cue is
        VoiceCueKind.PomodoroDone or
        VoiceCueKind.BreakDone or
        VoiceCueKind.TaskReward or
        VoiceCueKind.AppGoodbye or
        VoiceCueKind.AppStartup or
        VoiceCueKind.ShopBuy or
        VoiceCueKind.DecorPlaced or
        VoiceCueKind.PomodoroStart or
        VoiceCueKind.FriendVisitIn or
        VoiceCueKind.FriendVisitOut;

    public static bool IsLowPriorityCue(VoiceCueKind cue) => cue is
        VoiceCueKind.Click or
        VoiceCueKind.Headpat or
        VoiceCueKind.IdleHum or
        VoiceCueKind.IdleChat or
        VoiceCueKind.GreetMorning or
        VoiceCueKind.GreetAfternoon or
        VoiceCueKind.GreetEvening or
        VoiceCueKind.GreetNight;

    public static bool IsMutedByNotificationSetting(VoiceCueKind cue) => cue is
        VoiceCueKind.PomodoroDone or
        VoiceCueKind.BreakDone or
        VoiceCueKind.TaskReward or
        VoiceCueKind.ShopBuy or
        VoiceCueKind.PomodoroStart or
        VoiceCueKind.IdleHum or
        VoiceCueKind.IdleChat;

    public void UpdateSettings(AudioSettings audioSettings, AiSettings aiSettings)
    {
        var snapshot = new SettingsSnapshot(
            audioSettings ?? AudioSettings.CreateDefault(),
            aiSettings ?? AiSettings.CreateDefault());
        _settings = snapshot;

        if (!snapshot.Audio.SoundEnabled)
        {
            StopVoice();
            StopAmbient();
            return;
        }

        RunOnDispatcher(() =>
        {
            double master = ClampUnitVolume(snapshot.Audio.Volume, AudioSettings.DefaultVolume);
            double sfx = ClampUnitVolume(snapshot.Audio.SfxVolume, AudioSettings.DefaultSfxVolume);
            if (_voicePlayer is not null)
            {
                _voicePlayer.Volume = master;
            }

            if (_sfxPlayer is not null)
            {
                _sfxPlayer.Volume = master * sfx;
            }
        });

        ApplyAmbientState(snapshot.Audio);
    }

    public void SetCharacterVoiceSubtitles(IReadOnlyDictionary<string, string>? subtitles)
    {
        _voiceSubtitles.Clear();
        if (subtitles is null)
        {
            return;
        }

        foreach ((string key, string text) in subtitles)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            _voiceSubtitles[key.Trim()] = text.Trim();
        }
    }

    public string? ResolveSubtitle(VoiceCueKind cue, string? clipPath)
    {
        if (_voiceSubtitles.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(clipPath))
        {
            string stem = Path.GetFileNameWithoutExtension(clipPath);
            if (!string.IsNullOrWhiteSpace(stem) && _voiceSubtitles.TryGetValue(stem, out string? byStem))
            {
                return byStem;
            }
        }

        string cueKey = VoiceCueKeys.ToKey(cue);
        return _voiceSubtitles.TryGetValue(cueKey, out string? byCue) ? byCue : null;
    }

    public void SetCharacterVoiceClips(IReadOnlyDictionary<string, IReadOnlyList<string>>? clips)
    {
        _voiceClips.Clear();
        _roundRobinIndex.Clear();

        if (clips is null)
        {
            return;
        }

        foreach ((string cueKey, IReadOnlyList<string> files) in clips)
        {
            if (string.IsNullOrWhiteSpace(cueKey) || files is null || files.Count == 0)
            {
                continue;
            }

            _voiceClips[cueKey.Trim()] = files;
        }
    }

    public bool HasClipsForCue(VoiceCueKind cue)
    {
        string key = VoiceCueKeys.ToKey(cue);
        return _voiceClips.TryGetValue(key, out IReadOnlyList<string>? clipList) && clipList.Count > 0;
    }

    public void PlayUiClickSfx()
    {
        SettingsSnapshot snapshot = _settings;
        if (_disposed || !snapshot.Audio.SoundEnabled || !snapshot.Audio.SfxEnabled)
        {
            return;
        }

        if (_sfxFiles.TryGetValue("sfx_click.wav", out string? sfxPath) && File.Exists(sfxPath))
        {
            double vol = ComputeSfxVolume(snapshot.Audio, 0.9);
            PlayOnPlayer(isVoice: false, sfxPath, vol, isHighPriority: false);
        }
    }

    public void PlayCue(VoiceCueKind cue) => PlayCueWithSubtitle(cue, out _);

    public bool PlayCueWithSubtitle(VoiceCueKind cue, out string? subtitle)
    {
        subtitle = null;
        SettingsSnapshot snapshot = _settings;
        if (_disposed || !snapshot.Audio.SoundEnabled)
        {
            return false;
        }

        if (snapshot.Ai.MuteNotifications && IsMutedByNotificationSetting(cue))
        {
            return false;
        }

        DateTimeOffset now = _utcNowProvider();
        if (IsLowPriorityCue(cue) && IsVoiceActive(requireHighPriority: true, now))
        {
            return false;
        }

        if (cue == VoiceCueKind.Click)
        {
            lock (_playbackLock)
            {
                if (_lastClickCueAtUtc != DateTimeOffset.MinValue && (now - _lastClickCueAtUtc) < ClickCooldown)
                {
                    return false;
                }

                _lastClickCueAtUtc = now;
            }
        }

        bool playedVoiceClip = false;
        if (snapshot.Audio.VoiceClipsEnabled && TryTakeNextVoiceClipPath(cue, out string? clipPath))
        {
            playedVoiceClip = PlayOnPlayer(
                isVoice: true,
                clipPath,
                snapshot.Audio.Volume,
                isHighPriority: IsHighPriorityCue(cue));
            if (playedVoiceClip)
            {
                subtitle = ResolveSubtitle(cue, clipPath);
            }
        }

        if (cue is VoiceCueKind.IdleHum or VoiceCueKind.IdleChat)
        {
            return playedVoiceClip;
        }

        // Play chime SFX only when no voice clip is playing so chimes do not overlap speech.
        if (snapshot.Audio.SfxEnabled && !playedVoiceClip && !IsVoiceActive(requireHighPriority: false, _utcNowProvider()))
        {
            string sfxName = ProceduralSfxGenerator.GetSfxFileName(cue);
            if (_sfxFiles.TryGetValue(sfxName, out string? sfxPath) && File.Exists(sfxPath))
            {
                double vol = ComputeSfxVolume(snapshot.Audio, 1.0);
                return PlayOnPlayer(isVoice: false, sfxPath, vol, isHighPriority: false);
            }
        }

        return playedVoiceClip;
    }

    public bool PlayVoiceCueWithCompletedCallback(VoiceCueKind cue, Action onCompleted) =>
        PlayVoiceCueWithCompletedCallback(cue, onCompleted, out _);

    public bool PlayVoiceCueWithCompletedCallback(VoiceCueKind cue, Action onCompleted, out string? subtitle)
    {
        subtitle = null;
        ArgumentNullException.ThrowIfNull(onCompleted);
        SettingsSnapshot snapshot = _settings;
        if (_disposed || !snapshot.Audio.SoundEnabled || !snapshot.Audio.VoiceClipsEnabled)
        {
            return false;
        }

        if (snapshot.Ai.MuteNotifications && IsMutedByNotificationSetting(cue))
        {
            return false;
        }

        DateTimeOffset now = _utcNowProvider();
        if (IsLowPriorityCue(cue) && IsVoiceActive(requireHighPriority: true, now))
        {
            return false;
        }

        if (!TryTakeNextVoiceClipPath(cue, out string? clipPath))
        {
            return false;
        }

        double clampedVolume = ClampUnitVolume(snapshot.Audio.Volume, AudioSettings.DefaultVolume);
        bool isHighPriority = IsHighPriorityCue(cue);
        TimeSpan estimatedDuration = EstimateClipDuration(clipPath);
        bool started = false;

        RunOnDispatcher(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                MediaPlayer player = _voicePlayer ??= CreatePlayer("voice");
                DetachVoiceCallback();
                player.Stop();
                player.Close();

                long generation = MarkVoicePlaybackStarted(isHighPriority, estimatedDuration);
                AttachVoiceHandlers(player, generation, onCompleted);

                player.Volume = clampedVolume;
                player.Open(new Uri(Path.GetFullPath(clipPath), UriKind.Absolute));
                player.Play();
                started = true;
            }
            catch (Exception ex)
            {
                DetachVoiceCallback();
                ClearVoicePlaybackState();
                Trace.TraceWarning($"Audio playback with callback failed ({clipPath}): {ex.Message}");
                started = false;
            }
        });

        if (started)
        {
            subtitle = ResolveSubtitle(cue, clipPath);
        }

        return started;
    }

    private bool TryTakeNextVoiceClipPath(VoiceCueKind cue, out string clipPath)
    {
        clipPath = string.Empty;
        string key = VoiceCueKeys.ToKey(cue);
        if (!_voiceClips.TryGetValue(key, out IReadOnlyList<string>? clipList) || clipList.Count == 0)
        {
            return false;
        }

        int index = _roundRobinIndex.TryGetValue(key, out int prev) ? prev % clipList.Count : 0;
        _roundRobinIndex[key] = (index + 1) % clipList.Count;

        string candidate = clipList[index];
        if (!File.Exists(candidate))
        {
            return false;
        }

        clipPath = candidate;
        return true;
    }

    public bool PlayFile(string filePath)
    {
        SettingsSnapshot snapshot = _settings;
        if (_disposed || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        double volume = Math.Clamp(snapshot.Audio.Volume, 0.05, 1.0);
        return PlayOnPlayer(isVoice: true, filePath, volume, isHighPriority: false);
    }

    public async Task<AiResult<bool>> SpeakTextAsync(string text, CancellationToken ct = default)
    {
        SettingsSnapshot snapshot = _settings;
        if (_disposed)
        {
            return new AiResult<bool>(false, false, "Layanan audio sudah ditutup.");
        }

        if (!snapshot.Audio.SoundEnabled)
        {
            return new AiResult<bool>(false, false, "Suara sedang dibisukan. Aktifkan ikon speaker terlebih dahulu.");
        }

        if (snapshot.Audio.TtsProvider == TtsProviderKind.Disabled)
        {
            return new AiResult<bool>(false, false, "TTS dinonaktifkan di Pengaturan.");
        }

        CancellationTokenSource linked = BeginTtsRequest(ct);
        try
        {
            AiResult<string> synth = await _ttsClient.SynthesizeToCacheFileAsync(
                snapshot.Audio,
                snapshot.Ai,
                text,
                _audioCacheDirectory,
                linked.Token).ConfigureAwait(false);

            if (!synth.IsSuccess || string.IsNullOrWhiteSpace(synth.Value))
            {
                return new AiResult<bool>(false, false, synth.ErrorMessage ?? "Gagal menghasilkan suara TTS.");
            }

            SettingsSnapshot latest = _settings;
            if (_disposed || IsCancelledSafe(linked) || !latest.Audio.SoundEnabled)
            {
                return new AiResult<bool>(false, false, "Pemutaran suara dibatalkan.");
            }

            bool started = PlayOnPlayer(isVoice: true, synth.Value, latest.Audio.Volume, isHighPriority: false);
            return started
                ? new AiResult<bool>(true, true, null)
                : new AiResult<bool>(false, false, "Gagal memutar file audio hasil TTS.");
        }
        catch (OperationCanceledException)
        {
            return new AiResult<bool>(false, false, "Permintaan suara TTS dibatalkan.");
        }
        catch (ObjectDisposedException)
        {
            return new AiResult<bool>(false, false, "Permintaan suara TTS dibatalkan.");
        }
        finally
        {
            EndTtsRequest(linked);
        }
    }

    public void StopVoice()
    {
        CancelActiveTts();
        ClearVoicePlaybackState();
        RunOnDispatcher(() =>
        {
            try
            {
                DetachVoiceCallback();
                _voicePlayer?.Stop();
                _voicePlayer?.Close();
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Failed to stop voice player: {ex.Message}");
            }
        });
    }

    public void StopAmbient()
    {
        _activeAmbientMode = AudioSettings.DefaultAmbientMode;
        RunOnDispatcher(() =>
        {
            try
            {
                DetachAmbientLoopHandler();
                _ambientPlayer?.Stop();
                _ambientPlayer?.Close();
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Failed to stop ambient player: {ex.Message}");
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activeAmbientMode = AudioSettings.DefaultAmbientMode;
        CancelActiveTts();
        ClearVoicePlaybackState();
        RunOnDispatcher(() =>
        {
            DetachVoiceCallback();
            DetachAmbientLoopHandler();
            DisposePlayer(ref _voicePlayer);
            DisposePlayer(ref _sfxPlayer);
            DisposePlayer(ref _ambientPlayer);
        });
    }

    private void ApplyAmbientState(AudioSettings audio)
    {
        if (_disposed || !audio.SoundEnabled)
        {
            StopAmbient();
            return;
        }

        string mode = AudioSettings.NormalizeAmbientMode(audio.AmbientMode);
        if (string.Equals(mode, AudioSettings.DefaultAmbientMode, StringComparison.Ordinal))
        {
            StopAmbient();
            return;
        }

        double ambientVolume = ClampUnitVolume(audio.AmbientVolume, AudioSettings.DefaultAmbientVolume)
            * ClampUnitVolume(audio.Volume, AudioSettings.DefaultVolume);
        if (ambientVolume <= 0.001)
        {
            StopAmbient();
            return;
        }

        string? ambientPath;
        try
        {
            ambientPath = ProceduralSfxGenerator.EnsureAmbientFile(mode, _sfxDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Failed to prepare ambient file for '{mode}': {ex.Message}");
            return;
        }

        if (string.IsNullOrWhiteSpace(ambientPath) || !File.Exists(ambientPath))
        {
            StopAmbient();
            return;
        }

        string previousMode = _activeAmbientMode;
        _activeAmbientMode = mode;

        RunOnDispatcher(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                MediaPlayer player = _ambientPlayer ??= CreatePlayer("ambient");
                if (string.Equals(previousMode, mode, StringComparison.Ordinal) && player.Source is not null)
                {
                    player.Volume = ambientVolume;
                    return;
                }

                DetachAmbientLoopHandler();
                player.Stop();
                player.Close();

                EventHandler loopHandler = (_, _) =>
                {
                    if (_disposed || _ambientPlayer is null)
                    {
                        return;
                    }

                    try
                    {
                        _ambientPlayer.Position = TimeSpan.Zero;
                        _ambientPlayer.Play();
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceWarning($"Ambient loop restart failed: {ex.Message}");
                    }
                };
                _ambientEndedHandler = loopHandler;
                player.MediaEnded += loopHandler;

                player.Volume = ambientVolume;
                player.Open(new Uri(Path.GetFullPath(ambientPath), UriKind.Absolute));
                player.Play();
            }
            catch (Exception ex)
            {
                DetachAmbientLoopHandler();
                _activeAmbientMode = AudioSettings.DefaultAmbientMode;
                Trace.TraceWarning($"Ambient playback failed ({ambientPath}): {ex.Message}");
            }
        });
    }

    private void DetachAmbientLoopHandler()
    {
        if (_ambientPlayer is not null && _ambientEndedHandler is not null)
        {
            _ambientPlayer.MediaEnded -= _ambientEndedHandler;
        }

        _ambientEndedHandler = null;
    }

    private static double ClampUnitVolume(double raw, double fallback) =>
        Math.Clamp(double.IsFinite(raw) ? raw : fallback, 0.0, 1.0);

    private static double ComputeSfxVolume(AudioSettings audio, double factor) =>
        ClampUnitVolume(audio.Volume, AudioSettings.DefaultVolume)
        * ClampUnitVolume(audio.SfxVolume, AudioSettings.DefaultSfxVolume)
        * factor;

    private bool PlayOnPlayer(bool isVoice, string filePath, double volume, bool isHighPriority)
    {
        if (_disposed || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        double clampedVolume = Math.Clamp(double.IsFinite(volume) ? volume : AudioSettings.DefaultVolume, 0.0, 1.0);
        TimeSpan estimatedDuration = isVoice ? EstimateClipDuration(filePath) : TimeSpan.Zero;
        bool ok = false;

        RunOnDispatcher(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                MediaPlayer player = isVoice
                    ? (_voicePlayer ??= CreatePlayer("voice"))
                    : (_sfxPlayer ??= CreatePlayer("sfx"));

                if (isVoice)
                {
                    DetachVoiceCallback();
                }

                player.Stop();
                player.Close();

                if (isVoice)
                {
                    long generation = MarkVoicePlaybackStarted(isHighPriority, estimatedDuration);
                    AttachVoiceHandlers(player, generation, onCompleted: null);
                }

                player.Volume = clampedVolume;
                player.Open(new Uri(Path.GetFullPath(filePath), UriKind.Absolute));
                player.Play();
                ok = true;
            }
            catch (Exception ex)
            {
                if (isVoice)
                {
                    DetachVoiceCallback();
                    ClearVoicePlaybackState();
                }

                Trace.TraceWarning($"Audio playback failed ({filePath}): {ex.Message}");
                ok = false;
            }
        });

        return ok;
    }

    private void AttachVoiceHandlers(MediaPlayer player, long generation, Action? onCompleted)
    {
        int fired = 0;
        int detached = 0;
        EventHandler? onEnded = null;
        EventHandler<ExceptionEventArgs>? onFailed = null;
        Action detachAction = null!;

        detachAction = () =>
        {
            if (Interlocked.Exchange(ref detached, 1) != 0)
            {
                return;
            }

            if (onEnded is not null)
            {
                player.MediaEnded -= onEnded;
            }

            if (onFailed is not null)
            {
                player.MediaFailed -= onFailed;
            }

            if (ReferenceEquals(_detachVoiceCallback, detachAction))
            {
                _detachVoiceCallback = null;
            }
        };

        void CompleteOnce()
        {
            if (Interlocked.Exchange(ref fired, 1) != 0)
            {
                return;
            }

            detachAction();
            MarkVoicePlaybackEnded(generation);
            onCompleted?.Invoke();
        }

        onEnded = (_, _) => CompleteOnce();
        onFailed = (_, _) => CompleteOnce();

        _detachVoiceCallback = detachAction;
        player.MediaEnded += onEnded;
        player.MediaFailed += onFailed;
    }

    private void DetachVoiceCallback()
    {
        Action? detach = _detachVoiceCallback;
        _detachVoiceCallback = null;
        detach?.Invoke();
    }

    private long MarkVoicePlaybackStarted(bool isHighPriority, TimeSpan estimatedDuration)
    {
        DateTimeOffset now = _utcNowProvider();
        lock (_playbackLock)
        {
            _voicePlaybackGeneration++;
            _isVoiceClipPlaying = true;
            _isHighPriorityVoicePlaying = isHighPriority;
            _voicePlaybackExpiresAtUtc = now + estimatedDuration;
            return _voicePlaybackGeneration;
        }
    }

    private void MarkVoicePlaybackEnded(long generation)
    {
        lock (_playbackLock)
        {
            if (generation == _voicePlaybackGeneration)
            {
                _isVoiceClipPlaying = false;
                _isHighPriorityVoicePlaying = false;
                _voicePlaybackExpiresAtUtc = DateTimeOffset.MinValue;
            }
        }
    }

    private void ClearVoicePlaybackState()
    {
        lock (_playbackLock)
        {
            _voicePlaybackGeneration++;
            _isVoiceClipPlaying = false;
            _isHighPriorityVoicePlaying = false;
            _voicePlaybackExpiresAtUtc = DateTimeOffset.MinValue;
        }
    }

    private bool IsVoiceActive(bool requireHighPriority, DateTimeOffset now)
    {
        lock (_playbackLock)
        {
            if (!_isVoiceClipPlaying)
            {
                return false;
            }

            if (now >= _voicePlaybackExpiresAtUtc)
            {
                _isVoiceClipPlaying = false;
                _isHighPriorityVoicePlaying = false;
                _voicePlaybackExpiresAtUtc = DateTimeOffset.MinValue;
                return false;
            }

            return !requireHighPriority || _isHighPriorityVoicePlaying;
        }
    }

    private static TimeSpan EstimateClipDuration(string filePath)
    {
        try
        {
            if (string.Equals(Path.GetExtension(filePath), ".wav", StringComparison.OrdinalIgnoreCase))
            {
                Span<byte> header = stackalloc byte[44];
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (fs.Read(header) == 44 &&
                    header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F' &&
                    header[8] == 'W' && header[9] == 'A' && header[10] == 'V' && header[11] == 'E')
                {
                    int byteRate = BinaryPrimitives.ReadInt32LittleEndian(header[28..32]);
                    if (byteRate > 0)
                    {
                        long dataBytes = Math.Max(0, fs.Length - 44);
                        double seconds = (dataBytes / (double)byteRate) + 0.25;
                        var duration = TimeSpan.FromSeconds(seconds);
                        if (duration < MinVoiceActiveWindow)
                        {
                            return MinVoiceActiveWindow;
                        }

                        if (duration > MaxVoiceActiveWindow)
                        {
                            return MaxVoiceActiveWindow;
                        }

                        return duration;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }

        return DefaultVoiceActiveWindow;
    }

    private MediaPlayer CreatePlayer(string label)
    {
        var player = new MediaPlayer();
        player.MediaFailed += (_, args) =>
        {
            Trace.TraceWarning($"MediaPlayer ({label}) failed: {args.ErrorException?.Message}");
        };
        return player;
    }

    private static void DisposePlayer(ref MediaPlayer? player)
    {
        if (player is null)
        {
            return;
        }

        try
        {
            player.Stop();
            player.Close();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Failed to close MediaPlayer: {ex.Message}");
        }

        player = null;
    }

    private void RunOnDispatcher(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            _dispatcher.Invoke(action);
        }
    }

    private CancellationTokenSource BeginTtsRequest(CancellationToken externalCt)
    {
        CancelActiveTts();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        CancellationTokenSource? previous = Interlocked.Exchange(ref _activeTtsCts, cts);
        if (previous is not null)
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (_disposed)
        {
            CancelActiveTts();
        }

        return cts;
    }

    private void EndTtsRequest(CancellationTokenSource cts)
    {
        Interlocked.CompareExchange(ref _activeTtsCts, null, cts);
        SafeDispose(cts);
    }

    private void CancelActiveTts()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _activeTtsCts, null);
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static bool IsCancelledSafe(CancellationTokenSource cts)
    {
        try
        {
            return cts.IsCancellationRequested;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    private static void SafeDispose(CancellationTokenSource cts)
    {
        try
        {
            cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
