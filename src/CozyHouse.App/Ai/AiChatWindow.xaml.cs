using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CozyHouse.App.Overlay;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CozyHouse.App.Ai;

/// <summary>
/// Warm-cozy chat window for conversing with the AI companion and explicitly generating
/// task drafts with a preview/confirmation card before saving to SQLite.
/// </summary>
public partial class AiChatWindow : Window
{
    public const int MaxBubbleLength = 34;

    private const int InitialHistoryLimit = 50;
    private const string RoleUser = "user";
    private const string RoleAssistant = "assistant";
    private const string StatusReadyText = "Siap";
    private const string StatusKeyMissingText = "API key belum diisi";

    private static readonly SolidColorBrush CharacterBubbleBrush = CreateFrozenBrush(0x3B, 0x24, 0x1B);
    private static readonly SolidColorBrush UserBubbleBrush = CreateFrozenBrush(0x4E, 0x30, 0x22);
    private static readonly SolidColorBrush CharacterBorderBrush = CreateFrozenBrush(0x54, 0x35, 0x27);
    private static readonly SolidColorBrush UserBorderBrush = CreateFrozenBrush(0x69, 0x44, 0x31);
    private static readonly SolidColorBrush AccentGoldBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush SuccessSageBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);
    private static readonly SolidColorBrush SuccessSurfaceBrush = CreateFrozenBrush(0x2D, 0x36, 0x28);
    private static readonly SolidColorBrush WarningSurfaceBrush = CreateFrozenBrush(0x3B, 0x24, 0x1B);
    private static readonly SolidColorBrush DangerBrush = CreateFrozenBrush(0x9E, 0x3E, 0x31);
    private static readonly SolidColorBrush DangerSurfaceBrush = CreateFrozenBrush(0x4B, 0x22, 0x1D);
    private static readonly SolidColorBrush TextCreamBrush = CreateFrozenBrush(0xF2, 0xDE, 0xC4);

    private static readonly Thickness CharacterBubbleMargin = new(0, 0, 56, 7);
    private static readonly Thickness UserBubbleMargin = new(56, 0, 0, 7);
    private static readonly CornerRadius CharacterBubbleRadius = new(8, 8, 8, 2);
    private static readonly CornerRadius UserBubbleRadius = new(8, 8, 2, 8);

    private readonly AiClientService _aiClient;
    private readonly AiSettingsRepository _settingsRepo;
    private readonly ChatMessageRepository _chatRepo;
    private readonly EconomyAndTaskService _economyService;
    private readonly IClock _clock;
    private readonly string _activeCharacterId;
    private readonly Func<AiHouseContext> _contextProvider;
    private readonly Func<bool>? _isApiKeyConfigured;
    private readonly Func<string, CancellationToken, Task<AiResult<bool>>>? _speakTextAsync;
    private readonly Action? _openSettings;
    private readonly ObservableCollection<ChatBubbleViewModel> _messages = [];

    private CancellationTokenSource? _activeRequestCts;
    private AiTaskDraft? _pendingTaskDraft;
    private string _characterDisplayName = "Penghuni";
    private bool _isBusy;
    private bool _isClosed;

    public AiChatWindow(
        AiClientService aiClient,
        AiSettingsRepository settingsRepo,
        ChatMessageRepository chatRepo,
        EconomyAndTaskService economyService,
        IClock clock,
        string activeCharacterId,
        Func<AiHouseContext> contextProvider,
        Func<bool>? isApiKeyConfigured = null,
        Func<string, CancellationToken, Task<AiResult<bool>>>? speakTextAsync = null,
        Action? openSettings = null)
    {
        ArgumentNullException.ThrowIfNull(aiClient);
        ArgumentNullException.ThrowIfNull(settingsRepo);
        ArgumentNullException.ThrowIfNull(chatRepo);
        ArgumentNullException.ThrowIfNull(economyService);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeCharacterId);
        ArgumentNullException.ThrowIfNull(contextProvider);

        _aiClient = aiClient;
        _settingsRepo = settingsRepo;
        _chatRepo = chatRepo;
        _economyService = economyService;
        _clock = clock;
        _activeCharacterId = activeCharacterId.Trim();
        _contextProvider = contextProvider;
        _isApiKeyConfigured = isApiKeyConfigured;
        _speakTextAsync = speakTextAsync;
        _openSettings = openSettings;

        InitializeComponent();

        ChatItemsControl.ItemsSource = _messages;
        Loaded += OnWindowLoaded;

        RefreshHeaderState();
        LoadChatHistory();
        UpdateMessagePlaceholder();
    }

    public event EventHandler<string>? CharacterReplied;
    public event EventHandler<string>? CharacterRepliedFullText;

    public void RefreshHeaderState()
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshHeaderState);
            return;
        }

        AiSettings settings = _settingsRepo.Load();
        AiSettings defaults = AiSettings.CreateDefault();
        _characterDisplayName = string.IsNullOrWhiteSpace(settings.CharacterDisplayName)
            ? defaults.CharacterDisplayName
            : settings.CharacterDisplayName.Trim();

        Title = $"Obrolan AI - {_characterDisplayName}";
        CharacterNameText.Text = _characterDisplayName;
        EmptyGreetingText.Text = string.IsNullOrWhiteSpace(settings.Greeting)
            ? defaults.Greeting
            : settings.Greeting.Trim();

        bool isReady = _isApiKeyConfigured?.Invoke() ?? true;

        UpdateApiStatusVisual(isReady);
        RefreshCoinBalance();
        RefreshExistingCharacterLabels();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_isClosed)
        {
            _isClosed = true;
            Loaded -= OnWindowLoaded;
            CancelAndDisposeActiveRequest();
        }

        base.OnClosed(e);
        CharacterReplied = null;
        CharacterRepliedFullText = null;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        ScrollChatToBottom();
        MessageTextBox.Focus();
    }

    private void RefreshCoinBalance()
    {
        int balance = _economyService.GetCoinBalance();
        CoinBalanceText.Text = $"{balance} koin";
    }

    private void UpdateApiStatusVisual(bool isReady)
    {
        if (isReady)
        {
            ApiStatusText.Text = StatusReadyText;
            ApiStatusDot.Fill = SuccessSageBrush;
            OpenSettingsButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            ApiStatusText.Text = StatusKeyMissingText;
            ApiStatusDot.Fill = AccentGoldBrush;
            OpenSettingsButton.Visibility = _openSettings is not null
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void OpenSettingsButton_Click(object sender, RoutedEventArgs e) =>
        _openSettings?.Invoke();

    private void RefreshExistingCharacterLabels()
    {
        for (int i = 0; i < _messages.Count; i++)
        {
            ChatBubbleViewModel item = _messages[i];
            if (!item.IsUser && !string.Equals(item.SenderLabel, _characterDisplayName, StringComparison.Ordinal))
            {
                _messages[i] = item with { SenderLabel = _characterDisplayName };
            }
        }
    }

    private void LoadChatHistory()
    {
        _messages.Clear();
        IReadOnlyList<ChatMessageRecord> recent = _chatRepo.ListRecent(_activeCharacterId, InitialHistoryLimit);

        for (int i = 0; i < recent.Count; i++)
        {
            ChatMessageRecord record = recent[i];
            if (string.IsNullOrWhiteSpace(record.Content))
            {
                continue;
            }

            bool isUser = string.Equals(record.Role, RoleUser, StringComparison.OrdinalIgnoreCase);
            if (!isUser && !string.Equals(record.Role, RoleAssistant, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _messages.Add(CreateBubbleViewModel(isUser, record.Content, record.CreatedAt));
        }

        UpdateEmptyStateVisibility();
        ScrollChatToBottom();
    }

    private ChatBubbleViewModel CreateBubbleViewModel(bool isUser, string content, DateTimeOffset timestamp)
    {
        string senderLabel = isUser ? "Kamu" : _characterDisplayName;
        string timeLabel = timestamp.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

        return new ChatBubbleViewModel(
            IsUser: isUser,
            SenderLabel: senderLabel,
            TimeLabel: timeLabel,
            Content: content,
            Alignment: isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MetaAlignment: isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            BubbleMargin: isUser ? UserBubbleMargin : CharacterBubbleMargin,
            BubbleCornerRadius: isUser ? UserBubbleRadius : CharacterBubbleRadius,
            BubbleBackground: isUser ? UserBubbleBrush : CharacterBubbleBrush,
            BubbleBorder: isUser ? UserBorderBrush : CharacterBorderBrush,
            SenderBrush: isUser ? AccentGoldBrush : SuccessSageBrush,
            SpeakButtonVisibility: !isUser && _speakTextAsync is not null
                ? Visibility.Visible
                : Visibility.Collapsed);
    }

    private void UpdateEmptyStateVisibility()
    {
        EmptyStatePanel.Visibility = _messages.Count == 0 && !_isBusy
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateMessagePlaceholder()
    {
        MessagePlaceholderText.Visibility = string.IsNullOrEmpty(MessageTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ScrollChatToBottom()
    {
        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            () =>
            {
                if (!_isClosed)
                {
                    ChatScrollViewer.ScrollToEnd();
                }
            });
    }

    private void SetBusyState(bool isBusy, string? busyMessage = null)
    {
        _isBusy = isBusy;
        SendButton.IsEnabled = !isBusy;
        GenerateTaskButton.IsEnabled = !isBusy;
        ClearChatButton.IsEnabled = !isBusy;
        SaveTaskButton.IsEnabled = !isBusy;
        CancelTaskButton.IsEnabled = !isBusy;

        if (isBusy)
        {
            BusyIndicatorText.Text = busyMessage ?? "Sedang berpikir...";
            BusyIndicatorBorder.Visibility = Visibility.Visible;
            UpdateEmptyStateVisibility();
            ScrollChatToBottom();
        }
        else
        {
            BusyIndicatorBorder.Visibility = Visibility.Collapsed;
            UpdateEmptyStateVisibility();
        }
    }

    private void ShowBanner(string message, BannerTone tone)
    {
        StatusBannerText.Text = message;

        switch (tone)
        {
            case BannerTone.Success:
                StatusBannerBorder.Background = SuccessSurfaceBrush;
                StatusBannerBorder.BorderBrush = SuccessSageBrush;
                StatusBannerText.Foreground = TextCreamBrush;
                break;

            case BannerTone.Warning:
                StatusBannerBorder.Background = WarningSurfaceBrush;
                StatusBannerBorder.BorderBrush = AccentGoldBrush;
                StatusBannerText.Foreground = AccentGoldBrush;
                break;

            default:
                StatusBannerBorder.Background = DangerSurfaceBrush;
                StatusBannerBorder.BorderBrush = DangerBrush;
                StatusBannerText.Foreground = TextCreamBrush;
                break;
        }

        StatusBannerBorder.Visibility = Visibility.Visible;
    }

    private void HideBanner()
    {
        StatusBannerBorder.Visibility = Visibility.Collapsed;
        StatusBannerText.Text = string.Empty;
    }

    private void ShowTaskPreview(AiTaskDraft draft)
    {
        _pendingTaskDraft = draft;
        PreviewTitleText.Text = draft.Title;

        if (string.IsNullOrWhiteSpace(draft.Description))
        {
            PreviewDescriptionPanel.Visibility = Visibility.Collapsed;
            PreviewDescriptionText.Text = string.Empty;
        }
        else
        {
            PreviewDescriptionText.Text = draft.Description;
            PreviewDescriptionPanel.Visibility = Visibility.Visible;
        }

        PreviewCategoryText.Text = draft.Category;
        PreviewDifficultyText.Text = GetDifficultyLabel(draft.Difficulty);
        PreviewCoinsText.Text = $"+{draft.ClampedCoins} koin";
        TaskPreviewCard.Visibility = Visibility.Visible;
    }

    private void HideTaskPreview()
    {
        _pendingTaskDraft = null;
        TaskPreviewCard.Visibility = Visibility.Collapsed;
    }

    private CancellationTokenSource BeginRequest()
    {
        CancelAndDisposeActiveRequest();
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _activeRequestCts, cts);
        return cts;
    }

    private void EndRequest(CancellationTokenSource cts)
    {
        CancellationTokenSource? winner = Interlocked.CompareExchange(ref _activeRequestCts, null, cts);
        if (ReferenceEquals(winner, cts))
        {
            SafeDisposeCts(cts);
        }
    }

    private void CancelAndDisposeActiveRequest()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _activeRequestCts, null);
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
            // Already disposed elsewhere.
        }

        SafeDisposeCts(cts);
    }

    private static void SafeDisposeCts(CancellationTokenSource cts)
    {
        try
        {
            cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed elsewhere.
        }
    }

    private async Task SendChatMessageAsync()
    {
        if (_isClosed || _isBusy)
        {
            return;
        }

        string userText = MessageTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(userText))
        {
            return;
        }

        HideBanner();

        // Snapshot prior conversation before sending so SendChatAsync
        // does not include the same message twice in the HTTP payload.
        IReadOnlyList<ChatMessageRecord> priorHistory = _chatRepo.ListRecent(
            _activeCharacterId,
            AiClientService.MaxContextMessages);

        DateTimeOffset userTime = _clock.Now;
        ChatBubbleViewModel userBubble = CreateBubbleViewModel(isUser: true, userText, userTime);

        _messages.Add(userBubble);
        MessageTextBox.Clear();
        UpdateMessagePlaceholder();
        UpdateEmptyStateVisibility();
        ScrollChatToBottom();

        CancellationTokenSource cts = BeginRequest();
        SetBusyState(true, "Sedang berpikir...");

        try
        {
            AiHouseContext context = _contextProvider();
            AiResult<string> reply = await _aiClient.SendChatAsync(
                context,
                priorHistory,
                userText,
                cts.Token);

            if (_isClosed)
            {
                return;
            }

            if (reply.IsSuccess && !string.IsNullOrWhiteSpace(reply.Value))
            {
                string replyText = reply.Value.Trim();
                DateTimeOffset replyTime = _clock.Now;
                _chatRepo.Append(_activeCharacterId, RoleUser, userText, userTime);
                _chatRepo.Append(_activeCharacterId, RoleAssistant, replyText, replyTime);

                _messages.Add(CreateBubbleViewModel(isUser: false, replyText, replyTime));
                UpdateEmptyStateVisibility();
                ScrollChatToBottom();
                UpdateApiStatusVisual(_isApiKeyConfigured?.Invoke() ?? true);

                string bubbleSummary = TruncateForBubble(replyText, MaxBubbleLength);
                if (!string.IsNullOrEmpty(bubbleSummary))
                {
                    CharacterReplied?.Invoke(this, bubbleSummary);
                }

                CharacterRepliedFullText?.Invoke(this, replyText);
            }
            else
            {
                RollbackFailedSend(userBubble, userText);
                HandleAiFailure(reply.ErrorMessage, "Tidak dapat menerima balasan dari AI.");
            }
        }
        catch (OperationCanceledException)
        {
            if (!_isClosed)
            {
                RollbackFailedSend(userBubble, userText);
            }
        }
        catch (Exception)
        {
            if (!_isClosed)
            {
                RollbackFailedSend(userBubble, userText);
                ShowBanner("Terjadi kendala saat menghubungi layanan AI. Silakan coba lagi.", BannerTone.Error);
            }
        }
        finally
        {
            EndRequest(cts);
            if (!_isClosed)
            {
                SetBusyState(false);
            }
        }
    }

    private void RollbackFailedSend(ChatBubbleViewModel transientUserBubble, string userText)
    {
        _messages.Remove(transientUserBubble);
        if (string.IsNullOrEmpty(MessageTextBox.Text))
        {
            MessageTextBox.Text = userText;
            MessageTextBox.CaretIndex = userText.Length;
            UpdateMessagePlaceholder();
        }
    }

    private async Task GenerateTaskDraftAsync()
    {
        if (_isClosed || _isBusy)
        {
            return;
        }

        string goalText = MessageTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(goalText))
        {
            ShowBanner(
                "Tulis tujuan atau kegiatan di kotak pesan terlebih dahulu, lalu tekan \"Buat Task\".",
                BannerTone.Warning);
            MessageTextBox.Focus();
            return;
        }

        HideBanner();
        HideTaskPreview();

        CancellationTokenSource cts = BeginRequest();
        SetBusyState(true, "Sedang menyusun draft task...");

        try
        {
            AiHouseContext context = _contextProvider();
            AiResult<AiTaskDraft> result = await _aiClient.GenerateTaskAsync(
                context,
                goalText,
                cts.Token);

            if (_isClosed)
            {
                return;
            }

            if (result.IsSuccess && result.Value is not null)
            {
                UpdateApiStatusVisual(_isApiKeyConfigured?.Invoke() ?? true);
                if (string.Equals(MessageTextBox.Text.Trim(), goalText, StringComparison.Ordinal))
                {
                    MessageTextBox.Clear();
                    UpdateMessagePlaceholder();
                }

                ShowTaskPreview(result.Value);
            }
            else
            {
                HandleAiFailure(result.ErrorMessage, "Gagal membuat draft task dari AI.");
            }
        }
        catch (OperationCanceledException)
        {
            // Window closed or request canceled; nothing to display.
        }
        catch (Exception)
        {
            if (!_isClosed)
            {
                ShowBanner("Terjadi kendala saat membuat draft task. Silakan coba lagi.", BannerTone.Error);
            }
        }
        finally
        {
            EndRequest(cts);
            if (!_isClosed)
            {
                SetBusyState(false);
            }
        }
    }

    private void HandleAiFailure(string? errorMessage, string fallbackMessage)
    {
        string friendlyMessage = string.IsNullOrWhiteSpace(errorMessage)
            ? fallbackMessage
            : errorMessage;

        if (friendlyMessage.Contains("API key belum diatur", StringComparison.OrdinalIgnoreCase)
            || friendlyMessage.Contains("API key belum diisi", StringComparison.OrdinalIgnoreCase))
        {
            UpdateApiStatusVisual(isReady: false);
        }

        ShowBanner(friendlyMessage, BannerTone.Error);
    }

    private static string TruncateForBubble(string text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text) || maxLength <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(text.Length, maxLength + 8));
        bool previousWasSpace = false;

        foreach (char ch in text.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace)
                {
                    sb.Append(' ');
                    previousWasSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                previousWasSpace = false;
            }
        }

        string normalized = sb.ToString().Trim();
        if (normalized.Length <= maxLength)
        {
            return normalized;
        }

        if (maxLength == 1)
        {
            return "…";
        }

        int cutLength = maxLength - 1;
        while (cutLength > 0 && char.IsWhiteSpace(normalized[cutLength - 1]))
        {
            cutLength--;
        }

        if (cutLength > 0 && char.IsHighSurrogate(normalized[cutLength - 1]))
        {
            cutLength--;
        }

        return cutLength == 0
            ? "…"
            : string.Concat(normalized.AsSpan(0, cutLength), "…");
    }

    private static string GetDifficultyLabel(TaskDifficulty difficulty) =>
        difficulty switch
        {
            TaskDifficulty.Easy => "Mudah",
            TaskDifficulty.Medium => "Sedang",
            TaskDifficulty.Hard => "Sulit",
            _ => "Mudah"
        };

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private async void SpeakBubbleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _speakTextAsync is null)
        {
            return;
        }

        if (sender is not System.Windows.Controls.Button { Tag: string text } || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            AiResult<bool> result = await _speakTextAsync(text, CancellationToken.None);
            if (!_isClosed && !result.IsSuccess && !string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                ShowBanner(result.ErrorMessage, BannerTone.Warning);
            }
        }
        catch (Exception)
        {
            if (!_isClosed)
            {
                ShowBanner("Tidak dapat membacakan balasan saat ini.", BannerTone.Warning);
            }
        }
    }

    private void ClearChatButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _isBusy)
        {
            return;
        }

        MessageBoxResult choice = CozyDialogWindow.Show(
            this,
            $"Hapus semua riwayat obrolan dengan {_characterDisplayName}?",
            "Bersihkan Obrolan",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);

        if (choice != MessageBoxResult.Yes)
        {
            return;
        }

        _chatRepo.DeleteForCharacter(_activeCharacterId);
        _messages.Clear();
        HideBanner();
        UpdateEmptyStateVisibility();
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e) =>
        await SendChatMessageAsync();

    private async void GenerateTaskButton_Click(object sender, RoutedEventArgs e) =>
        await GenerateTaskDraftAsync();

    private void SaveTaskButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _isBusy || _pendingTaskDraft is null)
        {
            return;
        }

        AiTaskDraft draft = _pendingTaskDraft;
        TaskItem saved = _economyService.CreateAiTask(
            draft.Title,
            draft.Description,
            draft.Category,
            draft.Difficulty,
            draft.ClampedCoins);

        HideTaskPreview();
        RefreshCoinBalance();
        ShowBanner(
            $"Task disimpan: \"{saved.Title}\" (+{saved.CoinReward} koin saat selesai).",
            BannerTone.Success);
    }

    private void CancelTaskButton_Click(object sender, RoutedEventArgs e) =>
        HideTaskPreview();

    private void DismissBannerButton_Click(object sender, RoutedEventArgs e) =>
        HideBanner();

    private void MessageTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        UpdateMessagePlaceholder();

    private async void MessageTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
        {
            return;
        }

        e.Handled = true;
        if (!_isBusy)
        {
            await SendChatMessageAsync();
        }
    }

    private enum BannerTone
    {
        Error,
        Warning,
        Success
    }

    private sealed record ChatBubbleViewModel(
        bool IsUser,
        string SenderLabel,
        string TimeLabel,
        string Content,
        HorizontalAlignment Alignment,
        HorizontalAlignment MetaAlignment,
        Thickness BubbleMargin,
        CornerRadius BubbleCornerRadius,
        SolidColorBrush BubbleBackground,
        SolidColorBrush BubbleBorder,
        SolidColorBrush SenderBrush,
        Visibility SpeakButtonVisibility);
}
