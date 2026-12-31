using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CozyHouse.App.Overlay;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CozyHouse.App.Productivity;

/// <summary>
/// Dual-tab warm-cozy popup window hosting the offline study timer and manual task list.
/// </summary>
public partial class FocusAndTasksWindow : Window
{
    private const int RecentSessionLimit = 10;

    private static readonly SolidColorBrush SubtleBorderBrush = CreateFrozenBrush(0x54, 0x35, 0x27);
    private static readonly SolidColorBrush TextBrushCream = CreateFrozenBrush(0xF2, 0xDE, 0xC4);
    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(0xB8, 0x98, 0x78);
    private static readonly SolidColorBrush AccentGoldBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush SuccessSageBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);

    private static readonly IReadOnlyList<DifficultyOption> DifficultyOptions =
    [
        new("Mudah", TaskDifficulty.Easy),
        new("Sedang", TaskDifficulty.Medium),
        new("Sulit", TaskDifficulty.Hard)
    ];

    private readonly StudyTimerService _timerService;
    private readonly StudySessionRepository _sessionRepository;
    private readonly EconomyAndTaskService _economyService;
    private readonly CoinLedgerRepository? _coinLedgerRepository;
    private readonly IClock _clock;
    private readonly DispatcherTimer _uiTimer;
    private readonly Dictionary<string, int> _awardedCoinsByTaskId = new(StringComparer.Ordinal);

    private StudyTechnique _selectedTechnique;
    private bool _showAllTasks;
    private string? _statusMessage;
    private bool _isClosed;

    public FocusAndTasksWindow(
        StudyTimerService timerService,
        StudySessionRepository sessionRepository,
        EconomyAndTaskService economyService,
        IClock clock,
        CoinLedgerRepository? coinLedgerRepository = null)
    {
        ArgumentNullException.ThrowIfNull(timerService);
        ArgumentNullException.ThrowIfNull(sessionRepository);
        ArgumentNullException.ThrowIfNull(economyService);
        ArgumentNullException.ThrowIfNull(clock);

        _timerService = timerService;
        _sessionRepository = sessionRepository;
        _economyService = economyService;
        _clock = clock;
        _coinLedgerRepository = coinLedgerRepository;

        InitializeComponent();

        TaskDifficultyComboBox.ItemsSource = DifficultyOptions;
        TaskDifficultyComboBox.SelectedValue = TaskDifficulty.Easy;

        _selectedTechnique = _timerService.GetSnapshot().Technique;

        _uiTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _uiTimer.Tick += OnUiTimerTick;

        _timerService.FocusCompleted += OnFocusCompleted;
        _timerService.BreakCompleted += OnBreakCompleted;
        Loaded += OnWindowLoaded;

        UpdateFilterButtonVisuals();
        RefreshFocusSummary();
        RefreshRecentSessions();
        RefreshTimerUi(_timerService.GetSnapshot());
        RefreshTasksList();
    }

    public event EventHandler<string>? TaskCompleted;

    public void SelectTab(string tabName)
    {
        if (string.IsNullOrWhiteSpace(tabName))
        {
            return;
        }

        string normalized = tabName.Trim();
        if (string.Equals(normalized, "focus", StringComparison.OrdinalIgnoreCase))
        {
            MainTabControl.SelectedItem = FocusTabItem;
            RefreshFocusSummary();
            RefreshRecentSessions();
            RefreshTimerUi(_timerService.GetSnapshot());
        }
        else if (string.Equals(normalized, "tasks", StringComparison.OrdinalIgnoreCase))
        {
            MainTabControl.SelectedItem = TasksTabItem;
            RefreshTasksList();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_isClosed)
        {
            _isClosed = true;
            Loaded -= OnWindowLoaded;
            _uiTimer.Stop();
            _uiTimer.Tick -= OnUiTimerTick;
            _timerService.FocusCompleted -= OnFocusCompleted;
            _timerService.BreakCompleted -= OnBreakCompleted;
        }

        base.OnClosed(e);
        TaskCompleted = null;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        RefreshTimerUi(_timerService.Tick());
        _uiTimer.Start();
    }

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        if (_isClosed)
        {
            _uiTimer.Stop();
            return;
        }

        StudyTimerSnapshot snapshot = _timerService.Tick();
        RefreshTimerUi(snapshot);
    }

    private void OnFocusCompleted(object? sender, StudySessionRecord record)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnFocusCompleted(sender, record));
            return;
        }

        _statusMessage = record.CoinsEarned > 0
            ? $"Selesai: {record.ActualMinutes} mnt (+{record.CoinsEarned} koin)"
            : $"Selesai: {record.ActualMinutes} mnt (0 koin)";

        RefreshFocusSummary();
        RefreshRecentSessions();
        RefreshTimerUi(_timerService.GetSnapshot());
    }

    private void OnBreakCompleted(object? sender, EventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnBreakCompleted(sender, e));
            return;
        }

        _statusMessage = "Istirahat selesai. Siap mulai sesi baru.";
        RefreshTimerUi(_timerService.GetSnapshot());
    }

    private void SelectPreset(StudyTechnique technique)
    {
        StudyTimerSnapshot snapshot = _timerService.GetSnapshot();
        if (snapshot.Phase is not (StudyPhase.Idle or StudyPhase.Completed))
        {
            return;
        }

        _selectedTechnique = technique;
        _statusMessage = null;
        RefreshTimerUi(snapshot);
    }

    private void RefreshFocusSummary()
    {
        int balance = _economyService.GetCoinBalance();
        int todayMinutes = _sessionRepository.GetTotalFocusMinutesToday(_clock.Now);
        (int last7DaysMinutes, int studyStreakDays) = _sessionRepository.GetWeeklyFocusStats(_clock.Now);

        CoinBalanceText.Text = $"{balance} koin";
        TodayFocusMinutesText.Text = $"{todayMinutes} menit";
        WeeklyFocusStatsText.Text = $"{last7DaysMinutes} mnt";
        StudyStreakBadgeText.Text = $"Streak {studyStreakDays} hari";
    }

    private void RefreshRecentSessions()
    {
        IReadOnlyList<StudySessionRecord> sessions = _sessionRepository.ListRecent(RecentSessionLimit);
        var rows = new List<SessionRowViewModel>(sessions.Count);

        for (int i = 0; i < sessions.Count; i++)
        {
            StudySessionRecord session = sessions[i];
            string techniqueLabel = GetTechniqueLabel(session.Technique);
            string timestampLabel = session.StartedAt
                .ToLocalTime()
                .ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
            string durationLabel = $"{session.ActualMinutes} mnt";
            string coinsLabel = session.CoinsEarned > 0
                ? $"+{session.CoinsEarned} koin"
                : "0 koin";
            SolidColorBrush coinsBrush = session.CoinsEarned > 0
                ? AccentGoldBrush
                : MutedTextBrush;

            rows.Add(new SessionRowViewModel(
                techniqueLabel,
                timestampLabel,
                durationLabel,
                coinsLabel,
                coinsBrush));
        }

        RecentSessionsListBox.ItemsSource = rows;
        EmptySessionsText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshTimerUi(StudyTimerSnapshot snapshot)
    {
        bool canSwitchPreset = snapshot.Phase is StudyPhase.Idle or StudyPhase.Completed;
        StudyTechnique highlightedTechnique = canSwitchPreset ? _selectedTechnique : snapshot.Technique;

        UpdatePresetButtonVisual(PresetPomodoroButton, highlightedTechnique == StudyTechnique.Pomodoro, canSwitchPreset);
        UpdatePresetButtonVisual(Preset5217Button, highlightedTechnique == StudyTechnique.Rule5217, canSwitchPreset);
        UpdatePresetButtonVisual(PresetDeepWorkButton, highlightedTechnique == StudyTechnique.DeepWork, canSwitchPreset);
        UpdatePresetButtonVisual(PresetFlowtimeButton, highlightedTechnique == StudyTechnique.Flowtime, canSwitchPreset);

        UpdatePhaseBadge(snapshot.Phase);

        if (snapshot.Phase == StudyPhase.Idle)
        {
            StudyPreset selectedPreset = GetPreset(_selectedTechnique);
            TimeSpan previewDuration = selectedPreset.IsCountUp
                ? TimeSpan.Zero
                : TimeSpan.FromMinutes(selectedPreset.FocusMinutes);
            TimerDisplayText.Text = FormatDuration(previewDuration, roundUpSeconds: false);
            TimerHintText.Text = selectedPreset.IsCountUp
                ? "Flowtime | Stopwatch naik, istirahat = durasi / 5"
                : $"{selectedPreset.DisplayName} | Fokus {selectedPreset.FocusMinutes} mnt, istirahat {selectedPreset.BreakMinutes} mnt";
        }
        else if (snapshot.Phase == StudyPhase.Completed)
        {
            TimerDisplayText.Text = FormatDuration(snapshot.Elapsed, roundUpSeconds: false);
            TimerHintText.Text = _statusMessage ?? "Sesi selesai.";
        }
        else if (snapshot.Phase == StudyPhase.Break)
        {
            TimerDisplayText.Text = FormatDuration(snapshot.Remaining, roundUpSeconds: true);
            TimerHintText.Text = $"Istirahat {snapshot.PlannedBreakMinutes} mnt";
        }
        else if (snapshot.IsCountUp)
        {
            TimerDisplayText.Text = FormatDuration(snapshot.Elapsed, roundUpSeconds: false);
            TimerHintText.Text = snapshot.Phase == StudyPhase.Paused
                ? "Flowtime dijeda. Tekan Lanjut untuk meneruskan."
                : "Flowtime | Berjalan naik (istirahat min. 1 mnt)";
        }
        else
        {
            TimerDisplayText.Text = FormatDuration(snapshot.Remaining, roundUpSeconds: true);
            TimerHintText.Text = snapshot.Phase == StudyPhase.Paused
                ? "Timer dijeda. Tekan Lanjut untuk meneruskan."
                : $"{GetTechniqueLabel(snapshot.Technique)} | Target {snapshot.PlannedFocusMinutes} mnt";
        }

        StartButton.IsEnabled = snapshot.Phase is StudyPhase.Idle or StudyPhase.Completed or StudyPhase.Break;
        StartCustomFocusButton.IsEnabled = canSwitchPreset;
        PauseResumeButton.IsEnabled = snapshot.Phase is StudyPhase.Focus or StudyPhase.Paused;
        PauseResumeButton.Content = snapshot.Phase == StudyPhase.Paused ? "Lanjut" : "Jeda";
        BreakButton.IsEnabled = snapshot.Phase is StudyPhase.Idle or StudyPhase.Completed or StudyPhase.Focus or StudyPhase.Paused;
        StopSaveButton.IsEnabled = snapshot.Phase is StudyPhase.Focus or StudyPhase.Paused;
    }

    private void UpdatePhaseBadge(StudyPhase phase)
    {
        (string label, SolidColorBrush textBrush, SolidColorBrush borderBrush) = phase switch
        {
            StudyPhase.Focus => ("Fokus", AccentGoldBrush, AccentGoldBrush),
            StudyPhase.Paused => ("Dijeda", TextBrushCream, AccentGoldBrush),
            StudyPhase.Break => ("Istirahat", SuccessSageBrush, SuccessSageBrush),
            StudyPhase.Completed => ("Selesai", SuccessSageBrush, SuccessSageBrush),
            _ => ("Siap", MutedTextBrush, SubtleBorderBrush)
        };

        PhaseBadgeText.Text = label;
        PhaseBadgeText.Foreground = textBrush;
        PhaseBadgeBorder.BorderBrush = borderBrush;
    }

    private static void UpdatePresetButtonVisual(Button button, bool isSelected, bool isEnabled)
    {
        button.IsEnabled = isEnabled;
        button.Tag = isSelected ? "Selected" : "Unselected";
    }

    private void RefreshTasksList()
    {
        IReadOnlyList<TaskItem> items = _economyService.ListTasks(includeCompleted: _showAllTasks);
        Dictionary<string, int>? awardedAiCoins = null;
        var rows = new List<TaskRowViewModel>(items.Count);

        for (int i = 0; i < items.Count; i++)
        {
            TaskItem item = items[i];
            bool isCompleted = string.Equals(item.Status, EconomyAndTaskService.StatusCompleted, StringComparison.Ordinal);
            bool hasDescription = !string.IsNullOrWhiteSpace(item.Description);
            bool isAiTask = string.Equals(item.Source, EconomyAndTaskService.SourceAi, StringComparison.OrdinalIgnoreCase);

            int displayCoins;
            if (isCompleted && isAiTask && _coinLedgerRepository is not null)
            {
                awardedAiCoins ??= _coinLedgerRepository.GetAwardedCoinsMap(CoinLedgerRepository.ReasonAiTask);
                displayCoins = awardedAiCoins.GetValueOrDefault(item.Id, 0);
            }
            else
            {
                displayCoins = _awardedCoinsByTaskId.TryGetValue(item.Id, out int awarded)
                    ? awarded
                    : Math.Max(0, item.CoinReward);
            }

            bool showCoins = displayCoins > 0;
            string coinsLabel = isCompleted ? $"+{displayCoins} koin" : $"{displayCoins} koin";

            string difficultyLabel = GetDifficultyLabel(item.Difficulty);
            string sourceLabel = isAiTask ? "AI" : "Manual";
            string metadataLabel = $"{item.Category} | {difficultyLabel} | {sourceLabel}";

            rows.Add(new TaskRowViewModel(
                Id: item.Id,
                Title: item.Title,
                Description: item.Description,
                DescriptionVisibility: hasDescription ? Visibility.Visible : Visibility.Collapsed,
                MetadataLabel: metadataLabel,
                CoinsLabel: coinsLabel,
                CoinsVisibility: showCoins ? Visibility.Visible : Visibility.Collapsed,
                IsCompleted: isCompleted,
                CanComplete: !isCompleted,
                TitleBrush: isCompleted ? MutedTextBrush : TextBrushCream,
                TitleDecorations: isCompleted ? TextDecorations.Strikethrough : null));
        }

        TasksListBox.ItemsSource = rows;
        TasksCountText.Text = _showAllTasks
            ? $"Semua Task ({rows.Count})"
            : $"Task Aktif ({rows.Count})";

        EmptyTasksText.Text = _showAllTasks
            ? "Belum ada task tercatat."
            : "Belum ada task aktif.";
        EmptyTasksText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateFilterButtonVisuals()
    {
        UpdateFilterButtonVisual(FilterActiveButton, isActive: !_showAllTasks);
        UpdateFilterButtonVisual(FilterAllButton, isActive: _showAllTasks);
    }

    private static void UpdateFilterButtonVisual(Button button, bool isActive)
    {
        button.Tag = isActive ? "Selected" : "Unselected";
    }

    private void SubmitNewTask()
    {
        string title = TaskTitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            TaskFormFeedbackText.Text = "Judul task wajib diisi.";
            TaskFormFeedbackText.Visibility = Visibility.Visible;
            TaskTitleTextBox.Focus();
            return;
        }

        string description = TaskDescriptionTextBox.Text.Trim();
        string category = string.IsNullOrWhiteSpace(TaskCategoryTextBox.Text)
            ? "Umum"
            : TaskCategoryTextBox.Text.Trim();
        TaskDifficulty difficulty = TaskDifficultyComboBox.SelectedValue is TaskDifficulty selected
            ? selected
            : TaskDifficulty.Easy;

        _economyService.CreateManualTask(title, description, category, difficulty);

        TaskTitleTextBox.Clear();
        TaskDescriptionTextBox.Clear();
        TaskCategoryTextBox.Text = category;
        TaskFormFeedbackText.Visibility = Visibility.Collapsed;
        TaskTitleTextBox.Focus();

        RefreshTasksList();
    }

    private static string FormatDuration(TimeSpan duration, bool roundUpSeconds)
    {
        if (duration <= TimeSpan.Zero)
        {
            return "00:00";
        }

        long totalSeconds = roundUpSeconds
            ? (long)Math.Ceiling(duration.TotalSeconds)
            : (long)Math.Floor(duration.TotalSeconds);

        long hours = totalSeconds / 3600;
        long minutes = (totalSeconds % 3600) / 60;
        long seconds = totalSeconds % 60;

        if (hours > 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{hours:00}:{minutes:00}:{seconds:00}");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{minutes:00}:{seconds:00}");
    }

    private static StudyPreset GetPreset(StudyTechnique technique)
    {
        IReadOnlyList<StudyPreset> presets = StudyTimerService.Presets;
        for (int i = 0; i < presets.Count; i++)
        {
            if (presets[i].Technique == technique)
            {
                return presets[i];
            }
        }

        return presets[0];
    }

    private static string GetTechniqueLabel(StudyTechnique technique) =>
        technique switch
        {
            StudyTechnique.Pomodoro => "Pomodoro",
            StudyTechnique.Rule5217 => "52/17",
            StudyTechnique.DeepWork => "Deep Work",
            StudyTechnique.Flowtime => "Flowtime",
            _ => "Pomodoro"
        };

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

    private void PresetPomodoroButton_Click(object sender, RoutedEventArgs e) => SelectPreset(StudyTechnique.Pomodoro);
    private void Preset5217Button_Click(object sender, RoutedEventArgs e) => SelectPreset(StudyTechnique.Rule5217);
    private void PresetDeepWorkButton_Click(object sender, RoutedEventArgs e) => SelectPreset(StudyTechnique.DeepWork);
    private void PresetFlowtimeButton_Click(object sender, RoutedEventArgs e) => SelectPreset(StudyTechnique.Flowtime);

    private void StartButton_Click(object sender, RoutedEventArgs e)
    {
        _statusMessage = null;
        _timerService.StartFocus(_selectedTechnique);
        RefreshTimerUi(_timerService.GetSnapshot());
    }

    private void StartCustomFocusButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(CustomFocusMinutesTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int focusMinutes))
        {
            focusMinutes = 25;
        }

        if (!int.TryParse(CustomBreakMinutesTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int breakMinutes))
        {
            breakMinutes = 5;
        }

        focusMinutes = Math.Clamp(focusMinutes, 1, 180);
        breakMinutes = Math.Clamp(breakMinutes, 1, 60);
        CustomFocusMinutesTextBox.Text = focusMinutes.ToString(CultureInfo.InvariantCulture);
        CustomBreakMinutesTextBox.Text = breakMinutes.ToString(CultureInfo.InvariantCulture);

        _statusMessage = null;
        _timerService.StartCustomFocus(focusMinutes, breakMinutes);
        RefreshTimerUi(_timerService.GetSnapshot());
    }

    private void PauseResumeButton_Click(object sender, RoutedEventArgs e)
    {
        StudyTimerSnapshot snapshot = _timerService.GetSnapshot();
        if (snapshot.Phase == StudyPhase.Focus)
        {
            _timerService.Pause();
        }
        else if (snapshot.Phase == StudyPhase.Paused)
        {
            _timerService.Resume();
        }

        RefreshTimerUi(_timerService.GetSnapshot());
    }

    private void BreakButton_Click(object sender, RoutedEventArgs e)
    {
        StudyTimerSnapshot snapshot = _timerService.GetSnapshot();

        if (snapshot.Phase is StudyPhase.Focus or StudyPhase.Paused)
        {
            if (snapshot.IsCountUp)
            {
                StudySessionRecord? saved = _timerService.StopAndSaveFocus();
                _statusMessage = null;
                _timerService.StartBreak();
                if (saved is not null)
                {
                    RefreshFocusSummary();
                    RefreshRecentSessions();
                }
            }
            else
            {
                MessageBoxResult choice = CozyDialogWindow.Show(
                    this,
                    "Sesi fokus belum selesai. Simpan progres sebelum istirahat?",
                    "Mulai Istirahat",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);

                if (choice == MessageBoxResult.Cancel)
                {
                    return;
                }

                if (choice == MessageBoxResult.Yes)
                {
                    StudySessionRecord? saved = _timerService.StopAndSaveFocus();
                    _statusMessage = null;
                    _timerService.StartBreak();
                    if (saved is not null)
                    {
                        RefreshFocusSummary();
                        RefreshRecentSessions();
                    }
                }
                else
                {
                    _statusMessage = null;
                    _timerService.StartBreak();
                }
            }
        }
        else if (snapshot.Phase == StudyPhase.Idle
                 || (snapshot.Phase == StudyPhase.Completed && _selectedTechnique != snapshot.Technique))
        {
            StudyPreset selectedPreset = GetPreset(_selectedTechnique);
            _statusMessage = null;
            _timerService.StartBreak(Math.Max(1, selectedPreset.BreakMinutes));
        }
        else
        {
            _statusMessage = null;
            _timerService.StartBreak();
        }

        RefreshTimerUi(_timerService.GetSnapshot());
    }

    private void StopSaveButton_Click(object sender, RoutedEventArgs e)
    {
        StudySessionRecord? saved = _timerService.StopAndSaveFocus();
        if (saved is null)
        {
            RefreshTimerUi(_timerService.GetSnapshot());
        }
    }

    private void TaskTitleTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SubmitNewTask();
        }
    }

    private void AddTaskButton_Click(object sender, RoutedEventArgs e) => SubmitNewTask();

    private void FilterActiveButton_Click(object sender, RoutedEventArgs e)
    {
        _showAllTasks = false;
        UpdateFilterButtonVisuals();
        RefreshTasksList();
    }

    private void FilterAllButton_Click(object sender, RoutedEventArgs e)
    {
        _showAllTasks = true;
        UpdateFilterButtonVisuals();
        RefreshTasksList();
    }

    private void TaskCompleteCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkBox || checkBox.Tag is not string taskId)
        {
            return;
        }

        int awarded = _economyService.CompleteTask(taskId);
        _awardedCoinsByTaskId[taskId] = awarded;
        if (awarded > 0)
        {
            RefreshFocusSummary();
        }

        TaskCompleted?.Invoke(this, taskId);
        RefreshTasksList();
    }

    private void DeleteTaskButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string taskId)
        {
            return;
        }

        _economyService.DeleteTask(taskId);
        _awardedCoinsByTaskId.Remove(taskId);
        RefreshTasksList();
    }

    private sealed record DifficultyOption(string Label, TaskDifficulty Value);

    private sealed record SessionRowViewModel(
        string TechniqueLabel,
        string TimestampLabel,
        string DurationLabel,
        string CoinsLabel,
        SolidColorBrush CoinsBrush);

    private sealed record TaskRowViewModel(
        string Id,
        string Title,
        string Description,
        Visibility DescriptionVisibility,
        string MetadataLabel,
        string CoinsLabel,
        Visibility CoinsVisibility,
        bool IsCompleted,
        bool CanComplete,
        SolidColorBrush TitleBrush,
        TextDecorationCollection? TitleDecorations);
}
