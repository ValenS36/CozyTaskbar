using System.Globalization;
using CozyHouse.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CozyHouse.Core.Persistence;

/// <summary>
/// Persists and queries bookshelf items in the <c>books</c> table.
/// </summary>
public sealed class BooksRepository(HouseDatabase database)
{
    internal const string DefaultCategory = "Umum";

    private readonly HouseDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public IReadOnlyList<BookRecord> List(
        BookStatus? status = null,
        string? query = null,
        string? category = null)
    {
        string? trimmedQuery = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        string? trimmedCategory = string.IsNullOrWhiteSpace(category) ? null : category.Trim();

        var books = new List<BookRecord>();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, title, author, category, target_path, is_url, cover_path, status, current_page, total_pages, updated_at
            FROM books
            ORDER BY updated_at DESC, rowid DESC;
            """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            BookRecord book = MapBook(reader);

            if (status.HasValue && book.Status != status.Value)
            {
                continue;
            }

            if (trimmedQuery is not null &&
                !book.Title.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase) &&
                !book.Author.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (trimmedCategory is not null &&
                !string.Equals(book.Category, trimmedCategory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            books.Add(book);
        }

        // Re-sort stably by instant so mixed UTC/local offsets order consistently.
        return books.OrderByDescending(b => b.UpdatedAt).ToList();
    }

    public BookRecord? GetById(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, title, author, category, target_path, is_url, cover_path, status, current_page, total_pages, updated_at
            FROM books
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapBook(reader) : null;
    }

    public void Upsert(BookRecord book)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentException.ThrowIfNullOrWhiteSpace(book.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(book.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(book.TargetPath);

        if (!Enum.IsDefined(book.Status))
        {
            throw new ArgumentOutOfRangeException(nameof(book), book.Status, "Invalid book status.");
        }

        string category = NormalizeCategory(book.Category);
        string author = book.Author?.Trim() ?? string.Empty;
        object coverValue = string.IsNullOrWhiteSpace(book.CoverPath) ? DBNull.Value : book.CoverPath.Trim();

        using var connection = _database.OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO books (id, title, author, category, target_path, is_url, cover_path, status, current_page, total_pages, updated_at)
            VALUES ($id, $title, $author, $category, $targetPath, $isUrl, $coverPath, $status, $currentPage, $totalPages, $updatedAt)
            ON CONFLICT(id) DO UPDATE SET
                title = excluded.title,
                author = excluded.author,
                category = excluded.category,
                target_path = excluded.target_path,
                is_url = excluded.is_url,
                cover_path = excluded.cover_path,
                status = excluded.status,
                current_page = excluded.current_page,
                total_pages = excluded.total_pages,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", book.Id);
        cmd.Parameters.AddWithValue("$title", book.Title.Trim());
        cmd.Parameters.AddWithValue("$author", author);
        cmd.Parameters.AddWithValue("$category", category);
        cmd.Parameters.AddWithValue("$targetPath", book.TargetPath);
        cmd.Parameters.AddWithValue("$isUrl", book.IsUrl ? 1 : 0);
        cmd.Parameters.AddWithValue("$coverPath", coverValue);
        cmd.Parameters.AddWithValue("$status", book.Status.ToString());
        cmd.Parameters.AddWithValue("$currentPage", book.CurrentPage);
        cmd.Parameters.AddWithValue("$totalPages", book.TotalPages);
        cmd.Parameters.AddWithValue("$updatedAt", book.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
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
        cmd.CommandText = "DELETE FROM books WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    internal static string NormalizeCategory(string? category) =>
        string.IsNullOrWhiteSpace(category) ? DefaultCategory : category.Trim();

    private static BookRecord MapBook(SqliteDataReader reader)
    {
        string id = reader.GetString(0);
        string title = reader.GetString(1);
        string author = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
        string category = reader.IsDBNull(3) ? DefaultCategory : NormalizeCategory(reader.GetString(3));
        string targetPath = reader.GetString(4);
        bool isUrl = reader.GetInt64(5) != 0;
        string? coverPath = reader.IsDBNull(6) ? null : reader.GetString(6);

        string? rawStatus = reader.IsDBNull(7) ? null : reader.GetString(7);
        BookStatus status = Enum.TryParse<BookStatus>(rawStatus, ignoreCase: true, out var parsedStatus)
            && Enum.IsDefined(parsedStatus)
                ? parsedStatus
                : BookStatus.WantToRead;

        int currentPage = reader.GetInt32(8);
        int totalPages = reader.GetInt32(9);

        string? rawUpdatedAt = reader.IsDBNull(10) ? null : reader.GetString(10);
        DateTimeOffset updatedAt = DateTimeOffset.TryParse(
            rawUpdatedAt,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsedUpdatedAt)
                ? parsedUpdatedAt
                : DateTimeOffset.UnixEpoch;

        return new BookRecord(
            Id: id,
            Title: title,
            Author: author,
            Category: category,
            TargetPath: targetPath,
            IsUrl: isUrl,
            CoverPath: coverPath,
            Status: status,
            CurrentPage: currentPage,
            TotalPages: totalPages,
            UpdatedAt: updatedAt);
    }
}
