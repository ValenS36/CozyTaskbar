using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Threading;
using CozyHouse.App.Audio;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Domain;
using Xunit;

namespace CozyHouse.App.Tests.Audio;

public sealed class HouseAudioServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _sfxDir;
    private readonly string _cacheDir;
    private readonly string _shortWavPath;
    private readonly string _longWavPath;
    private readonly StaDispatcherHost _dispatcherHost;

    public HouseAudioServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"CozyHouse_AudioTests_{Guid.NewGuid():N}");
        _sfxDir = Path.Combine(_tempRoot, "sfx");
        _cacheDir = Path.Combine(_tempRoot, "cache");
        Directory.CreateDirectory(_sfxDir);
        Directory.CreateDirectory(_cacheDir);

        _shortWavPath = Path.Combine(_tempRoot, "short.wav");
        _longWavPath = Path.Combine(_tempRoot, "long.wav");
        File.WriteAllBytes(_shortWavPath, ProceduralSfxGenerator.BuildWavBytes(new float[ProceduralSfxGenerator.SampleRate / 2]));
        File.WriteAllBytes(_longWavPath, ProceduralSfxGenerator.BuildWavBytes(new float[ProceduralSfxGenerator.SampleRate * 2]));

        _dispatcherHost = new StaDispatcherHost();
    }

    public void Dispose()
    {
        _dispatcherHost.Dispose();
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public void CueClassification_MatchesPriorityAndMuteContracts()
    {
        VoiceCueKind[] highPriority =
        [
            VoiceCueKind.PomodoroDone,
            VoiceCueKind.BreakDone,
            VoiceCueKind.TaskReward,
            VoiceCueKind.AppGoodbye,
            VoiceCueKind.AppStartup,
            VoiceCueKind.ShopBuy,
            VoiceCueKind.DecorPlaced,
            VoiceCueKind.PomodoroStart
        ];

        VoiceCueKind[] lowPriority =
        [
            VoiceCueKind.Click,
            VoiceCueKind.Headpat,
            VoiceCueKind.IdleHum,
            VoiceCueKind.IdleChat,
            VoiceCueKind.GreetMorning,
            VoiceCueKind.GreetAfternoon,
            VoiceCueKind.GreetEvening,
            VoiceCueKind.GreetNight
        ];

        VoiceCueKind[] mutedByNotifications =
        [
            VoiceCueKind.PomodoroDone,
            VoiceCueKind.BreakDone,
            VoiceCueKind.TaskReward,
            VoiceCueKind.ShopBuy,
            VoiceCueKind.PomodoroStart,
            VoiceCueKind.IdleHum,
            VoiceCueKind.IdleChat
        ];

        foreach (VoiceCueKind cue in highPriority)
        {
            Assert.True(HouseAudioService.IsHighPriorityCue(cue));
            Assert.False(HouseAudioService.IsLowPriorityCue(cue));
        }

        foreach (VoiceCueKind cue in lowPriority)
        {
            Assert.True(HouseAudioService.IsLowPriorityCue(cue));
            Assert.False(HouseAudioService.IsHighPriorityCue(cue));
        }

        foreach (VoiceCueKind cue in mutedByNotifications)
        {
            Assert.True(HouseAudioService.IsMutedByNotificationSetting(cue));
        }

        Assert.False(HouseAudioService.IsMutedByNotificationSetting(VoiceCueKind.AppStartup));
        Assert.False(HouseAudioService.IsMutedByNotificationSetting(VoiceCueKind.AppGoodbye));
        Assert.False(HouseAudioService.IsMutedByNotificationSetting(VoiceCueKind.DecorPlaced));
        Assert.False(HouseAudioService.IsMutedByNotificationSetting(VoiceCueKind.Click));
        Assert.False(HouseAudioService.IsMutedByNotificationSetting(VoiceCueKind.Headpat));
    }

    [Fact]
    public void MuteNotifications_SuppressesConfiguredCuesAndAllowsNonMutedCues()
    {
        DateTimeOffset now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        using var service = CreateService(
            AudioSettings.CreateDefault(),
            AiSettings.CreateDefault() with { MuteNotifications = true },
            () => now);

        VoiceCueKind[] mutedCues =
        [
            VoiceCueKind.PomodoroDone,
            VoiceCueKind.BreakDone,
            VoiceCueKind.TaskReward,
            VoiceCueKind.ShopBuy,
            VoiceCueKind.PomodoroStart,
            VoiceCueKind.IdleHum,
            VoiceCueKind.IdleChat
        ];

        var clips = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (VoiceCueKind cue in Enum.GetValues<VoiceCueKind>())
        {
            clips[VoiceCueKeys.ToKey(cue)] = [_shortWavPath];
        }

        service.SetCharacterVoiceClips(clips);

        foreach (VoiceCueKind cue in mutedCues)
        {
            service.PlayCue(cue);
            Assert.False(service.IsVoiceClipActive);
            Assert.False(service.PlayVoiceCueWithCompletedCallback(cue, () => { }));
        }

        service.PlayCue(VoiceCueKind.AppStartup);
        Assert.True(service.IsVoiceClipActive);
        Assert.True(service.IsHighPriorityVoiceActive);
    }

    [Fact]
    public void HighPriorityCue_CannotBeChoppedByLowPriorityCues()
    {
        DateTimeOffset now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        using var service = CreateService(
            AudioSettings.CreateDefault(),
            AiSettings.CreateDefault(),
            () => now);

        var clips = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [VoiceCueKeys.ToKey(VoiceCueKind.AppStartup)] = [_longWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.Click)] = [_shortWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.Headpat)] = [_shortWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.IdleHum)] = [_shortWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.IdleChat)] = [_shortWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.GreetMorning)] = [_shortWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.GreetAfternoon)] = [_shortWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.GreetEvening)] = [_shortWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.GreetNight)] = [_shortWavPath]
        };
        service.SetCharacterVoiceClips(clips);

        service.PlayCue(VoiceCueKind.AppStartup);
        Assert.True(service.IsHighPriorityVoiceActive);

        // Low-priority cues must be ignored while the high-priority clip is active.
        service.PlayCue(VoiceCueKind.Click);
        service.PlayCue(VoiceCueKind.Headpat);
        service.PlayCue(VoiceCueKind.IdleHum);
        service.PlayCue(VoiceCueKind.IdleChat);
        service.PlayCue(VoiceCueKind.GreetMorning);
        Assert.True(service.IsHighPriorityVoiceActive);
        Assert.False(service.PlayVoiceCueWithCompletedCallback(VoiceCueKind.Headpat, () => { }));

        // Once the active window expires, low-priority cues are allowed again.
        now = now.AddSeconds(3);
        Assert.False(service.IsHighPriorityVoiceActive);
        service.PlayCue(VoiceCueKind.Headpat);
        Assert.True(service.IsVoiceClipActive);
        Assert.False(service.IsHighPriorityVoiceActive);
    }

    [Fact]
    public void ClickCue_EnforcesCooldownWindow()
    {
        DateTimeOffset now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        using var service = CreateService(
            AudioSettings.CreateDefault(),
            AiSettings.CreateDefault(),
            () => now);

        service.SetCharacterVoiceClips(new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [VoiceCueKeys.ToKey(VoiceCueKind.Click)] = [_shortWavPath]
        });

        service.PlayCue(VoiceCueKind.Click);
        Assert.True(service.IsVoiceClipActive);

        service.StopVoice();
        Assert.False(service.IsVoiceClipActive);

        now = now.AddMilliseconds(1100);
        service.PlayCue(VoiceCueKind.Click);
        Assert.False(service.IsVoiceClipActive);

        now = now.AddMilliseconds(150);
        service.PlayCue(VoiceCueKind.Click);
        Assert.True(service.IsVoiceClipActive);
    }

    [Fact]
    public async Task SpeakTextAsync_StopVoiceDuringInFlightRequest_DoesNotThrowObjectDisposed()
    {
        var handlerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new BlockingCancelHandler(handlerEntered);
        using var httpClient = new HttpClient(handler);
        var secretStore = new FakeSecretStore("test-key");
        var ttsClient = new TtsClientService(httpClient, secretStore);

        using var service = new HouseAudioService(
            _dispatcherHost.Dispatcher,
            ttsClient,
            AudioSettings.CreateDefault() with { TtsProvider = TtsProviderKind.Gemini },
            AiSettings.CreateDefault(),
            _sfxDir,
            _cacheDir);

        Task<AiResult<bool>> speakTask = service.SpeakTextAsync("Halo dunia!");
        await handlerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        service.StopVoice();

        AiResult<bool> result = await speakTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task SpeakTextAsync_DisposeDuringInFlightRequest_DoesNotThrowObjectDisposed()
    {
        var handlerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new BlockingCancelHandler(handlerEntered);
        using var httpClient = new HttpClient(handler);
        var secretStore = new FakeSecretStore("test-key");
        var ttsClient = new TtsClientService(httpClient, secretStore);

        var service = new HouseAudioService(
            _dispatcherHost.Dispatcher,
            ttsClient,
            AudioSettings.CreateDefault() with { TtsProvider = TtsProviderKind.Gemini },
            AiSettings.CreateDefault(),
            _sfxDir,
            _cacheDir);

        Task<AiResult<bool>> speakTask = service.SpeakTextAsync("Halo dunia!");
        await handlerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        service.Dispose();
        service.Dispose(); // Idempotent dispose.

        AiResult<bool> result = await speakTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task SpeakTextAsync_OverlappingCalls_CancelPreviousCleanly()
    {
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int callCount = 0;

        var handler = new DelegateAsyncHandler(async (req, ct) =>
        {
            int n = Interlocked.Increment(ref callCount);
            if (n == 1)
            {
                firstEntered.TrySetResult();
            }
            else
            {
                secondEntered.TrySetResult();
            }

            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var httpClient = new HttpClient(handler);
        var ttsClient = new TtsClientService(httpClient, new FakeSecretStore("test-key"));
        using var service = new HouseAudioService(
            _dispatcherHost.Dispatcher,
            ttsClient,
            AudioSettings.CreateDefault() with { TtsProvider = TtsProviderKind.Gemini },
            AiSettings.CreateDefault(),
            _sfxDir,
            _cacheDir);

        Task<AiResult<bool>> firstTask = service.SpeakTextAsync("First");
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Task<AiResult<bool>> secondTask = service.SpeakTextAsync("Second");
        await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        AiResult<bool> firstResult = await firstTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(firstResult.IsSuccess);

        service.StopVoice();
        AiResult<bool> secondResult = await secondTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(secondResult.IsSuccess);
    }

    [Fact]
    public async Task UpdateSettings_AndDispose_StopPlaybackAndPreventPostDisposeCalls()
    {
        DateTimeOffset now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        using var service = CreateService(
            AudioSettings.CreateDefault(),
            AiSettings.CreateDefault(),
            () => now);

        service.SetCharacterVoiceClips(new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [VoiceCueKeys.ToKey(VoiceCueKind.AppStartup)] = [_longWavPath],
            [VoiceCueKeys.ToKey(VoiceCueKind.AppGoodbye)] = [_shortWavPath]
        });

        Assert.True(service.PlayVoiceCueWithCompletedCallback(VoiceCueKind.AppGoodbye, () => { }));
        Assert.True(service.IsHighPriorityVoiceActive);

        // Restarting callback playback detaches prior handlers cleanly.
        Assert.True(service.PlayVoiceCueWithCompletedCallback(VoiceCueKind.AppGoodbye, () => { }));
        Assert.True(service.IsHighPriorityVoiceActive);

        AudioSettings mutedAudio = AudioSettings.CreateDefault() with { SoundEnabled = false };
        AiSettings mutedAi = AiSettings.CreateDefault() with { MuteNotifications = true };
        service.UpdateSettings(mutedAudio, mutedAi);

        Assert.False(service.CurrentSettings.SoundEnabled);
        Assert.False(service.IsVoiceClipActive);
        Assert.False(service.IsHighPriorityVoiceActive);

        service.Dispose();
        service.Dispose();

        service.PlayCue(VoiceCueKind.AppStartup);
        Assert.False(service.IsVoiceClipActive);
        Assert.False(service.PlayFile(_shortWavPath));
        Assert.False(service.PlayVoiceCueWithCompletedCallback(VoiceCueKind.AppGoodbye, () => { }));
        AiResult<bool> ttsAfterDispose = await service.SpeakTextAsync("Test");
        Assert.False(ttsAfterDispose.IsSuccess);
    }

    private HouseAudioService CreateService(
        AudioSettings audioSettings,
        AiSettings aiSettings,
        Func<DateTimeOffset> utcNowProvider)
    {
        var httpClient = new HttpClient(new DelegateAsyncHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
        var ttsClient = new TtsClientService(httpClient, new FakeSecretStore("test-key"));
        return new HouseAudioService(
            _dispatcherHost.Dispatcher,
            ttsClient,
            audioSettings,
            aiSettings,
            _sfxDir,
            _cacheDir,
            utcNowProvider);
    }

    [Fact]
    public void PlayCueWithSubtitle_PrefersClipStemOverCueKey()
    {
        DateTimeOffset now = new(2026, 12, 31, 9, 0, 0, TimeSpan.Zero);
        using var service = CreateService(
            AudioSettings.CreateDefault(),
            AiSettings.CreateDefault(),
            () => now);

        string stemWavPath = Path.Combine(_tempRoot, "greet_morning_1.wav");
        File.WriteAllBytes(stemWavPath, ProceduralSfxGenerator.BuildWavBytes(new float[ProceduralSfxGenerator.SampleRate / 2]));

        service.SetCharacterVoiceClips(new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["greet_morning"] = [stemWavPath],
            ["click"] = [_shortWavPath]
        });
        service.SetCharacterVoiceSubtitles(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["greet_morning_1"] = "Selamat pagi dari klip pertama!",
            ["greet_morning"] = "Fallback sapaan pagi.",
            ["click"] = "Ada yang bisa kubantu?"
        });

        bool playedMorning = service.PlayCueWithSubtitle(VoiceCueKind.GreetMorning, out string? morningSub);
        Assert.True(playedMorning);
        Assert.Equal("Selamat pagi dari klip pertama!", morningSub);

        bool playedClick = service.PlayCueWithSubtitle(VoiceCueKind.Click, out string? clickSub);
        Assert.True(playedClick);
        Assert.Equal("Ada yang bisa kubantu?", clickSub);
    }

    [Fact]
    public void AmbientMode_TracksModeAndSilencesWhenSoundDisabledOrOff()
    {
        DateTimeOffset now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        using var service = CreateService(
            AudioSettings.CreateDefault() with { AmbientMode = "rain", AmbientVolume = 0.4 },
            AiSettings.CreateDefault(),
            () => now);

        Assert.Equal("rain", service.ActiveAmbientMode);
        Assert.True(File.Exists(Path.Combine(_sfxDir, ProceduralSfxGenerator.AmbientRainFileName)));

        service.UpdateSettings(
            AudioSettings.CreateDefault() with { AmbientMode = "fireplace", AmbientVolume = 0.5 },
            AiSettings.CreateDefault());
        Assert.Equal("fireplace", service.ActiveAmbientMode);
        Assert.True(File.Exists(Path.Combine(_sfxDir, ProceduralSfxGenerator.AmbientFireplaceFileName)));

        service.UpdateSettings(
            AudioSettings.CreateDefault() with { SoundEnabled = false, AmbientMode = "fireplace" },
            AiSettings.CreateDefault());
        Assert.Equal("off", service.ActiveAmbientMode);

        service.UpdateSettings(
            AudioSettings.CreateDefault() with { SoundEnabled = true, AmbientMode = "off" },
            AiSettings.CreateDefault());
        Assert.Equal("off", service.ActiveAmbientMode);
    }

    private sealed class FakeSecretStore(string? secret) : ISecretStore
    {
        private string? _secret = secret;

        public bool HasSecret => !string.IsNullOrWhiteSpace(_secret);

        public string? Load() => _secret;

        public void Save(string value) => _secret = value;

        public void Delete() => _secret = null;
    }

    private sealed class BlockingCancelHandler(TaskCompletionSource entered) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class DelegateAsyncHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class StaDispatcherHost : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new(false);
        private Dispatcher? _dispatcher;

        public StaDispatcherHost()
        {
            _thread = new Thread(() =>
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                _ready.Set();
                Dispatcher.Run();
            })
            {
                IsBackground = true
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.Wait(TimeSpan.FromSeconds(5));
        }

        public Dispatcher Dispatcher => _dispatcher ?? throw new InvalidOperationException("Dispatcher not initialized.");

        public void Dispose()
        {
            if (_dispatcher is not null && !_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
            {
                _dispatcher.InvokeShutdown();
            }

            _thread.Join(TimeSpan.FromSeconds(5));
            _ready.Dispose();
        }
    }
}
