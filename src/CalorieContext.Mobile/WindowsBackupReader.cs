using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record BackupEntry(string Fingerprint, DiaryEntry Entry);

internal sealed record WindowsBackup(IReadOnlyList<BackupEntry> Entries, DiaryTargets Targets)
{
    internal DateOnly? FirstDay => Entries.Count == 0 ? null : Entries[0].Entry.Day;
    internal DateOnly? LastDay => Entries.Count == 0 ? null : Entries[^1].Entry.Day;
}

internal sealed record ImportPreview(int NewEntries, int AlreadyImported, DiaryTargets CurrentTargets);

internal sealed record ImportResult(int AddedEntries, int AlreadyImported, bool AppliedTargets, DateOnly? LatestAddedDay);

internal static class WindowsBackupReader
{
    internal static WindowsBackup Read(Stream selectedArchive, string cacheDirectory)
    {
        string workingPath = Path.Combine(cacheDirectory, $"windows-backup-{Guid.NewGuid():N}");
        var working = Directory.CreateDirectory(workingPath);
        string databasePath = Path.Combine(workingPath, "diary.sqlite");
        string archivePath = Path.Combine(workingPath, "backup.zip");
        try
        {
            using (var database = new FileStream(databasePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (selectedArchive.CanSeek)
                {
                    DiaryBackupArchive.Extract(selectedArchive, database);
                }
                else
                {
                    using var stagedArchive = new FileStream(archivePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                    selectedArchive.CopyTo(stagedArchive);
                    stagedArchive.Position = 0;
                    DiaryBackupArchive.Extract(stagedArchive, database);
                }
            }
            return ReadDiary(databasePath);
        }
        finally
        {
            try
            {
                File.Delete(archivePath);
                File.Delete(databasePath + "-shm");
                File.Delete(databasePath + "-wal");
                File.Delete(databasePath);
                working.Delete();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static WindowsBackup ReadDiary(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA trusted_schema=OFF;";
        command.ExecuteNonQuery();
        command.CommandText = "PRAGMA quick_check(1);";
        if (!Equals(command.ExecuteScalar(), "ok"))
            throw new InvalidDataException("The diary database in this backup is damaged.");

        command.CommandText = """
            SELECT count(*) FROM pragma_table_list
            WHERE schema = 'main' AND type = 'table' AND name IN ('entries', 'settings');
            """;
        if (!Equals(command.ExecuteScalar(), 2L))
            throw new InvalidDataException("This backup is missing its food diary or target settings.");

        var entries = new List<BackupEntry>();
        command.CommandText = """
            SELECT id, day, meal, name, serving, quantity, calories, protein, carbs, fat
            FROM entries ORDER BY day, id;
            """;
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                if (Enumerable.Range(0, 6).Any(rows.IsDBNull))
                    throw new InvalidDataException("A diary entry is missing a required field.");

                string dayKey = rows.GetString(1);
                double quantity = rows.GetDouble(5);
                if (!DateOnly.TryParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
                    !double.IsFinite(quantity) || quantity <= 0)
                    throw new InvalidDataException("A diary entry has an invalid date or serving quantity.");

                var nutrition = new Nutrition(Amount(rows, 6), Amount(rows, 7), Amount(rows, 8), Amount(rows, 9));
                var entry = new DiaryEntry(0, day, rows.GetString(2), rows.GetString(3), null, null, nutrition)
                {
                    Serving = rows.GetString(4),
                    Quantity = quantity
                };
                entries.Add(new BackupEntry(Fingerprint(rows.GetInt64(0), dayKey, entry, quantity), entry));
            }
        }
        return new WindowsBackup(entries, DiaryTargets.Read(db));
    }

    private static double? Amount(SqliteDataReader rows, int column)
    {
        if (rows.IsDBNull(column))
            return null;
        var value = rows.GetDouble(column);
        if (!double.IsFinite(value))
            throw new InvalidDataException("A diary entry has an invalid nutrient amount.");
        return value;
    }

    // Match unchanged rows across backups. The source row ID also distinguishes identical foods logged twice.
    private static string Fingerprint(long id, string day, DiaryEntry entry, double quantity)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(id);
            writer.Write(day);
            writer.Write(entry.Meal);
            writer.Write(entry.Name);
            writer.Write(entry.Serving!);
            writer.Write(quantity);
            WriteAmount(writer, entry.Nutrition.Calories);
            WriteAmount(writer, entry.Nutrition.Protein);
            WriteAmount(writer, entry.Nutrition.Carbs);
            WriteAmount(writer, entry.Nutrition.Fat);
        }
        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
    }

    private static void WriteAmount(BinaryWriter writer, double? value)
    {
        writer.Write(value.HasValue);
        if (value is double known)
            writer.Write(known);
    }
}
