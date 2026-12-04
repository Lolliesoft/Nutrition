using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed record MedicationChange(long Id, DateOnly Date, string Note);
internal sealed record MedicalDocument(long Id, DateOnly Date, string Title, string FileName, long Bytes)
{
    public string Size => (Bytes / 1024d).ToString("N1") + " KB";
    internal bool IsPdf => Path.GetExtension(FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
}

public sealed partial class Store
{
    private void CreateHealthRecordTables()
    {
        using var transaction = local.BeginTransaction();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = Cmd(local, "PRAGMA table_info(lab_results)"))
        {
            info.Transaction = transaction;
            using var rows = info.ExecuteReader();
            while (rows.Read()) columns.Add(rows.GetString(1));
        }

        using var schema = local.CreateCommand();
        schema.Transaction = transaction;
        foreach (var (name, definition) in new[]
        {
            ("source", "TEXT NOT NULL DEFAULT ''"),
            ("decimal_separator", "TEXT NOT NULL DEFAULT ''"),
            ("reported_critical", "INTEGER NOT NULL DEFAULT 0")
        })
        {
            if (columns.Contains(name)) continue;
            schema.CommandText = $"ALTER TABLE lab_results ADD COLUMN {name} {definition}";
            schema.ExecuteNonQuery();
        }
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS medication_changes(
                id INTEGER PRIMARY KEY, day TEXT NOT NULL, note TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS medical_documents(
                id INTEGER PRIMARY KEY, day TEXT NOT NULL, title TEXT NOT NULL, file_name TEXT NOT NULL, contents BLOB NOT NULL);
            """;
        schema.ExecuteNonQuery();
        transaction.Commit();
    }

    private static DateOnly HealthRecordDate(string key) => DateOnly.ParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal List<MedicationChange> MedicationChanges()
    {
        using var command = Cmd(local, "SELECT id,day,note FROM medication_changes ORDER BY day DESC,id DESC");
        using var row = command.ExecuteReader();
        var results = new List<MedicationChange>();
        while (row.Read()) results.Add(new(row.GetInt64(0), HealthRecordDate(row.GetString(1)), row.GetString(2)));
        return results;
    }

    internal long SaveMedicationChange(MedicationChange original, DateOnly date, string note)
    {
        note = note.Trim();
        if (note.Length is 0 or > 500) throw new ArgumentException("Enter a medication change of up to 500 characters.");
        if (original.Id == 0)
        {
            using var insert = Cmd(local, """
                INSERT INTO medication_changes(day,note) VALUES($day,$note) RETURNING id
                """, ("$day", ReportRange.Key(date)), ("$note", note));
            return (long)insert.ExecuteScalar()!;
        }
        if (Execute(local, """
            UPDATE medication_changes SET day=$day,note=$note WHERE id=$id AND day=$oldDay AND note=$oldNote
            """, ("$day", ReportRange.Key(date)), ("$note", note), ("$id", original.Id),
            ("$oldDay", ReportRange.Key(original.Date)), ("$oldNote", original.Note)) != 1)
            throw new InvalidOperationException("This medication change has been edited or removed. Reopen Health records to refresh it.");
        return original.Id;
    }

    internal void RemoveMedicationChange(MedicationChange change)
    {
        if (Execute(local, "DELETE FROM medication_changes WHERE id=$id AND day=$day AND note=$note",
            ("$id", change.Id), ("$day", ReportRange.Key(change.Date)), ("$note", change.Note)) != 1)
            throw new InvalidOperationException("This medication change has been edited or removed. Reopen Health records to refresh it.");
    }

    internal List<MedicalDocument> MedicalDocuments()
    {
        using var command = Cmd(local, "SELECT id,day,title,file_name,length(contents) FROM medical_documents ORDER BY day DESC,id DESC");
        using var row = command.ExecuteReader();
        var documents = new List<MedicalDocument>();
        while (row.Read())
            documents.Add(new(row.GetInt64(0), HealthRecordDate(row.GetString(1)), row.GetString(2), row.GetString(3), row.GetInt64(4)));
        return documents;
    }

    internal long AddMedicalDocument(DateOnly date, string title, string path)
    {
        title = title.Trim();
        if (title.Length is 0 or > 160) throw new ArgumentException("Enter a document title of up to 160 characters.");
        using var input = File.OpenRead(path);
        if (input.Length is 0 or > 50 * 1024 * 1024)
            throw new ArgumentException("Choose a document between 1 byte and 50 MB.");

        using var transaction = local.BeginTransaction();
        using var insert = Cmd(local, """
            INSERT INTO medical_documents(day,title,file_name,contents)
            VALUES($day,$title,$name,zeroblob($size)) RETURNING id
            """, ("$day", ReportRange.Key(date)), ("$title", title), ("$name", Path.GetFileName(path)), ("$size", input.Length));
        insert.Transaction = transaction;
        var id = (long)insert.ExecuteScalar()!;
        using (var blob = new SqliteBlob(local, "medical_documents", "contents", id))
        {
            input.CopyTo(blob);
            if (blob.Position != blob.Length) throw new IOException("The file changed while it was being attached.");
        }
        transaction.Commit();
        return id;
    }

    internal void SaveMedicalDocumentCopy(MedicalDocument document, string path)
    {
        string destination = Path.GetFullPath(path);
        if (string.Equals(destination, LocalPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(destination, CatalogPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a file other than the CalorieContext diary or catalog.");

        ReportExport.SaveFile(destination, stream => CopyMedicalDocument(document, stream));
    }

    internal void CopyMedicalDocument(MedicalDocument document, Stream destination)
    {
        using var transaction = local.BeginTransaction(deferred: true);
        using var exists = Cmd(local, """
            SELECT 1 FROM medical_documents WHERE id=$id AND day=$day AND file_name=$name AND title=$title AND length(contents)=$size
            """, MedicalDocumentParameters(document));
        exists.Transaction = transaction;
        if (exists.ExecuteScalar() is null) throw new InvalidOperationException("This document is no longer available.");
        using var blob = new SqliteBlob(local, "medical_documents", "contents", document.Id, readOnly: true);
        blob.CopyTo(destination);
    }

    internal void RemoveMedicalDocument(MedicalDocument document)
    {
        if (Execute(local, """
            DELETE FROM medical_documents WHERE id=$id AND day=$day AND file_name=$name AND title=$title AND length(contents)=$size
            """, MedicalDocumentParameters(document)) != 1) throw new InvalidOperationException("This document is no longer available.");
    }

    internal long UpdateMedicalDocument(MedicalDocument document, DateOnly date, string title)
    {
        title = title.Trim();
        if (title.Length is 0 or > 160) throw new ArgumentException("Enter a document title of up to 160 characters.");
        if (Execute(local, """
            UPDATE medical_documents SET day=$newDay,title=$newTitle
            WHERE id=$id AND day=$day AND file_name=$name AND title=$title AND length(contents)=$size
            """, [.. MedicalDocumentParameters(document), ("$newDay", ReportRange.Key(date)), ("$newTitle", title)]) != 1)
            throw new InvalidOperationException("This document has been edited or removed. Reopen Health records to refresh it.");
        return document.Id;
    }

    private static (string, object?)[] MedicalDocumentParameters(MedicalDocument document) =>
    [
        ("$id", document.Id), ("$day", ReportRange.Key(document.Date)), ("$name", document.FileName),
        ("$title", document.Title), ("$size", document.Bytes)
    ];
}
