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
    private readonly Dispatcher _dispatcher;
    private readonly TtsClientService _ttsClient;
    private readonly string _audioCacheDirectory;
    private readonly Dictionary<string, string> _sfxFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> _voiceClips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _roundRobinIndex = new(StringComparer.OrdinalIgnoreCase);

    private MediaPlayer? _voicePlayer;
    private MediaPlayer? _sfxPlayer;
    private CancellationTokenSource? _activeTtsCts;
    private AudioSettings _audioSettings;
    private AiSettings _aiSettings;
    private bool _disposed;

    public HouseAudioService(
        Dispatcher dispatcher,
        TtsClientService ttsClient,
        AudioSettings initialAudioSettings,
        AiSettings initialAiSettings,
        string? sfxDirectory = null,
        string? audioCacheDirectory = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _ttsClient = ttsClient ?? throw new ArgumentNullException(nameof(ttsClient));
        _audioSettings = initialAudioSettings ?? AudioSettings.CreateDefault();
        _aiSettings = initialAiSettings ?? AiSettings.CreateDefault();
        _audioCacheDirectory = string.IsNullOrWhiteSpace(audioCacheDirectory)
            ? TtsClientService.GetDefaultAudioCacheDirectory()
            : Path.GetFullPath(audioCacheDirectory);

        try
        {
            IReadOnlyDictionary<string, string> generated = ProceduralSfxGenerator.EnsureDefaultSfxFiles(sfxDirectory);
            foreach ((string name, string path) in generated)
            {
                _sfxFiles[name] = path;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Failed to initialize procedural SFX files: {ex.Message}");
        }
    }

    public AudioSettings CurrentSettings => _audioSettings;

    public void UpdateSettings(AudioSettings audioSettings, AiSettings aiSettings)
    {
        _audioSettings = audioSettings ?? AudioSettings.CreateDefault();
        _aiSettings = aiSettings ?? AiSettings.CreateDefault();

        if (!_audioSettings.SoundEnabled)
        {
            StopVoice();
        }
        else
        {
            RunOnDispatcher(() =>
            {
                double clamped = Math.Clamp(_audioSettings.Volume, 0.0, 1.0);
                if (_voicePlayer is not null)
                {
                    _voicePlayer.Volume = clamped;
                }

                if (_sfxPlayer is not null)
                {
                    _sfxPlayer.Volume = clamped * 0.55;
                }
            });
        }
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
        if (_disposed || !_audioSettings.SoundEnabled || !_audioSettings.SfxEnabled)
        {
            return;
        }

        if (_sfxFiles.TryGetValue("sfx_click.wav", out string? sfxPath) && File.Exists(sfxPath))
        {
            PlayOnPlayer(isVoice: false, sfxPath, _audioSettings.Volume * 0.55);
        }
    }

    public void PlayCue(VoiceCueKind cue)
    {
        if (_disposed || !_audioSettings.SoundEnabled)
        {
            return;
        }

        if (cue is VoiceCueKind.PomodoroDone or VoiceCueKind.BreakDone or VoiceCueKind.IdleHum or VoiceCueKind.IdleChat
            && _aiSettings.MuteNotifications)
        {
            return;
        }

        bool playedVoiceClip = false;
        if (_audioSettings.VoiceClipsEnabled && TryTakeNextVoiceClipPath(cue, out string? clipPath))
        {
            playedVoiceClip = PlayOnPlayer(isVoice: true, clipPath, _audioSettings.Volume);
        }

        if (cue is VoiceCueKind.IdleHum or VoiceCueKind.IdleChat)
        {
            return;
        }

        if (_audioSettings.SfxEnabled && !(playedVoiceClip && cue is VoiceCueKind.Click or VoiceCueKind.AppStartup or VoiceCueKind.AppGoodbye))
        {
            string sfxName = ProceduralSfxGenerator.GetSfxFileName(cue);
            if (_sfxFiles.TryGetValue(sfxName, out string? sfxPath) && File.Exists(sfxPath))
            {
                double sfxVolume = playedVoiceClip
                    ? _audioSettings.Volume * 0.35
                    : _audioSettings.Volume * 0.60;
                PlayOnPlayer(isVoice: false, sfxPath, sfxVolume);
            }
        }
    }

    public bool PlayVoiceCueWithCompletedCallback(VoiceCueKind cue, Action onCompleted)
    {
        ArgumentNullException.ThrowIfNull(onCompleted);
        if (_disposed || !_audioSettings.SoundEnabled || !_audioSettings.VoiceClipsEnabled)
        {
            return false;
        }

        if (!TryTakeNextVoiceClipPath(cue, out string? clipPath))
        {
            return false;
        }

        double clampedVolume = Math.Clamp(double.IsFinite(_audioSettings.Volume) ? _audioSettings.Volume : AudioSettings.DefaultVolume, 0.0, 1.0);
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
                player.Stop();
                player.Close();

                int fired = 0;
                EventHandler? onEnded = null;
                EventHandler<ExceptionEventArgs>? onFailed = null;

                void CompleteOnce()
                {
                    if (Interlocked.Exchange(ref fired, 1) != 0)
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

                    onCompleted();
                }

                onEnded = (_, _) => CompleteOnce();
                onFailed = (_, _) => CompleteOnce();
                player.MediaEnded += onEnded;
                player.MediaFailed += onFailed;

                player.Volume = clampedVolume;
                player.Open(new Uri(Path.GetFullPath(clipPath), UriKind.Absolute));
                player.Play();
                started = true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Audio playback with callback failed ({clipPath}): {ex.Message}");
                started = false;
            }
        });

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
        if (_disposed || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        double volume = Math.Clamp(_audioSettings.Volume, 0.05, 1.0);
        return PlayOnPlayer(isVoice: true, filePath, volume);
    }

    public async Task<AiResult<bool>> SpeakTextAsync(string text, CancellationToken ct = default)
    {
        if (_disposed)
        {
            return new AiResult<bool>(false, false, "Layanan audio sudah ditutup.");
        }

        if (!_audioSettings.SoundEnabled)
        {
            return new AiResult<bool>(false, false, "Suara sedang dibisukan. Aktifkan ikon speaker terlebih dahulu.");
        }

        if (_audioSettings.TtsProvider == TtsProviderKind.Disabled)
        {
            return new AiResult<bool>(false, false, "TTS dinonaktifkan di Pengaturan.");
        }

        CancellationTokenSource linked = BeginTtsRequest(ct);
        try
        {
            AiResult<string> synth = await _ttsClient.SynthesizeToCacheFileAsync(
                _audioSettings,
                _aiSettings,
                text,
                _audioCacheDirectory,
                linked.Token).ConfigureAwait(false);

            if (!synth.IsSuccess || string.IsNullOrWhiteSpace(synth.Value))
            {
                return new AiResult<bool>(false, false, synth.ErrorMessage ?? "Gagal menghasilkan suara TTS.");
            }

            if (_disposed || linked.IsCancellationRequested || !_audioSettings.SoundEnabled)
            {
                return new AiResult<bool>(false, false, "Pemutaran suara dibatalkan.");
            }

            bool started = PlayOnPlayer(isVoice: true, synth.Value, _audioSettings.Volume);
            return started
                ? new AiResult<bool>(true, true, null)
                : new AiResult<bool>(false, false, "Gagal memutar file audio hasil TTS.");
        }
        catch (OperationCanceledException)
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
        CancelAndDisposeActiveTts();
        RunOnDispatcher(() =>
        {
            try
            {
                _voicePlayer?.Stop();
                _voicePlayer?.Close();
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Failed to stop voice player: {ex.Message}");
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
        CancelAndDisposeActiveTts();
        RunOnDispatcher(() =>
        {
            DisposePlayer(ref _voicePlayer);
            DisposePlayer(ref _sfxPlayer);
        });
    }

    private bool PlayOnPlayer(bool isVoice, string filePath, double volume)
    {
        if (_disposed || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        double clampedVolume = Math.Clamp(double.IsFinite(volume) ? volume : AudioSettings.DefaultVolume, 0.0, 1.0);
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

                player.Stop();
                player.Close();
                player.Volume = clampedVolume;
                player.Open(new Uri(Path.GetFullPath(filePath), UriKind.Absolute));
                player.Play();
                ok = true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Audio playback failed ({filePath}): {ex.Message}");
                ok = false;
            }
        });

        return ok;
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
        CancelAndDisposeActiveTts();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        Interlocked.Exchange(ref _activeTtsCts, cts);
        return cts;
    }

    private void EndTtsRequest(CancellationTokenSource cts)
    {
        CancellationTokenSource? winner = Interlocked.CompareExchange(ref _activeTtsCts, null, cts);
        if (ReferenceEquals(winner, cts))
        {
            SafeDispose(cts);
        }
    }

    private void CancelAndDisposeActiveTts()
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

        SafeDispose(cts);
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
