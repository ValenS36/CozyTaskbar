using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CozyHouse.App.Overlay;
using CozyHouse.App.Rendering;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;
using WpfApplication = System.Windows.Application;

namespace CozyHouse.App;

/// <summary>
/// Application entry point wiring SQLite persistence, offline simulation,
/// SkiaSharp scene renderer, transparent overlay window, and system tray controller.
/// </summary>
public partial class App : WpfApplication
{
    private HouseSceneRenderer? _renderer;
    private OverlayWindow? _overlayWindow;
    private TrayIconController? _trayController;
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
                new SystemClock(),
                new SystemRandomSource(),
                clampedSettings.StartRoom,
                loadedCharacter);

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
        if (_trayController is not null)
        {
            _trayController.ToggleVisibilityRequested -= OnToggleVisibilityRequested;
            _trayController.ScaleRequested -= OnScaleRequested;
            _trayController.ResetPositionRequested -= OnResetPositionRequested;
            _trayController.ExitRequested -= OnExitRequested;
            _trayController.Dispose();
            _trayController = null;
        }

        if (_overlayWindow is not null)
        {
            _overlayWindow.ScaleChanged -= OnWindowScaleChanged;
            _overlayWindow.HiddenStateChanged -= OnWindowHiddenStateChanged;
            _overlayWindow.AllowClose();
            _overlayWindow.Close();
            _overlayWindow = null;
        }

        _renderer?.Dispose();
        _renderer = null;
    }

    private void OnToggleVisibilityRequested(object? sender, EventArgs e) =>
        _overlayWindow?.ToggleHiddenState();

    private void OnScaleRequested(object? sender, int scale) =>
        _overlayWindow?.SetScale(scale);

    private void OnResetPositionRequested(object? sender, EventArgs e) =>
        _overlayWindow?.ResetPosition();

    private void OnExitRequested(object? sender, EventArgs e) =>
        Shutdown();

    private void OnWindowScaleChanged(object? sender, int scale) =>
        _trayController?.UpdateScale(scale);

    private void OnWindowHiddenStateChanged(object? sender, bool isHidden) =>
        _trayController?.UpdateHiddenState(isHidden);
}
