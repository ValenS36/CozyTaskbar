using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CozyHouse.App.Overlay;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Productivity;
using Microsoft.Win32;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using TextBox = System.Windows.Controls.TextBox;

namespace CozyHouse.App.Productivity;

/// <summary>
/// Warm-cozy popup window for managing local book files, web links, covers, and reading progress.
/// </summary>
public partial class BookshelfWindow : Window
{
    private const string DefaultCategoryName = "Umum";
    private const string ThemeDictionaryUri = "/CozyHouse.App;component/Productivity/CozyToolTheme.xaml";

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(0xB8, 0x98, 0x78);
    private static readonly SolidColorBrush AccentGoldBrush = CreateFrozenBrush(0xF2, 0xC9, 0x6B);
    private static readonly SolidColorBrush SuccessSageBrush = CreateFrozenBrush(0x9A, 0xB8, 0x8A);
    private static readonly SolidColorBrush DangerBrush = CreateFrozenBrush(0xD8, 0x7A, 0x6B);

    private static readonly IReadOnlyList<StatusOption> FilterStatusOptions =
    [
        new("Semua", null),
        new("Ingin Dibaca", BookStatus.WantToRead),
        new("Sedang Dibaca", BookStatus.Reading),
        new("Selesai", BookStatus.Finished)
    ];

    private static readonly IReadOnlyList<StatusOption> EditableStatusOptions =
    [
        new("Ingin Dibaca", BookStatus.WantToRead),
        new("Sedang Dibaca", BookStatus.Reading),
        new("Selesai", BookStatus.Finished)
    ];

    private readonly BookshelfService _bookshelfService;
    private readonly string _coversRoot;
    private readonly string _coversRootWithSeparator;
    private readonly Dictionary<string, (string CoverPath, BitmapImage Image)> _coverCache = new(StringComparer.Ordinal);

    private BookRecord? _selectedBook;
    private bool _isSuppressingUiEvents;
    private bool _isClosed;

    public BookshelfWindow(BookshelfService bookshelfService, string coversDirectory)
    {
        _bookshelfService = bookshelfService ?? throw new ArgumentNullException(nameof(bookshelfService));
        ArgumentException.ThrowIfNullOrWhiteSpace(coversDirectory);

        _coversRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(coversDirectory));
        _coversRootWithSeparator = Path.EndsInDirectorySeparator(_coversRoot)
            ? _coversRoot
            : _coversRoot + Path.DirectorySeparatorChar;

        InitializeComponent();

        _isSuppressingUiEvents = true;
        try
        {
            StatusFilterComboBox.ItemsSource = FilterStatusOptions;
            StatusFilterComboBox.SelectedIndex = 0;
            DetailStatusComboBox.ItemsSource = EditableStatusOptions;
            DetailStatusComboBox.SelectedValue = BookStatus.WantToRead;
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }

