using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Characters;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using Xunit;

namespace CozyHouse.Core.Tests.Audio;

public sealed class AudioAndTtsTests : IDisposable
{
    private readonly string _tempRoot;

    public AudioAndTtsTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"CozyHouse_AudioTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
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
    public void AudioSettingsRepository_RoundTripsAndClampsValues()
    {
        string dbPath = Path.Combine(_tempRoot, "audio_settings.db");
        var db = new HouseDatabase(dbPath);
        db.Initialize();
        var repo = new AudioSettingsRepository(db);

        AudioSettings defaults = repo.Load();
        Assert.True(defaults.SoundEnabled);
        Assert.Equal(AudioSettings.DefaultGeminiTtsModel, defaults.TtsModel);
        Assert.Equal("ja-JP", defaults.TtsLanguageCode);
        Assert.Equal("off", defaults.AmbientMode);
        Assert.Equal(0.35, defaults.AmbientVolume);
        Assert.Equal(0.60, defaults.SfxVolume);
        Assert.True(defaults.AutonomousActivityVoiceEnabled);

        var custom = new AudioSettings(
            SoundEnabled: false,
            Volume: 1.75,
            SfxEnabled: false,
            VoiceClipsEnabled: true,
            AutoSpeakChat: true,
            TtsProvider: TtsProviderKind.CustomHttp,
            TtsModel: "my-local-tts",
            TtsVoice: "voice_abc123",
            TtsLanguageCode: "ja-JP",
            TtsStyle: "gentle whisper",
            CustomTtsEndpointUrl: "http://127.0.0.1:50021/synthesize",
            MaxTtsChars: 999,
            AmbientMode: "RAIN",
            AmbientVolume: 1.5,
            SfxVolume: -0.2,
            AutonomousActivityVoiceEnabled: false);

        repo.Save(custom);
        AudioSettings loaded = repo.Load();

        Assert.False(loaded.SoundEnabled);
        Assert.Equal(1.0, loaded.Volume);
        Assert.False(loaded.SfxEnabled);
        Assert.True(loaded.VoiceClipsEnabled);
        Assert.True(loaded.AutoSpeakChat);
        Assert.Equal(TtsProviderKind.CustomHttp, loaded.TtsProvider);
        Assert.Equal("my-local-tts", loaded.TtsModel);
        Assert.Equal("voice_abc123", loaded.TtsVoice);
        Assert.Equal("ja-JP", loaded.TtsLanguageCode);
        Assert.Equal("gentle whisper", loaded.TtsStyle);
        Assert.Equal("http://127.0.0.1:50021/synthesize", loaded.CustomTtsEndpointUrl);
        Assert.Equal(AudioSettings.MaxMaxTtsChars, loaded.MaxTtsChars);
        Assert.Equal("rain", loaded.AmbientMode);
        Assert.Equal(1.0, loaded.AmbientVolume);
        Assert.Equal(0.0, loaded.SfxVolume);
        Assert.False(loaded.AutonomousActivityVoiceEnabled);

        // Invalid ambient mode falls back to "off", fireplace persists properly.
        repo.Save(custom with { AmbientMode = "thunderstorm" });
        Assert.Equal("off", repo.Load().AmbientMode);
        repo.Save(custom with { AmbientMode = "fireplace", AmbientVolume = 0.42, SfxVolume = 0.77 });
        AudioSettings fireplace = repo.Load();
        Assert.Equal("fireplace", fireplace.AmbientMode);
        Assert.Equal(0.42, fireplace.AmbientVolume);
        Assert.Equal(0.77, fireplace.SfxVolume);

        // Backward-compatible 12-arg constructor still compiles and uses defaults.
        var legacy = new AudioSettings(true, 0.8, true, true, false, TtsProviderKind.Gemini, "m", "v", "ja-JP", "s", "", 220);
        Assert.Equal("off", legacy.AmbientMode);
        Assert.Equal(0.35, legacy.AmbientVolume);
        Assert.Equal(0.60, legacy.SfxVolume);
        Assert.True(legacy.AutonomousActivityVoiceEnabled);

        Assert.Throws<ArgumentException>(() =>
            repo.Save(custom with { CustomTtsEndpointUrl = "http://example.com/tts" }));
    }

