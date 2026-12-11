using System.Net.Http.Headers;
using System.Text;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record HealthDocument(long Id, DateOnly Day, string Title, string FileName, string MimeType, long Bytes)
{
    internal const int TitleLimit = 160;
    internal const int FileNameLimit = 160;
    internal const int MimeTypeLimit = 255;
    internal const long MaxBytes = 50L * 1024 * 1024;

    public string Details => $"{Day:d} · {FormatSize(Bytes)}";
    public string OpenDescription => $"Open {Title}";
    public string OptionsDescription => $"Options for {Title}";

    private static string FormatSize(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024):0.#} MB"
        : bytes >= 1024 ? $"{bytes / 1024d:0.#} KB" : $"{bytes:N0} B";

    internal static string SafeFileName(string? value)
    {
        string path = (value ?? "").Replace('\\', '/');
        var name = new string(path[(path.LastIndexOf('/') + 1)..]
            .Select(character => char.IsControl(character) || character is ':' or '<' or '>' or '"' or '|' or '?' or '*'
                ? '_' : character).ToArray()).Trim();
        if (name.Length == 0 || name is "." or "..")
            return "Attachment";
        if (Encoding.UTF8.GetByteCount(name) <= FileNameLimit)
            return name;

        string extension = Path.GetExtension(name);
        int extensionBytes = Encoding.UTF8.GetByteCount(extension);
        if (extensionBytes > 24)
        {
            extension = "";
            extensionBytes = 0;
        }
        var bounded = new StringBuilder();
        int bytes = extensionBytes;
        foreach (var character in name[..(name.Length - extension.Length)].EnumerateRunes())
        {
            if (bytes + character.Utf8SequenceLength > FileNameLimit)
                break;
            bounded.Append(character);
            bytes += character.Utf8SequenceLength;
        }
        string result = bounded.ToString().TrimEnd(' ', '.') + extension;
        return result.Length == 0 ? "Attachment" : result;
    }

    internal static string? NormalizeMimeType(string? value) =>
        MediaTypeHeaderValue.TryParse(value, out var type) && type.MediaType is { } mime && mime.Length <= MimeTypeLimit
        && !mime.Contains('*') ? mime.ToLowerInvariant() : null;
}

internal sealed partial class DiaryStore
{
    private const string HealthDocumentsTable = "health_documents";
    private const string HealthDocumentColumns = "id, day, title, file_name, mime_type, contents";
    private const string UnchangedHealthDocument = """
        id = $id AND day = $day AND title = $title AND file_name = $name AND mime_type = $type AND length(contents) = $bytes
        """;

