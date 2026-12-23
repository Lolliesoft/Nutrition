using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record DiaryStorage(long DatabaseBytes, long ReusableBytes, long FoodEntries, long AttachmentBytes)
{
    // VACUUM can need up to twice the database size alongside the original.
    internal long TemporaryBytes => checked(DatabaseBytes * 2 + 1024 * 1024);
}

internal sealed partial class DiaryStore
{
    private static void ValidateDiaryStructure(SqliteCommand command)
    {
        // Keep validation in step with the columns required by Android backups.
        command.Parameters.Clear();
        foreach (var (name, columns) in BackupTables)
        {
            command.CommandText = $"SELECT {columns} FROM main.{name} LIMIT 0;";
            command.ExecuteNonQuery();
        }
        command.CommandText = "PRAGMA main.foreign_key_check;";
        if (command.ExecuteScalar() != null)
            throw new InvalidDataException("Some diary records have missing links. Keep your last good backup.");
    }

    internal DiaryStorage ReadStorage(bool verify = false)
    {
        using var db = Open(pooling: false);
        return ReadStorage(db, verify);
    }

    private static DiaryStorage ReadStorage(SqliteConnection db, bool verify)
    {
        using var tx = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        if (verify)
        {
            command.CommandText = "PRAGMA main.integrity_check(1);";
            if (!Equals(command.ExecuteScalar(), "ok"))
                throw new InvalidDataException("The diary failed its storage check. Keep your last good backup.");
            ValidateDiaryStructure(command);
        }

        // Read logical pages, including committed writes still in the journal.
        // SQLite can measure BLOB lengths without loading the document contents.
        command.CommandText = $"""
            SELECT page_size * page_count, page_size * freelist_count,
                   (SELECT COUNT(*) FROM entries),
                   (SELECT COALESCE(SUM(length(contents)), 0) FROM {HealthDocumentsTable})
            FROM pragma_page_size, pragma_page_count, pragma_freelist_count;
            """;
        using var row = command.ExecuteReader();
        row.Read();
        return new(row.GetInt64(0), row.GetInt64(1), row.GetInt64(2), row.GetInt64(3));
    }

    internal (DiaryStorage Before, DiaryStorage After) CompactDiary(Func<long>? freeSpace = null)
    {
        using var db = Open(pooling: false);
        var before = ReadStorage(db, verify: true);
        if (before.ReusableBytes == 0) return (before, before);
        var folder = Path.GetDirectoryName(Path.GetFullPath(db.DataSource))!;
        if ((freeSpace?.Invoke() ?? BackupInput.AvailableBytes(folder)) < before.TemporaryBytes)
            throw new IOException("There isn’t enough temporary space. Free some device storage and try again.");

        // Let SQLite own the entire rewrite and rollback. Never replace a live
        // file by copying a snapshot over it or deleting journal files.
        using var command = db.CreateCommand();
        command.CommandText = "VACUUM main;";
        command.ExecuteNonQuery();
        return (before, ReadStorage(db, verify: true));
    }
}
