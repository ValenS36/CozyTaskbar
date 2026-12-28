using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;

namespace CozyHouse.Core.Productivity;

/// <summary>
/// Manages local bookshelf entries, progress clamping, URL safety checks, and launching.
/// </summary>
public sealed class BookshelfService(
    BooksRepository repository,
    IExternalLauncher launcher,
    IClock clock)
{
    private readonly BooksRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IExternalLauncher _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
    private readonly IClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public static string GetDefaultCoversDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozyTaskbarHouse",
            "data",
            "covers");

    public static bool IsValidHttpUrl(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        string trimmed = target.Trim();
        return Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && !string.IsNullOrEmpty(uri.Host);
    }

    public BookRecord AddBook(
        string title,
        string author,
        string category,
        string targetPath,
        bool isUrl,
        int totalPages = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        string trimmedTarget = targetPath.Trim();
        if (isUrl && !IsValidHttpUrl(trimmedTarget))
        {
            throw new ArgumentException("Only absolute http or https URLs are allowed.", nameof(targetPath));
        }

        var book = new BookRecord(
            Id: Guid.NewGuid().ToString("N"),
            Title: title.Trim(),
            Author: author?.Trim() ?? string.Empty,
            Category: BooksRepository.NormalizeCategory(category),
            TargetPath: trimmedTarget,
            IsUrl: isUrl,
            CoverPath: null,
            Status: BookStatus.WantToRead,
            CurrentPage: 0,
            TotalPages: Math.Max(0, totalPages),
            UpdatedAt: _clock.Now);

        _repository.Upsert(book);
        return book;
    }

    public BookRecord UpdateDetailsAndProgress(
        string id,
        string title,
        string author,
        string category,
        BookStatus status,
        int currentPage,
        int totalPages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Invalid book status.");
        }

        BookRecord existing = _repository.GetById(id)
            ?? throw new KeyNotFoundException($"Book '{id}' was not found.");

        int normalizedTotalPages = Math.Max(0, totalPages);
        int normalizedCurrentPage = normalizedTotalPages > 0
            ? Math.Clamp(currentPage, 0, normalizedTotalPages)
            : Math.Max(0, currentPage);

        BookStatus effectiveStatus = normalizedTotalPages > 0 && normalizedCurrentPage == normalizedTotalPages
            ? BookStatus.Finished
            : status;

        BookRecord updated = existing with
        {
            Title = title.Trim(),
            Author = author?.Trim() ?? string.Empty,
            Category = BooksRepository.NormalizeCategory(category),
            Status = effectiveStatus,
            CurrentPage = normalizedCurrentPage,
            TotalPages = normalizedTotalPages,
            UpdatedAt = _clock.Now
        };

        _repository.Upsert(updated);
        return updated;
    }

    public BookRecord RelinkTarget(string id, string newTargetPath, bool isUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(newTargetPath);

        string trimmedTarget = newTargetPath.Trim();
        if (isUrl && !IsValidHttpUrl(trimmedTarget))
        {
            throw new ArgumentException("Only absolute http or https URLs are allowed.", nameof(newTargetPath));
        }

        BookRecord existing = _repository.GetById(id)
            ?? throw new KeyNotFoundException($"Book '{id}' was not found.");

        BookRecord updated = existing with
        {
            TargetPath = trimmedTarget,
            IsUrl = isUrl,
            UpdatedAt = _clock.Now
        };

        _repository.Upsert(updated);
        return updated;
    }

    public BookRecord SetCoverPath(string id, string? coverPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        BookRecord existing = _repository.GetById(id)
            ?? throw new KeyNotFoundException($"Book '{id}' was not found.");

        string? normalizedCover = string.IsNullOrWhiteSpace(coverPath) ? null : coverPath.Trim();

        BookRecord updated = existing with
        {
            CoverPath = normalizedCover,
            UpdatedAt = _clock.Now
        };

        _repository.Upsert(updated);
        return updated;
    }

    public bool IsTargetMissing(BookRecord book)
    {
        ArgumentNullException.ThrowIfNull(book);

        if (book.IsUrl)
        {
            return !IsValidHttpUrl(book.TargetPath);
        }

        return string.IsNullOrWhiteSpace(book.TargetPath) || !File.Exists(book.TargetPath);
    }

    public bool TryOpenBook(string id, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            errorMessage = "Buku tidak ditemukan.";
            return false;
        }

        BookRecord? book = _repository.GetById(id);
        if (book is null)
        {
            errorMessage = "Buku tidak ditemukan.";
            return false;
        }

        string target = book.TargetPath?.Trim() ?? string.Empty;
        if (book.IsUrl)
        {
            if (!IsValidHttpUrl(target))
            {
                errorMessage = "Tautan buku tidak valid. Hanya alamat http:// atau https:// yang diizinkan.";
                return false;
            }

            return _launcher.TryOpen(target, out errorMessage);
        }

        if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
        {
            errorMessage = "File buku tidak ditemukan di lokasi tersimpan. Gunakan Relink untuk memperbarui lokasinya.";
            return false;
        }

        return _launcher.TryOpen(target, out errorMessage);
    }

    public bool DeleteBook(string id) => _repository.Delete(id);

    public IReadOnlyList<BookRecord> ListBooks(
        BookStatus? status = null,
        string? query = null,
        string? category = null) =>
        _repository.List(status, query, category);
}