    private static void CreateHealthDocuments(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {HealthDocumentsTable} (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                day TEXT NOT NULL,
                title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND {HealthDocument.TitleLimit}),
                file_name TEXT NOT NULL CHECK(length(file_name) BETWEEN 1 AND {HealthDocument.FileNameLimit}),
                mime_type TEXT NOT NULL CHECK(length(mime_type) BETWEEN 1 AND {HealthDocument.MimeTypeLimit}),
                contents BLOB NOT NULL CHECK(typeof(contents) = 'blob' AND length(contents) BETWEEN 1 AND {HealthDocument.MaxBytes})
            );
            CREATE INDEX health_documents_day ON {HealthDocumentsTable}(day);
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<HealthDocument> ReadHealthDocuments()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadHealthDocuments(command);
    }

    private static List<HealthDocument> ReadHealthDocuments(SqliteCommand command)
    {
        command.CommandText = $"""
            SELECT id, day, title, file_name, mime_type, length(contents), typeof(contents)
            FROM main.{HealthDocumentsTable} ORDER BY day DESC, id DESC;
            """;
        using var rows = command.ExecuteReader();
        var documents = new List<HealthDocument>();
        while (rows.Read())
        {
            if (rows.GetValue(0) is not long id || id <= 0 || rows.GetValue(1) is not string day ||
                rows.GetValue(2) is not string title || string.IsNullOrWhiteSpace(title) || title.Length > HealthDocument.TitleLimit ||
                rows.GetValue(3) is not string name || name != HealthDocument.SafeFileName(name) ||
                rows.GetValue(4) is not string mime || mime != HealthDocument.NormalizeMimeType(mime) ||
                rows.GetValue(5) is not long bytes || bytes is < 1 or > HealthDocument.MaxBytes || rows.GetString(6) != "blob")
                throw new InvalidDataException("The diary contains an unreadable health document.");
            documents.Add(new HealthDocument(id, ReadDayKey(day), title, name, mime, bytes));
        }
        return documents;
    }

    internal long AddHealthDocument(DateOnly day, string title, string fileName, string? mimeType, Stream input, string cacheDirectory)
    {
        title = DocumentTitle(title);
        string cachePath = Path.Combine(cacheDirectory, $"health-document-{Guid.NewGuid():N}.tmp");
        using var staged = new FileStream(cachePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 65536, options: FileOptions.DeleteOnClose);
        var buffer = new byte[65536];
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (staged.Length + count > HealthDocument.MaxBytes)
                throw new InvalidDataException("Choose a document up to 50 MB.");
            staged.Write(buffer, 0, count);
        }
        if (staged.Length == 0)
            throw new InvalidDataException("The selected document is empty.");
        staged.Position = 0;

        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var document = new HealthDocument(0, day, title, HealthDocument.SafeFileName(fileName),
            HealthDocument.NormalizeMimeType(mimeType) ?? "application/octet-stream", staged.Length);
        long id = InsertHealthDocument(command, document, staged);
        transaction.Commit();
        return id;
    }

    private static long InsertHealthDocument(SqliteCommand command, HealthDocument document, Stream source)
    {
        command.Parameters.Clear();
        command.CommandText = $"""
            INSERT INTO {HealthDocumentsTable} (day, title, file_name, mime_type, contents)
            VALUES ($day, $title, $name, $type, zeroblob($bytes)) RETURNING id;
            """;
        command.Parameters.AddWithValue("$day", DayKey(document.Day));
        command.Parameters.AddWithValue("$title", document.Title);
        command.Parameters.AddWithValue("$name", document.FileName);
        command.Parameters.AddWithValue("$type", document.MimeType);
        command.Parameters.AddWithValue("$bytes", document.Bytes);
        var id = (long)command.ExecuteScalar()!;
        using var contents = new SqliteBlob(command.Connection!, HealthDocumentsTable, "contents", id);
        source.CopyTo(contents);
        if (contents.Position != document.Bytes)
            throw new InvalidDataException("The health document could not be copied in full.");
        return id;
    }

    internal void CopyHealthDocument(HealthDocument document, Stream destination)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        BindHealthDocument(command, document);
        command.CommandText = $"SELECT 1 FROM {HealthDocumentsTable} WHERE {UnchangedHealthDocument};";
        if (command.ExecuteScalar() is null)
            throw new InvalidOperationException("This document has changed or been removed. Reopen Documents to refresh it.");
        using var contents = new SqliteBlob(db, HealthDocumentsTable, "contents", document.Id, readOnly: true);
        contents.CopyTo(destination);
    }

    internal void UpdateHealthDocument(HealthDocument document, DateOnly day, string title)
    {
        title = DocumentTitle(title);
        using var db = Open();
        using var command = db.CreateCommand();
        BindHealthDocument(command, document);
        command.Parameters.AddWithValue("$newDay", DayKey(day));
        command.Parameters.AddWithValue("$newTitle", title);
        command.CommandText = $"""
            UPDATE {HealthDocumentsTable} SET day = $newDay, title = $newTitle WHERE {UnchangedHealthDocument};
            """;
        EnsureHealthDocumentUpdated(command);
    }

    internal void DeleteHealthDocument(HealthDocument document)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        BindHealthDocument(command, document);
        command.CommandText = $"DELETE FROM {HealthDocumentsTable} WHERE {UnchangedHealthDocument};";
        EnsureHealthDocumentUpdated(command);
    }

    private static string DocumentTitle(string title)
    {
        string clean = title.Trim();
        if (clean.Length is 0 or > HealthDocument.TitleLimit)
            throw new ArgumentException($"Enter a title up to {HealthDocument.TitleLimit} characters.");
        return clean;
    }

    private static void BindHealthDocument(SqliteCommand command, HealthDocument document)
    {
        command.Parameters.AddWithValue("$id", document.Id);
        command.Parameters.AddWithValue("$day", DayKey(document.Day));
        command.Parameters.AddWithValue("$title", document.Title);
        command.Parameters.AddWithValue("$name", document.FileName);
        command.Parameters.AddWithValue("$type", document.MimeType);
        command.Parameters.AddWithValue("$bytes", document.Bytes);
    }

    private static void EnsureHealthDocumentUpdated(SqliteCommand command)
    {
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("This document has changed or been removed. Reopen Documents to refresh it.");
    }
}