    [Fact]
    public void CharacterPackValidator_LoadsManifestVoiceClipsAndAutoDiscoversVoicesDirectory()
    {
        string packDir = Path.Combine(_tempRoot, "voice-pack");
        string voicesDir = Path.Combine(packDir, "voices");
        Directory.CreateDirectory(voicesDir);

        WriteMinimalPng(Path.Combine(packDir, "idle.png"), 32, 32);
        WriteMinimalWav(Path.Combine(voicesDir, "greet_morning.wav"));
        WriteMinimalWav(Path.Combine(voicesDir, "headpat_1.wav"));
        WriteMinimalMp3(Path.Combine(voicesDir, "headpat_2.mp3"));
        File.WriteAllBytes(Path.Combine(voicesDir, "cook.wav"), [1, 2, 3, 4]); // invalid short wav -> warning only

        var manifest = new
        {
            schema_version = 1,
            id = "voice-pack",
            display_name = "Voice Pack Test",
            frame_width = 32,
            frame_height = 32,
            anchor_y = 0.96,
            facing_default = "right",
            voice = new
            {
                language_code = "ja-JP",
                gemini_voice = "voice_custom_01",
                gemini_style = "warm Japanese tone",
                clips = new
                {
                    greet_morning = "voices/greet_morning.wav",
                    task_reward = "voices/missing_clip.wav"
                }
            },
            animations = new
            {
                idle = new { file = "idle.png", frames = 1, fps = 4, loop = true }
            }
        };
        File.WriteAllText(Path.Combine(packDir, "character.json"), JsonSerializer.Serialize(manifest));

        (bool ok, LoadedCharacterPackInfo? pack, string? error) = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.True(ok, error);
        Assert.NotNull(pack);
        Assert.NotNull(pack.Manifest.Voice);
        Assert.Equal("ja-JP", pack.Manifest.Voice.LanguageCode);
        Assert.Equal("voice_custom_01", pack.Manifest.Voice.GeminiVoice);
        Assert.Equal("warm Japanese tone", pack.Manifest.Voice.GeminiStyle);

        Assert.NotNull(pack.ResolvedVoiceFiles);
        Assert.Single(pack.ResolvedVoiceFiles["greet_morning"]);
        Assert.Equal(2, pack.ResolvedVoiceFiles["headpat"].Count);
        Assert.False(pack.ResolvedVoiceFiles.ContainsKey("cook"));
        Assert.Contains(pack.Warnings, w => w.Contains("missing_clip.wav", StringComparison.Ordinal));
        Assert.Contains(pack.Warnings, w => w.Contains("cook.wav", StringComparison.Ordinal));
    }

    [Fact]
    public void CharacterPackValidator_RejectsVoiceClipPathTraversal()
    {
        string packDir = Path.Combine(_tempRoot, "bad-voice-pack");
        Directory.CreateDirectory(packDir);
        WriteMinimalPng(Path.Combine(packDir, "idle.png"), 32, 32);

        var manifest = new
        {
            schema_version = 1,
            id = "bad-voice-pack",
            frame_width = 32,
            frame_height = 32,
            voice = new
            {
                clips = new
                {
                    headpat = "../outside.wav"
                }
            },
            animations = new
            {
                idle = new { file = "idle.png", frames = 1, fps = 4, loop = true }
            }
        };
        File.WriteAllText(Path.Combine(packDir, "character.json"), JsonSerializer.Serialize(manifest));

        (bool ok, LoadedCharacterPackInfo? pack, string? error) = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.False(ok);
        Assert.Null(pack);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void TtsClientService_UrlNormalizationAndTextSanitization_WorkSafely()
    {
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/interactions",
            TtsClientService.BuildGeminiInteractionsUrl("https://generativelanguage.googleapis.com/v1beta/models/gemini-4:generateContent"));
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/voices",
            TtsClientService.BuildGeminiVoicesUrl("https://generativelanguage.googleapis.com"));
        Assert.Throws<ArgumentException>(() =>
            TtsClientService.BuildGeminiInteractionsUrl("https://generativelanguage.googleapis.com?key=secret"));
        Assert.Throws<ArgumentException>(() =>
            TtsClientService.BuildGeminiVoicesUrl("http://example.com"));

