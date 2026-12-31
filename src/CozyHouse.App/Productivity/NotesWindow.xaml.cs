using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CozyHouse.App.Overlay;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Productivity;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CozyHouse.App.Productivity;

/// <summary>
/// Warm-cozy popup window for managing local Markdown notes with pure WPF FlowDocument preview.
/// </summary>
public partial class NotesWindow : Window, IForceClosableWindow
{
    private const string DefaultFolderName = "Umum";
    private const string AllFoldersLabel = "Semua";

    private static readonly SolidColorBrush SubtleBorderBrush = CreateFrozenBrush(0x54, 0x35, 0x27);
    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(0xB8, 0x98, 0x78);
    private static readonly SolidColorBrush AccentGoldBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush SuccessSageBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);
    private static readonly SolidColorBrush DangerBrush = CreateFrozenBrush(0xD8, 0x7A, 0x6B);

    private readonly NotesService _notesService;
    private readonly DispatcherTimer _previewDebounceTimer;

    private EditorViewMode _viewMode = EditorViewMode.Split;
    private string? _selectedNoteId;
    private string? _selectedFolderFilter;
    private bool _isDirty;
    private bool _noteLoadFailed;
    private bool _isSuppressingUiEvents;
    private bool _hasSyncedOnLoad;
    private bool _isClosed;
    private bool _forceClose;

    public NotesWindow(NotesService notesService)
    {
        _notesService = notesService ?? throw new ArgumentNullException(nameof(notesService));

        InitializeComponent();

        _previewDebounceTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _previewDebounceTimer.Tick += OnPreviewDebounceTick;

        Loaded += OnWindowLoaded;
        ApplyViewMode(EditorViewMode.Split);
        UpdateDirtyIndicator();
        UpdateDeleteButtonState();
    }

    public void ForceClose()
    {
        _forceClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose && !_isClosed && !ConfirmSaveOrDiscardIfDirty())
        {
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_isClosed)
        {
            _isClosed = true;
            Loaded -= OnWindowLoaded;
            _previewDebounceTimer.Stop();
            _previewDebounceTimer.Tick -= OnPreviewDebounceTick;
            PreviewViewer.Document = null;
            NotesListBox.ItemsSource = null;
            FolderFilterComboBox.ItemsSource = null;
        }

        base.OnClosed(e);
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _hasSyncedOnLoad)
        {
            return;
        }

        _hasSyncedOnLoad = true;
        RunDiskSync();
        RefreshFolderOptions(preserveFilter: false);
        RefreshNotesList(selectNoteId: null, autoSelectFirst: true);
    }

    private void OnPreviewDebounceTick(object? sender, EventArgs e)
    {
        _previewDebounceTimer.Stop();
        if (_isClosed || _viewMode == EditorViewMode.Edit)
        {
            return;
        }

        RefreshPreview();
    }

    private void RunDiskSync()
    {
        try
        {
            NotesSyncResult result = _notesService.SyncFromDisk();
            SyncSummaryText.Text = FormatSyncSummary(result);
            SyncSummaryText.Foreground = MutedTextBrush;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SyncSummaryText.Text = $"Gagal sinkronisasi: {ex.Message}";
            SyncSummaryText.Foreground = DangerBrush;
        }
    }

    private void RefreshFolderOptions(bool preserveFilter)
    {
        string? desiredFolder = preserveFilter ? _selectedFolderFilter : null;
        IReadOnlyList<string> folders = _notesService.ListFolders();

        var options = new List<FolderFilterOption>(folders.Count + 1)
        {
            new(AllFoldersLabel, null)
        };

        int selectedIndex = 0;
        for (int i = 0; i < folders.Count; i++)
        {
            string folder = folders[i];
            options.Add(new FolderFilterOption(folder, folder));
            if (desiredFolder is not null &&
                string.Equals(folder, desiredFolder, StringComparison.OrdinalIgnoreCase))
            {
                selectedIndex = i + 1;
            }
        }

        _isSuppressingUiEvents = true;
        try
        {
            FolderFilterComboBox.ItemsSource = options;
            FolderFilterComboBox.SelectedIndex = selectedIndex;
            _selectedFolderFilter = options[selectedIndex].Value;
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }
    }

    private void RefreshNotesList(string? selectNoteId, bool autoSelectFirst)
    {
        string? query = string.IsNullOrWhiteSpace(SearchTextBox.Text) ? null : SearchTextBox.Text.Trim();
        IReadOnlyList<NoteRecord> notes = _notesService.Search(query: query, folder: _selectedFolderFilter);

        var rows = new List<NoteRowViewModel>(notes.Count);
        NoteRowViewModel? targetRow = null;

        for (int i = 0; i < notes.Count; i++)
        {
            NoteRecord note = notes[i];
            string updatedLabel = note.UpdatedAt
                .ToLocalTime()
                .ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
            string subtitle = note.Tags.Count > 0
                ? $"{note.Folder} | {updatedLabel} | {string.Join(", ", note.Tags)}"
                : $"{note.Folder} | {updatedLabel}";

            var row = new NoteRowViewModel(note, note.Id, note.Title, subtitle);
            rows.Add(row);

            if (selectNoteId is not null && string.Equals(note.Id, selectNoteId, StringComparison.Ordinal))
            {
                targetRow = row;
            }
        }

        _isSuppressingUiEvents = true;
        try
        {
            NotesListBox.ItemsSource = rows;
            EmptyNotesText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (targetRow is not null)
            {
                NotesListBox.SelectedItem = targetRow;
                NotesListBox.ScrollIntoView(targetRow);
            }
            else if (autoSelectFirst && rows.Count > 0)
            {
                targetRow = rows[0];
                NotesListBox.SelectedItem = targetRow;
            }
            else
            {
                NotesListBox.SelectedItem = null;
            }
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }

        if (autoSelectFirst)
        {
            if (targetRow is not null)
            {
                LoadNoteIntoEditor(targetRow.Record);
            }
            else
            {
                BeginNewDraft(focusTitle: false);
            }
        }
    }

    private void LoadNoteIntoEditor(NoteRecord note)
    {
        _previewDebounceTimer.Stop();

        string content = string.Empty;
        string? loadError = null;
        try
        {
            content = _notesService.ReadContent(note.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            loadError = $"Gagal membaca isi file: {ex.Message}";
        }

        _isSuppressingUiEvents = true;
        try
        {
            _selectedNoteId = note.Id;
            _noteLoadFailed = loadError is not null;
            TitleTextBox.Text = note.Title;
            FolderTextBox.Text = note.Folder;
            TagsTextBox.Text = note.Tags.Count > 0 ? string.Join(", ", note.Tags) : string.Empty;
            EditorTextBox.Text = content;
            _isDirty = false;
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }

        UpdateDirtyIndicator();
        UpdateEditorAvailability();
        UpdateDeleteButtonState();
        RefreshPreviewIfVisible();

        if (loadError is not null)
        {
            SetStatusMessage(loadError, isError: true);
        }
        else
        {
            EditorStatusText.Text = Path.GetFileName(note.FilePath);
            EditorStatusText.Foreground = MutedTextBrush;
            EditorStatusText.ToolTip = note.FilePath;
        }
    }

    private void BeginNewDraft(bool focusTitle)
    {
        _previewDebounceTimer.Stop();

        _isSuppressingUiEvents = true;
        try
        {
            _selectedNoteId = null;
            _noteLoadFailed = false;
            NotesListBox.SelectedItem = null;
            TitleTextBox.Text = string.Empty;
            FolderTextBox.Text = string.IsNullOrWhiteSpace(_selectedFolderFilter)
                ? DefaultFolderName
                : _selectedFolderFilter;
            TagsTextBox.Text = string.Empty;
            EditorTextBox.Text = string.Empty;
            _isDirty = false;
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }

        UpdateDirtyIndicator();
        UpdateEditorAvailability();
        UpdateDeleteButtonState();
        RefreshPreviewIfVisible();
        EditorStatusText.Text = "Catatan baru siap ditulis.";
        EditorStatusText.Foreground = MutedTextBrush;
        EditorStatusText.ToolTip = null;

        if (focusTitle)
        {
            TitleTextBox.Focus();
        }
    }

    private bool SaveCurrentNote()
    {
        if (_noteLoadFailed)
        {
            SetStatusMessage("File catatan gagal dibaca. Penyimpanan diblokir agar isi file tidak tertimpa.", isError: true);
            return false;
        }

        string title = TitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            SetStatusMessage("Judul catatan wajib diisi.", isError: true);
            TitleTextBox.Focus();
            return false;
        }

        string folder = string.IsNullOrWhiteSpace(FolderTextBox.Text)
            ? DefaultFolderName
            : FolderTextBox.Text.Trim();
        IReadOnlyList<string> tags = ParseTags(TagsTextBox.Text);
        string content = EditorTextBox.Text ?? string.Empty;

        NoteRecord saved;
        try
        {
            saved = _selectedNoteId is null
                ? _notesService.CreateNote(title, folder, tags, content)
                : _notesService.SaveNote(_selectedNoteId, title, folder, tags, content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            SetStatusMessage($"Gagal menyimpan catatan: {ex.Message}", isError: true);
            return false;
        }

        _isSuppressingUiEvents = true;
        try
        {
            _selectedNoteId = saved.Id;
            TitleTextBox.Text = saved.Title;
            FolderTextBox.Text = saved.Folder;
            TagsTextBox.Text = saved.Tags.Count > 0 ? string.Join(", ", saved.Tags) : string.Empty;
            _isDirty = false;
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }

        UpdateDirtyIndicator();
        UpdateDeleteButtonState();
        RefreshFolderOptions(preserveFilter: true);
        RefreshNotesList(selectNoteId: saved.Id, autoSelectFirst: false);
        RefreshPreviewIfVisible();

        EditorStatusText.Text = $"Tersimpan ({Path.GetFileName(saved.FilePath)})";
        EditorStatusText.Foreground = SuccessSageBrush;
        EditorStatusText.ToolTip = saved.FilePath;
        return true;
    }

    private bool ConfirmSaveOrDiscardIfDirty()
    {
        if (!_isDirty)
        {
            return true;
        }

        MessageBoxResult result = CozyDialogWindow.Show(
            this,
            "Perubahan pada catatan belum disimpan. Simpan sekarang?",
            "Perubahan Belum Disimpan",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question,
            MessageBoxResult.Yes);

        return result switch
        {
            MessageBoxResult.Yes => SaveCurrentNote(),
            MessageBoxResult.No => true,
            _ => false
        };
    }

    private void MarkDirty()
    {
        if (_isSuppressingUiEvents || _isDirty)
        {
            return;
        }

        _isDirty = true;
        UpdateDirtyIndicator();
    }

    private void UpdateDirtyIndicator()
    {
        if (_isDirty)
        {
            DirtyBadgeText.Text = "Belum disimpan";
            DirtyBadgeText.Foreground = AccentGoldBrush;
            DirtyBadgeBorder.BorderBrush = AccentGoldBrush;
        }
        else if (_selectedNoteId is null)
        {
            DirtyBadgeText.Text = "Draf baru";
            DirtyBadgeText.Foreground = MutedTextBrush;
            DirtyBadgeBorder.BorderBrush = SubtleBorderBrush;
        }
        else
        {
            DirtyBadgeText.Text = "Tersimpan";
            DirtyBadgeText.Foreground = SuccessSageBrush;
            DirtyBadgeBorder.BorderBrush = SubtleBorderBrush;
        }
    }

    private void UpdateEditorAvailability()
    {
        bool isEditable = !_noteLoadFailed;
        TitleTextBox.IsEnabled = isEditable;
        FolderTextBox.IsEnabled = isEditable;
        TagsTextBox.IsEnabled = isEditable;
        EditorTextBox.IsEnabled = isEditable;
        SaveButton.IsEnabled = isEditable;
    }

    private void UpdateDeleteButtonState()
    {
        DeleteButton.IsEnabled = _selectedNoteId is not null;
    }

    private void ApplyViewMode(EditorViewMode mode)
    {
        _viewMode = mode;
        _previewDebounceTimer.Stop();

        switch (mode)
        {
            case EditorViewMode.Edit:
                EditorColumn.Width = new GridLength(1, GridUnitType.Star);
                WorkspaceSpacerColumn.Width = new GridLength(0);
                PreviewColumn.Width = new GridLength(0);
                EditorTextBox.Visibility = Visibility.Visible;
                PreviewContainer.Visibility = Visibility.Collapsed;
                break;

            case EditorViewMode.Preview:
                EditorColumn.Width = new GridLength(0);
                WorkspaceSpacerColumn.Width = new GridLength(0);
                PreviewColumn.Width = new GridLength(1, GridUnitType.Star);
                EditorTextBox.Visibility = Visibility.Collapsed;
                PreviewContainer.Visibility = Visibility.Visible;
                RefreshPreview();
                break;

            default:
                EditorColumn.Width = new GridLength(1, GridUnitType.Star);
                WorkspaceSpacerColumn.Width = new GridLength(8);
                PreviewColumn.Width = new GridLength(1, GridUnitType.Star);
                EditorTextBox.Visibility = Visibility.Visible;
                PreviewContainer.Visibility = Visibility.Visible;
                RefreshPreview();
                break;
        }

        EditModeButton.Tag = mode == EditorViewMode.Edit ? "Selected" : "Unselected";
        PreviewModeButton.Tag = mode == EditorViewMode.Preview ? "Selected" : "Unselected";
        SplitModeButton.Tag = mode == EditorViewMode.Split ? "Selected" : "Unselected";
    }

    private void RefreshPreviewIfVisible()
    {
        if (_viewMode != EditorViewMode.Edit)
        {
            RefreshPreview();
        }
    }

    private void RefreshPreview()
    {
        PreviewViewer.Document = MarkdownFlowDocumentBuilder.Build(EditorTextBox.Text);
    }

    private void SelectRowById(string? noteId)
    {
        _isSuppressingUiEvents = true;
        try
        {
            if (noteId is null || NotesListBox.ItemsSource is not IEnumerable<NoteRowViewModel> rows)
            {
                NotesListBox.SelectedItem = null;
                return;
            }

            foreach (NoteRowViewModel row in rows)
            {
                if (string.Equals(row.Id, noteId, StringComparison.Ordinal))
                {
                    NotesListBox.SelectedItem = row;
                    NotesListBox.ScrollIntoView(row);
                    return;
                }
            }

            NotesListBox.SelectedItem = null;
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }
    }

    private void SetStatusMessage(string message, bool isError)
    {
        EditorStatusText.Text = message;
        EditorStatusText.Foreground = isError ? DangerBrush : SuccessSageBrush;
        EditorStatusText.ToolTip = message;
    }

    private static IReadOnlyList<string> ParseTags(string? rawTags)
    {
        if (string.IsNullOrWhiteSpace(rawTags))
        {
            return [];
        }

        string[] parts = rawTags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? [] : parts;
    }

    private static string FormatSyncSummary(NotesSyncResult result) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"+{result.Added} baru, ~{result.Updated} ubah, -{result.Removed} hapus");

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            SaveCurrentNote();
        }
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholderText.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_isSuppressingUiEvents || !_hasSyncedOnLoad)
        {
            return;
        }

        RefreshNotesList(selectNoteId: _selectedNoteId, autoSelectFirst: false);
    }

    private void FolderFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingUiEvents || !_hasSyncedOnLoad)
        {
            return;
        }

        _selectedFolderFilter = FolderFilterComboBox.SelectedItem is FolderFilterOption option
            ? option.Value
            : null;
        RefreshNotesList(selectNoteId: _selectedNoteId, autoSelectFirst: false);
    }

    private void NewNoteButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmSaveOrDiscardIfDirty())
        {
            return;
        }

        BeginNewDraft(focusTitle: true);
    }

    private void SyncButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmSaveOrDiscardIfDirty())
        {
            return;
        }

        string? previousId = _selectedNoteId;
        RunDiskSync();
        RefreshFolderOptions(preserveFilter: true);
        RefreshNotesList(selectNoteId: previousId, autoSelectFirst: previousId is null);

        if (previousId is not null && NotesListBox.SelectedItem is NoteRowViewModel stillPresent)
        {
            LoadNoteIntoEditor(stillPresent.Record);
        }
        else if (previousId is not null)
        {
            NoteRecord? existingUnfiltered = FindNoteByIdUnfiltered(previousId);
            if (existingUnfiltered is not null)
            {
                LoadNoteIntoEditor(existingUnfiltered);
            }
            else
            {
                BeginNewDraft(focusTitle: false);
            }
        }
    }

    private NoteRecord? FindNoteByIdUnfiltered(string noteId)
    {
        IReadOnlyList<NoteRecord> allNotes = _notesService.Search();
        for (int i = 0; i < allNotes.Count; i++)
        {
            if (string.Equals(allNotes[i].Id, noteId, StringComparison.Ordinal))
            {
                return allNotes[i];
            }
        }

        return null;
    }

    private void NotesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingUiEvents)
        {
            return;
        }

        if (NotesListBox.SelectedItem is not NoteRowViewModel selectedRow)
        {
            return;
        }

        if (string.Equals(selectedRow.Id, _selectedNoteId, StringComparison.Ordinal))
        {
            return;
        }

        if (_isDirty)
        {
            if (!ConfirmSaveOrDiscardIfDirty())
            {
                SelectRowById(_selectedNoteId);
                return;
            }

            // Saving rebuilds NotesListBox.ItemsSource and selects the saved note,
            // so restore selection to the newly clicked note.
            SelectRowById(selectedRow.Id);
        }

        LoadNoteIntoEditor(selectedRow.Record);
    }

    private void MetadataField_TextChanged(object sender, TextChangedEventArgs e) => MarkDirty();

    private void EditorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSuppressingUiEvents)
        {
            return;
        }

        MarkDirty();

        if (_viewMode == EditorViewMode.Split)
        {
            _previewDebounceTimer.Stop();
            _previewDebounceTimer.Start();
        }
    }

    private void EditModeButton_Click(object sender, RoutedEventArgs e) => ApplyViewMode(EditorViewMode.Edit);
    private void PreviewModeButton_Click(object sender, RoutedEventArgs e) => ApplyViewMode(EditorViewMode.Preview);
    private void SplitModeButton_Click(object sender, RoutedEventArgs e) => ApplyViewMode(EditorViewMode.Split);

    private void SaveButton_Click(object sender, RoutedEventArgs e) => SaveCurrentNote();

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedNoteId is null)
        {
            return;
        }

        string displayTitle = string.IsNullOrWhiteSpace(TitleTextBox.Text)
            ? "catatan ini"
            : TitleTextBox.Text.Trim();

        MessageBoxResult confirmation = CozyDialogWindow.Show(
            this,
            $"Hapus catatan \"{displayTitle}\" beserta file Markdown-nya?",
            "Hapus Catatan",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        string deletingId = _selectedNoteId;
        try
        {
            _notesService.DeleteNote(deletingId, deleteFile: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatusMessage($"Gagal menghapus catatan: {ex.Message}", isError: true);
            return;
        }

        _isDirty = false;
        _selectedNoteId = null;
        RefreshFolderOptions(preserveFilter: true);
        RefreshNotesList(selectNoteId: null, autoSelectFirst: true);
        SetStatusMessage("Catatan dihapus.", isError: false);
    }

    private enum EditorViewMode
    {
        Edit,
        Preview,
        Split
    }

    private sealed record FolderFilterOption(string Label, string? Value);

    private sealed record NoteRowViewModel(
        NoteRecord Record,
        string Id,
        string Title,
        string Subtitle);
}
