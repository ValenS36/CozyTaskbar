using System.IO;
using System.Media;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CozyHouse.App.Ai;
using CozyHouse.App.Audio;
using CozyHouse.App.Decor;
using CozyHouse.App.Overlay;
using CozyHouse.App.Productivity;
using CozyHouse.App.Rendering;
using CozyHouse.App.Settings;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Characters;
using CozyHouse.Core.Decor;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using WpfApplication = System.Windows.Application;

namespace CozyHouse.App;

/// <summary>
/// Application entry point wiring SQLite persistence, offline simulation,
/// productivity services, SkiaSharp scene renderer, transparent overlay window,
/// and system tray controller.
/// </summary>
public partial class App : WpfApplication
{
    private const string SingleInstanceMutexName = @"Local\CozyTaskbarHouse_SingleInstance_v1";

    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private bool _exceptionHandlersRegistered;
    private HouseSceneRenderer? _renderer;
    private OverlayWindow? _overlayWindow;
    private TrayIconController? _trayController;
    private ToolWindowManager? _toolWindowManager;
    private HouseStateEngine? _engine;
    private HttpClient? _httpClient;
    private StudyTimerService? _studyTimerService;
    private StudySessionRepository? _studySessionRepository;
    private CoinLedgerRepository? _coinLedgerRepository;
    private DecorRepository? _decorRepository;
    private ShopAndDecorService? _shopAndDecorService;
    private EconomyAndTaskService? _economyAndTaskService;
    private NotesService? _notesService;
    private BookshelfService? _bookshelfService;
    private AiSettingsRepository? _aiSettingsRepository;
    private AudioSettingsRepository? _audioSettingsRepository;
    private ChatMessageRepository? _chatMessageRepository;
    private DpapiSecretStore? _secretStore;
    private AiClientService? _aiClientService;
    private TtsClientService? _ttsClientService;
    private HouseAudioService? _audioService;
    private AiSettings _aiSettings = AiSettings.CreateDefault();
    private AudioSettings _audioSettings = AudioSettings.CreateDefault();
    private string _activeCharacterId = string.Empty;
    private string _charactersDirectory = string.Empty;
    private AiChatWindow? _openChatWindow;
    private EventHandler? _openChatClosedHandler;
    private SettingsWindow? _openSettingsWindow;
    private EventHandler? _openSettingsClosedHandler;
    private ShopAndDecorWindow? _openShopDecorWindow;
    private EventHandler? _openShopDecorClosedHandler;
    private IClock? _clock;
    private string? _coversDirectory;
    private DispatcherTimer? _focusTickTimer;
    private DispatcherTimer? _startupGreetingTimer;
    private DispatcherTimer? _goodbyeTimeoutTimer;
    private readonly Dictionary<RoomId, int> _placedDecorCountsByRoom = new();
    private bool _isGoodbyeExiting;
    private bool _cleanedUp;

