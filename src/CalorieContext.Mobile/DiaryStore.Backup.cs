using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    // The provider can return a non-seekable stream. Hash in bounded chunks and
    // leave the staged copy ready for another attempt.
    internal static void VerifyDelivery(Stream staged, Stream delivered)
    {
        staged.Position = 0;
        var expected = System.Security.Cryptography.SHA256.HashData(staged);
        staged.Position = 0;
        if (!System.Security.Cryptography.SHA256.HashData(delivered).AsSpan().SequenceEqual(expected))
            throw new IOException("The saved file differs from the diary export. Choose another location.");
    }

    internal AndroidBackupSummary StageVerifiedBackup(Stream archive, string cacheDirectory, DateTimeOffset createdAt,
        char[]? password = null)
    {
        if (password is null)
            ExportBackup(archive, cacheDirectory, createdAt);
        else
        {
            using var zip = AndroidBackupFile.Temporary(cacheDirectory);
            ExportBackup(zip, cacheDirectory, createdAt);
            AndroidBackupFile.Protect(zip, archive, password);
        }
        archive.Position = 0;
        using var preview = password is null ? PrepareAndroidBackup(archive, cacheDirectory)
            : AndroidBackupFile.Unlock(archive, cacheDirectory, password);
        archive.Position = 0;
        return preview.Summary;
    }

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
