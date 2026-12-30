using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Characters;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;

namespace CozyHouse.App.Settings;

/// <summary>
/// Settings window for overlay display scale, notification mute, DPAPI-backed cloud AI
/// connection settings, character persona, and read-only local data location.
/// </summary>
public partial class SettingsWindow : Window
{
    private const int MinScale = 1;
    private const int MaxScale = 3;
    private const int MaxTestReplyPreviewLength = 100;

    private const string KeySavedBadgeText = "Tersimpan (terenkripsi DPAPI)";
    private const string KeyMissingBadgeText = "Belum diisi";
    private const string KeyCorruptBadgeText = "File key rusak, simpan ulang";
    private const string StarterDisplayLabel = "Starter (Bawaan)";

    private static readonly SolidColorBrush AccentGoldBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush SuccessSageBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);
    private static readonly SolidColorBrush SuccessSurfaceBrush = CreateFrozenBrush(0x2D, 0x36, 0x28);
    private static readonly SolidColorBrush WarningSurfaceBrush = CreateFrozenBrush(0x3B, 0x24, 0x1B);
    private static readonly SolidColorBrush DangerBrush = CreateFrozenBrush(0x9E, 0x3E, 0x31);
    private static readonly SolidColorBrush DangerSurfaceBrush = CreateFrozenBrush(0x4B, 0x22, 0x1D);
    private static readonly SolidColorBrush BackgroundBrush = CreateFrozenBrush(0x2B, 0x1B, 0x17);
    private static readonly SolidColorBrush SubtleBorderBrush = CreateFrozenBrush(0x54, 0x35, 0x27);
    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(0xB8, 0x98, 0x78);
    private static readonly SolidColorBrush TextCreamBrush = CreateFrozenBrush(0xF2, 0xDE, 0xC4);

    private static readonly ProviderOption[] ProviderOptions =
    [
        new(AiProviderKind.OpenAiCompatible, "OpenAI-compatible"),
        new(AiProviderKind.Gemini, "Gemini")
    ];

    private readonly AiSettingsRepository _aiSettingsRepo;
    private readonly ISecretStore _secretStore;
    private readonly AiClientService _aiClient;
    private readonly Action<int> _onScaleSelected;
    private readonly Action _onResetPosition;
    private readonly string _charactersDirectory;
    private readonly Func<string, (bool IsSuccess, string? ErrorMessage)>? _onCharacterSelected;

    private CancellationTokenSource? _testConnectionCts;
    private IReadOnlyList<CharacterOption> _characterOptions = [];
    private IReadOnlyList<string> _lastCharacterScanErrors = [];
    private string _activeCharacterId;
    private int _currentScale;
    private bool _isTestingConnection;
    private bool _isInitializing;
    private bool _isClosed;

    public SettingsWindow(
        AiSettingsRepository aiSettingsRepo,
        ISecretStore secretStore,
        AiClientService aiClient,
        int currentScale,
        Action<int> onScaleSelected,
        Action onResetPosition,
        string? activeCharacterId = null,
        string? charactersDirectory = null,
        Func<string, (bool IsSuccess, string? ErrorMessage)>? onCharacterSelected = null)
    {
        ArgumentNullException.ThrowIfNull(aiSettingsRepo);
        ArgumentNullException.ThrowIfNull(secretStore);
        ArgumentNullException.ThrowIfNull(aiClient);
        ArgumentNullException.ThrowIfNull(onScaleSelected);
        ArgumentNullException.ThrowIfNull(onResetPosition);

        _aiSettingsRepo = aiSettingsRepo;
        _secretStore = secretStore;
        _aiClient = aiClient;
        _onScaleSelected = onScaleSelected;
        _onResetPosition = onResetPosition;
        _onCharacterSelected = onCharacterSelected;
        _activeCharacterId = string.IsNullOrWhiteSpace(activeCharacterId)
            ? CharacterPackValidator.StarterCharacterId
            : activeCharacterId.Trim();
        _charactersDirectory = ResolveCharactersDirectory(charactersDirectory);
        _currentScale = Math.Clamp(currentScale, MinScale, MaxScale);

        _isInitializing = true;
        InitializeComponent();

        ProviderComboBox.ItemsSource = ProviderOptions;
        DataLocationTextBox.Text = GetDataDirectoryPath();

        LoadCurrentSettings();
        ApplyScaleHighlight(_currentScale);
        RefreshApiKeyStatus();
        UpdateProviderHints();
        ValidateEndpointLive();
        RefreshCharacterPacks(showStatusMessage: false);

        _isInitializing = false;
    }

    public event EventHandler<AiSettings>? SettingsSaved;

    public void UpdateScaleDisplay(int scale)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => UpdateScaleDisplay(scale));
            return;
        }

        _currentScale = Math.Clamp(scale, MinScale, MaxScale);
        ApplyScaleHighlight(_currentScale);
    }

    public void UpdateActiveCharacterDisplay(string characterId)
    {
        if (_isClosed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => UpdateActiveCharacterDisplay(characterId));
            return;
        }

        _activeCharacterId = string.IsNullOrWhiteSpace(characterId)
            ? CharacterPackValidator.StarterCharacterId
            : characterId.Trim();
        RefreshActiveCharacterBadge();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_isClosed)
        {
            _isClosed = true;
            CancelAndDisposeTestRequest();
        }

        base.OnClosed(e);
        SettingsSaved = null;
    }

    private void LoadCurrentSettings()
    {
        AiSettings settings = _aiSettingsRepo.Load();
        ApplySettingsToInputs(settings);
    }

    private void ApplySettingsToInputs(AiSettings settings)
    {
        bool previousInitializing = _isInitializing;
        _isInitializing = true;

        try
        {
            ProviderComboBox.SelectedValue = settings.Provider;
            if (ProviderComboBox.SelectedIndex < 0)
            {
                ProviderComboBox.SelectedIndex = 0;
            }

            EndpointUrlTextBox.Text = settings.EndpointUrl;
            ModelNameTextBox.Text = settings.ModelName;
            CharacterNameTextBox.Text = settings.CharacterDisplayName;
            GreetingTextBox.Text = settings.Greeting;
            SystemPromptTextBox.Text = settings.SystemPrompt;
            MuteNotificationsCheckBox.IsChecked = settings.MuteNotifications;
        }
        finally
        {
            _isInitializing = previousInitializing;
        }
    }

    private void ApplyScaleHighlight(int scale)
    {
        Scale1Button.Tag = scale == 1 ? "Selected" : "Unselected";
        Scale2Button.Tag = scale == 2 ? "Selected" : "Unselected";
        Scale3Button.Tag = scale == 3 ? "Selected" : "Unselected";
    }

    private ApiKeyState GetApiKeyState()
    {
        if (!_secretStore.HasSecret)
        {
            return ApiKeyState.Missing;
        }

        string? loaded = _secretStore.Load();
        return !string.IsNullOrWhiteSpace(loaded)
            ? ApiKeyState.Saved
            : ApiKeyState.Corrupt;
    }

    private void RefreshApiKeyStatus()
    {
        ApiKeyState state = GetApiKeyState();
        switch (state)
        {
            case ApiKeyState.Saved:
                ApiKeyStatusText.Text = KeySavedBadgeText;
                ApiKeyStatusText.Foreground = SuccessSageBrush;
                ApiKeyStatusBadge.Background = SuccessSurfaceBrush;
                ApiKeyStatusBadge.BorderBrush = SuccessSageBrush;
                DeleteKeyButton.IsEnabled = !_isTestingConnection;
                break;

            case ApiKeyState.Corrupt:
                ApiKeyStatusText.Text = KeyCorruptBadgeText;
                ApiKeyStatusText.Foreground = TextCreamBrush;
                ApiKeyStatusBadge.Background = DangerSurfaceBrush;
                ApiKeyStatusBadge.BorderBrush = DangerBrush;
                DeleteKeyButton.IsEnabled = !_isTestingConnection;
                break;

            default:
                ApiKeyStatusText.Text = KeyMissingBadgeText;
                ApiKeyStatusText.Foreground = MutedTextBrush;
                ApiKeyStatusBadge.Background = BackgroundBrush;
                ApiKeyStatusBadge.BorderBrush = SubtleBorderBrush;
                DeleteKeyButton.IsEnabled = false;
                break;
        }
    }

    private AiProviderKind GetSelectedProvider() =>
        ProviderComboBox.SelectedValue is AiProviderKind provider && Enum.IsDefined(provider)
            ? provider
            : AiProviderKind.OpenAiCompatible;

    private void UpdateProviderHints()
    {
        if (GetSelectedProvider() == AiProviderKind.Gemini)
        {
            EndpointHintText.Text = "Contoh: https://generativelanguage.googleapis.com (tanpa ?key=).";
            ModelHintText.Text = "Contoh: gemini-2.5-flash";
        }
        else
        {
            EndpointHintText.Text = "Contoh: https://api.openai.com/v1/chat/completions atau http://localhost:11434/v1/chat/completions.";
            ModelHintText.Text = "Contoh: gpt-4o-mini";
        }
    }

    private bool ValidateEndpointLive()
    {
        bool isValid = TryValidateEndpoint(GetSelectedProvider(), EndpointUrlTextBox.Text, out string? errorMessage);
        if (isValid)
        {
            EndpointErrorBorder.Visibility = Visibility.Collapsed;
            EndpointErrorText.Text = string.Empty;
        }
        else
        {
            EndpointErrorText.Text = errorMessage ?? "Endpoint URL tidak valid.";
            EndpointErrorBorder.Visibility = Visibility.Visible;
        }

        return isValid;
    }

    private static bool TryValidateEndpoint(AiProviderKind provider, string? rawUrl, out string? errorMessage)
    {
        if (!AiSettings.IsValidEndpoint(rawUrl))
        {
            errorMessage = "Endpoint URL wajib memakai https://, atau http:// hanya untuk loopback (localhost, 127.0.0.1, ::1).";
            return false;
        }

        if (provider == AiProviderKind.Gemini)
        {
            var uri = new Uri(rawUrl!.Trim(), UriKind.Absolute);
            if (HasKeyQueryParameter(uri.Query))
            {
                errorMessage = "Jangan menaruh API key (?key=) di URL endpoint Gemini. Hapus parameter key; kunci dikirim lewat header x-goog-api-key.";
                return false;
            }
        }

        errorMessage = null;
        return true;
    }

    private static bool HasKeyQueryParameter(string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return false;
        }

        string trimmed = query.TrimStart('?');
        foreach (string pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eqIndex = pair.IndexOf('=');
            string rawName = eqIndex >= 0 ? pair[..eqIndex] : pair;
            string decodedName = Uri.UnescapeDataString(rawName);
            if (string.Equals(decodedName, "key", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsValidHeaderApiKey(string key)
    {
        if (key.Length == 0)
        {
            return false;
        }

        foreach (char ch in key)
        {
            if (ch <= ' ' || ch > '~')
            {
                return false;
            }
        }

        return true;
    }

    private AiSettings BuildSettingsFromInputs() => new(
        Provider: GetSelectedProvider(),
        EndpointUrl: EndpointUrlTextBox.Text.Trim(),
        ModelName: ModelNameTextBox.Text.Trim(),
        CharacterDisplayName: CharacterNameTextBox.Text.Trim(),
        SystemPrompt: SystemPromptTextBox.Text.Trim(),
        Greeting: GreetingTextBox.Text.Trim(),
        MuteNotifications: MuteNotificationsCheckBox.IsChecked == true);

    private void SetTestingState(bool isTesting)
    {
        _isTestingConnection = isTesting;
        TestConnectionButton.IsEnabled = !isTesting;
        SaveKeyButton.IsEnabled = !isTesting;

        if (isTesting)
        {
            DeleteKeyButton.IsEnabled = false;
        }
        else
        {
            RefreshApiKeyStatus();
        }
    }

    private void ShowConnectionStatus(string message, StatusTone tone)
    {
        ConnectionStatusText.Text = message;
        ApplyToneStyle(ConnectionStatusBorder, ConnectionStatusText, tone);
        ConnectionStatusBorder.Visibility = Visibility.Visible;
    }

    private void ShowBanner(string message, StatusTone tone)
    {
        StatusBannerText.Text = message;
        ApplyToneStyle(StatusBannerBorder, StatusBannerText, tone);
        StatusBannerBorder.Visibility = Visibility.Visible;
    }

    private void HideBanner()
    {
        StatusBannerBorder.Visibility = Visibility.Collapsed;
        StatusBannerText.Text = string.Empty;
    }

    private static void ApplyToneStyle(Border border, TextBlock text, StatusTone tone)
    {
        switch (tone)
        {
            case StatusTone.Success:
                border.Background = SuccessSurfaceBrush;
                border.BorderBrush = SuccessSageBrush;
                text.Foreground = TextCreamBrush;
                break;

            case StatusTone.Warning:
                border.Background = WarningSurfaceBrush;
                border.BorderBrush = AccentGoldBrush;
                text.Foreground = AccentGoldBrush;
                break;

            case StatusTone.Error:
                border.Background = DangerSurfaceBrush;
                border.BorderBrush = DangerBrush;
                text.Foreground = TextCreamBrush;
                break;

            default:
                border.Background = BackgroundBrush;
                border.BorderBrush = SubtleBorderBrush;
                text.Foreground = MutedTextBrush;
                break;
        }
    }

    private CancellationTokenSource BeginTestRequest()
    {
        CancelAndDisposeTestRequest();
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _testConnectionCts, cts);
        return cts;
    }

    private void EndTestRequest(CancellationTokenSource cts)
    {
        CancellationTokenSource? winner = Interlocked.CompareExchange(ref _testConnectionCts, null, cts);
        if (ReferenceEquals(winner, cts))
        {
            SafeDisposeCts(cts);
        }
    }

    private void CancelAndDisposeTestRequest()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _testConnectionCts, null);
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

    private static string GetDataDirectoryPath()
    {
        string? directory = Path.GetDirectoryName(HouseDatabase.GetDefaultDbPath());
        if (!string.IsNullOrWhiteSpace(directory))
        {
            return directory;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozyTaskbarHouse",
            "data");
    }

    private static string FormatReplyPreview(string text)
    {
        string normalized = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length <= MaxTestReplyPreviewLength)
        {
            return normalized;
        }

        int cutLength = MaxTestReplyPreviewLength - 1;
        if (cutLength > 0 && char.IsHighSurrogate(normalized[cutLength - 1]))
        {
            cutLength--;
        }

        return cutLength <= 0
            ? "…"
            : string.Concat(normalized.AsSpan(0, cutLength), "…");
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void Scale1Button_Click(object sender, RoutedEventArgs e) => SelectScale(1);

    private void Scale2Button_Click(object sender, RoutedEventArgs e) => SelectScale(2);

    private void Scale3Button_Click(object sender, RoutedEventArgs e) => SelectScale(3);

    private void SelectScale(int scale)
    {
        if (_isClosed)
        {
            return;
        }

        _currentScale = Math.Clamp(scale, MinScale, MaxScale);
        ApplyScaleHighlight(_currentScale);
        _onScaleSelected(_currentScale);
    }

    private void ResetPositionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        _onResetPosition();
        ShowBanner("Posisi jendela overlay dikembalikan ke atas taskbar.", StatusTone.Info);
    }

    private void ProviderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _isClosed)
        {
            return;
        }

        UpdateProviderHints();
        ValidateEndpointLive();
    }

    private void EndpointUrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing || _isClosed)
        {
            return;
        }

        ValidateEndpointLive();
    }

    private void SaveKeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _isTestingConnection)
        {
            return;
        }

        string rawKey = ApiKeyPasswordBox.Password;
        string trimmedKey = rawKey.Trim();

        if (string.IsNullOrEmpty(trimmedKey))
        {
            ApiKeyPasswordBox.Clear();
            ShowConnectionStatus("API key tidak boleh kosong.", StatusTone.Warning);
            ApiKeyPasswordBox.Focus();
            return;
        }

        if (!IsValidHeaderApiKey(trimmedKey))
        {
            ApiKeyPasswordBox.Clear();
            ShowConnectionStatus(
                "Format API key tidak valid. Pastikan tidak ada spasi, karakter kontrol, atau karakter non-ASCII.",
                StatusTone.Error);
            ApiKeyPasswordBox.Focus();
            return;
        }

        try
        {
            _secretStore.Save(trimmedKey);
            ShowConnectionStatus("API key berhasil disimpan (terenkripsi DPAPI).", StatusTone.Success);
        }
        catch (Exception)
        {
            ShowConnectionStatus(
                "Gagal menyimpan API key terenkripsi. Pastikan folder data dapat ditulis.",
                StatusTone.Error);
        }
        finally
        {
            ApiKeyPasswordBox.Clear();
            RefreshApiKeyStatus();
        }
    }

    private void DeleteKeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _isTestingConnection)
        {
            return;
        }

        if (!_secretStore.HasSecret)
        {
            RefreshApiKeyStatus();
            return;
        }

        MessageBoxResult choice = MessageBox.Show(
            this,
            "Hapus API key yang tersimpan?",
            "Hapus API Key",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);

        if (choice != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _secretStore.Delete();
            ApiKeyPasswordBox.Clear();
            ShowConnectionStatus("API key telah dihapus dari penyimpanan terenkripsi.", StatusTone.Info);
        }
        catch (Exception)
        {
            ShowConnectionStatus(
                "Gagal menghapus file API key. Pastikan file tidak sedang dikunci proses lain.",
                StatusTone.Error);
        }
        finally
        {
            RefreshApiKeyStatus();
        }
    }

    private async void TestConnectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _isTestingConnection)
        {
            return;
        }

        HideBanner();

        AiSettings candidateSettings = BuildSettingsFromInputs();
        if (!TryValidateEndpoint(candidateSettings.Provider, candidateSettings.EndpointUrl, out string? endpointError))
        {
            ValidateEndpointLive();
            ShowConnectionStatus(endpointError ?? "Endpoint URL tidak valid.", StatusTone.Error);
            ShowBanner(endpointError ?? "Endpoint URL tidak valid.", StatusTone.Error);
            EndpointUrlTextBox.Focus();
            return;
        }

        if (ApiKeyPasswordBox.Password.Length > 0)
        {
            ShowConnectionStatus(
                "API key di kotak input belum disimpan. Tekan \"Simpan Key\" terlebih dahulu sebelum menguji koneksi.",
                StatusTone.Warning);
            return;
        }

        ApiKeyState keyState = GetApiKeyState();
        RefreshApiKeyStatus();

        if (keyState == ApiKeyState.Missing)
        {
            ShowConnectionStatus(
                "API key belum disimpan. Isi API key lalu tekan \"Simpan Key\" terlebih dahulu.",
                StatusTone.Warning);
            return;
        }

        if (keyState == ApiKeyState.Corrupt)
        {
            ShowConnectionStatus(
                "File API key rusak atau tidak dapat dibaca. Simpan ulang API key terlebih dahulu.",
                StatusTone.Error);
            return;
        }

        CancellationTokenSource cts = BeginTestRequest();
        SetTestingState(true);
        ShowConnectionStatus("Menguji koneksi ke layanan AI...", StatusTone.Info);

        try
        {
            AiResult<string> result = await _aiClient.TestConnectionAsync(candidateSettings, cts.Token);
            if (_isClosed)
            {
                return;
            }

            if (result.IsSuccess && !string.IsNullOrWhiteSpace(result.Value))
            {
                string preview = FormatReplyPreview(result.Value);
                ShowConnectionStatus($"Koneksi berhasil. Balasan: \"{preview}\"", StatusTone.Success);
            }
            else
            {
                string message = string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "Koneksi ke layanan AI gagal."
                    : result.ErrorMessage;
                ShowConnectionStatus(message, StatusTone.Error);
            }
        }
        catch (OperationCanceledException)
        {
            // Window closed or test canceled; nothing to display.
        }
        catch (Exception)
        {
            if (!_isClosed)
            {
                ShowConnectionStatus("Terjadi kendala saat menguji koneksi AI. Silakan coba lagi.", StatusTone.Error);
            }
        }
        finally
        {
            EndTestRequest(cts);
            if (!_isClosed)
            {
                SetTestingState(false);
            }
        }
    }

    private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        AiSettings candidate = BuildSettingsFromInputs();
        if (!TryValidateEndpoint(candidate.Provider, candidate.EndpointUrl, out string? endpointError))
        {
            ValidateEndpointLive();
            ShowBanner(endpointError ?? "Endpoint URL tidak valid.", StatusTone.Error);
            EndpointUrlTextBox.Focus();
            return;
        }

        try
        {
            _aiSettingsRepo.Save(candidate);
            AiSettings saved = _aiSettingsRepo.Load();
            ApplySettingsToInputs(saved);
            ValidateEndpointLive();
            SettingsSaved?.Invoke(this, saved);

            if (ApiKeyPasswordBox.Password.Length > 0)
            {
                ShowBanner(
                    "Pengaturan disimpan. Catatan: API key di kotak input belum disimpan; tekan \"Simpan Key\" jika ingin memperbaruinya.",
                    StatusTone.Warning);
            }
            else
            {
                ShowBanner("Pengaturan berhasil disimpan.", StatusTone.Success);
            }
        }
        catch (ArgumentException ex)
        {
            ShowBanner(ex.Message, StatusTone.Error);
        }
        catch (Exception)
        {
            ShowBanner("Gagal menyimpan pengaturan. Pastikan database dapat ditulis.", StatusTone.Error);
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void DismissBannerButton_Click(object sender, RoutedEventArgs e) => HideBanner();

    private enum ApiKeyState
    {
        Missing,
        Saved,
        Corrupt
    }

    private enum StatusTone
    {
        Info,
        Success,
        Warning,
        Error
    }

    private static string ResolveCharactersDirectory(string? charactersDirectory)
    {
        string raw = string.IsNullOrWhiteSpace(charactersDirectory)
            ? CharacterPackScanner.GetDefaultCharactersDirectory()
            : charactersDirectory.Trim();

        try
        {
            return Path.GetFullPath(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return raw;
        }
    }

    private void RefreshCharacterPacks(bool showStatusMessage)
    {
        string? previousSelectionId = (CharacterComboBox.SelectedItem as CharacterOption)?.CharacterId;
        CharacterPackScanResult scanResult = CharacterPackScanner.ScanDirectory(_charactersDirectory);
        _lastCharacterScanErrors = scanResult.Errors;

        var options = new List<CharacterOption>(scanResult.Packs.Count + 1)
        {
            new(CharacterPackValidator.StarterCharacterId, StarterDisplayLabel, null)
        };

        for (int i = 0; i < scanResult.Packs.Count; i++)
        {
            LoadedCharacterPackInfo pack = scanResult.Packs[i];
            string label = string.Equals(pack.Manifest.DisplayName, pack.Manifest.Id, StringComparison.OrdinalIgnoreCase)
                ? pack.Manifest.DisplayName
                : $"{pack.Manifest.DisplayName} ({pack.Manifest.Id})";
            options.Add(new CharacterOption(pack.Manifest.Id, label, pack));
        }

        _characterOptions = options;

        bool previousInitializing = _isInitializing;
        _isInitializing = true;
        try
        {
            CharacterComboBox.ItemsSource = options;

            string preferredId = previousSelectionId ?? _activeCharacterId;
            int selectedIndex = FindCharacterOptionIndex(options, preferredId);
            if (selectedIndex < 0)
            {
                selectedIndex = FindCharacterOptionIndex(options, _activeCharacterId);
            }

            CharacterComboBox.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        }
        finally
        {
            _isInitializing = previousInitializing;
        }

        RefreshActiveCharacterBadge();
        UpdateSelectedCharacterDetails();

        if (showStatusMessage)
        {
            if (scanResult.Errors.Count > 0)
            {
                ShowCharacterStatus(
                    $"Daftar diperbarui: {scanResult.Packs.Count} paket valid, {scanResult.Errors.Count} folder bermasalah.",
                    StatusTone.Warning);
            }
            else if (scanResult.Packs.Count == 0)
            {
                ShowCharacterStatus(
                    "Daftar diperbarui. Belum ada paket karakter custom di folder karakter.",
                    StatusTone.Info);
            }
            else
            {
                ShowCharacterStatus(
                    $"Daftar diperbarui: {scanResult.Packs.Count} paket karakter custom ditemukan.",
                    StatusTone.Success);
            }
        }
    }

    private static int FindCharacterOptionIndex(IReadOnlyList<CharacterOption> options, string characterId)
    {
        for (int i = 0; i < options.Count; i++)
        {
            if (string.Equals(options[i].CharacterId, characterId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void RefreshActiveCharacterBadge()
    {
        if (string.Equals(_activeCharacterId, CharacterPackValidator.StarterCharacterId, StringComparison.Ordinal))
        {
            ActiveCharacterBadgeText.Text = $"Aktif: {StarterDisplayLabel}";
            ActiveCharacterBadgeText.Foreground = SuccessSageBrush;
            ActiveCharacterBadge.Background = SuccessSurfaceBrush;
            ActiveCharacterBadge.BorderBrush = SuccessSageBrush;
            return;
        }

        int index = FindCharacterOptionIndex(_characterOptions, _activeCharacterId);
        if (index >= 0 && _characterOptions[index].Pack is { } pack)
        {
            ActiveCharacterBadgeText.Text = $"Aktif: {pack.Manifest.DisplayName}";
            ActiveCharacterBadgeText.Foreground = AccentGoldBrush;
            ActiveCharacterBadge.Background = WarningSurfaceBrush;
            ActiveCharacterBadge.BorderBrush = AccentGoldBrush;
            return;
        }

        ActiveCharacterBadgeText.Text = $"Aktif: {_activeCharacterId} (tidak ditemukan)";
        ActiveCharacterBadgeText.Foreground = TextCreamBrush;
        ActiveCharacterBadge.Background = DangerSurfaceBrush;
        ActiveCharacterBadge.BorderBrush = DangerBrush;
    }

    private void UpdateSelectedCharacterDetails()
    {
        CharacterOption? selected = CharacterComboBox.SelectedItem as CharacterOption;
        if (selected?.Pack is { } pack)
        {
            CharacterPackManifest manifest = pack.Manifest;
            string warningSuffix = pack.Warnings.Count > 0
                ? $" | {pack.Warnings.Count} fallback"
                : string.Empty;
            SelectedCharacterInfoText.Text =
                $"ID: {manifest.Id} | Frame: {manifest.FrameWidth}x{manifest.FrameHeight} px{warningSuffix}";
            ApplyPersonaButton.IsEnabled = true;
        }
        else
        {
            SelectedCharacterInfoText.Text =
                $"Karakter bawaan aplikasi. Taruh paket custom ke: {_charactersDirectory}";
            ApplyPersonaButton.IsEnabled = false;
        }

        UpdateCharacterWarningsPanel(selected);
    }

    private void UpdateCharacterWarningsPanel(CharacterOption? selected)
    {
        var lines = new List<string>();
        bool hasErrors = _lastCharacterScanErrors.Count > 0;
        bool hasWarnings = false;

        if (selected?.Pack is { } selectedPack && selectedPack.Warnings.Count > 0)
        {
            hasWarnings = true;
            for (int i = 0; i < selectedPack.Warnings.Count; i++)
            {
                lines.Add($"[Fallback] {selectedPack.Warnings[i]}");
            }
        }
        else
        {
            for (int i = 0; i < _characterOptions.Count; i++)
            {
                LoadedCharacterPackInfo? pack = _characterOptions[i].Pack;
                if (pack is null || pack.Warnings.Count == 0)
                {
                    continue;
                }

                hasWarnings = true;
                for (int w = 0; w < pack.Warnings.Count; w++)
                {
                    lines.Add($"[Fallback {pack.Manifest.Id}] {pack.Warnings[w]}");
                }
            }
        }

        for (int i = 0; i < _lastCharacterScanErrors.Count; i++)
        {
            lines.Add($"[Error] {_lastCharacterScanErrors[i]}");
        }

        if (lines.Count == 0)
        {
            CharacterWarningsBorder.Visibility = Visibility.Collapsed;
            CharacterWarningsText.Text = string.Empty;
            return;
        }

        CharacterWarningsText.Text = string.Join(Environment.NewLine, lines);
        ApplyToneStyle(
            CharacterWarningsBorder,
            CharacterWarningsText,
            hasErrors ? StatusTone.Error : (hasWarnings ? StatusTone.Warning : StatusTone.Info));
        CharacterWarningsBorder.Visibility = Visibility.Visible;
    }

    private void ShowCharacterStatus(string message, StatusTone tone)
    {
        CharacterStatusText.Text = message;
        ApplyToneStyle(CharacterStatusBorder, CharacterStatusText, tone);
        CharacterStatusBorder.Visibility = Visibility.Visible;
    }

    private void CharacterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _isClosed)
        {
            return;
        }

        UpdateSelectedCharacterDetails();
    }

    private void RefreshCharactersButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        RefreshCharacterPacks(showStatusMessage: true);
    }

    private void OpenCharactersFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_charactersDirectory);
            Process.Start(new ProcessStartInfo(_charactersDirectory)
            {
                UseShellExecute = true
            });
            ShowCharacterStatus("Folder karakter dibuka di Windows Explorer.", StatusTone.Info);
        }
        catch (Exception)
        {
            ShowCharacterStatus(
                "Gagal membuka folder karakter. Pastikan lokasi folder dapat diakses.",
                StatusTone.Error);
        }
    }

    private void ApplyCharacterButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || CharacterComboBox.SelectedItem is not CharacterOption selected)
        {
            return;
        }

        if (_onCharacterSelected is null)
        {
            _activeCharacterId = selected.CharacterId;
            RefreshActiveCharacterBadge();
            ShowCharacterStatus($"Karakter aktif diatur ke {selected.Label}.", StatusTone.Success);
            return;
        }

        bool isSuccess;
        string? errorMessage;
        try
        {
            (isSuccess, errorMessage) = _onCharacterSelected(selected.CharacterId);
        }
        catch (Exception ex)
        {
            isSuccess = false;
            errorMessage = $"Gagal mengganti karakter: {ex.Message}";
        }

        if (isSuccess)
        {
            _activeCharacterId = selected.CharacterId;
            RefreshActiveCharacterBadge();
            ShowCharacterStatus($"Karakter aktif diganti ke {selected.Label}.", StatusTone.Success);
        }
        else
        {
            RefreshActiveCharacterBadge();
            ShowCharacterStatus(
                string.IsNullOrWhiteSpace(errorMessage)
                    ? $"Gagal memuat karakter '{selected.Label}'."
                    : errorMessage,
                StatusTone.Error);
        }
    }

    private void ApplyPersonaButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        if (CharacterComboBox.SelectedItem is not CharacterOption { Pack: { } pack })
        {
            ShowCharacterStatus(
                "Pilih paket karakter custom terlebih dahulu untuk menyalin persona ke AI.",
                StatusTone.Warning);
            return;
        }

        CharacterPackManifest manifest = pack.Manifest;
        var copiedFields = new List<string>(3);

        if (!string.IsNullOrWhiteSpace(manifest.DisplayName))
        {
            CharacterNameTextBox.Text = manifest.DisplayName.Trim();
            copiedFields.Add("Nama");
        }

        if (!string.IsNullOrWhiteSpace(manifest.Persona.Greeting))
        {
            GreetingTextBox.Text = manifest.Persona.Greeting.Trim();
            copiedFields.Add("Sapaan");
        }

        if (!string.IsNullOrWhiteSpace(manifest.Persona.SystemPrompt))
        {
            SystemPromptTextBox.Text = manifest.Persona.SystemPrompt.Trim();
            copiedFields.Add("System Prompt");
        }

        if (copiedFields.Count == 0)
        {
            ShowCharacterStatus(
                "Paket karakter ini belum memiliki data persona untuk disalin.",
                StatusTone.Warning);
            return;
        }

        ShowCharacterStatus(
            $"Persona ({string.Join(", ", copiedFields)}) disalin ke Kepribadian Karakter. Tekan \"Simpan Pengaturan\" untuk menyimpan.",
            StatusTone.Success);
    }

    private sealed record ProviderOption(AiProviderKind Value, string Label);

    private sealed record CharacterOption(
        string CharacterId,
        string Label,
        LoadedCharacterPackInfo? Pack);
}
