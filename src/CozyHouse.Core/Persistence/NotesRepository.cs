using System.Globalization;
using System.Text.Json;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and queries Markdown note metadata in the <c>notes</c> table.
/// </summary>
public sealed class NotesRepository(HouseDatabase database)
{
    internal const string DefaultFolder = "Umum";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public IReadOnlyList<NoteRecord> List(string? query = null, string? folder = null, string? tag = null)
    {
        string? trimmedQuery = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        string? trimmedFolder = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
        string? trimmedTag = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();

        var notes = new List<NoteRecord>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, title, folder, tags_json, file_path, updated_at
            FROM notes
            ORDER BY updated_at DESC, rowid DESC;
            """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            NoteRecord note = MapNote(reader);

            if (trimmedQuery is not null &&
                !note.Title.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (trimmedFolder is not null &&
                !string.Equals(note.Folder, trimmedFolder, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (trimmedTag is not null &&
                !ContainsTag(note.Tags, trimmedTag))
            {
                continue;
            }

            notes.Add(note);
        }

        // Re-sort stably by instant so mixed UTC/local offsets order consistently.
        return notes.OrderByDescending(n => n.UpdatedAt).ToList();
    }

    public NoteRecord? GetById(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, title, folder, tags_json, file_path, updated_at
            FROM notes
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapNote(reader) : null;
    }

    public void Upsert(NoteRecord note)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentException.ThrowIfNullOrWhiteSpace(note.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(note.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(note.FilePath);

        string folder = NormalizeFolder(note.Folder);
        IReadOnlyList<string> tags = NormalizeTags(note.Tags);
        string tagsJson = JsonSerializer.Serialize(tags);

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO notes (id, title, folder, tags_json, file_path, updated_at)
            VALUES ($id, $title, $folder, $tagsJson, $filePath, $updatedAt)
            ON CONFLICT(id) DO UPDATE SET
                title = excluded.title,
                folder = excluded.folder,
                tags_json = excluded.tags_json,
                file_path = excluded.file_path,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", note.Id);
        cmd.Parameters.AddWithValue("$title", note.Title.Trim());
        cmd.Parameters.AddWithValue("$folder", folder);
        cmd.Parameters.AddWithValue("$tagsJson", tagsJson);
        cmd.Parameters.AddWithValue("$filePath", note.FilePath);
        cmd.Parameters.AddWithValue("$updatedAt", note.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public bool Delete(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM notes WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    public IReadOnlyList<string> ListFolders()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new List<string>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT DISTINCT folder
            FROM notes
            ORDER BY folder COLLATE NOCASE ASC;
            """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string rawFolder = reader.IsDBNull(0) ? DefaultFolder : reader.GetString(0);
            string normalized = NormalizeFolder(rawFolder);
            if (seen.Add(normalized))
            {
                folders.Add(normalized);
            }
        }

        folders.Sort(StringComparer.OrdinalIgnoreCase);
        return folders;
    }

    internal static string NormalizeFolder(string? folder) =>
        string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder.Trim();

    internal static IReadOnlyList<string> NormalizeTags(IReadOnlyList<string>? tags)
    {
        if (tags is null || tags.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<string>(tags.Count);
        for (int i = 0; i < tags.Count; i++)
        {
            string? tag = tags[i];
            if (string.IsNullOrWhiteSpace(tag))
            {
                continue;
            }

            string trimmed = tag.Trim();
            if (seen.Add(trimmed))
            {
                normalized.Add(trimmed);
            }
        }

        return normalized;
    }

    private static bool ContainsTag(IReadOnlyList<string> tags, string target)
    {
        for (int i = 0; i < tags.Count; i++)
        {
            if (string.Equals(tags[i], target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static NoteRecord MapNote(SqliteDataReader reader)
    {
        string id = reader.GetString(0);
        string title = reader.GetString(1);
        string folder = reader.IsDBNull(2) ? DefaultFolder : NormalizeFolder(reader.GetString(2));
        string tagsJson = reader.IsDBNull(3) ? "[]" : reader.GetString(3);
        string filePath = reader.GetString(4);

        IReadOnlyList<string> tags = DeserializeTags(tagsJson);

        string? rawUpdatedAt = reader.IsDBNull(5) ? null : reader.GetString(5);
        DateTimeOffset updatedAt = DateTimeOffset.TryParse(
            rawUpdatedAt,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsedUpdatedAt)
                ? parsedUpdatedAt
                : DateTimeOffset.UnixEpoch;

        return new NoteRecord(id, title, folder, tags, filePath, updatedAt);
    }

    private static IReadOnlyList<string> DeserializeTags(string tagsJson)
    {
        if (string.IsNullOrWhiteSpace(tagsJson))
        {
            return [];
        }

        try
        {
            List<string>? parsed = JsonSerializer.Deserialize<List<string>>(tagsJson);
            return NormalizeTags(parsed);
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
