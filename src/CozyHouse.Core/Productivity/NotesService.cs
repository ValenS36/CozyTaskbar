using System.Text;
using CozyHouse.Core.Domain;
using CozyHouse.Core.Persistence;
using CozyHouse.Core.Simulation;

namespace CozyHouse.Core.Productivity;

/// <summary>
/// Summary of changes applied when synchronizing Markdown files on disk with SQLite.
/// </summary>
public sealed record NotesSyncResult(int Added, int Updated, int Removed);

/// <summary>
/// Manages local plain UTF-8 Markdown notes and their SQLite metadata index.
/// </summary>
public sealed class NotesService
{
    private const int MaxSlugLength = 64;
    private const string DefaultSlug = "note";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly string _notesRoot;
    private readonly string _notesRootWithSeparator;
    private readonly NotesRepository _repository;
    private readonly IClock _clock;

    public NotesService(string notesDirectory, NotesRepository repository, IClock clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(notesDirectory);
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

        _notesRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(notesDirectory));
        _notesRootWithSeparator = Path.EndsInDirectorySeparator(_notesRoot)
            ? _notesRoot
            : _notesRoot + Path.DirectorySeparatorChar;
    }

    public string NotesDirectory => _notesRoot;

    public static string GetDefaultNotesDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozyTaskbarHouse",
            "data",
            "notes");

    public NoteRecord CreateNote(
        string title,
        string folder,
        IReadOnlyList<string> tags,
        string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Directory.CreateDirectory(_notesRoot);

        string id = Guid.NewGuid().ToString("N");
        string slug = SanitizeSlug(title);
        string filePath = AllocateUniqueNotePath(slug, id);
        string safePath = EnsureInsideNotesDirectory(filePath);
        DateTimeOffset now = _clock.Now;

        var record = new NoteRecord(
            Id: id,
            Title: title.Trim(),
            Folder: NotesRepository.NormalizeFolder(folder),
            Tags: NotesRepository.NormalizeTags(tags),
            FilePath: safePath,
            UpdatedAt: now);

        WriteFileWithTimestamp(safePath, content ?? string.Empty, now);

        try
        {
            _repository.Upsert(record);
        }
        catch
        {
            TryDeleteFile(safePath);
            throw;
        }

        return record;
    }

    public NoteRecord SaveNote(
        string id,
        string title,
        string folder,
        IReadOnlyList<string> tags,
        string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        NoteRecord existing = _repository.GetById(id)
            ?? throw new KeyNotFoundException($"Note '{id}' was not found.");

        string safePath = EnsureInsideNotesDirectory(existing.FilePath);
        string? parentDir = Path.GetDirectoryName(safePath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        DateTimeOffset now = _clock.Now;
        WriteFileWithTimestamp(safePath, content ?? string.Empty, now);

        var updated = new NoteRecord(
            Id: existing.Id,
            Title: title.Trim(),
            Folder: NotesRepository.NormalizeFolder(folder),
            Tags: NotesRepository.NormalizeTags(tags),
            FilePath: safePath,
            UpdatedAt: now);

        _repository.Upsert(updated);
        return updated;
    }

    public string ReadContent(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return string.Empty;
        }

        NoteRecord? note = _repository.GetById(id);
        if (note is null)
        {
            return string.Empty;
        }

        string safePath = EnsureInsideNotesDirectory(note.FilePath);
        if (!File.Exists(safePath))
        {
            return string.Empty;
        }

        return File.ReadAllText(safePath, Encoding.UTF8);
    }

    public bool DeleteNote(string id, bool deleteFile = true)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        NoteRecord? note = _repository.GetById(id);
        if (note is null)
        {
            return false;
        }

        if (deleteFile)
        {
            string safePath = EnsureInsideNotesDirectory(note.FilePath);
            if (File.Exists(safePath))
            {
                File.Delete(safePath);
            }
        }

        return _repository.Delete(id);
    }

    public NotesSyncResult SyncFromDisk()
    {
        Directory.CreateDirectory(_notesRoot);

        HashSet<string> diskFiles = ScanMarkdownFilesSafely();
        IReadOnlyList<NoteRecord> existingRecords = _repository.List();

        var existingByPath = new Dictionary<string, NoteRecord>(PathComparer);
        for (int i = 0; i < existingRecords.Count; i++)
        {
            NoteRecord record = existingRecords[i];
            if (TryGetSafeFullPath(record.FilePath, out string safePath))
            {
                existingByPath.TryAdd(safePath, record);
            }
        }

        int added = 0;
        int updated = 0;
        int removed = 0;
        TimeSpan localOffset = _clock.Now.Offset;

        foreach (string fullPath in diskFiles)
        {
            DateTime diskWriteUtc = DateTime.SpecifyKind(File.GetLastWriteTimeUtc(fullPath), DateTimeKind.Utc);
            DateTimeOffset diskUpdatedAt = new DateTimeOffset(diskWriteUtc, TimeSpan.Zero).ToOffset(localOffset);

            if (existingByPath.TryGetValue(fullPath, out NoteRecord? existing))
            {
                if (diskWriteUtc != existing.UpdatedAt.UtcDateTime)
                {
                    _repository.Upsert(existing with { UpdatedAt = diskUpdatedAt });
                    updated++;
                }
            }
            else
            {
                string title = Path.GetFileNameWithoutExtension(fullPath);
                if (string.IsNullOrWhiteSpace(title))
                {
                    title = Path.GetFileName(fullPath);
                }

                string folder = ResolveDefaultFolder(fullPath);
                var discovered = new NoteRecord(
                    Id: Guid.NewGuid().ToString("N"),
                    Title: title,
                    Folder: folder,
                    Tags: [],
                    FilePath: fullPath,
                    UpdatedAt: diskUpdatedAt);

                _repository.Upsert(discovered);
                added++;
            }
        }

        for (int i = 0; i < existingRecords.Count; i++)
        {
            NoteRecord record = existingRecords[i];
            if (!TryGetSafeFullPath(record.FilePath, out string safePath))
            {
                continue;
            }

            if (!diskFiles.Contains(safePath))
            {
                if (_repository.Delete(record.Id))
                {
                    removed++;
                }
            }
        }

        return new NotesSyncResult(added, updated, removed);
    }

    public IReadOnlyList<NoteRecord> Search(string? query = null, string? folder = null, string? tag = null) =>
        _repository.List(query, folder, tag);

    public IReadOnlyList<string> ListFolders() =>
        _repository.ListFolders();

    public string EnsureInsideNotesDirectory(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            throw new InvalidOperationException("Note path must not be empty.");
        }

        string resolved = Path.GetFullPath(fullPath);
        string trimmedResolved = Path.TrimEndingDirectorySeparator(resolved);

        if (string.Equals(trimmedResolved, _notesRoot, PathComparison) ||
            !resolved.StartsWith(_notesRootWithSeparator, PathComparison))
        {
            throw new InvalidOperationException($"Note path '{fullPath}' escapes the notes directory.");
        }

        if (ContainsReparsePointInsideRoot(trimmedResolved))
        {
            throw new InvalidOperationException($"Note path '{fullPath}' traverses a symlink or reparse point.");
        }

        return resolved;
    }

    private string AllocateUniqueNotePath(string slug, string id)
    {
        string shortPath = Path.Combine(_notesRoot, $"{slug}-{id[..8]}.md");
        if (!File.Exists(shortPath))
        {
            return shortPath;
        }

        return Path.Combine(_notesRoot, $"{slug}-{id}.md");
    }

    private static void WriteFileWithTimestamp(string fullPath, string content, DateTimeOffset timestamp)
    {
        File.WriteAllText(fullPath, content, Utf8NoBom);
        File.SetLastWriteTimeUtc(fullPath, timestamp.UtcDateTime);
    }

    private static void TryDeleteFile(string fullPath)
    {
        try
        {
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup when indexing fails.
        }
    }

    private HashSet<string> ScanMarkdownFilesSafely()
    {
        var files = new HashSet<string>(PathComparer);
        var pendingDirs = new Stack<string>();
        pendingDirs.Push(_notesRoot);

        while (pendingDirs.Count > 0)
        {
            string currentDir = pendingDirs.Pop();

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (string subDir in subDirs)
            {
                if (IsReparsePoint(subDir))
                {
                    continue;
                }

                if (TryGetSafeFullPath(subDir, out string safeDir))
                {
                    pendingDirs.Push(safeDir);
                }
            }

            IEnumerable<string> mdFiles;
            try
            {
                mdFiles = Directory.EnumerateFiles(currentDir, "*.md");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (string mdFile in mdFiles)
            {
                if (IsReparsePoint(mdFile))
                {
                    continue;
                }

                if (TryGetSafeFullPath(mdFile, out string safeFile))
                {
                    files.Add(safeFile);
                }
            }
        }

        return files;
    }

    private string ResolveDefaultFolder(string fullPath)
    {
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return NotesRepository.DefaultFolder;
        }

        string relative = Path.GetRelativePath(_notesRoot, directory);
        if (string.IsNullOrWhiteSpace(relative) || relative == ".")
        {
            return NotesRepository.DefaultFolder;
        }

        return relative.Replace('\\', '/');
    }

    private bool TryGetSafeFullPath(string path, out string safePath)
    {
        safePath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            safePath = EnsureInsideNotesDirectory(path);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private bool ContainsReparsePointInsideRoot(string trimmedResolvedPath)
    {
        string? current = trimmedResolvedPath;
        while (!string.IsNullOrEmpty(current))
        {
            string trimmedCurrent = Path.TrimEndingDirectorySeparator(current);
            if (string.Equals(trimmedCurrent, _notesRoot, PathComparison))
            {
                break;
            }

            if (trimmedCurrent.Length <= _notesRoot.Length &&
                !trimmedCurrent.StartsWith(_notesRootWithSeparator, PathComparison))
            {
                break;
            }

            if (IsReparsePoint(trimmedCurrent))
            {
                return true;
            }

            string? parent = Path.GetDirectoryName(trimmedCurrent);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, trimmedCurrent, PathComparison))
            {
                break;
            }

            current = parent;
        }

        return false;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            FileAttributes attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static string SanitizeSlug(string title)
    {
        var sb = new StringBuilder(Math.Min(title.Length, MaxSlugLength));
        bool pendingDash = false;

        foreach (char ch in title)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                if (pendingDash && sb.Length > 0)
                {
                    if (sb.Length >= MaxSlugLength)
                    {
                        break;
                    }

                    sb.Append('-');
                }

                if (sb.Length >= MaxSlugLength)
                {
                    break;
                }

                sb.Append(char.ToLowerInvariant(ch));
                pendingDash = false;
            }
            else if (sb.Length > 0)
            {
                pendingDash = true;
            }
        }

        string slug = sb.ToString().Trim('-', '.', ' ');
        if (string.IsNullOrEmpty(slug) || WindowsReservedNames.Contains(slug))
        {
            return DefaultSlug;
        }

        return slug;
    }
}
