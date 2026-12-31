using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CozyHouse.App.Rendering;
using CozyHouse.Core.Characters;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;
using SkiaSharp;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using DomainHitTestResult = CozyHouse.Core.Domain.HitTestResult;
using MouseButton = System.Windows.Input.MouseButton;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseButtonState = System.Windows.Input.MouseButtonState;
using Point = System.Windows.Point;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using Thickness = System.Windows.Thickness;

namespace CozyHouse.App.Overlay;

/// <summary>
/// Frameless, transparent, click-through overlay window hosting the 340x110 pixel canvas
/// and compact dark-walnut HUD bar directly above the Windows taskbar.
/// </summary>
public partial class OverlayWindow : Window
{
    public const double HudHeight = 28;

    private const double SpeechBubbleDurationSeconds = 3.5;
    private const double MaxFrameDeltaSeconds = 0.1;
    private const double AnimTimeWrapSeconds = 3600.0;
    private const double HeadpatStrokeThresholdPx = 24.0;
    private const double HeadpatCooldownSeconds = 4.0;

    private static readonly string[] HeadpatMessages =
    [
        "Hehe, terima kasih~",
        "Nyaman sekali...",
        "Semangat ya hari ini!"
    ];

    private static readonly string[] CharacterClickBubbles =
    [
        "Ya, ada apa?",
        "Ada yang bisa kubantu?",
        "Aku di sini kok~",
        "Eh, kaget! Ada apa?",
        "Panggil saja kapan pun ya."
    ];

    private static readonly double[] IdleVoiceIntervalsSeconds = [85.0, 110.0, 95.0, 125.0];

    private static readonly string[] IdleHumBubbles =
    [
        "Suasana hari ini nyaman sekali~",
        "Tenang dan damai ya...",
        "Di ruangan ini rasanya tenang."
    ];

    private static readonly string[] IdleChatBubbles =
    [
        "Hari ini mau ngapain ya?",
        "Enaknya bikin teh hangat...",
        "Jangan terlalu memaksakan diri ya."
    ];

    private static readonly SolidColorBrush TransparentBrush = CreateFrozenBrush(0, 0, 0, 0);

    private static readonly SolidColorBrush ActiveTabBackgroundBrush = CreateFrozenBrush(0x4E, 0x30, 0x22);
    private static readonly SolidColorBrush InactiveTabBackgroundBrush = CreateFrozenBrush(0x3B, 0x24, 0x1B);
    private static readonly SolidColorBrush OutlineBorderBrush = CreateFrozenBrush(0x1E, 0x13, 0x10);
    private static readonly SolidColorBrush CreamTextBrush = CreateFrozenBrush(0xF2, 0xDE, 0xC4);
    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(0xC8, 0xAE, 0x92);
    private static readonly SolidColorBrush ActiveAccentBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush MorningIconBrush = CreateFrozenBrush(0xF6, 0xC8, 0x6E);
    private static readonly SolidColorBrush DayIconBrush = CreateFrozenBrush(0xFF, 0xD8, 0x6B);
    private static readonly SolidColorBrush EveningIconBrush = CreateFrozenBrush(0xF0, 0x93, 0x59);
    private static readonly SolidColorBrush NightIconBrush = CreateFrozenBrush(0xC8, 0xD8, 0xF5);
    private static readonly Geometry MorningSunGeometry = CreateFrozenGeometry(
        "M 1.5,9.5 L 10.5,9.5 M 3.2,9.5 A 2.8,2.8 0 0 1 8.8,9.5 M 6,2.2 L 6,4.2 M 2.4,4.4 L 3.7,5.7 M 9.6,4.4 L 8.3,5.7");
    private static readonly Geometry DaySunGeometry = CreateFrozenGeometry(
        "M 6,3.5 A 2.5,2.5 0 1 1 5.99,3.5 M 6,1 L 6,2.2 M 6,9.8 L 6,11 M 1,6 L 2.2,6 M 9.8,6 L 11,6 M 2.4,2.4 L 3.3,3.3 M 8.7,8.7 L 9.6,9.6 M 9.6,2.4 L 8.7,3.3 M 3.3,8.7 L 2.4,9.6");
    private static readonly Geometry EveningSunsetGeometry = CreateFrozenGeometry(
        "M 1.5,8.2 L 10.5,8.2 M 3.2,8.2 A 2.8,2.8 0 0 1 8.8,8.2 M 3.2,10.2 L 8.8,10.2 M 6,2.2 L 6,3.8 M 2.6,4.2 L 3.7,5.3 M 9.4,4.2 L 8.3,5.3");
    private static readonly Geometry NightMoonGeometry = CreateFrozenGeometry(
        "M 7.8,1.8 A 4.3,4.3 0 1 0 10.2,8.6 A 3.4,3.4 0 1 1 7.8,1.8 Z");
    private static readonly Geometry SoundOnGeometry = CreateFrozenGeometry(
        "M 1.5,4.5 L 3.8,4.5 L 6.5,2.2 L 6.5,9.8 L 3.8,7.5 L 1.5,7.5 Z M 8.3,4.1 A 2.8,2.8 0 0 1 8.3,7.9 M 9.8,2.5 A 4.8,4.8 0 0 1 9.8,9.5");
    private static readonly Geometry SoundOffGeometry = CreateFrozenGeometry(
        "M 1.5,4.5 L 3.8,4.5 L 6.5,2.2 L 6.5,9.8 L 3.8,7.5 L 1.5,7.5 Z M 8.2,4.1 L 11,7.9 M 11,4.1 L 8.2,7.9");

