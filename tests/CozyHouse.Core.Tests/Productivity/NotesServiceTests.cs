using System.Diagnostics;
using System.Text;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Productivity;
using CozyHouse.Core.Simulation;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CozyHouse.Core.Tests.Productivity;

public sealed class NotesServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _notesDir;
    private readonly string _outsideDir;
    private readonly string _tempDb;
    private readonly HouseDatabase _db;
    private readonly NotesRepository _repository;
    private readonly FakeClock _clock;
    private readonly NotesService _service;

    public NotesServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"cozyhouse_notes_{Guid.NewGuid():N}");
        _notesDir = Path.Combine(_tempRoot, "notes");
        _outsideDir = Path.Combine(_tempRoot, "outside");
        _tempDb = Path.Combine(_tempRoot, "cozyhouse.db");

        Directory.CreateDirectory(_notesDir);
        Directory.CreateDirectory(_outsideDir);

        _db = new HouseDatabase(_tempDb);
        _db.Initialize();
        _repository = new NotesRepository(_db);
        _clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(7)));
        _service = new NotesService(_notesDir, _repository, _clock);
    }

    [Fact]
    public void CreateNote_WritesUtf8MarkdownFileAndIndexesInSqlite_AndReadContentMatchesExactly()
    {
        const string content = "# Catatan Pagi\n\nHalo dunia — belajar C# dan SQLite. ☕\n";

        var note = _service.CreateNote("Catatan Pagi", "Harian", ["Pagi", "Belajar", "pagi"], content);

        Assert.False(string.IsNullOrWhiteSpace(note.Id));
        Assert.Equal("Catatan Pagi", note.Title);
        Assert.Equal("Harian", note.Folder);
        Assert.Equal(["Pagi", "Belajar"], note.Tags);
        Assert.Equal(_clock.Now, note.UpdatedAt);
        Assert.True(File.Exists(note.FilePath));
        Assert.EndsWith(".md", note.FilePath, StringComparison.OrdinalIgnoreCase);

        byte[] rawBytes = File.ReadAllBytes(note.FilePath);
        Assert.False(
            rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
            "Note file should be plain UTF-8 without BOM.");
        Assert.Equal(content, Encoding.UTF8.GetString(rawBytes));

        var reloaded = _repository.GetById(note.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(note.Title, reloaded.Title);
        Assert.Equal(note.Folder, reloaded.Folder);
        Assert.Equal(note.Tags, reloaded.Tags);
        Assert.Equal(note.FilePath, reloaded.FilePath);
        Assert.Equal(note.UpdatedAt, reloaded.UpdatedAt);

        Assert.Equal(content, _service.ReadContent(note.Id));
        Assert.Equal(string.Empty, _service.ReadContent("missing-id"));

        File.Delete(note.FilePath);
        Assert.Equal(string.Empty, _service.ReadContent(note.Id));
    }

    [Theory]
    [InlineData("../../evil")]
    [InlineData("..\\..\\evil")]
    [InlineData("../../../")]
    [InlineData("...")]
    [InlineData("CON")]
    [InlineData("Catatan: 28/12/2026")]
    public void CreateNote_SanitizesDangerousTitleAndStaysInsideNotesDirectory(string dangerousTitle)
    {
        var note = _service.CreateNote(dangerousTitle, "Keamanan", ["uji"], "isi aman");

        string fullNotePath = Path.GetFullPath(note.FilePath);
        string fullNotesRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_notesDir)) + Path.DirectorySeparatorChar;
        Assert.StartsWith(fullNotesRoot, fullNotePath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(fullNotePath));
        Assert.Equal("isi aman", _service.ReadContent(note.Id));
    }

    [Fact]
    public void EnsureInsideNotesDirectory_AndTamperedDbRows_BlockPathEscape()
    {
        string outsideFile = Path.Combine(_outsideDir, "secret.md");
        File.WriteAllText(outsideFile, "rahasia", new UTF8Encoding(false));

        string siblingDir = _tempRoot + Path.DirectorySeparatorChar + "notes-evil";
        Directory.CreateDirectory(siblingDir);
        string siblingFile = Path.Combine(siblingDir, "escape.md");

        Assert.Throws<InvalidOperationException>(() =>
            _service.EnsureInsideNotesDirectory(Path.Combine(_notesDir, "..", "outside", "secret.md")));
        Assert.Throws<InvalidOperationException>(() =>
            _service.EnsureInsideNotesDirectory(siblingFile));
        Assert.Throws<InvalidOperationException>(() =>
            _service.EnsureInsideNotesDirectory(_notesDir));
        Assert.Throws<InvalidOperationException>(() =>
            _service.EnsureInsideNotesDirectory("   "));

        var tampered = new NoteRecord(
            Id: "tampered-1",
            Title: "Tampered",
            Folder: "Umum",
            Tags: [],
            FilePath: outsideFile,
            UpdatedAt: _clock.Now);
        _repository.Upsert(tampered);

        Assert.Throws<InvalidOperationException>(() => _service.ReadContent("tampered-1"));
        Assert.Throws<InvalidOperationException>(() =>
            _service.SaveNote("tampered-1", "Hacked", "Umum", [], "ditimpa"));
        Assert.Throws<InvalidOperationException>(() => _service.DeleteNote("tampered-1", deleteFile: true));

        Assert.True(File.Exists(outsideFile));
        Assert.Equal("rahasia", File.ReadAllText(outsideFile, Encoding.UTF8));

        // SyncFromDisk must ignore out-of-root records without touching the external file.
        var sync = _service.SyncFromDisk();
        Assert.Equal(new NotesSyncResult(0, 0, 0), sync);
        Assert.True(File.Exists(outsideFile));
    }

    [Fact]
    public void SaveNote_UpdatesContentAndMetadata_AndPreservesFilePath()
    {
        var created = _service.CreateNote("Draf Awal", "Umum", ["draf"], "v1");

        _clock.Now = _clock.Now.AddMinutes(15);
        var updated = _service.SaveNote(created.Id, "Final", "Kuliah", ["kuliah", "selesai"], "v2 final");

        Assert.Equal(created.Id, updated.Id);
        Assert.Equal(created.FilePath, updated.FilePath);
        Assert.Equal("Final", updated.Title);
        Assert.Equal("Kuliah", updated.Folder);
        Assert.Equal(["kuliah", "selesai"], updated.Tags);
        Assert.Equal(_clock.Now, updated.UpdatedAt);
        Assert.Equal("v2 final", _service.ReadContent(created.Id));

        Assert.Throws<KeyNotFoundException>(() =>
            _service.SaveNote("tidak-ada", "Judul", "Umum", [], "isi"));
    }

    [Fact]
    public void CreateAndSaveNote_WriteAtomicallyWithoutLeavingTmpFiles()
    {
        var created = _service.CreateNote("Atomic Test", "Umum", [], "v1");
        Assert.Empty(Directory.GetFiles(_notesDir, "*.tmp"));
        Assert.Equal("v1", _service.ReadContent(created.Id));

        _clock.Now = _clock.Now.AddMinutes(5);
        _service.SaveNote(created.Id, "Atomic Test", "Umum", ["ok"], "v2-updated-atomically");
        Assert.Empty(Directory.GetFiles(_notesDir, "*.tmp"));
        Assert.Equal("v2-updated-atomically", _service.ReadContent(created.Id));
        Assert.Equal(_clock.Now.UtcDateTime, File.GetLastWriteTimeUtc(created.FilePath));
    }

    [Fact]
    public void Search_FiltersByTitleFolderAndTagCaseInsensitively_AndListFoldersIsDistinctSorted()
    {
        var n1 = _service.CreateNote("Belajar SQLite", "Kuliah", ["Database", "CSharp"], "isi 1");
        _clock.Now = _clock.Now.AddMinutes(1);
        var n2 = _service.CreateNote("Resep Kopi Susu", "Rumah", ["Minuman"], "isi 2");
        _clock.Now = _clock.Now.AddMinutes(1);
        var n3 = _service.CreateNote("Rangkuman Basis Data", "kuliah", ["database", "Ujian"], "isi 3");

        Assert.Equal(3, _service.Search().Count);

        var byTitle = _service.Search(query: "SQLITE");
        Assert.Single(byTitle);
        Assert.Equal(n1.Id, byTitle[0].Id);

        var byFolder = _service.Search(folder: "KULIAH");
        Assert.Equal([n3.Id, n1.Id], byFolder.Select(n => n.Id).ToArray());

        var byTag = _service.Search(tag: "DATABASE");
        Assert.Equal([n3.Id, n1.Id], byTag.Select(n => n.Id).ToArray());

        var combined = _service.Search(query: "basis", folder: "kuliah", tag: "ujian");
        Assert.Single(combined);
        Assert.Equal(n3.Id, combined[0].Id);

        var noPartialTagMatch = _service.Search(tag: "data");
        Assert.Empty(noPartialTagMatch);

        var noTitleFallbackToTag = _service.Search(query: "minuman");
        Assert.Empty(noTitleFallbackToTag);

        var folders = _service.ListFolders();
        Assert.Equal(["Kuliah", "Rumah"], folders);
    }

    [Fact]
    public void SyncFromDisk_DetectsAddedUpdatedAndRemovedNotes_IncludingSubfolders()
    {
        var kept = _service.CreateNote("Tetap", "Umum", [], "awal");
        var edited = _service.CreateNote("Diedit", "Umum", [], "sebelum");
        var deleted = _service.CreateNote("Dihapus", "Umum", [], "akan hilang");

        // Immediately after creation, disk mtime matches DB updated_at.
        Assert.Equal(new NotesSyncResult(0, 0, 0), _service.SyncFromDisk());

        // 1. Add one external top-level file.
        string externalTopPath = Path.Combine(_notesDir, "catatan-luar.md");
        File.WriteAllText(externalTopPath, "dari luar", new UTF8Encoding(false));

        // 2. Edit one existing file externally and advance its mtime.
        File.WriteAllText(edited.FilePath, "sesudah diedit", new UTF8Encoding(false));
        DateTime newWriteUtc = edited.UpdatedAt.UtcDateTime.AddSeconds(10);
        File.SetLastWriteTimeUtc(edited.FilePath, newWriteUtc);

        // 3. Delete one existing file externally.
        File.Delete(deleted.FilePath);

        var firstSync = _service.SyncFromDisk();
        Assert.Equal(new NotesSyncResult(Added: 1, Updated: 1, Removed: 1), firstSync);

        var addedTop = _service.Search(query: "catatan-luar");
        Assert.Single(addedTop);
        Assert.Equal("catatan-luar", addedTop[0].Title);
        Assert.Equal("Umum", addedTop[0].Folder);
        Assert.Equal("dari luar", _service.ReadContent(addedTop[0].Id));

        var reloadedEdited = _repository.GetById(edited.Id);
        Assert.NotNull(reloadedEdited);
        Assert.Equal(newWriteUtc, reloadedEdited.UpdatedAt.UtcDateTime);
        Assert.Equal("sesudah diedit", _service.ReadContent(edited.Id));

        Assert.Null(_repository.GetById(deleted.Id));
        Assert.NotNull(_repository.GetById(kept.Id));

        // Second sync is idempotent.
        Assert.Equal(new NotesSyncResult(0, 0, 0), _service.SyncFromDisk());

        // Subfolder .md file uses relative subdirectory as default folder.
        string subDir = Path.Combine(_notesDir, "Kuliah");
        Directory.CreateDirectory(subDir);
        string subFile = Path.Combine(subDir, "ringkasan-bab-1.md");
        File.WriteAllText(subFile, "isi bab 1", new UTF8Encoding(false));

        var subSync = _service.SyncFromDisk();
        Assert.Equal(new NotesSyncResult(Added: 1, Updated: 0, Removed: 0), subSync);

        var addedSub = _service.Search(folder: "Kuliah");
        Assert.Single(addedSub);
        Assert.Equal("ringkasan-bab-1", addedSub[0].Title);
        Assert.Equal("Kuliah", addedSub[0].Folder);
    }

    [Fact]
    public void SyncFromDisk_SkipsJunctionOrSymlinkPointingOutsideNotesDirectory()
    {
        string outsideNote = Path.Combine(_outsideDir, "bocor.md");
        File.WriteAllText(outsideNote, "jangan diindeks", new UTF8Encoding(false));

        string junctionPath = Path.Combine(_notesDir, "linked-outside");
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionPath}\" \"{_outsideDir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            process!.WaitForExit(5000);
            Assert.Equal(0, process.ExitCode);
        }
        else
        {
            Directory.CreateSymbolicLink(junctionPath, _outsideDir);
        }

        try
        {
            var result = _service.SyncFromDisk();
            Assert.Equal(new NotesSyncResult(0, 0, 0), result);
            Assert.Empty(_service.Search());

            string escapedViaJunction = Path.Combine(junctionPath, "bocor.md");
            var ensureEx = Assert.Throws<InvalidOperationException>(() =>
                _service.EnsureInsideNotesDirectory(escapedViaJunction));
            Assert.Contains("reparse point", ensureEx.Message, StringComparison.OrdinalIgnoreCase);

            var tamperedBehindJunction = new NoteRecord(
                Id: "tampered-junction",
                Title: "Tampered Junction",
                Folder: "Umum",
                Tags: [],
                FilePath: escapedViaJunction,
                UpdatedAt: _clock.Now);
            _repository.Upsert(tamperedBehindJunction);

            var readEx = Assert.Throws<InvalidOperationException>(() =>
                _service.ReadContent("tampered-junction"));
            Assert.Contains("reparse point", readEx.Message, StringComparison.OrdinalIgnoreCase);

            // Top-down check stops at the junction itself before probing deeper segments (which would fail with IOException).
            string unprobedChild = Path.Combine(junctionPath, "nested", "bad*name.md");
            var topDownEx = Assert.Throws<InvalidOperationException>(() =>
                _service.EnsureInsideNotesDirectory(unprobedChild));
            Assert.Contains("reparse point", topDownEx.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(junctionPath))
            {
                Directory.Delete(junctionPath, recursive: false);
            }
        }
    }

    [Fact]
    public void DeleteNote_RemovesDbEntryAndFile_AndRespectsDeleteFileFalse()
    {
        var withFileDelete = _service.CreateNote("Hapus Semua", "Umum", [], "konten 1");
        var keepFile = _service.CreateNote("Hapus Indeks Saja", "Umum", [], "konten 2");

        Assert.True(_service.DeleteNote(withFileDelete.Id, deleteFile: true));
        Assert.Null(_repository.GetById(withFileDelete.Id));
        Assert.False(File.Exists(withFileDelete.FilePath));

        Assert.True(_service.DeleteNote(keepFile.Id, deleteFile: false));
        Assert.Null(_repository.GetById(keepFile.Id));
        Assert.True(File.Exists(keepFile.FilePath));

        Assert.False(_service.DeleteNote(withFileDelete.Id));
        Assert.False(_service.DeleteNote("   "));
    }

    [Fact]
    public void GetDefaultNotesDirectory_TargetsAppDataCozyTaskbarHouseDataNotes()
    {
        string expectedSuffix = Path.Combine("CozyTaskbarHouse", "data", "notes");
        string actual = NotesService.GetDefaultNotesDirectory();
        Assert.EndsWith(expectedSuffix, actual, StringComparison.OrdinalIgnoreCase);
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
}