        string cleaned = TtsClientService.PrepareTextForSpeech(
            "## Halo **Mei**! Cek https://example.com/a/b ya. `kode` tetap rapi.",
            80);
        Assert.DoesNotContain("https://", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain("**", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain("`", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain("##", cleaned, StringComparison.Ordinal);
        Assert.True(cleaned.Length <= 80);
    }

    [Fact]
    public void TtsClientService_EnsureWavContainer_WrapsRawPcm16AndPreservesWav()
    {
        byte[] rawPcm = new byte[100];
        byte[] wrapped = TtsClientService.EnsureWavContainer(rawPcm, "audio/l16", 24000);
        Assert.Equal(144, wrapped.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wrapped, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wrapped, 8, 4));

        byte[] existingWav = CreateMinimalWavBytes();
        byte[] preserved = TtsClientService.EnsureWavContainer(existingWav, "audio/wav", 24000);
        Assert.Same(existingWav, preserved);
    }

    [Fact]
    public async Task TtsClientService_GeminiSynthesizeCachesOnDiskAndRedactsErrors()
    {
        const string fakeSecret = "AIzaTestSecretKey12345";
        int callCount = 0;
        byte[] wavBytes = CreateMinimalWavBytes();
        string b64Wav = Convert.ToBase64String(wavBytes);

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            callCount++;
            Assert.Equal("https://generativelanguage.googleapis.com/v1beta/interactions", req.RequestUri!.AbsoluteUri);
            Assert.Equal(fakeSecret, req.Headers.GetValues("x-goog-api-key").Single());

            if (callCount == 1)
            {
                string json = JsonSerializer.Serialize(new
                {
                    steps = new[]
                    {
                        new
                        {
                            type = "model_output",
                            content = new[]
                            {
                                new { type = "audio", mime_type = "audio/wav", data = b64Wav }
                            }
                        }
                    }
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent($"Invalid key {fakeSecret}", Encoding.UTF8, "text/plain")
            });
        });

        using var http = new HttpClient(handler);
        var service = new TtsClientService(http, new InMemorySecretStore(fakeSecret));
        string cacheDir = Path.Combine(_tempRoot, "tts_cache");
        AudioSettings audio = AudioSettings.CreateDefault();
        AiSettings ai = AiSettings.CreateDefault() with
        {
            Provider = AiProviderKind.Gemini,
            EndpointUrl = "https://generativelanguage.googleapis.com"
        };

        AiResult<string> first = await service.SynthesizeToCacheFileAsync(audio, ai, "おかえりなさい。", cacheDir);
        Assert.True(first.IsSuccess, first.ErrorMessage);
        Assert.NotNull(first.Value);
        Assert.True(File.Exists(first.Value));
        Assert.Equal(1, callCount);

        // Second call with identical text and settings must hit disk cache without making an HTTP call.
        AiResult<string> second = await service.SynthesizeToCacheFileAsync(audio, ai, "おかえりなさい。", cacheDir);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value, second.Value);
        Assert.Equal(1, callCount);