    private readonly HouseStateEngine _engine;
    private readonly HouseSceneRenderer _renderer;
    private readonly SettingsRepository _settingsRepository;
    private readonly CharacterStateRepository _characterStateRepository;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _interactionStopwatch = Stopwatch.StartNew();
    private readonly Dictionary<RoomId, IReadOnlyList<PlacedItem>> _placedItemsByRoom = new();

    private OverlaySettings _settings;
    private ActiveCharacterSpriteSet? _activeSpriteSet;
    private int _currentScale;
    private int _currentTargetFps = -1;
    private long _lastTickTimestamp;
    private double _animTimeSeconds;
    private bool _isHidden;
    private bool _isClosed;
    private bool _allowClose;
    private RoomId _lastObservedCharacterRoom;
    private string? _speechBubbleText;
    private double _speechBubbleRemainingSeconds;
    private bool _isInteractiveMode;
    private bool _isSoundEnabled = true;
    private string _ambientMode = AudioSettings.DefaultAmbientMode;
    private string? _guestVisitorName;
    private int _coinBalance;
    private long _lastClockMinuteKey = -1;
    private long _hamburgerPopupClosedTimestamp;
    private double? _lastHeadpatCursorX;
    private double _headpatAccumulatedDistance;
    private double _headpatCooldownRemaining;
    private int _headpatMessageIndex;
    private int _characterClickCount;
    private double _idleVoiceElapsedSeconds;
    private int _idleVoiceStepIndex;

    public OverlayWindow(
        HouseStateEngine engine,
        HouseSceneRenderer renderer,
        SettingsRepository settingsRepository,
        CharacterStateRepository characterStateRepository,
        OverlaySettings initialSettings,
        bool initialSoundEnabled = true,
        int initialCoinBalance = 0,
        string? initialAmbientMode = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(settingsRepository);
        ArgumentNullException.ThrowIfNull(characterStateRepository);
        ArgumentNullException.ThrowIfNull(initialSettings);

        InitializeComponent();

        _engine = engine;
        _renderer = renderer;
        _settingsRepository = settingsRepository;
        _characterStateRepository = characterStateRepository;
        _settings = initialSettings;
        _currentScale = ScreenBoundsClamp.NormalizeScale(initialSettings.Scale);
        _lastObservedCharacterRoom = _engine.CharacterRoom;

        _timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _timer.Tick += OnRenderTimerTick;

        ApplyWindowDimensionsAndHudLayout(_currentScale);
        ScreenPoint startPos = ResolveInitialPosition(initialSettings);
        Left = startPos.X;
        Top = startPos.Y;
        _settings = _settings with
        {
            WindowX = startPos.X,
            WindowY = startPos.Y,
            Scale = _currentScale,
            StartRoom = _engine.ActiveViewedRoom
        };

        _isSoundEnabled = initialSoundEnabled;
        _ambientMode = AudioSettings.NormalizeAmbientMode(initialAmbientMode);
        _coinBalance = Math.Max(0, initialCoinBalance);
        UpdateRoomTabsUi();
        UpdateInteractiveButtonUi();
        UpdateSoundButtonUi();
        UpdateAmbientButtonUi();
        UpdateCoinBalanceDisplay();
        UpdateClockDisplay(force: true);
        RenderCurrentFrame();

        Loaded += OnWindowLoaded;
        Closed += OnWindowClosed;
    }

    public event EventHandler<int>? ScaleChanged;
    public event EventHandler<bool>? HiddenStateChanged;
    public event EventHandler<string>? ToolRequested;
    public event EventHandler? SoundToggleRequested;
    public event EventHandler? AmbientCycleRequested;
    public event EventHandler<VoiceCueKind>? VoiceCueTriggered;
    public event EventHandler? UiClickSfxRequested;
    public event EventHandler? HeadpatTriggered;

    private Func<VoiceCueKind, string?>? _voiceCueSubtitleHandler;

    public void SetVoiceCueHandler(Func<VoiceCueKind, string?>? handler) =>
        _voiceCueSubtitleHandler = handler;