    static App()
    {
        // Avoid loading Direct3D/GPU shader compiler DLLs for a small pixel-art overlay.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        RegisterGlobalExceptionHandlers();

        if (!TryAcquireSingleInstanceMutex())
        {
            AppLogger.Info("Another instance of CozyTaskbarHouse is already running. Exiting.");
            Shutdown(0);
            return;
        }

        try
        {
            var database = new HouseDatabase(HouseDatabase.GetDefaultDbPath());
            database.Initialize();

            var settingsRepository = new SettingsRepository(database);
            var characterStateRepository = new CharacterStateRepository(database);
            _coinLedgerRepository = new CoinLedgerRepository(database);
            _decorRepository = new DecorRepository(database);
            _decorRepository.SeedDefaultCatalog();
            var taskRepository = new TaskRepository(database);
            _studySessionRepository = new StudySessionRepository(database);
            var notesRepository = new NotesRepository(database);
            var booksRepository = new BooksRepository(database);
            _aiSettingsRepository = new AiSettingsRepository(database);
            _audioSettingsRepository = new AudioSettingsRepository(database);
            _chatMessageRepository = new ChatMessageRepository(database);

            var clock = new SystemClock();
            _clock = clock;
            _charactersDirectory = CharacterPackScanner.GetDefaultCharactersDirectory();

            OverlaySettings loadedSettings = settingsRepository.Load();
            CharacterState loadedCharacter = characterStateRepository.Load();
            _aiSettings = _aiSettingsRepository.Load();
            _audioSettings = _audioSettingsRepository.Load();
            _secretStore = new DpapiSecretStore(DpapiSecretStore.GetDefaultSecretPath());
            _httpClient = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15)
            });
            _aiClientService = new AiClientService(_httpClient, _secretStore);
            _ttsClientService = new TtsClientService(_httpClient, _secretStore);
            _audioService = new HouseAudioService(
                Dispatcher,
                _ttsClientService,
                _audioSettings,
                _aiSettings);

            int scale = ScreenBoundsClamp.NormalizeScale(loadedSettings.Scale);
            Rect workAreaRect = SystemParameters.WorkArea;
            var workArea = new ScreenRect(
                workAreaRect.Left,
                workAreaRect.Top,
                workAreaRect.Width,
                workAreaRect.Height);

            ScreenPoint initialPosition = loadedSettings.HasSavedPosition
                ? ScreenBoundsClamp.ClampToWorkArea(
                    new ScreenPoint(loadedSettings.WindowX, loadedSettings.WindowY),
                    workArea,
                    scale,
                    OverlayWindow.HudHeight)
                : ScreenBoundsClamp.GetDefaultAboveTaskbarPosition(
                    workArea,
                    scale,
                    OverlayWindow.HudHeight);

            OverlaySettings clampedSettings = loadedSettings with
            {
                WindowX = initialPosition.X,
                WindowY = initialPosition.Y,
                Scale = scale
            };

            _activeCharacterId = clampedSettings.ActiveCharacterId;
            _engine = new HouseStateEngine(
                clock,
                new SystemRandomSource(),
                clampedSettings.StartRoom,
                loadedCharacter);

            _economyAndTaskService = new EconomyAndTaskService(
                database,
                taskRepository,
                _coinLedgerRepository,
                clock);
            _shopAndDecorService = new ShopAndDecorService(
                database,
                _decorRepository,
                _coinLedgerRepository,
                clock);
            _studyTimerService = new StudyTimerService(
                clock,
                _studySessionRepository,
                _coinLedgerRepository,
                active => _overlayWindow?.SetCharacterFocusMode(active));
            _notesService = new NotesService(
                NotesService.GetDefaultNotesDirectory(),
                notesRepository,
                clock);
            _coversDirectory = BookshelfService.GetDefaultCoversDirectory();
            _bookshelfService = new BookshelfService(
                booksRepository,
                new ShellExternalLauncher(),
                clock);
            _toolWindowManager = new ToolWindowManager();

            _economyAndTaskService.CoinsAwarded += OnTaskCoinsAwarded;
            _studyTimerService.FocusStarted += OnStudyFocusStarted;
            _studyTimerService.FocusCompleted += OnStudyFocusCompleted;
            _studyTimerService.BreakCompleted += OnStudyBreakCompleted;

            _renderer = new HouseSceneRenderer();
            _overlayWindow = new OverlayWindow(
                _engine,
                _renderer,
                settingsRepository,
                characterStateRepository,
                clampedSettings,
                _audioSettings.SoundEnabled,
                _coinLedgerRepository.GetBalance());

            foreach (RoomId room in Enum.GetValues<RoomId>())
            {
                IReadOnlyList<PlacedItem> initialItems = _decorRepository.ListPlacedItems(room);
                _placedDecorCountsByRoom[room] = initialItems.Count;
                _overlayWindow.SetRoomDecor(room, initialItems);
            }

            LoadInitialActiveCharacter();

            _trayController = new TrayIconController(clampedSettings.Scale);

            _trayController.ToggleVisibilityRequested += OnToggleVisibilityRequested;
            _trayController.ScaleRequested += OnScaleRequested;
            _trayController.ResetPositionRequested += OnResetPositionRequested;
            _trayController.ExitRequested += OnExitRequested;
            _overlayWindow.ScaleChanged += OnWindowScaleChanged;
            _overlayWindow.HiddenStateChanged += OnWindowHiddenStateChanged;
            _overlayWindow.ToolRequested += OnToolRequested;
            _overlayWindow.SoundToggleRequested += OnOverlaySoundToggleRequested;
            _overlayWindow.VoiceCueTriggered += OnOverlayVoiceCueTriggered;
            _overlayWindow.UiClickSfxRequested += OnOverlayUiClickSfxRequested;

            _focusTickTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _focusTickTimer.Tick += OnFocusTimerTick;
            _focusTickTimer.Start();

            MainWindow = _overlayWindow;
            _overlayWindow.Show();

            _startupGreetingTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(600)
            };
            _startupGreetingTimer.Tick += OnStartupGreetingTimerTick;
            _startupGreetingTimer.Start();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Fatal error during application startup.", ex);
            DisposeResources();
            throw;
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        PersistStateSafe();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_cleanedUp)
        {
            _cleanedUp = true;
            try
            {
                PersistStateSafe();
            }
            finally
            {
                DisposeResources();
            }
        }

        base.OnExit(e);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        if (_exceptionHandlersRegistered)
        {
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        _exceptionHandlersRegistered = true;
    }

    private void UnregisterGlobalExceptionHandlers()
    {
        if (!_exceptionHandlersRegistered)
        {
            return;
        }

        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        _exceptionHandlersRegistered = false;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLogger.Error("Unhandled dispatcher exception.", e.Exception);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            AppLogger.Error($"Unhandled AppDomain exception (IsTerminating={e.IsTerminating}).", ex);
        }
        else
        {
            AppLogger.Error($"Unhandled AppDomain exception object (IsTerminating={e.IsTerminating}): {e.ExceptionObject}");
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLogger.Error("Unobserved task exception.", e.Exception);
        e.SetObserved();
    }

    private bool TryAcquireSingleInstanceMutex()
    {
        try
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            _ownsSingleInstanceMutex = createdNew;
            if (!createdNew)
            {
                try
                {
                    _ownsSingleInstanceMutex = _singleInstanceMutex.WaitOne(0, false);
                }
                catch (AbandonedMutexException)
                {
                    _ownsSingleInstanceMutex = true;
                }
            }

            return _ownsSingleInstanceMutex;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException or ArgumentException)
        {
            AppLogger.Warn($"Single-instance mutex check failed; continuing startup: {ex.Message}");
            return true;
        }
    }

    private void PersistStateSafe()
    {
        try
        {
            _overlayWindow?.SaveState();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Failed to persist state during shutdown: {ex.Message}");
        }
    }

    private void DisposeResources()
    {
        RunCleanupSafe("stop focus tick timer", () =>
        {
            if (_focusTickTimer is not null)
            {
                _focusTickTimer.Stop();
                _focusTickTimer.Tick -= OnFocusTimerTick;
                _focusTickTimer = null;
            }
        });

        RunCleanupSafe("stop startup and goodbye timers", () =>
        {
            StopStartupGreetingTimer();
            StopGoodbyeTimeoutTimer();
        });

        RunCleanupSafe("detach economy task events", () =>
        {
            if (_economyAndTaskService is not null)
            {
                _economyAndTaskService.CoinsAwarded -= OnTaskCoinsAwarded;
                _economyAndTaskService = null;
            }
        });

        RunCleanupSafe("detach study timer events", () =>
        {
            if (_studyTimerService is not null)
            {
                _studyTimerService.FocusStarted -= OnStudyFocusStarted;
                _studyTimerService.FocusCompleted -= OnStudyFocusCompleted;
                _studyTimerService.BreakCompleted -= OnStudyBreakCompleted;
                _studyTimerService = null;
            }
        });

        RunCleanupSafe("detach overlay tool event", () =>
        {
            if (_overlayWindow is not null)
            {
                _overlayWindow.ToolRequested -= OnToolRequested;
                _overlayWindow.SoundToggleRequested -= OnOverlaySoundToggleRequested;
                _overlayWindow.VoiceCueTriggered -= OnOverlayVoiceCueTriggered;
                _overlayWindow.UiClickSfxRequested -= OnOverlayUiClickSfxRequested;
            }
        });

        RunCleanupSafe("detach ai tool window events", () =>
        {
            DetachChatWindowEvents();
            DetachSettingsWindowEvents();
            DetachShopDecorWindowEvents();
        });

        RunCleanupSafe("dispose tray controller", () =>
        {
            if (_trayController is not null)
            {
                _trayController.ToggleVisibilityRequested -= OnToggleVisibilityRequested;
                _trayController.ScaleRequested -= OnScaleRequested;
                _trayController.ResetPositionRequested -= OnResetPositionRequested;
                _trayController.ExitRequested -= OnExitRequested;
                _trayController.Dispose();
                _trayController = null;
            }
        });

        RunCleanupSafe("close tool windows", () =>
        {
            if (_toolWindowManager is not null)
            {
                _toolWindowManager.Dispose();
                _toolWindowManager = null;
            }
        });

        RunCleanupSafe("dispose audio service", () =>
        {
            _audioService?.Dispose();
            _audioService = null;
            _ttsClientService = null;
        });

        RunCleanupSafe("dispose http client", () =>
        {
            _aiClientService = null;
            if (_httpClient is not null)
            {
                _httpClient.Dispose();
                _httpClient = null;
            }
        });

        RunCleanupSafe("close overlay window", () =>
        {
            if (_overlayWindow is not null)
            {
                _overlayWindow.ScaleChanged -= OnWindowScaleChanged;
                _overlayWindow.HiddenStateChanged -= OnWindowHiddenStateChanged;
                _overlayWindow.AllowClose();
                _overlayWindow.Close();
                _overlayWindow.DisposeActiveCharacterSpriteSet();
                _overlayWindow = null;
            }
        });

        RunCleanupSafe("dispose renderer", () =>
        {
            _renderer?.Dispose();
            _renderer = null;
        });

        RunCleanupSafe("release single-instance mutex", () =>
        {
            if (_singleInstanceMutex is not null)
            {
                try
                {
                    if (_ownsSingleInstanceMutex)
                    {
                        _singleInstanceMutex.ReleaseMutex();
                    }
                }
                catch (ApplicationException ex)
                {
                    AppLogger.Warn($"Failed to release single-instance mutex: {ex.Message}");
                }
                finally
                {
                    _ownsSingleInstanceMutex = false;
                    _singleInstanceMutex.Dispose();
                    _singleInstanceMutex = null;
                }
            }
        });

        RunCleanupSafe("detach global exception handlers", UnregisterGlobalExceptionHandlers);
    }

    private static void RunCleanupSafe(string stepName, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Cleanup step '{stepName}' failed: {ex.Message}");
        }
    }

    private void OnTaskCoinsAwarded(object? sender, int coins)
    {
        if (coins <= 0)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnTaskCoinsAwarded(sender, coins));
            return;
        }

        _openShopDecorWindow?.RefreshState();
        _openChatWindow?.RefreshHeaderState();
        RefreshOverlayCoinBalance();
        _overlayWindow?.TriggerCharacterCelebration($"+{coins} koin! Keren!");
        _audioService?.PlayCue(VoiceCueKind.TaskReward);
    }

    private void OnFocusTimerTick(object? sender, EventArgs e) =>
        _studyTimerService?.Tick();

    private void OnStartupGreetingTimerTick(object? sender, EventArgs e)
    {
        StopStartupGreetingTimer();
        _overlayWindow?.ShowNotificationBubble("Selamat datang kembali~");
        _audioService?.PlayCue(VoiceCueKind.AppStartup);
    }

    private void StopStartupGreetingTimer()
    {
        if (_startupGreetingTimer is not null)
        {
            _startupGreetingTimer.Stop();
            _startupGreetingTimer.Tick -= OnStartupGreetingTimerTick;
            _startupGreetingTimer = null;
        }
    }

    private void StopGoodbyeTimeoutTimer()
    {
        if (_goodbyeTimeoutTimer is not null)
        {
            _goodbyeTimeoutTimer.Stop();
            _goodbyeTimeoutTimer.Tick -= OnGoodbyeTimeoutTick;
            _goodbyeTimeoutTimer = null;
        }
    }

    private void OnGoodbyeTimeoutTick(object? sender, EventArgs e) => CompleteGoodbyeShutdown();

    private void CompleteGoodbyeShutdown()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(CompleteGoodbyeShutdown);
            return;
        }

        if (_cleanedUp)
        {
            return;
        }

        StopGoodbyeTimeoutTimer();
        Shutdown();
    }

    private void OnStudyFocusStarted(object? sender, StudyTechnique technique)
    {
        _overlayWindow?.ShowNotificationBubble("Ayo mulai sesi fokus!");
        _audioService?.PlayCue(VoiceCueKind.PomodoroStart);
    }

    private void OnStudyFocusCompleted(object? sender, StudySessionRecord record)
    {
        string message = record.CoinsEarned > 0
            ? $"Sesi fokus selesai! +{record.CoinsEarned} koin."
            : "Sesi fokus selesai!";
        _overlayWindow?.TriggerCharacterCelebration(message);
        if (record.CoinsEarned > 0)
        {
            _openShopDecorWindow?.RefreshState();
            RefreshOverlayCoinBalance();
        }
        PlaySoftNotificationSound(VoiceCueKind.PomodoroDone);
    }

    private void OnStudyBreakCompleted(object? sender, EventArgs e)
    {
        _overlayWindow?.ShowNotificationBubble("Istirahat selesai, siap fokus!");
        PlaySoftNotificationSound(VoiceCueKind.BreakDone);
    }

    private void PlaySoftNotificationSound(VoiceCueKind cue)
    {
        if (_aiSettings.MuteNotifications)
        {
            return;
        }

        if (_audioService is not null)
        {
            _audioService.PlayCue(cue);
            return;
        }

        try
        {
            SystemSounds.Asterisk.Play();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Failed to play notification sound: {ex.Message}");
        }
    }

    private void OnToolRequested(object? sender, string toolKey)
    {
        if (_toolWindowManager is null)
        {
            return;
        }

        switch (toolKey)
        {
            case "bookshelf":
                if (_bookshelfService is not null && _coversDirectory is not null)
                {
                    _toolWindowManager.ShowOrActivate(
                        "bookshelf",
                        () => new BookshelfWindow(_bookshelfService, _coversDirectory));
                }
                break;

            case "study_desk":
            case "note_board":
                if (_notesService is not null)
                {
                    _toolWindowManager.ShowOrActivate(
                        "notes",
                        () => new NotesWindow(_notesService));
                }
                break;

            case "wall_clock":
            case "focus":
                if (_studyTimerService is not null &&
                    _studySessionRepository is not null &&
                    _economyAndTaskService is not null &&
                    _clock is not null)
                {
                    FocusAndTasksWindow window = _toolWindowManager.ShowOrActivate(
                        "focus",
                        () => new FocusAndTasksWindow(
                            _studyTimerService,
                            _studySessionRepository,
                            _economyAndTaskService,
                            _clock,
                            _coinLedgerRepository));
                    window.SelectTab("focus");
                }
                break;

            case "chat":
                OpenChatWindow();
                break;

            case "shop":
                OpenShopAndDecorWindow("shop");
                break;

            case "decor":
                OpenShopAndDecorWindow("decor");
                break;

            case "settings":
                OpenSettingsWindow();
                break;
        }
    }

    private void OpenChatWindow()
    {
        if (_toolWindowManager is null ||
            _aiClientService is null ||
            _aiSettingsRepository is null ||
            _chatMessageRepository is null ||
            _economyAndTaskService is null ||
            _clock is null ||
            _secretStore is null ||
            _engine is null)
        {
            return;
        }

        AiChatWindow window = _toolWindowManager.ShowOrActivate(
            "chat",
            () => new AiChatWindow(
                _aiClientService,
                _aiSettingsRepository,
                _chatMessageRepository,
                _economyAndTaskService,
                _clock,
                _activeCharacterId,
                BuildAiHouseContext,
                () => _secretStore.HasSecret,
                _audioService is null ? null : (text, ct) => _audioService.SpeakTextAsync(text, ct)));

        AttachChatWindowEvents(window);
    }

    private void AttachChatWindowEvents(AiChatWindow window)
    {
        if (ReferenceEquals(_openChatWindow, window))
        {
            return;
        }

        DetachChatWindowEvents();
        _openChatWindow = window;
        _openChatClosedHandler = (_, _) => DetachChatWindowEvents();
        window.CharacterReplied += OnCharacterAiReplied;
        window.CharacterRepliedFullText += OnCharacterAiRepliedFullText;
        window.Closed += _openChatClosedHandler;
    }

    private void DetachChatWindowEvents()
    {
        if (_openChatWindow is null)
        {
            return;
        }

        AiChatWindow window = _openChatWindow;
        EventHandler? closedHandler = _openChatClosedHandler;
        _openChatWindow = null;
        _openChatClosedHandler = null;

        window.CharacterReplied -= OnCharacterAiReplied;
        window.CharacterRepliedFullText -= OnCharacterAiRepliedFullText;
        if (closedHandler is not null)
        {
            window.Closed -= closedHandler;
        }
    }

    private void OnCharacterAiReplied(object? sender, string summary) =>
        _overlayWindow?.HandleCharacterAiReply(summary);

    private void OnCharacterAiRepliedFullText(object? sender, string fullText)
    {
        if (_audioService is null ||
            !_audioSettings.SoundEnabled ||
            !_audioSettings.AutoSpeakChat ||
            _audioSettings.TtsProvider == TtsProviderKind.Disabled)
        {
            return;
        }

        _ = SpeakChatReplySafelyAsync(fullText);
    }

    private async Task SpeakChatReplySafelyAsync(string text)
    {
        if (_audioService is null)
        {
            return;
        }

        try
        {
            AiResult<bool> result = await _audioService.SpeakTextAsync(text);
            if (!result.IsSuccess && !string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                AppLogger.Warn($"Auto-speak TTS skipped/failed: {result.ErrorMessage}");
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Auto-speak TTS error: {ex.Message}");
        }
    }

    private void OnOverlaySoundToggleRequested(object? sender, EventArgs e)
    {
        _audioSettings = _audioSettings with { SoundEnabled = !_audioSettings.SoundEnabled };
        _audioSettingsRepository?.Save(_audioSettings);
        _audioService?.UpdateSettings(_audioSettings, _aiSettings);
        _overlayWindow?.SetSoundEnabledDisplay(_audioSettings.SoundEnabled);
        _openSettingsWindow?.UpdateSoundEnabledDisplay(_audioSettings.SoundEnabled);
        _overlayWindow?.ShowNotificationBubble(
            _audioSettings.SoundEnabled ? "Suara diaktifkan." : "Suara dibisukan.");
    }

    private void OnOverlayVoiceCueTriggered(object? sender, VoiceCueKind cue) =>
        _audioService?.PlayCue(cue);

    private void OnOverlayUiClickSfxRequested(object? sender, EventArgs e) =>
        _audioService?.PlayUiClickSfx();

    private void OpenSettingsWindow()
    {
        if (_toolWindowManager is null ||
            _aiSettingsRepository is null ||
            _secretStore is null ||
            _aiClientService is null ||
            _overlayWindow is null)
        {
            return;
        }

        SettingsWindow window = _toolWindowManager.ShowOrActivate(
            "settings",
            () => new SettingsWindow(
                _aiSettingsRepository,
                _secretStore,
                _aiClientService,
                _overlayWindow.CurrentScale,
                scale => _overlayWindow?.SetScale(scale),
                () => _overlayWindow?.ResetPosition(),
                _activeCharacterId,
                _charactersDirectory,
                HandleCharacterSelected,
                _audioSettingsRepository,
                _ttsClientService,
                path => _audioService?.PlayFile(path) == true,
                OnAudioSettingsSaved));

        AttachSettingsWindowEvents(window);
    }

    private void OpenShopAndDecorWindow(string initialTab)
    {
        if (_toolWindowManager is null ||
            _shopAndDecorService is null ||
            _decorRepository is null ||
            _engine is null)
        {
            return;
        }

        ShopAndDecorWindow window = _toolWindowManager.ShowOrActivate(
            "shop_decor",
            () => new ShopAndDecorWindow(
                _shopAndDecorService,
                _decorRepository,
                _engine.ActiveViewedRoom,
                OnRoomDecorChanged));

        AttachShopDecorWindowEvents(window);
        window.SelectTab(initialTab);
    }

    private void AttachShopDecorWindowEvents(ShopAndDecorWindow window)
    {
        if (ReferenceEquals(_openShopDecorWindow, window))
        {
            return;
        }

        DetachShopDecorWindowEvents();
        _openShopDecorWindow = window;
        _openShopDecorClosedHandler = (_, _) =>
        {
            DetachShopDecorWindowEvents();
            RefreshOverlayCoinBalance();
        };
        window.ItemPurchased += OnShopItemPurchased;
        window.Closed += _openShopDecorClosedHandler;
    }

    private void DetachShopDecorWindowEvents()
    {
        if (_openShopDecorWindow is null)
        {
            return;
        }

        ShopAndDecorWindow window = _openShopDecorWindow;
        EventHandler? closedHandler = _openShopDecorClosedHandler;
        _openShopDecorWindow = null;
        _openShopDecorClosedHandler = null;

        window.ItemPurchased -= OnShopItemPurchased;
        if (closedHandler is not null)
        {
            window.Closed -= closedHandler;
        }
    }

    private void OnShopItemPurchased(object? sender, ShopItem item)
    {
        RefreshOverlayCoinBalance();
        _overlayWindow?.TriggerCharacterCelebration($"Yey! {item.Name} dibeli!");
        _audioService?.PlayCue(VoiceCueKind.ShopBuy);
    }

    private void RefreshOverlayCoinBalance() =>
        _overlayWindow?.SetCoinBalance(_coinLedgerRepository?.GetBalance() ?? 0);

    private void OnRoomDecorChanged(RoomId room)
    {
        if (_decorRepository is null || _overlayWindow is null)
        {
            return;
        }

        IReadOnlyList<PlacedItem> items = _decorRepository.ListPlacedItems(room);
        _placedDecorCountsByRoom.TryGetValue(room, out int previousCount);
        _placedDecorCountsByRoom[room] = items.Count;
        _overlayWindow.SetRoomDecor(room, items);

        if (items.Count > previousCount && _engine is not null && room == _engine.ActiveViewedRoom)
        {
            _overlayWindow.TriggerCharacterCelebration("Wah, ruangannya makin rapi!");
            _audioService?.PlayCue(VoiceCueKind.DecorPlaced);
        }
    }

    private void LoadInitialActiveCharacter()
    {
        if (_overlayWindow is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_activeCharacterId) ||
            string.Equals(_activeCharacterId, CharacterPackValidator.StarterCharacterId, StringComparison.Ordinal))
        {
            _activeCharacterId = CharacterPackValidator.StarterCharacterId;
            _audioService?.SetCharacterVoiceClips(null);
            return;
        }

        ActiveCharacterSpriteSet? spriteSet = TryLoadCharacterSpriteSet(_activeCharacterId, out LoadedCharacterPackInfo? packInfo, out string? errorMessage);
        if (spriteSet is not null)
        {
            _overlayWindow.SetActiveCharacterSpriteSet(spriteSet);
            _audioService?.SetCharacterVoiceClips(packInfo?.ResolvedVoiceFiles);
            return;
        }

        AppLogger.Warn(
            $"Failed to load saved custom character '{_activeCharacterId}', falling back to starter: {errorMessage}");
        _activeCharacterId = CharacterPackValidator.StarterCharacterId;
        _audioService?.SetCharacterVoiceClips(null);
        _overlayWindow.SetActiveCharacterId(_activeCharacterId);
    }

    private (bool IsSuccess, string? ErrorMessage) HandleCharacterSelected(string characterId)
    {
        if (_overlayWindow is null)
        {
            return (false, "Jendela overlay belum siap.");
        }

        string normalized = string.IsNullOrWhiteSpace(characterId)
            ? CharacterPackValidator.StarterCharacterId
            : characterId.Trim();

        if (string.Equals(normalized, CharacterPackValidator.StarterCharacterId, StringComparison.Ordinal))
        {
            _overlayWindow.SetActiveCharacterSpriteSet(null);
            _audioService?.SetCharacterVoiceClips(null);
            _activeCharacterId = CharacterPackValidator.StarterCharacterId;
            _overlayWindow.SetActiveCharacterId(_activeCharacterId);
            return (true, null);
        }

        ActiveCharacterSpriteSet? spriteSet = TryLoadCharacterSpriteSet(normalized, out LoadedCharacterPackInfo? packInfo, out string? errorMessage);
        if (spriteSet is null)
        {
            return (false, errorMessage ?? $"Gagal memuat paket karakter '{normalized}'.");
        }

        _overlayWindow.SetActiveCharacterSpriteSet(spriteSet);
        _audioService?.SetCharacterVoiceClips(packInfo?.ResolvedVoiceFiles);
        _activeCharacterId = normalized;
        _overlayWindow.SetActiveCharacterId(_activeCharacterId);
        return (true, null);
    }

    private ActiveCharacterSpriteSet? TryLoadCharacterSpriteSet(
        string characterId,
        out LoadedCharacterPackInfo? loadedPack,
        out string? errorMessage)
    {
        loadedPack = null;
        CharacterPackScanResult scanResult = CharacterPackScanner.ScanDirectory(_charactersDirectory);
        LoadedCharacterPackInfo? match = null;

        for (int i = 0; i < scanResult.Packs.Count; i++)
        {
            if (string.Equals(scanResult.Packs[i].Manifest.Id, characterId, StringComparison.Ordinal))
            {
                match = scanResult.Packs[i];
                break;
            }
        }

        if (match is null)
        {
            string? folderError = scanResult.Errors.FirstOrDefault(
                err => err.StartsWith(characterId + ":", StringComparison.OrdinalIgnoreCase));
            errorMessage = folderError ?? $"Paket karakter '{characterId}' tidak ditemukan atau tidak valid.";
            return null;
        }

        loadedPack = match;
        return ActiveCharacterSpriteSet.Load(match, out errorMessage);
    }

    private void AttachSettingsWindowEvents(SettingsWindow window)
    {
        if (ReferenceEquals(_openSettingsWindow, window))
        {
            return;
        }

        DetachSettingsWindowEvents();
        _openSettingsWindow = window;
        _openSettingsClosedHandler = (_, _) => DetachSettingsWindowEvents();
        window.SettingsSaved += OnSettingsSaved;
        window.Closed += _openSettingsClosedHandler;
    }

    private void DetachSettingsWindowEvents()
    {
        if (_openSettingsWindow is null)
        {
            return;
        }

        SettingsWindow window = _openSettingsWindow;
        EventHandler? closedHandler = _openSettingsClosedHandler;
        _openSettingsWindow = null;
        _openSettingsClosedHandler = null;

        window.SettingsSaved -= OnSettingsSaved;
        if (closedHandler is not null)
        {
            window.Closed -= closedHandler;
        }
    }

    private void OnSettingsSaved(object? sender, AiSettings savedSettings)
    {
        _aiSettings = savedSettings;
        _audioService?.UpdateSettings(_audioSettings, _aiSettings);
        _openChatWindow?.RefreshHeaderState();
    }

    private void OnAudioSettingsSaved(AudioSettings savedAudio)
    {
        _audioSettings = savedAudio;
        _audioService?.UpdateSettings(_audioSettings, _aiSettings);
        _overlayWindow?.SetSoundEnabledDisplay(_audioSettings.SoundEnabled);
    }

    private AiHouseContext BuildAiHouseContext() => new(
        LocalNow: _clock?.Now.ToLocalTime() ?? DateTimeOffset.Now,
        CurrentRoom: _engine?.ActiveViewedRoom ?? RoomId.Bedroom,
        FsmState: _engine?.CharacterState ?? CharacterFsmState.Idle,
        Settings: _aiSettings);

    private void OnToggleVisibilityRequested(object? sender, EventArgs e) =>
        _overlayWindow?.ToggleHiddenState();

    private void OnScaleRequested(object? sender, int scale) =>
        _overlayWindow?.SetScale(scale);

    private void OnResetPositionRequested(object? sender, EventArgs e) =>
        _overlayWindow?.ResetPosition();

    private void OnExitRequested(object? sender, EventArgs e)
    {
        if (_isGoodbyeExiting)
        {
            StopGoodbyeTimeoutTimer();
            Shutdown();
            return;
        }

        if (_toolWindowManager is not null && _toolWindowManager.OpenCount > 0)
        {
            if (!_toolWindowManager.TryCloseKey("notes"))
            {
                return;
            }

            _toolWindowManager.CloseAll();
            if (_toolWindowManager.OpenCount > 0)
            {
                return;
            }
        }

        if (_audioService is not null && _audioService.PlayVoiceCueWithCompletedCallback(VoiceCueKind.AppGoodbye, CompleteGoodbyeShutdown))
        {
            _isGoodbyeExiting = true;
            _overlayWindow?.ShowNotificationBubble("Sampai jumpa nanti~");
            _goodbyeTimeoutTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(6)
            };
            _goodbyeTimeoutTimer.Tick += OnGoodbyeTimeoutTick;
            _goodbyeTimeoutTimer.Start();
            return;
        }

        Shutdown();
    }

    private void OnWindowScaleChanged(object? sender, int scale)
    {
        _trayController?.UpdateScale(scale);
        _openSettingsWindow?.UpdateScaleDisplay(scale);
    }

    private void OnWindowHiddenStateChanged(object? sender, bool isHidden) =>
        _trayController?.UpdateHiddenState(isHidden);
}
