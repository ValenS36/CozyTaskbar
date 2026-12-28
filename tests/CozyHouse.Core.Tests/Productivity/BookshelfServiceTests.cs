using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Productivity;

public sealed class BookshelfServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _tempDb;
    private readonly HouseDatabase _db;
    private readonly BooksRepository _repository;
    private readonly RecordingLauncher _launcher;
    private readonly FakeClock _clock;
    private readonly BookshelfService _service;

    public BookshelfServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"cozyhouse_books_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        _tempDb = Path.Combine(_tempRoot, "cozyhouse.db");

        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
        _repository = new BooksRepository(_db);
        _launcher = new RecordingLauncher();
        _clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.FromHours(7)));
        _service = new BookshelfService(_repository, _launcher, _clock);
    }

    [Fact]
    public void AddBook_AndListBooks_SupportsLocalAndValidUrlWithFilters()
    {
        string localFile = CreateTempFile("clean-code.pdf", "dummy pdf");

        var localBook = _service.AddBook(
            title: "Clean Code",
            author: "Robert Martin",
            category: "Pemrograman",
            targetPath: localFile,
            isUrl: false,
            totalPages: 464);

        _clock.Now = _clock.Now.AddMinutes(5);
        var urlBook = _service.AddBook(
            title: "Rust Book",
            author: "Steve Klabnik",
            category: "pemrograman",
            targetPath: "https://doc.rust-lang.org/book/",
            isUrl: true,
            totalPages: 500);

        _clock.Now = _clock.Now.AddMinutes(5);
        var httpBook = _service.AddBook(
            title: "Catatan Sejarah",
            author: "A. Penulis",
            category: "",
            targetPath: "HTTP://example.com/sejarah",
            isUrl: true);

        Assert.Equal(BookStatus.WantToRead, localBook.Status);
        Assert.Equal(0, localBook.CurrentPage);
        Assert.Equal(464, localBook.TotalPages);
        Assert.False(localBook.IsUrl);
        Assert.False(_service.IsTargetMissing(localBook));
        Assert.False(_service.IsTargetMissing(urlBook));
        Assert.False(_service.IsTargetMissing(httpBook));
        Assert.Equal("Umum", httpBook.Category);

        Assert.Equal([httpBook.Id, urlBook.Id, localBook.Id], _service.ListBooks().Select(b => b.Id).ToArray());

        _clock.Now = _clock.Now.AddMinutes(5);
        var updated = _service.UpdateDetailsAndProgress(
            localBook.Id,
            "Clean Code (Ed. 1)",
            "Robert C. Martin",
            "Pemrograman",
            BookStatus.Reading,
            currentPage: 999,
            totalPages: 100);

        Assert.Equal("Clean Code (Ed. 1)", updated.Title);
        Assert.Equal("Robert C. Martin", updated.Author);
        Assert.Equal(100, updated.CurrentPage);
        Assert.Equal(100, updated.TotalPages);
        Assert.Equal(BookStatus.Finished, updated.Status);
        Assert.Equal(localFile, updated.TargetPath);
        Assert.False(updated.IsUrl);

        var finishedOnly = _service.ListBooks(status: BookStatus.Finished);
        Assert.Single(finishedOnly);
        Assert.Equal(localBook.Id, finishedOnly[0].Id);

        var queryByAuthor = _service.ListBooks(query: "klabnik");
        Assert.Single(queryByAuthor);
        Assert.Equal(urlBook.Id, queryByAuthor[0].Id);

        var byCategory = _service.ListBooks(category: "PEMROGRAMAN");
        Assert.Equal([localBook.Id, urlBook.Id], byCategory.Select(b => b.Id).ToArray());

        var combined = _service.ListBooks(status: BookStatus.WantToRead, query: "rust", category: "pemrograman");
        Assert.Single(combined);
        Assert.Equal(urlBook.Id, combined[0].Id);

        Assert.True(_service.TryOpenBook(urlBook.Id, out string? error));
        Assert.Null(error);
        Assert.Equal(["https://doc.rust-lang.org/book/"], _launcher.OpenedTargets);
    }

    [Fact]
    public void UpdateDetailsAndProgress_ClampsNegativePagesAndRespectsNonFinishedStatus()
    {
        var book = _service.AddBook("Fokus", "Penulis", "Umum", "https://example.com/fokus", isUrl: true, totalPages: 200);

        var reading = _service.UpdateDetailsAndProgress(
            book.Id,
            "Fokus",
            "Penulis",
            "Umum",
            BookStatus.Reading,
            currentPage: -12,
            totalPages: 200);

        Assert.Equal(0, reading.CurrentPage);
        Assert.Equal(200, reading.TotalPages);
        Assert.Equal(BookStatus.Reading, reading.Status);

        var noTotal = _service.UpdateDetailsAndProgress(
            book.Id,
            "Fokus",
            "Penulis",
            "Umum",
            BookStatus.Reading,
            currentPage: 15,
            totalPages: -5);

        Assert.Equal(15, noTotal.CurrentPage);
        Assert.Equal(0, noTotal.TotalPages);
        Assert.Equal(BookStatus.Reading, noTotal.Status);

        Assert.Throws<KeyNotFoundException>(() =>
            _service.UpdateDetailsAndProgress("missing", "T", "A", "Umum", BookStatus.Reading, 1, 10));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JAVASCRIPT:alert(1)")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("cmd.exe")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("ftp://example.com/book.pdf")]
    [InlineData("http:///nohost")]
    [InlineData("   ")]
    public void UnsafeUrls_AreRejectedByAddRelinkAndTryOpen_WithoutInvokingLauncher(string dangerousTarget)
    {
        var existing = _service.AddBook("Aman", "Penulis", "Umum", "https://example.com/safe", isUrl: true);

        Assert.Throws<ArgumentException>(() =>
            _service.AddBook("Bahaya", "Penyerang", "Umum", dangerousTarget, isUrl: true));
        Assert.Single(_service.ListBooks());

        Assert.Throws<ArgumentException>(() =>
            _service.RelinkTarget(existing.Id, dangerousTarget, isUrl: true));
        Assert.Equal("https://example.com/safe", _repository.GetById(existing.Id)?.TargetPath);

        // Simulate a tampered SQLite row bypassing AddBook/RelinkTarget and repository guards.
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO books (id, title, author, category, target_path, is_url, cover_path, status, current_page, total_pages, updated_at)
                VALUES ('tampered-url', 'Bahaya', 'Penyerang', 'Umum', $targetPath, 1, NULL, 'WantToRead', 0, 0, $updatedAt);
                """;
            cmd.Parameters.AddWithValue("$targetPath", dangerousTarget);
            cmd.Parameters.AddWithValue("$updatedAt", _clock.Now.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        var tampered = _repository.GetById("tampered-url");
        Assert.NotNull(tampered);

        Assert.True(_service.IsTargetMissing(tampered));
        Assert.False(_service.TryOpenBook(tampered.Id, out string? errorMessage));
        Assert.False(string.IsNullOrWhiteSpace(errorMessage));
        Assert.Empty(_launcher.OpenedTargets);
    }

    [Fact]
    public void MissingLocalFile_IsDetected_BlockedFromOpen_AndCanBeRelinked()
    {
        string originalPath = CreateTempFile("draft.pdf", "content");
        string replacementPath = CreateTempFile("moved-draft.pdf", "moved content");
        var book = _service.AddBook("Draf Skripsi", "Mahasiswa", "Kuliah", originalPath, isUrl: false, totalPages: 80);

        File.Delete(originalPath);

        Assert.True(_service.IsTargetMissing(book));
        Assert.False(_service.TryOpenBook(book.Id, out string? missingError));
        Assert.False(string.IsNullOrWhiteSpace(missingError));
        Assert.Empty(_launcher.OpenedTargets);

        _clock.Now = _clock.Now.AddMinutes(10);
        var relinked = _service.RelinkTarget(book.Id, replacementPath, isUrl: false);

        Assert.Equal(replacementPath, relinked.TargetPath);
        Assert.False(relinked.IsUrl);
        Assert.False(_service.IsTargetMissing(relinked));

        Assert.True(_service.TryOpenBook(book.Id, out string? openError));
        Assert.Null(openError);
        Assert.Equal([replacementPath], _launcher.OpenedTargets);

        _launcher.NextResult = false;
        _launcher.NextError = "Tidak ada aplikasi PDF.";
        Assert.False(_service.TryOpenBook(book.Id, out string? launchError));
        Assert.Equal("Tidak ada aplikasi PDF.", launchError);
    }

    [Fact]
    public void SetCoverPath_DeleteBook_AndRepositoryEdgeCases_WorkAsExpected()
    {
        var book = _service.AddBook("Komik Cozy", "Artis", "Hiburan", "https://example.com/komik", isUrl: true);
        string fakeCover = Path.Combine(_tempRoot, "covers", $"{book.Id}.png");

        var withCover = _service.SetCoverPath(book.Id, fakeCover);
        Assert.Equal(fakeCover, withCover.CoverPath);
        Assert.Equal(fakeCover, _repository.GetById(book.Id)?.CoverPath);

        var cleared = _service.SetCoverPath(book.Id, "   ");
        Assert.Null(cleared.CoverPath);
        Assert.Null(_repository.GetById(book.Id)?.CoverPath);

        Assert.True(_service.DeleteBook(book.Id));
        Assert.Null(_repository.GetById(book.Id));
        Assert.False(_service.DeleteBook(book.Id));
        Assert.False(_service.DeleteBook("   "));
        Assert.Null(_repository.GetById("   "));

        Assert.False(_service.TryOpenBook("tidak-ada", out string? notFoundError));
        Assert.False(string.IsNullOrWhiteSpace(notFoundError));

        // Unknown DB status string degrades cleanly to WantToRead.
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO books (id, title, author, category, target_path, is_url, cover_path, status, current_page, total_pages, updated_at)
                VALUES ('legacy-1', 'Buku Lama', 'Anon', 'Umum', 'https://example.com/old', 1, NULL, 'UnknownStatus', 2, 10, $updatedAt);
                """;
            cmd.Parameters.AddWithValue("$updatedAt", _clock.Now.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        var legacy = _repository.GetById("legacy-1");
        Assert.NotNull(legacy);
        Assert.Equal(BookStatus.WantToRead, legacy.Status);
    }

    [Fact]
    public void GetDefaultCoversDirectory_TargetsAppDataCozyTaskbarHouseDataCovers()
    {
        string expectedSuffix = Path.Combine("CozyTaskbarHouse", "data", "covers");
        Assert.EndsWith(expectedSuffix, BookshelfService.GetDefaultCoversDirectory(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ListBooks_OrdersByTimestampInstantAcrossMixedOffsets()
    {
        var earlierLocal = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.FromHours(7)); // 05:00 UTC
        var laterUtc = new DateTimeOffset(2026, 12, 28, 6, 0, 0, TimeSpan.Zero); // 06:00 UTC

        _repository.Upsert(new BookRecord("local", "Lebih Awal", "A", "Umum", "https://example.com/1", true, null, BookStatus.WantToRead, 0, 10, earlierLocal));
        _repository.Upsert(new BookRecord("utc", "Lebih Baru", "B", "Umum", "https://example.com/2", true, null, BookStatus.WantToRead, 0, 10, laterUtc));

        Assert.Equal(["utc", "local"], _service.ListBooks().Select(b => b.Id).ToArray());
    }

    private string CreateTempFile(string fileName, string contents)
    {
        string path = Path.Combine(_tempRoot, fileName);
        File.WriteAllText(path, contents);
        return path;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private sealed class FakeClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
    }

    private sealed class RecordingLauncher : IExternalLauncher
    {
        public List<string> OpenedTargets { get; } = [];
        public bool NextResult { get; set; } = true;
        public string? NextError { get; set; }

        public bool TryOpen(string target, out string? errorMessage)
        {
            OpenedTargets.Add(target);
            errorMessage = NextResult ? null : NextError;
            return NextResult;
        }
    }
}