    public void SetAmbientModeDisplay(string? mode)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetAmbientModeDisplay(mode));
            return;
        }

        _ambientMode = AudioSettings.NormalizeAmbientMode(mode);
        UpdateAmbientButtonUi();
    }

    public void SetActiveGuestVisitor(string? guestName, string? note = null)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetActiveGuestVisitor(guestName, note));
            return;
        }

        string? normalized = string.IsNullOrWhiteSpace(guestName) ? null : guestName.Trim();
        _guestVisitorName = normalized;

        if (normalized is not null)
        {
            string bubble = string.IsNullOrWhiteSpace(note)
                ? $"{normalized} datang berkunjung~"
                : $"{normalized}: {note.Trim()}";
            ShowNotificationBubble(TruncateForBubble(bubble));
        }
        else if (!_isHidden)
        {
            RegisterInteraction();
            RenderCurrentFrame();
        }
    }

    public void SetSoundEnabledDisplay(bool enabled)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetSoundEnabledDisplay(enabled));
            return;
        }

        _isSoundEnabled = enabled;
        UpdateSoundButtonUi();
    }

    public void SetCoinBalance(int balance)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetCoinBalance(balance));
            return;
        }

        _coinBalance = Math.Max(0, balance);
        UpdateCoinBalanceDisplay();
    }

    public bool IsHidden => _isHidden;
    public int CurrentScale => _currentScale;

    public void SetScale(int scale)
    {
        int normalized = ScreenBoundsClamp.NormalizeScale(scale);
        _currentScale = normalized;

        ApplyWindowDimensionsAndHudLayout(normalized);
        ScreenPoint clamped = ScreenBoundsClamp.ClampToWorkArea(
            new ScreenPoint(Left, Top),
            GetCurrentMonitorWorkArea(),
            _currentScale,
            HudHeight);
        Left = clamped.X;
        Top = clamped.Y;

        _settings = _settings with
        {
            WindowX = clamped.X,
            WindowY = clamped.Y,
            Scale = _currentScale
        };
        _settingsRepository.Save(_settings);

        RegisterInteraction();
        RenderCurrentFrame();
        ScaleChanged?.Invoke(this, _currentScale);
    }

    public void ResetPosition()
    {
        ScreenPoint pos = ScreenBoundsClamp.GetDefaultAboveTaskbarPosition(
            GetCurrentMonitorWorkArea(),
            _currentScale,
            HudHeight);
        Left = pos.X;
        Top = pos.Y;

        _settings = _settings with
        {
            WindowX = pos.X,
            WindowY = pos.Y,
            HasSavedPosition = false,
            Scale = _currentScale
        };
        _settingsRepository.Save(_settings);

        if (_isHidden)
        {
            SetHiddenState(false);
        }
        else
        {
            RegisterInteraction();
            RenderCurrentFrame();
        }
    }

    public void ToggleHiddenState() => SetHiddenState(!_isHidden);

    public void SetHiddenState(bool hidden)
    {
        if (_isClosed)
        {
            return;
        }

        if (_isHidden == hidden)
        {
            if (!hidden && !IsVisible)
            {
                Show();
                Activate();
            }

            return;
        }

        _isHidden = hidden;
        if (hidden)
        {
            HamburgerPopup.IsOpen = false;
            _timer.Stop();
            _currentTargetFps = 0;
            Hide();
        }
        else
        {
            _lastTickTimestamp = Stopwatch.GetTimestamp();
            RegisterInteraction();
            UpdateRoomTabsUi();
            UpdateClockDisplay(force: true);
            Show();
            Activate();
            RenderCurrentFrame();
            UpdateTimerInterval();
            _timer.Start();
        }

        HiddenStateChanged?.Invoke(this, hidden);
    }

    public void SetCharacterFocusMode(bool active)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetCharacterFocusMode(active));
            return;
        }

        _engine.SetFocusMode(active);
        _lastObservedCharacterRoom = _engine.CharacterRoom;
        UpdateRoomTabsUi();

        if (!_isHidden)
        {
            RegisterInteraction();
            RenderCurrentFrame();
        }
    }

    public void ShowNotificationBubble(string message)
    {
        if (_isClosed || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ShowNotificationBubble(message));
            return;
        }

        _speechBubbleText = message;
        _speechBubbleRemainingSeconds = SpeechBubbleDurationSeconds;

        if (!_isHidden)
        {
            RegisterInteraction();
            RenderCurrentFrame();
        }
    }

    public void HandleCharacterAiReply(string summary)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => HandleCharacterAiReply(summary));
            return;
        }

        _engine.HandleCharacterClicked();
        string truncated = TruncateForBubble(summary);
        if (!string.IsNullOrEmpty(truncated))
        {
            ShowNotificationBubble(truncated);
        }
        else if (!_isHidden)
        {
            RegisterInteraction();
            RenderCurrentFrame();
        }
    }

    public void SetRoomDecor(RoomId roomId, IReadOnlyList<PlacedItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetRoomDecor(roomId, items));
            return;
        }

        _placedItemsByRoom[roomId] = items;

        if (!_isHidden && roomId == _engine.ActiveViewedRoom)
        {
            RegisterInteraction();
            RenderCurrentFrame();
        }
    }

    public void SetActiveCharacterSpriteSet(ActiveCharacterSpriteSet? spriteSet)
    {
        if (_isClosed)
        {
            spriteSet?.Dispose();
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetActiveCharacterSpriteSet(spriteSet));
            return;
        }

        ActiveCharacterSpriteSet? previous = _activeSpriteSet;
        if (ReferenceEquals(previous, spriteSet))
        {
            return;
        }

        _activeSpriteSet = spriteSet;
        previous?.Dispose();

        if (!_isHidden)
        {
            RegisterInteraction();
            RenderCurrentFrame();
        }
    }

    public void SetActiveCharacterId(string characterId)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetActiveCharacterId(characterId));
            return;
        }

        string normalized = string.IsNullOrWhiteSpace(characterId)
            ? CharacterPackValidator.StarterCharacterId
            : characterId.Trim();

        _settings = _settings with { ActiveCharacterId = normalized };
        _settingsRepository.Save(_settings);

        CharacterState snapshot = _engine.CaptureCharacterState(normalized);
        _characterStateRepository.Save(snapshot);
    }

    internal void DisposeActiveCharacterSpriteSet()
    {
        ActiveCharacterSpriteSet? previous = _activeSpriteSet;
        _activeSpriteSet = null;
        previous?.Dispose();
    }

    public void AllowClose() => _allowClose = true;

    public void SaveState()
    {
        PersistCurrentSettings();
        CharacterState snapshot = _engine.CaptureCharacterState(_settings.ActiveCharacterId);
        _characterStateRepository.Save(snapshot);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_isClosed)
        {
            return;
        }

        ApplyWindowDimensionsAndHudLayout(_currentScale);
        ScreenPoint clamped = ScreenBoundsClamp.ClampToWorkArea(
            new ScreenPoint(Left, Top),
            GetCurrentMonitorWorkArea(newDpi),
            _currentScale,
            HudHeight);
        Left = clamped.X;
        Top = clamped.Y;

        _settings = _settings with
        {
            WindowX = clamped.X,
            WindowY = clamped.Y,
            Scale = _currentScale
        };

        if (!_isHidden)
        {
            RenderCurrentFrame();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            SetHiddenState(true);
            return;
        }

        base.OnClosing(e);
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _isHidden)
        {
            return;
        }

        _lastTickTimestamp = Stopwatch.GetTimestamp();
        RegisterInteraction();
        UpdateTimerInterval();
        _timer.Start();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        _isClosed = true;
        HamburgerPopup.IsOpen = false;
        Loaded -= OnWindowLoaded;
        Closed -= OnWindowClosed;
        _timer.Stop();
        _timer.Tick -= OnRenderTimerTick;
        DisposeActiveCharacterSpriteSet();
        _placedItemsByRoom.Clear();
    }

    private void OnRenderTimerTick(object? sender, EventArgs e)
    {
        if (_isClosed || _isHidden)
        {
            _timer.Stop();
            return;
        }

        long now = Stopwatch.GetTimestamp();
        double rawDelta = (now - _lastTickTimestamp) / (double)Stopwatch.Frequency;
        _lastTickTimestamp = now;
        double deltaSeconds = Math.Clamp(rawDelta, 0.0, MaxFrameDeltaSeconds);
        _animTimeSeconds = (_animTimeSeconds + deltaSeconds) % AnimTimeWrapSeconds;

        if (_speechBubbleRemainingSeconds > 0)
        {
            _speechBubbleRemainingSeconds -= deltaSeconds;
            if (_speechBubbleRemainingSeconds <= 0)
            {
                _speechBubbleRemainingSeconds = 0;
                _speechBubbleText = null;
            }
        }

        _engine.Tick((float)deltaSeconds);

        if (_headpatCooldownRemaining > 0)
        {
            _headpatCooldownRemaining = Math.Max(0, _headpatCooldownRemaining - deltaSeconds);
        }

        if (_engine.CharacterRoom != _lastObservedCharacterRoom)
        {
            _lastObservedCharacterRoom = _engine.CharacterRoom;
            UpdateRoomTabsUi();
        }

        if (_engine.IsCharacterInViewedRoom &&
            _engine.CharacterState is CharacterFsmState.Idle or CharacterFsmState.Walk or CharacterFsmState.Eat or CharacterFsmState.TendGarden &&
            _speechBubbleRemainingSeconds <= 0 &&
            _interactionStopwatch.Elapsed.TotalSeconds >= 20.0)
        {
            _idleVoiceElapsedSeconds += deltaSeconds;
            double threshold = IdleVoiceIntervalsSeconds[_idleVoiceStepIndex % IdleVoiceIntervalsSeconds.Length];
            if (_idleVoiceElapsedSeconds >= threshold)
            {
                _idleVoiceElapsedSeconds = 0;
                bool playHum = _idleVoiceStepIndex % 2 == 0;
                int phraseIdx = _idleVoiceStepIndex / 2;
                _idleVoiceStepIndex++;

                VoiceCueKind idleCue = playHum ? VoiceCueKind.IdleHum : VoiceCueKind.IdleChat;
                string idleBubble = playHum
                    ? IdleHumBubbles[phraseIdx % IdleHumBubbles.Length]
                    : IdleChatBubbles[phraseIdx % IdleChatBubbles.Length];

                string? subtitle = TriggerVoiceCue(idleCue);
                ShowSpeechBubble(!string.IsNullOrWhiteSpace(subtitle) ? subtitle : idleBubble);
            }
        }

        UpdateClockDisplay();
        RenderCurrentFrame();
        UpdateTimerInterval();
    }

    public void TriggerCharacterCelebration(string message)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => TriggerCharacterCelebration(message));
            return;
        }

        _engine.TriggerCelebration();
        if (!string.IsNullOrWhiteSpace(message))
        {
            _speechBubbleText = message;
            _speechBubbleRemainingSeconds = SpeechBubbleDurationSeconds;
        }

        if (!_isHidden)
        {
            RegisterInteraction();
            RenderCurrentFrame();
        }
    }

    private void RenderCurrentFrame()
    {
        _placedItemsByRoom.TryGetValue(_engine.ActiveViewedRoom, out IReadOnlyList<PlacedItem>? placedItems);
        SKBitmap frame = _renderer.RenderFrame(
            _engine,
            _speechBubbleText,
            placedItems,
            _activeSpriteSet,
            _animTimeSeconds,
            DateTime.Now.Hour,
            _guestVisitorName);
        CanvasControl.Present(frame, _currentScale);
    }

    private void RegisterInteraction()
    {
        _idleVoiceElapsedSeconds = 0;
        _interactionStopwatch.Restart();
        if (!_isHidden && !_isClosed)
        {
            UpdateTimerInterval();
        }
    }

    private void UpdateTimerInterval()
    {
        int targetFps = HouseStateEngine.GetTargetFps(_isHidden, _interactionStopwatch.Elapsed.TotalSeconds);
        if (targetFps == _currentTargetFps)
        {
            return;
        }

        _currentTargetFps = targetFps;
        if (targetFps <= 0)
        {
            _timer.Stop();
            return;
        }

        long ticks = Math.Max(1L, (long)Math.Round(TimeSpan.TicksPerSecond / (double)targetFps));
        _timer.Interval = TimeSpan.FromTicks(ticks);
    }

    private void ApplyWindowDimensionsAndHudLayout(int scale)
    {
        var (canvasWidth, canvasHeight) = ScreenBoundsClamp.GetWindowSize(scale);
        Width = canvasWidth;
        Height = canvasHeight + HudHeight;

        bool isCompact = scale == 1;
        double tabFontSize = isCompact ? 8.5 : 10.5;
        Thickness tabPadding = isCompact ? new Thickness(3, 1, 3, 1) : new Thickness(7, 2, 7, 2);
        Thickness tabMargin = isCompact ? new Thickness(0, 0, 1, 0) : new Thickness(0, 0, 2, 0);

        ApplyTabLayout(KitchenTabButton, tabFontSize, tabPadding, tabMargin);
        ApplyTabLayout(LivingTabButton, tabFontSize, tabPadding, tabMargin);
        ApplyTabLayout(BedroomTabButton, tabFontSize, tabPadding, tabMargin);
        ApplyTabLayout(GardenTabButton, tabFontSize, tabPadding, new Thickness(0));

        double leftGutter = HouseStateEngine.RoomLeftX * scale;
        double rightGutter = (ScreenBoundsClamp.VirtualWidth - HouseStateEngine.RoomRightX) * scale;
        double topGutter = HouseStateEngine.RoofTopY * scale;

        HudBar.Margin = new Thickness(leftGutter, 0, rightGutter, 0);

        double insetTop = isCompact ? 5 : 6;
        double insetRight = isCompact ? 4 : 6;
        HamburgerButton.Width = isCompact ? 20 : 26;
        HamburgerButton.Height = isCompact ? 18 : 22;
        HamburgerButton.Margin = new Thickness(0, topGutter + insetTop, rightGutter + insetRight, 0);

        double phaseIconSize = isCompact ? 11 : 12;
        ClockPhaseIconPath.Width = phaseIconSize;
        ClockPhaseIconPath.Height = phaseIconSize;
        ClockPhaseIconPath.Margin = isCompact ? new Thickness(0, 0, 3, 0) : new Thickness(0, 0, 4, 0);

        CoinBadgeBorder.Padding = isCompact ? new Thickness(4, 0, 4, 0) : new Thickness(6, 1, 6, 1);
        CoinBadgeBorder.Margin = isCompact ? new Thickness(0, 0, 4, 0) : new Thickness(0, 0, 6, 0);
        CoinBalanceText.FontSize = isCompact ? 9 : 10.5;
        ClockTimeText.FontSize = isCompact ? 9.5 : 11;

        Visibility dateVisibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
        ClockSeparatorText.Visibility = dateVisibility;
        ClockDateText.Visibility = dateVisibility;

        HudBar.Padding = isCompact ? new Thickness(2, 0, 2, 0) : new Thickness(4, 0, 4, 0);
    }

    private static void ApplyTabLayout(Button button, double fontSize, Thickness padding, Thickness margin)
    {
        button.FontSize = fontSize;
        button.Padding = padding;
        button.Margin = margin;
    }

    private void UpdateRoomTabsUi()
    {
        RoomId viewed = _engine.ActiveViewedRoom;
        RoomId characterRoom = _engine.CharacterRoom;

        ApplyTabVisualState(KitchenTabButton, KitchenDot, RoomId.Kitchen, viewed, characterRoom);
        ApplyTabVisualState(LivingTabButton, LivingDot, RoomId.Living, viewed, characterRoom);
        ApplyTabVisualState(BedroomTabButton, BedroomDot, RoomId.Bedroom, viewed, characterRoom);
        ApplyTabVisualState(GardenTabButton, GardenDot, RoomId.Garden, viewed, characterRoom);
    }

    private static void ApplyTabVisualState(
        Button button,
        FrameworkElement dot,
        RoomId tabRoom,
        RoomId viewedRoom,
        RoomId characterRoom)
    {
        bool isActive = tabRoom == viewedRoom;
        button.Background = isActive ? ActiveTabBackgroundBrush : InactiveTabBackgroundBrush;
        button.BorderBrush = isActive ? ActiveAccentBrush : OutlineBorderBrush;
        button.Foreground = isActive ? ActiveAccentBrush : CreamTextBrush;
        button.FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal;

        dot.Visibility = tabRoom == characterRoom && characterRoom != viewedRoom
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SwitchRoom(RoomId room)
    {
        _engine.SwitchViewedRoom(room);
        _settings = _settings with { StartRoom = room };
        _speechBubbleText = null;
        _speechBubbleRemainingSeconds = 0;

        RegisterInteraction();
        UpdateRoomTabsUi();
        UpdateInteractiveButtonUi();
        RenderCurrentFrame();
    }

    private void ShowSpeechBubble(string message) => ShowNotificationBubble(message);

    private static string TruncateForBubble(string text) =>
        PlaceholderPixelAssets.TruncateSpeechBubbleText(text);

    private void BeginDragMove()
    {
        RegisterInteraction();
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // OS drag loop may decline if the primary mouse button was already released.
        }

        ScreenPoint clamped = ScreenBoundsClamp.ClampToWorkArea(
            new ScreenPoint(Left, Top),
            GetCurrentMonitorWorkArea(),
            _currentScale,
            HudHeight);
        Left = clamped.X;
        Top = clamped.Y;

        _settings = _settings with
        {
            WindowX = clamped.X,
            WindowY = clamped.Y,
            HasSavedPosition = true,
            Scale = _currentScale,
            StartRoom = _engine.ActiveViewedRoom
        };
        _settingsRepository.Save(_settings);
    }

    private void PersistCurrentSettings()
    {
        _settings = _settings with
        {
            WindowX = Left,
            WindowY = Top,
            Scale = _currentScale,
            StartRoom = _engine.ActiveViewedRoom
        };
        _settingsRepository.Save(_settings);
    }

    private ScreenPoint ResolveInitialPosition(OverlaySettings settings)
    {
        if (settings.HasSavedPosition)
        {
            ScreenRect savedMonitorWorkArea = MonitorWorkAreaHelper.GetWorkAreaForPoint(
                settings.WindowX,
                settings.WindowY,
                this);
            return ScreenBoundsClamp.ClampToWorkArea(
                new ScreenPoint(settings.WindowX, settings.WindowY),
                savedMonitorWorkArea,
                _currentScale,
                HudHeight);
        }

        return ScreenBoundsClamp.GetDefaultAboveTaskbarPosition(
            GetCurrentMonitorWorkArea(),
            _currentScale,
            HudHeight);
    }

    private ScreenRect GetCurrentMonitorWorkArea(DpiScale? dpiOverride = null) =>
        MonitorWorkAreaHelper.GetWorkAreaForWindow(this, dpiOverride);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b) =>
        CreateFrozenBrush(255, r, g, b);

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Geometry CreateFrozenGeometry(string pathData)
    {
        Geometry geometry = Geometry.Parse(pathData);
        geometry.Freeze();
        return geometry;
    }

    private void UpdateCoinBalanceDisplay()
    {
        CoinBalanceText.Text = HudClockFormatter.FormatCoins(_coinBalance);
        CoinBadgeBorder.ToolTip = $"Saldo koin: {_coinBalance} koin (klik untuk Shop)";
    }

    private void UpdateClockDisplay(bool force = false)
    {
        HudClockSnapshot snapshot = HudClockFormatter.Format(DateTimeOffset.Now);
        if (!force && snapshot.MinuteKey == _lastClockMinuteKey)
        {
            return;
        }

        _lastClockMinuteKey = snapshot.MinuteKey;
        ApplyClockPhaseIcon(snapshot.Phase);
        ClockTimeText.Text = snapshot.TimeText;
        ClockDateText.Text = snapshot.ShortDateText;
        ClockInfoPanel.ToolTip = $"{snapshot.PhaseLabel} • {snapshot.FullDateText} ({snapshot.TimeText}) • Klik untuk Fokus & Tugas";
    }

    private void ApplyClockPhaseIcon(HudTimeOfDayPhase phase)
    {
        switch (phase)
        {
            case HudTimeOfDayPhase.Morning:
                ClockPhaseIconPath.Data = MorningSunGeometry;
                ClockPhaseIconPath.Stroke = MorningIconBrush;
                ClockPhaseIconPath.Fill = TransparentBrush;
                break;

            case HudTimeOfDayPhase.Day:
                ClockPhaseIconPath.Data = DaySunGeometry;
                ClockPhaseIconPath.Stroke = DayIconBrush;
                ClockPhaseIconPath.Fill = TransparentBrush;
                break;

            case HudTimeOfDayPhase.Evening:
                ClockPhaseIconPath.Data = EveningSunsetGeometry;
                ClockPhaseIconPath.Stroke = EveningIconBrush;
                ClockPhaseIconPath.Fill = TransparentBrush;
                break;

            default:
                ClockPhaseIconPath.Data = NightMoonGeometry;
                ClockPhaseIconPath.Stroke = TransparentBrush;
                ClockPhaseIconPath.Fill = NightIconBrush;
                break;
        }
    }

    private void UpdateSoundButtonUi()
    {
        SoundIconPath.Data = _isSoundEnabled ? SoundOnGeometry : SoundOffGeometry;
        SoundMenuButton.Foreground = _isSoundEnabled ? CreamTextBrush : ActiveAccentBrush;
        SoundMenuStatusText.Text = _isSoundEnabled ? "Aktif" : "Dibisukan";
        SoundMenuStatusText.Foreground = _isSoundEnabled ? CreamTextBrush : ActiveAccentBrush;
    }

    private void UpdateAmbientButtonUi()
    {
        (string label, SolidColorBrush fg) = _ambientMode switch
        {
            "rain" => ("Hujan", ActiveAccentBrush),
            "fireplace" => ("Perapian", ActiveAccentBrush),
            _ => ("Mati", MutedTextBrush)
        };
        AmbientMenuStatusText.Text = label;
        AmbientMenuStatusText.Foreground = fg;
        AmbientMenuButton.Foreground = _ambientMode == "off" ? CreamTextBrush : ActiveAccentBrush;
    }

    private string? TriggerVoiceCue(VoiceCueKind cue)
    {
        if (_voiceCueSubtitleHandler is not null)
        {
            return _voiceCueSubtitleHandler(cue);
        }

        VoiceCueTriggered?.Invoke(this, cue);
        return null;
    }

    private static VoiceCueKind GetGreetingCue(int hour) => HudClockFormatter.GetPhase(hour) switch
    {
        HudTimeOfDayPhase.Morning => VoiceCueKind.GreetMorning,
        HudTimeOfDayPhase.Day => VoiceCueKind.GreetAfternoon,
        HudTimeOfDayPhase.Evening => VoiceCueKind.GreetEvening,
        _ => VoiceCueKind.GreetNight
    };

    private static VoiceCueKind MapActivityToCue(CharacterFsmState activity) => activity switch
    {
        CharacterFsmState.Cook => VoiceCueKind.Cook,
        CharacterFsmState.Eat => VoiceCueKind.Eat,
        CharacterFsmState.Study => VoiceCueKind.Study,
        CharacterFsmState.Sleep => VoiceCueKind.Sleep,
        CharacterFsmState.TendGarden => VoiceCueKind.TendGarden,
        _ => VoiceCueKind.Click
    };

    private void UpdateInteractiveButtonUi()
    {
        HamburgerInteractiveDot.Visibility = _isInteractiveMode ? Visibility.Visible : Visibility.Collapsed;
        InteractiveMenuButton.Foreground = _isInteractiveMode ? ActiveAccentBrush : CreamTextBrush;
        InteractiveMenuStatusText.Text = _isInteractiveMode ? "Aktif" : "Mati";
        InteractiveMenuStatusText.Foreground = _isInteractiveMode ? ActiveAccentBrush : MutedTextBrush;
    }

    private static string GetTimeOfDayGreeting(int hour) => HudClockFormatter.GetPhase(hour) switch
    {
        HudTimeOfDayPhase.Morning => "Selamat pagi! Semangat hari ini.",
        HudTimeOfDayPhase.Day => "Selamat siang! Jangan lupa makan.",
        HudTimeOfDayPhase.Evening => "Selamat sore! Waktunya teh hangat.",
        _ => hour is >= 18 and <= 21
            ? "Selamat malam! Bagaimana harimu?"
            : "Sudah larut, yuk istirahat."
    };

    private void ResetHeadpatTracking()
    {
        _lastHeadpatCursorX = null;
        _headpatAccumulatedDistance = 0;
    }

    private void CanvasControl_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isInteractiveMode || _isHidden || _isClosed || !_engine.IsCharacterInViewedRoom)
        {
            return;
        }

        Point pt = e.GetPosition(CanvasControl);
        ScreenPoint v = ScreenBoundsClamp.ScreenToVirtual(pt.X, pt.Y, _currentScale);

        if (Math.Abs(v.X - _engine.CharacterPosX) <= 70.0)
        {
            _engine.LookToward((float)v.X);
        }

        if (_engine.IsPointInHeadZone(pt.X, pt.Y, _currentScale))
        {
            if (_lastHeadpatCursorX is { } prevX)
            {
                _headpatAccumulatedDistance += Math.Abs(v.X - prevX);
            }

            _lastHeadpatCursorX = v.X;
            if (_headpatAccumulatedDistance >= HeadpatStrokeThresholdPx && _headpatCooldownRemaining <= 0)
            {
                ResetHeadpatTracking();
                _headpatCooldownRemaining = HeadpatCooldownSeconds;
                _engine.TriggerHeadpat();
                string message = HeadpatMessages[_headpatMessageIndex % HeadpatMessages.Length];
                _headpatMessageIndex++;
                RegisterInteraction();
                string? headpatSubtitle = TriggerVoiceCue(VoiceCueKind.Headpat);
                ShowSpeechBubble(!string.IsNullOrWhiteSpace(headpatSubtitle) ? headpatSubtitle : message);
                HeadpatTriggered?.Invoke(this, EventArgs.Empty);
            }
        }
        else
        {
            ResetHeadpatTracking();
        }
    }

    private void CanvasControl_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) =>
        ResetHeadpatTracking();

    private void CanvasControl_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        Point clickPoint = e.GetPosition(CanvasControl);
        DomainHitTestResult hit = _engine.HitTest(clickPoint.X, clickPoint.Y, _currentScale);
        switch (hit.Kind)
        {
            case HitTargetKind.Character:
                _engine.HandleCharacterClicked();
                RegisterInteraction();
                if (e.ClickCount >= 2)
                {
                    ToolRequested?.Invoke(this, "chat");
                }
                else
                {
                    if (_engine.LastClickWasWhileSleeping)
                    {
                        string? sleepSub = TriggerVoiceCue(VoiceCueKind.Sleep);
                        ShowSpeechBubble(!string.IsNullOrWhiteSpace(sleepSub) ? sleepSub : "Mmm... masih ngantuk nih...");
                    }
                    else if (_characterClickCount % 3 == 0)
                    {
                        int hour = DateTime.Now.Hour;
                        string? greetSub = TriggerVoiceCue(GetGreetingCue(hour));
                        ShowSpeechBubble(!string.IsNullOrWhiteSpace(greetSub) ? greetSub : GetTimeOfDayGreeting(hour));
                    }
                    else
                    {
                        string bubble = CharacterClickBubbles[_characterClickCount % CharacterClickBubbles.Length];
                        string? clickSub = TriggerVoiceCue(VoiceCueKind.Click);
                        ShowSpeechBubble(!string.IsNullOrWhiteSpace(clickSub) ? clickSub : bubble);
                    }

                    _characterClickCount++;
                }

                e.Handled = true;
                break;

            case HitTargetKind.Furniture:
                if (hit.TargetId is "bookshelf" or "study_desk" or "note_board" or "wall_clock")
                {
                    RegisterInteraction();
                    ToolRequested?.Invoke(this, hit.TargetId);
                    e.Handled = true;
                }
                else if (_isInteractiveMode && TryGetInteractiveFurnitureCommand(hit.TargetId, out RoomId targetRoom, out CharacterFsmState activity, out string bubble))
                {
                    _engine.CommandActivity(targetRoom, activity);
                    _lastObservedCharacterRoom = _engine.CharacterRoom;
                    UpdateRoomTabsUi();
                    RegisterInteraction();
                    string? actSub = TriggerVoiceCue(MapActivityToCue(activity));
                    ShowSpeechBubble(!string.IsNullOrWhiteSpace(actSub) ? actSub : bubble);
                    e.Handled = true;
                }
                else if (!string.IsNullOrWhiteSpace(hit.PlaceholderMessage))
                {
                    RegisterInteraction();
                    ShowSpeechBubble(hit.PlaceholderMessage);
                    e.Handled = true;
                }
                break;

            case HitTargetKind.None:
                if (_isInteractiveMode)
                {
                    ScreenPoint v = ScreenBoundsClamp.ScreenToVirtual(clickPoint.X, clickPoint.Y, _currentScale);
                    if (v.X >= HouseStateEngine.RoomLeftX &&
                        v.X < HouseStateEngine.RoomRightX &&
                        v.Y >= HouseStateEngine.RoofTopY &&
                        v.Y < ScreenBoundsClamp.VirtualHeight)
                    {
                        _engine.CommandWalkTo(_engine.ActiveViewedRoom, (float)v.X);
                        _lastObservedCharacterRoom = _engine.CharacterRoom;
                        UpdateRoomTabsUi();
                        RegisterInteraction();
                        e.Handled = true;
                    }
                }
                break;
        }
    }

    private static bool TryGetInteractiveFurnitureCommand(
        string? targetId,
        out RoomId room,
        out CharacterFsmState activity,
        out string bubbleMessage)
    {
        switch (targetId)
        {
            case "stove":
                room = RoomId.Kitchen;
                activity = CharacterFsmState.Cook;
                bubbleMessage = "Baik, aku masak dulu ya.";
                return true;
            case "dining_table":
                room = RoomId.Kitchen;
                activity = CharacterFsmState.Eat;
                bubbleMessage = "Waktunya minum teh hangat.";
                return true;
            case "sofa":
                room = RoomId.Living;
                activity = CharacterFsmState.Eat;
                bubbleMessage = "Santai sebentar di sofa.";
                return true;
            case "bed":
                room = RoomId.Bedroom;
                activity = CharacterFsmState.Sleep;
                bubbleMessage = "Aku istirahat dulu ya...";
                return true;
            case "garden_plants":
                room = RoomId.Garden;
                activity = CharacterFsmState.TendGarden;
                bubbleMessage = "Ayo siram tanaman taman!";
                return true;
            default:
                room = default;
                activity = default;
                bubbleMessage = string.Empty;
                return false;
        }
    }

    private void HamburgerButton_Click(object sender, RoutedEventArgs e)
    {
        if (HamburgerPopup.IsOpen)
        {
            HamburgerPopup.IsOpen = false;
            return;
        }

        double elapsedMs = (Stopwatch.GetTimestamp() - _hamburgerPopupClosedTimestamp) * 1000.0 / Stopwatch.Frequency;
        if (_hamburgerPopupClosedTimestamp != 0 && elapsedMs < 200.0)
        {
            return;
        }

        RegisterInteraction();
        HamburgerPopup.IsOpen = true;
    }

    private void HamburgerPopup_Closed(object? sender, EventArgs e) =>
        _hamburgerPopupClosedTimestamp = Stopwatch.GetTimestamp();

    private void InteractiveButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        _isInteractiveMode = !_isInteractiveMode;
        ResetHeadpatTracking();
        UpdateInteractiveButtonUi();
        ShowSpeechBubble(_isInteractiveMode ? "Mode interaktif aktif!" : "Mode interaktif dimatikan.");
        UiClickSfxRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SoundButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        RegisterInteraction();
        SoundToggleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void AmbientButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        RegisterInteraction();
        AmbientCycleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void CoinBadgeBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        RegisterInteraction();
        ToolRequested?.Invoke(this, "shop");
    }

    private void ClockInfoPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        RegisterInteraction();
        ToolRequested?.Invoke(this, "focus");
    }

    private void HudBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            e.Handled = true;
            BeginDragMove();
        }
    }

    private void KitchenTabButton_Click(object sender, RoutedEventArgs e) => SwitchRoom(RoomId.Kitchen);
    private void LivingTabButton_Click(object sender, RoutedEventArgs e) => SwitchRoom(RoomId.Living);
    private void BedroomTabButton_Click(object sender, RoutedEventArgs e) => SwitchRoom(RoomId.Bedroom);
    private void GardenTabButton_Click(object sender, RoutedEventArgs e) => SwitchRoom(RoomId.Garden);

    private void FocusButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        RegisterInteraction();
        ToolRequested?.Invoke(this, "focus");
    }

    private void ChatButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        RegisterInteraction();
        ToolRequested?.Invoke(this, "chat");
    }

    private void ShopButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        RegisterInteraction();
        ToolRequested?.Invoke(this, "shop");
    }

    private void DecorButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        RegisterInteraction();
        ToolRequested?.Invoke(this, "decor");
    }

    private void FriendsButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        RegisterInteraction();
        ToolRequested?.Invoke(this, "friends");
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        RegisterInteraction();
        ToolRequested?.Invoke(this, "settings");
    }

    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        HamburgerPopup.IsOpen = false;
        SetHiddenState(true);
    }
}
