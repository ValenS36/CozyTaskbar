using System.Diagnostics;
using System.Media;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CozyHouse.App.Overlay;
using CozyHouse.App.Productivity;
using CozyHouse.App.Rendering;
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
    private HouseSceneRenderer? _renderer;
    private OverlayWindow? _overlayWindow;
    private TrayIconController? _trayController;
    private ToolWindowManager? _toolWindowManager;
    private StudyTimerService? _studyTimerService;
    private StudySessionRepository? _studySessionRepository;
    private EconomyAndTaskService? _economyAndTaskService;
    private NotesService? _notesService;
    private BookshelfService? _bookshelfService;
    private IClock? _clock;
    private string? _coversDirectory;
    private DispatcherTimer? _focusTickTimer;
    private bool _cleanedUp;

    static App()
    {
        // Avoid loading Direct3D/GPU shader compiler DLLs for a small pixel-art overlay.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var database = new HouseDatabase(HouseDatabase.GetDefaultDbPath());
            database.Initialize();

            var settingsRepository = new SettingsRepository(database);
            var characterStateRepository = new CharacterStateRepository(database);
            var coinLedgerRepository = new CoinLedgerRepository(database);
            var taskRepository = new TaskRepository(database);
            _studySessionRepository = new StudySessionRepository(database);
            var notesRepository = new NotesRepository(database);
            var booksRepository = new BooksRepository(database);

            var clock = new SystemClock();
            _clock = clock;

            OverlaySettings loadedSettings = settingsRepository.Load();
            CharacterState loadedCharacter = characterStateRepository.Load();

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

            var engine = new HouseStateEngine(
                clock,
                new SystemRandomSource(),
                clampedSettings.StartRoom,
                loadedCharacter);

            _economyAndTaskService = new EconomyAndTaskService(
                database,
                taskRepository,
                coinLedgerRepository,
                clock);
            _studyTimerService = new StudyTimerService(
                clock,
                _studySessionRepository,
                coinLedgerRepository,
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

            _studyTimerService.FocusCompleted += OnStudyFocusCompleted;
            _studyTimerService.BreakCompleted += OnStudyBreakCompleted;

            _renderer = new HouseSceneRenderer();
            _overlayWindow = new OverlayWindow(
                engine,
                _renderer,
                settingsRepository,
                characterStateRepository,
                clampedSettings);
            _trayController = new TrayIconController(clampedSettings.Scale);

            _trayController.ToggleVisibilityRequested += OnToggleVisibilityRequested;
            _trayController.ScaleRequested += OnScaleRequested;
            _trayController.ResetPositionRequested += OnResetPositionRequested;
            _trayController.ExitRequested += OnExitRequested;
            _overlayWindow.ScaleChanged += OnWindowScaleChanged;
            _overlayWindow.HiddenStateChanged += OnWindowHiddenStateChanged;
            _overlayWindow.ToolRequested += OnToolRequested;

            _focusTickTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _focusTickTimer.Tick += OnFocusTimerTick;
            _focusTickTimer.Start();

            MainWindow = _overlayWindow;
            _overlayWindow.Show();
        }
        catch
        {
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

    private void PersistStateSafe()
    {
        try
        {
            _overlayWindow?.SaveState();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Failed to persist state during shutdown: {ex.Message}");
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

        RunCleanupSafe("detach study timer events", () =>
        {
            if (_studyTimerService is not null)
            {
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
            }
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

        RunCleanupSafe("close overlay window", () =>
        {
            if (_overlayWindow is not null)
            {
                _overlayWindow.ScaleChanged -= OnWindowScaleChanged;
                _overlayWindow.HiddenStateChanged -= OnWindowHiddenStateChanged;
                _overlayWindow.AllowClose();
                _overlayWindow.Close();
                _overlayWindow = null;
            }
        });

        RunCleanupSafe("dispose renderer", () =>
        {
            _renderer?.Dispose();
            _renderer = null;
        });
    }

    private static void RunCleanupSafe(string stepName, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Cleanup step '{stepName}' failed: {ex.Message}");
        }
    }

    private void OnFocusTimerTick(object? sender, EventArgs e) =>
        _studyTimerService?.Tick();

    private void OnStudyFocusCompleted(object? sender, StudySessionRecord record)
    {
        string message = record.CoinsEarned > 0
            ? $"Sesi fokus selesai! +{record.CoinsEarned} koin."
            : "Sesi fokus selesai!";
        _overlayWindow?.ShowNotificationBubble(message);
        PlaySoftNotificationSound();
    }

    private void OnStudyBreakCompleted(object? sender, EventArgs e)
    {
        _overlayWindow?.ShowNotificationBubble("Istirahat selesai, siap fokus!");
        PlaySoftNotificationSound();
    }

    private static void PlaySoftNotificationSound()
    {
        try
        {
            SystemSounds.Asterisk.Play();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Failed to play notification sound: {ex.Message}");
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
                            _clock));
                    window.SelectTab("focus");
                }
                break;
        }
    }

    private void OnToggleVisibilityRequested(object? sender, EventArgs e) =>
        _overlayWindow?.ToggleHiddenState();

    private void OnScaleRequested(object? sender, int scale) =>
        _overlayWindow?.SetScale(scale);

    private void OnResetPositionRequested(object? sender, EventArgs e) =>
        _overlayWindow?.ResetPosition();

    private void OnExitRequested(object? sender, EventArgs e)
    {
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

        Shutdown();
    }

    private void OnWindowScaleChanged(object? sender, int scale) =>
        _trayController?.UpdateScale(scale);

    private void OnWindowHiddenStateChanged(object? sender, bool isHidden) =>
        _trayController?.UpdateHiddenState(isHidden);
}
