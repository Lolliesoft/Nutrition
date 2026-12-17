using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal void ExportBackup(Stream archive, string cacheDirectory, DateTimeOffset createdAt)
    {
        string snapshotPath = Path.Combine(cacheDirectory, $"android-diary-{Guid.NewGuid():N}.sqlite");
        try
        {
            SnapshotDiary(snapshotPath);
            using var database = File.OpenRead(snapshotPath);
            DiaryBackupArchive.WriteAndroid(database, archive, createdAt);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-journal", "-wal", "-shm" })
            {
                try { File.Delete(snapshotPath + suffix); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void SnapshotDiary(string snapshotPath)
    {
        using var snapshot = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = snapshotPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        snapshot.Open();
        using (var source = Open())
            source.BackupDatabase(snapshot);

        using var command = snapshot.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=DELETE;";
        if (!Equals(command.ExecuteScalar(), "delete"))
            throw new IOException("The backup could not be prepared as a standalone diary file.");

        // Rewrite the copy so that freed pages do not carry deleted records into the archive.
        ClearScanUndo(command);
        command.CommandText = "VACUUM;";
        command.ExecuteNonQuery();
        command.CommandText = "PRAGMA quick_check(1);";
        if (!Equals(command.ExecuteScalar(), "ok"))
            throw new InvalidDataException("The diary data could not be verified for backup.");
    }
}
