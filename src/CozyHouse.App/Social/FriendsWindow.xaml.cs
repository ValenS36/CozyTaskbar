using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CozyHouse.Core.Domain.Social;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Social;

namespace CozyHouse.App.Social;

/// <summary>
/// Dark-walnut opt-in social popup for managing friend codes, room snapshots, and visits.
/// </summary>
public partial class FriendsWindow : Window
{
    private static readonly SolidColorBrush AccentBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush SuccessBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);
    private static readonly SolidColorBrush SuccessSurfaceBrush = CreateFrozenBrush(0x2D, 0x36, 0x28);
    private static readonly SolidColorBrush DangerBrush = CreateFrozenBrush(0x9E, 0x3E, 0x31);
    private static readonly SolidColorBrush DangerSurfaceBrush = CreateFrozenBrush(0x4B, 0x22, 0x1D);
    private static readonly SolidColorBrush MutedBrush = CreateFrozenBrush(0xB8, 0x98, 0x78);
    private static readonly SolidColorBrush SubtleBorderBrush = CreateFrozenBrush(0x54, 0x35, 0x27);
    private static readonly SolidColorBrush BackgroundBrush = CreateFrozenBrush(0x2B, 0x1B, 0x17);

    private readonly SocialRepository _socialRepository;
    private readonly ISocialSyncService _socialSyncService;
    private readonly Func<RoomSnapshot>? _localSnapshotProvider;
    private readonly Func<string>? _activeCharacterIdProvider;
    private readonly ObservableCollection<FriendRowViewModel> _friends = [];
    private readonly ObservableCollection<VisitRowViewModel> _incomingVisits = [];
    private readonly CancellationTokenSource _lifetimeCts = new();
    private bool _isBusy;
    private bool _isClosed;

    public event Action<RoomSnapshot>? VisitFriendRoomRequested;
    public event Action<FriendVisitNotice>? VisitReceived;
    public event Action<SocialSettings>? SocialSettingsChanged;

    public FriendsWindow(
        SocialRepository socialRepository,
        ISocialSyncService socialSyncService,
        Func<RoomSnapshot>? localSnapshotProvider = null,
        Func<string>? activeCharacterIdProvider = null)
    {
        _socialRepository = socialRepository ?? throw new ArgumentNullException(nameof(socialRepository));
        _socialSyncService = socialSyncService ?? throw new ArgumentNullException(nameof(socialSyncService));
        _localSnapshotProvider = localSnapshotProvider;
        _activeCharacterIdProvider = activeCharacterIdProvider;

        InitializeComponent();

        FriendsListBox.ItemsSource = _friends;
        IncomingVisitsListBox.ItemsSource = _incomingVisits;

        LoadFromRepository();
        Closing += FriendsWindow_Closing;
    }

    private void FriendsWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _isClosed = true;
        _lifetimeCts.Cancel();
        _lifetimeCts.Dispose();
    }

    private void LoadFromRepository()
    {
        SocialSettings settings = _socialRepository.LoadSettings();
        OnlineEnabledCheckBox.IsChecked = settings.OnlineEnabled;
        ServerUrlTextBox.Text = settings.ServerUrl;
        HideLiveActivityCheckBox.IsChecked = settings.HideLiveActivity;
        HandleTextBox.Text = settings.Handle;
        FriendCodeTextBox.Text = settings.FriendCode;

        UpdateOnlineBadge(settings.OnlineEnabled);
        ReplaceFriendItems(_socialRepository.ListFriends());
        UpdateEmptyIndicators();
    }

    private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        TryPersistSettings(showSuccessBanner: true);
    }

    private bool TryPersistSettings(bool showSuccessBanner)
    {
        bool onlineEnabled = OnlineEnabledCheckBox.IsChecked == true;
        string serverUrl = ServerUrlTextBox.Text.Trim();
        bool hideActivity = HideLiveActivityCheckBox.IsChecked == true;
        string handle = HandleTextBox.Text.Trim();
        string friendCode = FriendCodeTextBox.Text.Trim().ToUpperInvariant();

        if (serverUrl.Length > 0 && !SocialSettings.IsValidServerUrl(serverUrl))
        {
            ShowBanner("URL server harus memakai https:// (atau http:// hanya untuk localhost/127.0.0.1/::1).", isError: true);
            return false;
        }

        if (onlineEnabled && serverUrl.Length == 0)
        {
            ShowBanner("Isi URL server HTTPS sebelum mengaktifkan mode online.", isError: true);
            return false;
        }

        var updated = new SocialSettings(onlineEnabled, serverUrl, handle, friendCode, hideActivity);
        _socialRepository.SaveSettings(updated);
        UpdateOnlineBadge(onlineEnabled);
        SocialSettingsChanged?.Invoke(updated);

        if (showSuccessBanner)
        {
            ShowBanner("Pengaturan sosial disimpan.", isError: false);
        }

        return true;
    }

    private async void RegisterProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !TryPersistSettings(showSuccessBanner: false))
        {
            return;
        }

        string handle = HandleTextBox.Text.Trim();
        if (!SocialValidation.TryNormalizeHandle(handle, out string normalizedHandle, out string? handleErr))
        {
            ShowBanner(handleErr ?? "Handle tidak valid.", isError: true);
            return;
        }

        await RunBusyAsync(async ct =>
        {
            SocialResult<SocialProfileResult> result = await _socialSyncService.RegisterProfileAsync(normalizedHandle, ct);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowBanner(result.ErrorMessage ?? "Registrasi profil gagal.", isError: true);
                return;
            }

            SocialSettings current = _socialRepository.LoadSettings();
            var updated = current with
            {
                Handle = result.Value.Handle,
                FriendCode = result.Value.FriendCode
            };
            _socialRepository.SaveSettings(updated);

            HandleTextBox.Text = updated.Handle;
            FriendCodeTextBox.Text = updated.FriendCode;
            SocialSettingsChanged?.Invoke(updated);
            ShowBanner($"Profil terdaftar. Kode teman: {updated.FriendCode}", isError: false);
        });
    }

    private void CopyFriendCodeButton_Click(object sender, RoutedEventArgs e)
    {
        string code = FriendCodeTextBox.Text.Trim();
        if (string.IsNullOrEmpty(code))
        {
            ShowBanner("Belum ada kode teman untuk disalin.", isError: true);
            return;
        }

        Clipboard.SetText(code);
        ShowBanner("Kode teman disalin ke clipboard.", isError: false);
    }

    private async void RotateFriendCodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !TryPersistSettings(showSuccessBanner: false))
        {
            return;
        }

        await RunBusyAsync(async ct =>
        {
            SocialResult<string> result = await _socialSyncService.RotateFriendCodeAsync(ct);
            if (!result.IsSuccess || string.IsNullOrWhiteSpace(result.Value))
            {
                ShowBanner(result.ErrorMessage ?? "Gagal merotasi kode teman.", isError: true);
                return;
            }

            SocialSettings current = _socialRepository.LoadSettings();
            var updated = current with { FriendCode = result.Value };
            _socialRepository.SaveSettings(updated);

            FriendCodeTextBox.Text = updated.FriendCode;
            SocialSettingsChanged?.Invoke(updated);
            ShowBanner($"Kode teman baru: {updated.FriendCode}", isError: false);
        });
    }

    private async void UploadSnapshotButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !TryPersistSettings(showSuccessBanner: false))
        {
            return;
        }

        if (_localSnapshotProvider is null)
        {
            ShowBanner("Penyedia snapshot ruangan lokal belum terhubung.", isError: true);
            return;
        }

        RoomSnapshot snapshot = _localSnapshotProvider();
        bool hideActivity = HideLiveActivityCheckBox.IsChecked == true;

        await RunBusyAsync(async ct =>
        {
            SocialResult<string?> result = await _socialSyncService.UploadRoomSnapshotAsync(snapshot, hideActivity, ct);
            if (!result.IsSuccess)
            {
                ShowBanner(result.ErrorMessage ?? "Gagal mengunggah snapshot ruangan.", isError: true);
                return;
            }

            ShowBanner(
                hideActivity
                    ? "Snapshot ruangan diunggah (tanpa aktivitas langsung)."
                    : "Snapshot ruangan berhasil diperbarui.",
                isError: false);
        });
    }

    private async void AddFriendButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !TryPersistSettings(showSuccessBanner: false))
        {
            return;
        }

        if (!SocialValidation.TryNormalizeFriendCode(AddFriendCodeTextBox.Text, out string code, out string? codeErr))
        {
            ShowBanner(codeErr ?? "Kode teman tidak valid.", isError: true);
            return;
        }

        await RunBusyAsync(async ct =>
        {
            SocialResult<FriendEntry> result = await _socialSyncService.SendFriendRequestAsync(code, ct);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowBanner(result.ErrorMessage ?? "Gagal mengirim permintaan teman.", isError: true);
                return;
            }

            _socialRepository.UpsertFriend(result.Value);
            AddFriendCodeTextBox.Clear();
            ReplaceFriendItems(_socialRepository.ListFriends());
            ShowBanner($"Permintaan terkirim ke {result.Value.Handle} ({result.Value.FriendCode}).", isError: false);
        });
    }

    private async void RefreshAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !TryPersistSettings(showSuccessBanner: false))
        {
            return;
        }

        await RunBusyAsync(async ct =>
        {
            SocialResult<IReadOnlyList<FriendEntry>> friendsResult = await _socialSyncService.ListFriendsAsync(ct);
            if (friendsResult.IsSuccess && friendsResult.Value is not null)
            {
                _socialRepository.ReplaceFriends(friendsResult.Value);
                ReplaceFriendItems(_socialRepository.ListFriends());
            }

            SocialResult<IReadOnlyList<FriendVisitNotice>> visitsResult = await _socialSyncService.PollIncomingVisitsAsync(ct);
            if (visitsResult.IsSuccess && visitsResult.Value is not null)
            {
                var knownIds = new HashSet<string>(_incomingVisits.Select(v => v.VisitId), StringComparer.Ordinal);
                _incomingVisits.Clear();
                foreach (FriendVisitNotice notice in visitsResult.Value)
                {
                    _incomingVisits.Add(VisitRowViewModel.FromNotice(notice));
                    if (knownIds.Add(notice.VisitId))
                    {
                        VisitReceived?.Invoke(notice);
                    }
                }
            }

            UpdateEmptyIndicators();

            if (!friendsResult.IsSuccess)
            {
                ShowBanner(friendsResult.ErrorMessage ?? "Gagal memuat daftar teman.", isError: true);
            }
            else if (!visitsResult.IsSuccess)
            {
                ShowBanner(visitsResult.ErrorMessage ?? "Gagal memuat kunjungan masuk.", isError: true);
            }
            else
            {
                ShowBanner("Daftar teman dan kunjungan diperbarui.", isError: false);
            }
        });
    }

    private async void AcceptFriendButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button { Tag: string friendCode })
        {
            return;
        }

        await RunBusyAsync(async ct =>
        {
            SocialResult<FriendEntry> result = await _socialSyncService.RespondFriendRequestAsync(friendCode, accept: true, ct);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowBanner(result.ErrorMessage ?? "Gagal menerima permintaan teman.", isError: true);
                return;
            }

            _socialRepository.UpsertFriend(result.Value);
            ReplaceFriendItems(_socialRepository.ListFriends());
            ShowBanner($"{result.Value.Handle} sekarang menjadi teman Anda.", isError: false);
        });
    }

    private async void BlockFriendButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button { Tag: string friendCode })
        {
            return;
        }

        await RunBusyAsync(async ct =>
        {
            SocialResult<bool> result = await _socialSyncService.RemoveOrBlockFriendAsync(friendCode, block: true, ct);
            if (!result.IsSuccess)
            {
                ShowBanner(result.ErrorMessage ?? "Gagal memblokir teman.", isError: true);
                return;
            }

            FriendEntry? existing = _socialRepository.GetFriend(friendCode);
            if (existing is not null)
            {
                _socialRepository.UpsertFriend(existing with { Status = FriendStatus.Blocked, UpdatedAt = DateTimeOffset.UtcNow });
            }

            ReplaceFriendItems(_socialRepository.ListFriends());
            ShowBanner($"Pengguna {friendCode} telah diblokir.", isError: false);
        });
    }

    private async void VisitRoomButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button { Tag: string friendCode })
        {
            return;
        }

        await RunBusyAsync(async ct =>
        {
            FriendEntry? cached = _socialRepository.GetFriend(friendCode);
            SocialResult<SocialRoomFetchResult> result = await _socialSyncService.FetchFriendRoomWithETagAsync(
                friendCode,
                cached?.LastETag,
                ct);

            if (!result.IsSuccess || result.Value is null)
            {
                ShowBanner(result.ErrorMessage ?? "Gagal mengambil ruangan teman.", isError: true);
                return;
            }

            if (result.Value.NotModified)
            {
                ShowBanner("Ruangan teman belum berubah sejak kunjungan terakhir.", isError: false);
                return;
            }

            if (result.Value.Snapshot is null)
            {
                ShowBanner("Teman belum membagikan snapshot ruangan.", isError: true);
                return;
            }

            _socialRepository.UpdateFriendETag(friendCode, result.Value.ETag, DateTimeOffset.UtcNow);
            VisitFriendRoomRequested?.Invoke(result.Value.Snapshot);
            ShowBanner($"Menampilkan ruangan {result.Value.Snapshot.OwnerName}.", isError: false);
        });
    }

    private async void SendVisitButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button { Tag: string friendCode })
        {
            return;
        }

        if (!SocialValidation.TryValidateNote(VisitNoteTextBox.Text, out string? note, out string? noteErr))
        {
            ShowBanner(noteErr ?? "Catatan kunjungan tidak valid.", isError: true);
            return;
        }

        string characterId = _activeCharacterIdProvider?.Invoke() ?? "starter";

        await RunBusyAsync(async ct =>
        {
            bool sent = await _socialSyncService.SendVisitAsync(friendCode, characterId, note, ct);
            if (!sent)
            {
                ShowBanner("Gagal mengirim kunjungan. Pastikan mode online aktif dan berteman.", isError: true);
                return;
            }

            VisitNoteTextBox.Clear();
            ShowBanner($"Kunjungan terkirim ke {friendCode}.", isError: false);
        });
    }

    private async void AcknowledgeVisitButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button { Tag: string visitId })
        {
            return;
        }

        await RunBusyAsync(async ct =>
        {
            SocialResult<bool> result = await _socialSyncService.AcknowledgeVisitAsync(visitId, ct);
            if (!result.IsSuccess)
            {
                ShowBanner(result.ErrorMessage ?? "Gagal menandai kunjungan.", isError: true);
                return;
            }

            VisitRowViewModel? match = _incomingVisits.FirstOrDefault(v => v.VisitId == visitId);
            if (match is not null)
            {
                _incomingVisits.Remove(match);
            }

            UpdateEmptyIndicators();
            ShowBanner("Kunjungan ditandai telah dibaca.", isError: false);
        });
    }

    private void VisitNoteTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        int len = VisitNoteTextBox.Text.Length;
        VisitNoteCountText.Text = $"{len}/{SocialValidation.MaxNoteLength}";
        VisitNoteCountText.Foreground = len > SocialValidation.MaxNoteLength ? DangerBrush : MutedBrush;
    }

    private void DismissBannerButton_Click(object sender, RoutedEventArgs e)
    {
        StatusBannerBorder.Visibility = Visibility.Collapsed;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> action)
    {
        _isBusy = true;
        SetActionsEnabled(false);
        try
        {
            await action(_lifetimeCts.Token);
        }
        catch (OperationCanceledException) when (_isClosed)
        {
            // Window closed while request was running.
        }
        catch (Exception ex)
        {
            if (!_isClosed)
            {
                ShowBanner($"Terjadi kesalahan: {ex.Message}", isError: true);
            }
        }
        finally
        {
            _isBusy = false;
            if (!_isClosed)
            {
                SetActionsEnabled(true);
            }
        }
    }

    private void SetActionsEnabled(bool enabled)
    {
        SaveSettingsButton.IsEnabled = enabled;
        RefreshAllButton.IsEnabled = enabled;
        RegisterProfileButton.IsEnabled = enabled;
        RotateFriendCodeButton.IsEnabled = enabled;
        UploadSnapshotButton.IsEnabled = enabled;
        AddFriendButton.IsEnabled = enabled;
        FriendsListBox.IsEnabled = enabled;
        IncomingVisitsListBox.IsEnabled = enabled;
    }

    private void ReplaceFriendItems(IReadOnlyList<FriendEntry> entries)
    {
        _friends.Clear();
        foreach (FriendEntry entry in entries)
        {
            _friends.Add(FriendRowViewModel.FromEntry(entry));
        }

        UpdateEmptyIndicators();
    }

    private void UpdateEmptyIndicators()
    {
        EmptyFriendsText.Visibility = _friends.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyVisitsText.Visibility = _incomingVisits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateOnlineBadge(bool onlineEnabled)
    {
        if (onlineEnabled)
        {
            OnlineBadgeText.Text = "Online (Opt-in)";
            OnlineBadgeText.Foreground = SuccessBrush;
            OnlineBadgeBorder.Background = SuccessSurfaceBrush;
            OnlineBadgeBorder.BorderBrush = SuccessBrush;
        }
        else
        {
            OnlineBadgeText.Text = "Offline";
            OnlineBadgeText.Foreground = MutedBrush;
            OnlineBadgeBorder.Background = BackgroundBrush;
            OnlineBadgeBorder.BorderBrush = SubtleBorderBrush;
        }
    }

    private void ShowBanner(string message, bool isError)
    {
        StatusBannerText.Text = message;
        StatusBannerBorder.Background = isError ? DangerSurfaceBrush : SuccessSurfaceBrush;
        StatusBannerBorder.BorderBrush = isError ? DangerBrush : AccentBrush;
        StatusBannerBorder.Visibility = Visibility.Visible;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private sealed record FriendRowViewModel(
        string Handle,
        string FriendCode,
        string FriendCodeLabel,
        string StatusLabel,
        Visibility AcceptVisibility,
        Visibility AcceptedActionsVisibility,
        Visibility BlockVisibility)
    {
        public static FriendRowViewModel FromEntry(FriendEntry entry)
        {
            string statusLabel = entry.Status switch
            {
                FriendStatus.PendingIncoming => "Permintaan Masuk",
                FriendStatus.PendingOutgoing => "Menunggu Konfirmasi",
                FriendStatus.Accepted => "Teman",
                FriendStatus.Blocked => "Diblokir",
                _ => entry.Status.ToString()
            };

            return new FriendRowViewModel(
                entry.Handle,
                entry.FriendCode,
                $"({entry.FriendCode})",
                statusLabel,
                entry.Status == FriendStatus.PendingIncoming ? Visibility.Visible : Visibility.Collapsed,
                entry.Status == FriendStatus.Accepted ? Visibility.Visible : Visibility.Collapsed,
                entry.Status != FriendStatus.Blocked ? Visibility.Visible : Visibility.Collapsed);
        }
    }

    private sealed record VisitRowViewModel(
        string VisitId,
        string Header,
        string NoteLine,
        Visibility NoteVisibility,
        string TimeLabel)
    {
        public static VisitRowViewModel FromNotice(FriendVisitNotice notice)
        {
            bool hasNote = !string.IsNullOrWhiteSpace(notice.Note);
            return new VisitRowViewModel(
                notice.VisitId,
                $"{notice.FromHandle} ({notice.CharacterId})",
                hasNote ? notice.Note! : string.Empty,
                hasNote ? Visibility.Visible : Visibility.Collapsed,
                notice.CreatedAt.ToLocalTime().ToString("dd MMM HH:mm", CultureInfo.InvariantCulture));
        }
    }
}