        RefreshBooksList(selectBookId: null, autoSelectFirst: true);
    }

    public event EventHandler<BookRecord>? BookFinished;

    protected override void OnClosed(EventArgs e)
    {
        if (!_isClosed)
        {
            _isClosed = true;
            BooksListBox.ItemsSource = null;
            DetailCoverImage.Source = null;
            _selectedBook = null;
            _coverCache.Clear();
        }

        base.OnClosed(e);
        BookFinished = null;
    }

    private void RefreshBooksList(string? selectBookId, bool autoSelectFirst)
    {
        BookStatus? statusFilter = StatusFilterComboBox.SelectedItem is StatusOption selectedFilter
            ? selectedFilter.Value
            : null;
        string? query = string.IsNullOrWhiteSpace(SearchTextBox.Text) ? null : SearchTextBox.Text.Trim();

        IReadOnlyList<BookRecord> books = _bookshelfService.ListBooks(status: statusFilter, query: query);
        var rows = new List<BookRowViewModel>(books.Count);
        BookRowViewModel? targetRow = null;

        for (int i = 0; i < books.Count; i++)
        {
            BookRecord book = books[i];
            BitmapImage? coverImage = GetOrLoadCoverImage(book);
            bool isMissing = _bookshelfService.IsTargetMissing(book);
            (string statusLabel, SolidColorBrush statusBrush) = GetStatusPresentation(book.Status);
            string pageSummary = book.TotalPages > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{book.CurrentPage}/{book.TotalPages}")
                : string.Empty;

            var row = new BookRowViewModel(
                Record: book,
                Id: book.Id,
                Title: book.Title,
                Author: book.Author,
                AuthorVisibility: string.IsNullOrWhiteSpace(book.Author) ? Visibility.Collapsed : Visibility.Visible,
                StatusLabel: statusLabel,
                StatusBrush: statusBrush,
                PageSummary: pageSummary,
                PageSummaryVisibility: string.IsNullOrEmpty(pageSummary) ? Visibility.Collapsed : Visibility.Visible,
                MissingVisibility: isMissing ? Visibility.Visible : Visibility.Collapsed,
                CoverImage: coverImage,
                ImageVisibility: coverImage is not null ? Visibility.Visible : Visibility.Collapsed,
                PlaceholderVisibility: coverImage is not null ? Visibility.Collapsed : Visibility.Visible,
                CoverInitial: GetCoverInitial(book.Title));

            rows.Add(row);

            if (selectBookId is not null && string.Equals(book.Id, selectBookId, StringComparison.Ordinal))
            {
                targetRow = row;
            }
        }

        _isSuppressingUiEvents = true;
        try
        {
            BooksListBox.ItemsSource = rows;
            EmptyBooksText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (targetRow is not null)
            {
                BooksListBox.SelectedItem = targetRow;
                BooksListBox.ScrollIntoView(targetRow);
            }
            else if (autoSelectFirst && rows.Count > 0)
            {
                targetRow = rows[0];
                BooksListBox.SelectedItem = targetRow;
            }
            else
            {
                BooksListBox.SelectedItem = null;
            }
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }

        if (targetRow is not null)
        {
            ShowBookDetail(targetRow.Record, targetRow.CoverImage);
        }
        else if (autoSelectFirst || selectBookId is null || _selectedBook is null)
        {
            ClearBookDetail();
        }
    }

    private void ShowBookDetail(BookRecord book, BitmapImage? preloadedCover)
    {
        _selectedBook = book;
        EmptyDetailText.Visibility = Visibility.Collapsed;
        DetailScrollViewer.Visibility = Visibility.Visible;

        _isSuppressingUiEvents = true;
        try
        {
            DetailTitleTextBox.Text = book.Title;
            DetailAuthorTextBox.Text = book.Author;
            DetailCategoryTextBox.Text = book.Category;
            DetailStatusComboBox.SelectedValue = book.Status;
            CurrentPageTextBox.Text = book.CurrentPage.ToString(CultureInfo.InvariantCulture);
            TotalPagesTextBox.Text = book.TotalPages.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }

        DetailTargetPathText.Text = book.TargetPath;
        DetailTargetPathText.ToolTip = book.TargetPath;

        (string statusLabel, SolidColorBrush statusBrush) = GetStatusPresentation(book.Status);
        DetailStatusBadgeText.Text = statusLabel;
        DetailStatusBadgeText.Foreground = statusBrush;
        DetailStatusBadge.BorderBrush = statusBrush;

        bool isMissing = _bookshelfService.IsTargetMissing(book);
        MissingBadgeBorder.Visibility = isMissing ? Visibility.Visible : Visibility.Collapsed;
        MissingBadgeText.Text = book.IsUrl ? "URL tidak valid" : "File tidak ditemukan";

        DetailCoverMonogram.Text = GetCoverInitial(book.Title);
        DetailCoverTypeLabel.Text = book.IsUrl ? "URL" : "BUKU";

        BitmapImage? coverImage = preloadedCover ?? GetOrLoadCoverImage(book);
        if (coverImage is not null)
        {
            DetailCoverImage.Source = coverImage;
            DetailCoverImage.Visibility = Visibility.Visible;
            DetailCoverPlaceholder.Visibility = Visibility.Collapsed;
        }
        else
        {
            DetailCoverImage.Source = null;
            DetailCoverImage.Visibility = Visibility.Collapsed;
            DetailCoverPlaceholder.Visibility = Visibility.Visible;
        }

        UpdateProgressBarPreview(book.CurrentPage, book.TotalPages);
        ClearDetailFeedback();
    }

    private void ClearBookDetail()
    {
        _selectedBook = null;
        DetailCoverImage.Source = null;
        DetailScrollViewer.Visibility = Visibility.Collapsed;
        EmptyDetailText.Visibility = Visibility.Visible;
        ClearDetailFeedback();
    }

    private void UpdateProgressBarPreview(int currentPage, int totalPages)
    {
        if (totalPages <= 0)
        {
            ReadingProgressBar.Value = 0;
            ProgressPercentText.Text = "-";
            return;
        }

        int clampedCurrent = Math.Clamp(currentPage, 0, totalPages);
        double percent = (double)clampedCurrent / totalPages * 100.0;
        ReadingProgressBar.Value = percent;
        ProgressPercentText.Text = string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(percent)}%");
    }

    private void ShowDetailFeedback(string message, bool isError)
    {
        DetailFeedbackText.Text = message;
        DetailFeedbackText.Foreground = isError ? DangerBrush : SuccessSageBrush;
        DetailFeedbackText.Visibility = Visibility.Visible;
    }

    private void ClearDetailFeedback()
    {
        DetailFeedbackText.Text = string.Empty;
        DetailFeedbackText.Visibility = Visibility.Collapsed;
    }

    private BitmapImage? GetOrLoadCoverImage(BookRecord book)
    {
        if (string.IsNullOrWhiteSpace(book.CoverPath))
        {
            _coverCache.Remove(book.Id);
            return null;
        }

        if (_coverCache.TryGetValue(book.Id, out (string CoverPath, BitmapImage Image) cached) &&
            string.Equals(cached.CoverPath, book.CoverPath, PathComparison))
        {
            return cached.Image;
        }

        BitmapImage? loaded = LoadCoverImage(book.CoverPath);
        if (loaded is not null)
        {
            _coverCache[book.Id] = (book.CoverPath, loaded);
        }
        else
        {
            _coverCache.Remove(book.Id);
        }

        return loaded;
    }

    private void EnsureBookDetailSynced(BookRecord book)
    {
        if (BooksListBox.SelectedItem is BookRowViewModel selectedRow &&
            string.Equals(selectedRow.Id, book.Id, StringComparison.Ordinal))
        {
            return;
        }

        ShowBookDetail(book, preloadedCover: null);
    }

    /// <summary>
    /// Loads a cover PNG strictly into memory with BitmapCacheOption.OnLoad + Freeze()
    /// so the file on disk is never locked when replaced or deleted.
    /// </summary>
    private static BitmapImage? LoadCoverImage(string? coverPath)
    {
        if (string.IsNullOrWhiteSpace(coverPath) || !File.Exists(coverPath))
        {
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(coverPath);
            if (bytes.Length == 0)
            {
                return null;
            }

            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException or FormatException or COMException)
        {
            return null;
        }
    }

    private void TryDeleteManagedCoverFile(string? coverPath)
    {
        if (string.IsNullOrWhiteSpace(coverPath))
        {
            return;
        }

        try
        {
            string fullPath = Path.GetFullPath(coverPath);
            if (!fullPath.StartsWith(_coversRootWithSeparator, PathComparison) ||
                !string.Equals(Path.GetDirectoryName(fullPath), _coversRoot, PathComparison))
            {
                return;
            }

            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Cover deletion is best-effort cleanup after removing the book record.
        }
    }

    private static (string Label, SolidColorBrush Brush) GetStatusPresentation(BookStatus status) =>
        status switch
        {
            BookStatus.Reading => ("Sedang Dibaca", AccentGoldBrush),
            BookStatus.Finished => ("Selesai", SuccessSageBrush),
            _ => ("Ingin Dibaca", MutedTextBrush)
        };

    private static string GetCoverInitial(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "B";
        }

        string trimmed = title.Trim();
        return char.ToUpper(trimmed[0], CultureInfo.CurrentCulture).ToString();
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholderText.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_isSuppressingUiEvents)
        {
            return;
        }

        RefreshBooksList(selectBookId: _selectedBook?.Id, autoSelectFirst: false);
    }

    private void StatusFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingUiEvents)
        {
            return;
        }

        RefreshBooksList(selectBookId: _selectedBook?.Id, autoSelectFirst: false);
    }

    private void BooksListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSuppressingUiEvents)
        {
            return;
        }

        if (BooksListBox.SelectedItem is BookRowViewModel row)
        {
            ShowBookDetail(row.Record, row.CoverImage);
        }
    }

    private void AddFileBookButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Pilih File Buku",
            Filter = "Dokumen Buku (*.pdf;*.epub;*.docx;*.txt)|*.pdf;*.epub;*.docx;*.txt|PDF (*.pdf)|*.pdf|EPUB (*.epub)|*.epub|DOCX (*.docx)|*.docx|Teks (*.txt)|*.txt|Semua File (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        string title = Path.GetFileNameWithoutExtension(dialog.FileName);
        if (string.IsNullOrWhiteSpace(title))
        {
            title = Path.GetFileName(dialog.FileName);
        }

        BookRecord created;
        try
        {
            created = _bookshelfService.AddBook(
                title: title,
                author: string.Empty,
                category: DefaultCategoryName,
                targetPath: dialog.FileName,
                isUrl: false);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            CozyDialogWindow.Show(this, ex.Message, "Gagal Menambah Buku", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        ResetFiltersToShowBook(created);
        RefreshBooksList(selectBookId: created.Id, autoSelectFirst: false);
        EnsureBookDetailSynced(created);
        ShowDetailFeedback("Buku file berhasil ditambahkan.", isError: false);
    }

    private void AddUrlBookButton_Click(object sender, RoutedEventArgs e)
    {
        BookRecord? created = null;
        var dialog = new UrlBookDialog(
            owner: this,
            isRelinkMode: false,
            initialTitle: string.Empty,
            initialAuthor: string.Empty,
            initialCategory: DefaultCategoryName,
            initialUrl: string.Empty,
            onSubmit: (title, author, category, url) =>
            {
                try
                {
                    created = _bookshelfService.AddBook(
                        title: title,
                        author: author,
                        category: category,
                        targetPath: url,
                        isUrl: true);
                    return null;
                }
                catch (ArgumentException ex)
                {
                    return ex.Message;
                }
            });

        if (dialog.ShowDialog() != true || created is null)
        {
            return;
        }

        ResetFiltersToShowBook(created);
        RefreshBooksList(selectBookId: created.Id, autoSelectFirst: false);
        EnsureBookDetailSynced(created);
        ShowDetailFeedback("Tautan buku berhasil ditambahkan.", isError: false);
    }

    private void ResetFiltersToShowBook(BookRecord book)
    {
        _isSuppressingUiEvents = true;
        try
        {
            if (StatusFilterComboBox.SelectedItem is StatusOption filter &&
                filter.Value.HasValue &&
                filter.Value.Value != book.Status)
            {
                StatusFilterComboBox.SelectedIndex = 0;
            }

            if (!string.IsNullOrWhiteSpace(SearchTextBox.Text) &&
                !book.Title.Contains(SearchTextBox.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
                !book.Author.Contains(SearchTextBox.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                SearchTextBox.Clear();
            }
        }
        finally
        {
            _isSuppressingUiEvents = false;
        }
    }

    private void OpenBookButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedBook is null)
        {
            return;
        }

        if (!_bookshelfService.TryOpenBook(_selectedBook.Id, out string? errorMessage))
        {
            bool isMissing = _bookshelfService.IsTargetMissing(_selectedBook);
            MissingBadgeBorder.Visibility = isMissing ? Visibility.Visible : Visibility.Collapsed;
            MissingBadgeText.Text = _selectedBook.IsUrl ? "URL tidak valid" : "File tidak ditemukan";

            RefreshBooksList(selectBookId: _selectedBook.Id, autoSelectFirst: false);
            ShowDetailFeedback(errorMessage ?? "Buku gagal dibuka.", isError: true);
            return;
        }

        ClearDetailFeedback();
    }

    private void ChooseCoverButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedBook is null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Pilih Gambar Sampul",
            Filter = "Gambar (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|Semua File (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        BookRecord updated;
        try
        {
            string savedCoverPath = CoverImageHelper.ImportAndResizeCover(
                dialog.FileName,
                _coversRoot,
                _selectedBook.Id);
            updated = _bookshelfService.SetCoverPath(_selectedBook.Id, savedCoverPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            ShowDetailFeedback($"Gagal memasang sampul: {ex.Message}", isError: true);
            return;
        }

        _coverCache.Remove(updated.Id);
        RefreshBooksList(selectBookId: updated.Id, autoSelectFirst: false);
        EnsureBookDetailSynced(updated);
        ShowDetailFeedback("Sampul diperbarui.", isError: false);
    }

    private void RelinkButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedBook is null)
        {
            return;
        }

        BookRecord targetBook = _selectedBook;
        if (targetBook.IsUrl)
        {
            BookRecord? relinked = null;
            var dialog = new UrlBookDialog(
                owner: this,
                isRelinkMode: true,
                initialTitle: targetBook.Title,
                initialAuthor: targetBook.Author,
                initialCategory: targetBook.Category,
                initialUrl: targetBook.TargetPath,
                onSubmit: (_, _, _, url) =>
                {
                    try
                    {
                        relinked = _bookshelfService.RelinkTarget(targetBook.Id, url, isUrl: true);
                        return null;
                    }
                    catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
                    {
                        return ex.Message;
                    }
                });

            if (dialog.ShowDialog() != true || relinked is null)
            {
                return;
            }

            RefreshBooksList(selectBookId: relinked.Id, autoSelectFirst: false);
            EnsureBookDetailSynced(relinked);
            ShowDetailFeedback("Tautan URL diperbarui.", isError: false);
            return;
        }

        var fileDialog = new OpenFileDialog
        {
            Title = "Tautkan Ulang File Buku",
            Filter = "Dokumen Buku (*.pdf;*.epub;*.docx;*.txt)|*.pdf;*.epub;*.docx;*.txt|PDF (*.pdf)|*.pdf|EPUB (*.epub)|*.epub|DOCX (*.docx)|*.docx|Teks (*.txt)|*.txt|Semua File (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (fileDialog.ShowDialog(this) != true)
        {
            return;
        }

        BookRecord updated;
        try
        {
            updated = _bookshelfService.RelinkTarget(targetBook.Id, fileDialog.FileName, isUrl: false);
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or IOException)
        {
            ShowDetailFeedback($"Gagal menautkan ulang: {ex.Message}", isError: true);
            return;
        }

        RefreshBooksList(selectBookId: updated.Id, autoSelectFirst: false);
        EnsureBookDetailSynced(updated);
        ShowDetailFeedback("File buku berhasil ditautkan ulang.", isError: false);
    }

    private void ProgressTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSuppressingUiEvents || _selectedBook is null)
        {
            return;
        }

        if (int.TryParse(CurrentPageTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int currentPage) &&
            int.TryParse(TotalPagesTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int totalPages) &&
            currentPage >= 0 &&
            totalPages >= 0)
        {
            UpdateProgressBarPreview(currentPage, totalPages);
        }
    }

    private void SaveProgressButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedBook is null)
        {
            return;
        }

        string title = DetailTitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            ShowDetailFeedback("Judul buku wajib diisi.", isError: true);
            DetailTitleTextBox.Focus();
            return;
        }

        string currentRaw = CurrentPageTextBox.Text.Trim();
        if (!int.TryParse(currentRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int currentPage) || currentPage < 0)
        {
            ShowDetailFeedback("Halaman saat ini harus berupa bilangan bulat 0 atau lebih.", isError: true);
            CurrentPageTextBox.Focus();
            return;
        }

        string totalRaw = TotalPagesTextBox.Text.Trim();
        if (!int.TryParse(totalRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int totalPages) || totalPages < 0)
        {
            ShowDetailFeedback("Total halaman harus berupa bilangan bulat 0 atau lebih.", isError: true);
            TotalPagesTextBox.Focus();
            return;
        }

        string author = DetailAuthorTextBox.Text.Trim();
        string category = string.IsNullOrWhiteSpace(DetailCategoryTextBox.Text)
            ? DefaultCategoryName
            : DetailCategoryTextBox.Text.Trim();
        BookStatus status = DetailStatusComboBox.SelectedValue is BookStatus selectedStatus
            ? selectedStatus
            : BookStatus.WantToRead;

        BookStatus previousStatus = _selectedBook.Status;
        BookRecord updated;
        try
        {
            updated = _bookshelfService.UpdateDetailsAndProgress(
                _selectedBook.Id,
                title,
                author,
                category,
                status,
                currentPage,
                totalPages);
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
        {
            ShowDetailFeedback($"Gagal menyimpan progres: {ex.Message}", isError: true);
            return;
        }

        if (previousStatus != BookStatus.Finished && updated.Status == BookStatus.Finished)
        {
            BookFinished?.Invoke(this, updated);
        }

        RefreshBooksList(selectBookId: updated.Id, autoSelectFirst: false);
        EnsureBookDetailSynced(updated);

        string message = updated.TotalPages > 0 && updated.CurrentPage == updated.TotalPages
            ? "Progres disimpan. Buku ditandai Selesai."
            : "Perubahan & progres disimpan.";
        ShowDetailFeedback(message, isError: false);
    }

    private void DeleteBookButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedBook is null)
        {
            return;
        }

        BookRecord deleting = _selectedBook;
        MessageBoxResult confirmation = CozyDialogWindow.Show(
            this,
            $"Hapus \"{deleting.Title}\" dari rak buku? File asli di disk tidak akan dihapus.",
            "Hapus Buku",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        _bookshelfService.DeleteBook(deleting.Id);
        _coverCache.Remove(deleting.Id);
        TryDeleteManagedCoverFile(deleting.CoverPath);
        RefreshBooksList(selectBookId: null, autoSelectFirst: true);
    }

    private sealed record StatusOption(string Label, BookStatus? Value);

    private sealed record BookRowViewModel(
        BookRecord Record,
        string Id,
        string Title,
        string Author,
        Visibility AuthorVisibility,
        string StatusLabel,
        SolidColorBrush StatusBrush,
        string PageSummary,
        Visibility PageSummaryVisibility,
        Visibility MissingVisibility,
        BitmapImage? CoverImage,
        Visibility ImageVisibility,
        Visibility PlaceholderVisibility,
        string CoverInitial);

    /// <summary>
    /// Lightweight warm-cozy WPF modal dialog for adding or relinking http/https book URLs.
    /// </summary>
    private sealed class UrlBookDialog : Window
    {
        private readonly bool _isRelinkMode;
        private readonly Func<string, string, string, string, string?> _onSubmit;
        private readonly TextBox _titleBox;
        private readonly TextBox _authorBox;
        private readonly TextBox _categoryBox;
        private readonly TextBox _urlBox;
        private readonly TextBlock _errorText;

        public UrlBookDialog(
            Window owner,
            bool isRelinkMode,
            string initialTitle,
            string initialAuthor,
            string initialCategory,
            string initialUrl,
            Func<string, string, string, string, string?> onSubmit)
        {
            _isRelinkMode = isRelinkMode;
            _onSubmit = onSubmit;

            Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(ThemeDictionaryUri, UriKind.Relative)
            });

            Owner = owner;
            Title = isRelinkMode ? "Tautkan Ulang URL" : "Tambah Tautan URL";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)FindResource("CozyBackgroundBrush");
            Foreground = (Brush)FindResource("CozyTextBrush");
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            var textBoxStyle = (Style)FindResource("CozyTextBoxStyle");
            var primaryStyle = (Style)FindResource("PrimaryButtonStyle");
            var secondaryStyle = (Style)FindResource("SecondaryButtonStyle");
            var surfaceBrush = (Brush)FindResource("CozySurfaceBrush");
            var borderBrush = (Brush)FindResource("CozyBorderBrush");
            var mutedBrush = (Brush)FindResource("CozyMutedTextBrush");

            var panel = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };

            var formCard = new Border
            {
                Background = surfaceBrush,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };

            var formStack = new StackPanel();
            formCard.Child = formStack;

            _titleBox = CreateLabeledTextBox(formStack, "Judul", initialTitle, textBoxStyle, mutedBrush, 180, !isRelinkMode);
            _authorBox = CreateLabeledTextBox(formStack, "Penulis", initialAuthor, textBoxStyle, mutedBrush, 140, !isRelinkMode);
            _categoryBox = CreateLabeledTextBox(formStack, "Kategori", initialCategory, textBoxStyle, mutedBrush, 60, !isRelinkMode);
            _urlBox = CreateLabeledTextBox(formStack, "URL (http/https)", initialUrl, textBoxStyle, mutedBrush, 500, isEnabled: true);
            _urlBox.Margin = new Thickness(0, 0, 0, 2);

            panel.Children.Add(formCard);

            _errorText = new TextBlock
            {
                FontSize = 11,
                Foreground = DangerBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 0, 2, 10),
                Visibility = Visibility.Collapsed
            };
            panel.Children.Add(_errorText);

            var buttonsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var cancelButton = new Button
            {
                Content = "Batal",
                Style = secondaryStyle,
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 8, 0),
                IsCancel = true
            };

            var submitButton = new Button
            {
                Content = isRelinkMode ? "Simpan URL" : "Tambahkan",
                Style = primaryStyle,
                Padding = new Thickness(14, 5, 14, 5),
                IsDefault = true
            };
            submitButton.Click += OnSubmitClick;

            buttonsPanel.Children.Add(cancelButton);
            buttonsPanel.Children.Add(submitButton);
            panel.Children.Add(buttonsPanel);

            Content = panel;
            Loaded += (_, _) =>
            {
                if (_isRelinkMode)
                {
                    _urlBox.Focus();
                    _urlBox.SelectAll();
                }
                else
                {
                    _titleBox.Focus();
                }
            };
        }

        private static TextBox CreateLabeledTextBox(
            StackPanel parent,
            string label,
            string initialValue,
            Style style,
            Brush labelBrush,
            int maxLength,
            bool isEnabled)
        {
            parent.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = labelBrush,
                Margin = new Thickness(0, 0, 0, 2)
            });

            var box = new TextBox
            {
                Text = initialValue,
                Style = style,
                MaxLength = maxLength,
                IsEnabled = isEnabled,
                Margin = new Thickness(0, 0, 0, 8)
            };
            parent.Children.Add(box);
            return box;
        }

        private void OnSubmitClick(object sender, RoutedEventArgs e)
        {
            string title = _titleBox.Text.Trim();
            string author = _authorBox.Text.Trim();
            string category = string.IsNullOrWhiteSpace(_categoryBox.Text)
                ? DefaultCategoryName
                : _categoryBox.Text.Trim();
            string url = _urlBox.Text.Trim();

            if (!_isRelinkMode && string.IsNullOrWhiteSpace(title))
            {
                ShowError("Judul buku wajib diisi.");
                _titleBox.Focus();
                return;
            }

            if (!BookshelfService.IsValidHttpUrl(url))
            {
                ShowError("URL tidak valid. Gunakan alamat lengkap http:// atau https://.");
                _urlBox.Focus();
                return;
            }

            string? serviceError = _onSubmit(title, author, category, url);
            if (!string.IsNullOrWhiteSpace(serviceError))
            {
                ShowError(serviceError);
                _urlBox.Focus();
                return;
            }

            DialogResult = true;
        }

        private void ShowError(string message)
        {
            _errorText.Text = message;
            _errorText.Visibility = Visibility.Visible;
        }
    }
}