        // Uncached text returning HTTP 401 must redact API key.
        AiResult<string> errorResult = await service.SynthesizeToCacheFileAsync(audio, ai, "こんにちは。", cacheDir);
        Assert.False(errorResult.IsSuccess);
        Assert.DoesNotContain(fakeSecret, errorResult.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", errorResult.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TtsClientService_CreateDesignedVoiceAsync_SendsPromptedPayloadAndReturnsPreview()
    {
        string? capturedBody = null;
        byte[] sampleWav = CreateMinimalWavBytes();

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            Assert.Equal("https://generativelanguage.googleapis.com/v1beta/voices", req.RequestUri!.AbsoluteUri);
            capturedBody = await req.Content!.ReadAsStringAsync(ct);

            string json = JsonSerializer.Serialize(new
            {
                id = "voice_ja_test_01",
                display_name = "Mei Custom",
                sample_audio = new
                {
                    mime_type = "audio/wav",
                    data = Convert.ToBase64String(sampleWav)
                }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var http = new HttpClient(handler);
        var service = new TtsClientService(http, new InMemorySecretStore("AIzaVoiceDesignKey"));

        AiResult<DesignedVoiceResult> result = await service.CreateDesignedVoiceAsync(
            "https://generativelanguage.googleapis.com",
            "gemini-3.8-flash-lite-tts",
            "Mei Custom",
            "female",
            "ja-JP",
            "Calm, warm, soothing young Japanese female voice.");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.NotNull(result.Value);
        Assert.Equal("voice_ja_test_01", result.Value.VoiceId);
        Assert.NotNull(result.Value.SampleWavBytes);
        Assert.Equal(sampleWav.Length, result.Value.SampleWavBytes.Length);
        Assert.NotNull(capturedBody);
        Assert.Contains("\"type\":\"prompted\"", capturedBody, StringComparison.Ordinal);
        Assert.Contains("\"language_code\":\"ja-JP\"", capturedBody, StringComparison.Ordinal);
        Assert.Contains("\"store\":true", capturedBody, StringComparison.Ordinal);
    }

    [Fact]
    public void VoiceCueKeys_SupportsAll23CanonicalKeysAndPhaseBNumberedVariants()
    {
        Assert.Equal(23, VoiceCueKeys.AllKeys.Count);

        (string Key, VoiceCueKind Expected)[] cases =
        [
            ("idle_hum_1", VoiceCueKind.IdleHum),
            ("idle_chat_3", VoiceCueKind.IdleChat),
            ("app_startup_2", VoiceCueKind.AppStartup),
            ("app_goodbye_1", VoiceCueKind.AppGoodbye),
            ("pomodoro_start_2", VoiceCueKind.PomodoroStart),
            ("shop_buy_1", VoiceCueKind.ShopBuy),
            ("friend_visit_in_1", VoiceCueKind.FriendVisitIn),
            ("friend_visit_out_2", VoiceCueKind.FriendVisitOut)
        ];

        foreach ((string key, VoiceCueKind expected) in cases)
        {
            Assert.True(VoiceCueKeys.TryParseCueKey(key, out VoiceCueKind actual), $"Failed to parse '{key}'");
            Assert.Equal(expected, actual);
            Assert.Contains(VoiceCueKeys.ToKey(expected), VoiceCueKeys.AllKeys);
        }
    }

    [Fact]
    public void CharacterPackValidator_AutoDiscoversPhaseBVoiceClips()
    {
        string packDir = Path.Combine(_tempRoot, "phase-b-pack");
        string voicesDir = Path.Combine(packDir, "voices");
        Directory.CreateDirectory(voicesDir);

        WriteMinimalPng(Path.Combine(packDir, "idle.png"), 32, 32);
        string[] files =
        [
            "idle_hum_1.wav",
            "idle_chat_2.wav",
            "app_startup_1.wav",
            "app_goodbye_1.wav",
            "pomodoro_start_1.wav",
            "shop_buy_1.wav",
            "friend_visit_in_1.wav",
            "friend_visit_out_2.wav"
        ];
        foreach (string file in files)
        {
            WriteMinimalWav(Path.Combine(voicesDir, file));
        }

        var manifest = new
        {
            schema_version = 1,
            id = "phase-b-pack",
            frame_width = 32,
            frame_height = 32,
            animations = new
            {
                idle = new { file = "idle.png", frames = 1, fps = 4, loop = true }
            }
        };
        File.WriteAllText(Path.Combine(packDir, "character.json"), JsonSerializer.Serialize(manifest));

        (bool ok, LoadedCharacterPackInfo? pack, string? error) = CharacterPackValidator.ValidatePackDirectory(packDir);

        Assert.True(ok, error);
        Assert.NotNull(pack);
        Assert.NotNull(pack.ResolvedVoiceFiles);
        Assert.DoesNotContain(pack.Warnings, w => w.Contains(".wav", StringComparison.OrdinalIgnoreCase));
        Assert.Single(pack.ResolvedVoiceFiles["idle_hum"]);
        Assert.Single(pack.ResolvedVoiceFiles["idle_chat"]);
        Assert.Single(pack.ResolvedVoiceFiles["app_startup"]);
        Assert.Single(pack.ResolvedVoiceFiles["app_goodbye"]);
        Assert.Single(pack.ResolvedVoiceFiles["pomodoro_start"]);
        Assert.Single(pack.ResolvedVoiceFiles["shop_buy"]);
        Assert.Single(pack.ResolvedVoiceFiles["friend_visit_in"]);
        Assert.Single(pack.ResolvedVoiceFiles["friend_visit_out"]);
    }

    [Fact]
    public void StudyTimerService_StartFocus_RaisesFocusStartedEvent()
    {
        string dbPath = Path.Combine(_tempRoot, "focus_started.db");
        var db = new HouseDatabase(dbPath);
        db.Initialize();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.FromHours(7)));
        var service = new StudyTimerService(
            clock,
            new StudySessionRepository(db),
            new CoinLedgerRepository(db),
            _ => { });

        StudyTechnique? fired = null;
        service.FocusStarted += (_, technique) => fired = technique;

        service.StartFocus(StudyTechnique.DeepWork);

        Assert.Equal(StudyTechnique.DeepWork, fired);
    }

    [Theory]
    [InlineData(null, "custom")]
    [InlineData("", "custom")]
    [InlineData("   ", "custom")]
    [InlineData("../../../", "custom")]
    [InlineData("!!!???", "custom")]
    [InlineData("voice_ja-JP_01", "voice_ja-JP_01")]
    [InlineData("../../evil/id:1", "evilid1")]
    public void TtsClientService_SanitizeVoiceIdForFileName_AppliesAllowlistAndFallback(string? raw, string expected)
    {
        Assert.Equal(expected, TtsClientService.SanitizeVoiceIdForFileName(raw));
    }

    [Fact]
    public void TtsClientService_SanitizeVoiceIdForFileName_TruncatesTo64Chars()
    {
        string longId = new('a', 100);
        string sanitized = TtsClientService.SanitizeVoiceIdForFileName(longId);
        Assert.Equal(64, sanitized.Length);
        Assert.Equal(new string('a', 64), sanitized);
    }

    [Fact]
    public async Task TtsClientService_CreateDesignedVoiceAsync_SanitizesMaliciousVoiceId()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            string json = JsonSerializer.Serialize(new
            {
                id = "../evil/voice@99",
                display_name = "Test"
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        using var http = new HttpClient(handler);
        var service = new TtsClientService(http, new InMemorySecretStore("AIzaVoiceKey"));

        AiResult<DesignedVoiceResult> result = await service.CreateDesignedVoiceAsync(
            "https://generativelanguage.googleapis.com",
            "gemini-3.8-flash-lite-tts",
            "Test",
            "female",
            "ja-JP",
            "Warm voice");

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal("evilvoice99", result.Value!.VoiceId);
    }

    [Fact]
    public async Task TtsClientService_SynthesizeCustomHttp_NeverSendsPrimaryLlmKey()
    {
        const string llmKey = "AIzaPrimaryLlmSecretKey";
        const string customTtsKey = "custom-tts-token-42";
        byte[] wav = CreateMinimalWavBytes();

        string? capturedAuth = null;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedAuth = req.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(wav)
                {
                    Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav") }
                }
            });
        });

        using var http = new HttpClient(handler);
        AudioSettings audio = AudioSettings.CreateDefault() with
        {
            TtsProvider = TtsProviderKind.CustomHttp,
            CustomTtsEndpointUrl = "http://127.0.0.1:50021/synthesize"
        };
        AiSettings ai = AiSettings.CreateDefault();

        // No custom TTS secret store -> must NOT send primary LLM key.
        var serviceNoCustom = new TtsClientService(http, new InMemorySecretStore(llmKey));
        string cacheDir1 = Path.Combine(_tempRoot, "custom_no_key");
        AiResult<string> res1 = await serviceNoCustom.SynthesizeToCacheFileAsync(audio, ai, "テスト1", cacheDir1);
        Assert.True(res1.IsSuccess, res1.ErrorMessage);
        Assert.Null(capturedAuth);

        // With dedicated custom TTS secret store -> sends ONLY custom TTS key.
        var serviceWithCustom = new TtsClientService(
            http,
            new InMemorySecretStore(llmKey),
            new InMemorySecretStore(customTtsKey));
        string cacheDir2 = Path.Combine(_tempRoot, "custom_with_key");
        AiResult<string> res2 = await serviceWithCustom.SynthesizeToCacheFileAsync(audio, ai, "テスト2", cacheDir2);
        Assert.True(res2.IsSuccess, res2.ErrorMessage);
        Assert.Equal($"Bearer {customTtsKey}", capturedAuth);
    }

    [Fact]
    public async Task TtsClientService_PrunesBothTtsAndVoicePreviewFiles()
    {
        string cacheDir = Path.Combine(_tempRoot, "prune_cache");
        Directory.CreateDirectory(cacheDir);
        byte[] wav = CreateMinimalWavBytes();

        DateTime baseTime = DateTime.UtcNow.AddMinutes(-60);
        for (int i = 0; i < 15; i++)
        {
            string ttsFile = Path.Combine(cacheDir, $"tts_old_{i:D2}.wav");
            File.WriteAllBytes(ttsFile, wav);
            File.SetLastWriteTimeUtc(ttsFile, baseTime.AddSeconds(i));

            string previewFile = Path.Combine(cacheDir, $"voice_preview_old_{i:D2}.wav");
            File.WriteAllBytes(previewFile, wav);
            File.SetLastWriteTimeUtc(previewFile, baseTime.AddSeconds(i + 0.5));
        }

        // Total pre-existing cache files = 30. Adding 1 more = 31 -> pruned to 25.
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            string json = JsonSerializer.Serialize(new
            {
                steps = new[]
                {
                    new
                    {
                        type = "model_output",
                        content = new[]
                        {
                            new { type = "audio", mime_type = "audio/wav", data = Convert.ToBase64String(wav) }
                        }
                    }
                }
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        using var http = new HttpClient(handler);
        var service = new TtsClientService(http, new InMemorySecretStore("AIzaPruneKey"));
        AiResult<string> result = await service.SynthesizeToCacheFileAsync(
            AudioSettings.CreateDefault(),
            AiSettings.CreateDefault() with { Provider = AiProviderKind.Gemini },
            "ぷるーん",
            cacheDir);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        string[] remaining = Directory.GetFiles(cacheDir);
        Assert.Equal(TtsClientService.MaxCacheFiles, remaining.Length);
        // Oldest files (both tts_old_00 and voice_preview_old_00) must be deleted.
        Assert.DoesNotContain(remaining, f => Path.GetFileName(f) == "tts_old_00.wav");
        Assert.DoesNotContain(remaining, f => Path.GetFileName(f) == "voice_preview_old_00.wav");
    }

    [Fact]
    public async Task TtsClientService_EnforcesGeminiResponseCapAndErrorTruncationAndRedaction()
    {
        const string fakeKey = "AIzaCase+Key/Test=99";
        string escapedKey = Uri.EscapeDataString(fakeKey);

        int mode = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            if (mode == 0)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new OversizedStreamContent(TtsClientService.MaxGeminiJsonResponseBytes + 1024)
                });
            }

            string errorBody = $"Key {fakeKey.ToLowerInvariant()} and {escapedKey} rejected. " + new string('E', 300 * 1024);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent(errorBody, Encoding.UTF8, "text/plain")
            });
        });

        using var http = new HttpClient(handler);
        var service = new TtsClientService(http, new InMemorySecretStore(fakeKey));
        string cacheDir = Path.Combine(_tempRoot, "cap_cache");
        AudioSettings audio = AudioSettings.CreateDefault();
        AiSettings ai = AiSettings.CreateDefault() with { Provider = AiProviderKind.Gemini };

        // Oversized Gemini JSON must fail cleanly.
        AiResult<string> tooLarge = await service.SynthesizeToCacheFileAsync(audio, ai, "おおきい", cacheDir);
        Assert.False(tooLarge.IsSuccess);
        Assert.Contains("batas aman", tooLarge.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        // Error body > 256 KB must truncate and redact case-insensitively and URL-escaped.
        mode = 1;
        AiResult<string> err = await service.SynthesizeToCacheFileAsync(audio, ai, "えらー", cacheDir);
        Assert.False(err.IsSuccess);
        Assert.DoesNotContain(fakeKey, err.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(escapedKey, err.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", err.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("audio/l16;rate=16000", 24000, 16000)]
    [InlineData("audio/L16; codec=pcm; rate=48000", 24000, 48000)]
    [InlineData("audio/pcm;rate=22050", 24000, 22050)]
    [InlineData("audio/l16", 16000, 16000)]
    [InlineData("audio/pcm", 0, 24000)]
    public void TtsClientService_EnsureWavContainer_ParsesRateFromMimeType(string mimeType, int fallbackRate, int expectedRate)
    {
        byte[] pcm = new byte[64];
        byte[] wav = TtsClientService.EnsureWavContainer(pcm, mimeType, fallbackRate);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(expectedRate, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24, 4)));
        Assert.Equal(expectedRate * 2, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(28, 4)));
    }

    [Fact]
    public async Task TtsClientService_WriteFailure_CleansUpTmpFile()
    {
        byte[] wav = CreateMinimalWavBytes();
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            string json = JsonSerializer.Serialize(new
            {
                steps = new[]
                {
                    new
                    {
                        type = "model_output",
                        content = new[]
                        {
                            new { type = "audio", mime_type = "audio/wav", data = Convert.ToBase64String(wav) }
                        }
                    }
                }
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        using var http = new HttpClient(handler);
        var service = new TtsClientService(http, new InMemorySecretStore("AIzaTmpCleanupKey"));
        string cacheDir = Path.Combine(_tempRoot, "tmp_cleanup_cache");
        Directory.CreateDirectory(cacheDir);

        // First synthesize normally to learn the exact deterministic cache filename.
        AudioSettings audio = AudioSettings.CreateDefault();
        AiSettings ai = AiSettings.CreateDefault() with { Provider = AiProviderKind.Gemini };
        AiResult<string> first = await service.SynthesizeToCacheFileAsync(audio, ai, "てんぽらり", cacheDir);
        Assert.True(first.IsSuccess, first.ErrorMessage);
        string targetPath = first.Value!;

        // Replace target file with a directory so File.Move throws IOException/UnauthorizedAccessException.
        File.Delete(targetPath);
        Directory.CreateDirectory(targetPath);

        AiResult<string> failed = await service.SynthesizeToCacheFileAsync(audio, ai, "てんぽらり", cacheDir);
        Assert.False(failed.IsSuccess);
        Assert.Empty(Directory.GetFiles(cacheDir, "*.tmp"));
    }

    [Fact]
    public void CharacterVoiceDef_DefaultSubtitlesIsEmpty_AndValidatorParsesAndTrimsSubtitles()
    {
        var legacy = new CharacterVoiceDef(
            "ja-JP",
            "Kore",
            "warm",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
        Assert.NotNull(legacy.Subtitles);
        Assert.Empty(legacy.Subtitles);

        string packDir = Path.Combine(_tempRoot, "subtitle-pack");
        Directory.CreateDirectory(packDir);
        WriteMinimalPng(Path.Combine(packDir, "idle.png"), 32, 32);

        string longSubtitle = "  " + new string('あ', 150) + "  ";
        var manifest = new
        {
            schema_version = 1,
            id = "subtitle-pack",
            frame_width = 32,
            frame_height = 32,
            voice = new
            {
                language_code = "ja-JP",
                subtitles = new Dictionary<string, object>
                {
                    ["GREET_MORNING"] = "  Selamat pagi!  ",
                    ["headpat"] = longSubtitle,
                    ["empty_entry"] = "   ",
                    ["bad_type"] = 123
                }
            },
            animations = new
            {
                idle = new { file = "idle.png", frames = 1, fps = 4, loop = true }
            }
        };
        File.WriteAllText(Path.Combine(packDir, "character.json"), JsonSerializer.Serialize(manifest));

        (bool ok, LoadedCharacterPackInfo? pack, string? error) = CharacterPackValidator.ValidatePackDirectory(packDir);
        Assert.True(ok, error);
        Assert.NotNull(pack);
        Assert.NotNull(pack!.Manifest.Voice);
        Assert.NotNull(pack.Manifest.Voice!.Subtitles);
        IReadOnlyDictionary<string, string> subtitles = pack.Manifest.Voice.Subtitles!;
        Assert.Equal("Selamat pagi!", subtitles["greet_morning"]);
        Assert.Equal(120, subtitles["headpat"].Length);
        Assert.False(subtitles.ContainsKey("empty_entry"));
        Assert.False(subtitles.ContainsKey("bad_type"));
        Assert.Contains(pack.Warnings, w => w.Contains("bad_type", StringComparison.Ordinal));
        Assert.Contains(pack.Warnings, w => w.Contains("headpat", StringComparison.Ordinal));
    }

    private sealed class OversizedStreamContent(int totalBytes) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            byte[] chunk = new byte[64 * 1024];
            Array.Fill(chunk, (byte)'x');
            int remaining = totalBytes;
            while (remaining > 0)
            {
                int toWrite = Math.Min(chunk.Length, remaining);
                await stream.WriteAsync(chunk.AsMemory(0, toWrite));
                remaining -= toWrite;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now => now;
    }

    private sealed class InMemorySecretStore(string? value) : ISecretStore
    {
        public bool HasSecret => !string.IsNullOrEmpty(value);
        public string? Load() => value;
        public void Save(string secret) => value = secret;
        public void Delete() => value = null;
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private static void WriteMinimalPng(string path, int width, int height)
    {
        byte[] header = new byte[24];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8, 4), 13);
        header[12] = (byte)'I';
        header[13] = (byte)'H';
        header[14] = (byte)'D';
        header[15] = (byte)'R';
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20, 4), (uint)height);
        File.WriteAllBytes(path, header);
    }

    private static byte[] CreateMinimalWavBytes()
    {
        var bytes = new byte[64];
        "RIFF"u8.CopyTo(bytes.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4, 4), bytes.Length - 8);
        "WAVE"u8.CopyTo(bytes.AsSpan(8, 4));
        "fmt "u8.CopyTo(bytes.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22, 2), 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24, 4), 24000);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28, 4), 48000);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32, 2), 2);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34, 2), 16);
        "data"u8.CopyTo(bytes.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40, 4), 20);
        return bytes;
    }

    private static void WriteMinimalWav(string path) => File.WriteAllBytes(path, CreateMinimalWavBytes());

    private static void WriteMinimalMp3(string path)
    {
        byte[] bytes = new byte[24];
        bytes[0] = (byte)'I';
        bytes[1] = (byte)'D';
        bytes[2] = (byte)'3';
        File.WriteAllBytes(path, bytes);
    }
}
