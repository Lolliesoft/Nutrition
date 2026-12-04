using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed class DiaryBackup(string diaryPath)
{
    private const string Format = "CalorieContext.DiaryBackup";
    private const int FormatVersion = 1;
    private const string ManifestName = "backup.json";
    private const string DatabaseName = "diary.sqlite";
    private const int BufferSize = 128 * 1024;

    internal string RecoveryDirectory => Path.Combine(Path.GetDirectoryName(diaryPath)!, "Diary backups");

    internal static FileStream LockDiary(string dataDirectory, FileShare sharing)
    {
        Directory.CreateDirectory(dataDirectory);
        return new FileStream(Path.Combine(dataDirectory, "diary-access.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, sharing);
    }

    internal void Create(string archivePath)
    {
        if (!Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Save the backup with a .zip file extension.", nameof(archivePath));
        using var work = new WorkingDirectory();
        SnapshotDiary(work.DatabasePath);
        WriteArchive(work.DatabasePath, archivePath);
    }

    private void SnapshotDiary(string snapshotPath)
    {
        using var source = OpenDatabase(diaryPath, SqliteOpenMode.ReadOnly);
        using var snapshot = OpenDatabase(snapshotPath, SqliteOpenMode.ReadWriteCreate);
        source.BackupDatabase(snapshot);

        using var command = snapshot.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=DELETE";
        if (!Equals(command.ExecuteScalar(), "delete"))
            throw new IOException("CalorieContext could not prepare a standalone diary file for backup.");

        HealthProfileStorage.Load(snapshot, diaryPath);

        // Preserve event links and remove the Windows account's saved authorization, including freed pages.
        command.CommandText = """
            UPDATE health_calendar_connections SET credentials=NULL WHERE credentials IS NOT NULL;
            DELETE FROM health_calendar_pending_signin;
            VACUUM;
            """;
        command.ExecuteNonQuery();
    }

    private static void WriteArchive(string snapshotPath, string archivePath)
    {
        string absolutePath = Path.GetFullPath(archivePath);
        string stagingPath = Path.Combine(Path.GetDirectoryName(absolutePath)!, $".caloriecontext-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var snapshot = File.OpenRead(snapshotPath))
            using (var output = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var metadata = new Manifest(Format, FormatVersion, DateTimeOffset.UtcNow, snapshot.Length,
                    Convert.ToHexString(SHA256.HashData(snapshot)));
                snapshot.Position = 0;
                using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                {
                    using (var manifest = zip.CreateEntry(ManifestName).Open()) JsonSerializer.Serialize(manifest, metadata);
                    using var database = zip.CreateEntry(DatabaseName, CompressionLevel.Fastest).Open();
                    snapshot.CopyTo(database);
                }
                output.Flush(flushToDisk: true);
            }
            File.Move(stagingPath, absolutePath, overwrite: true);
        }
        finally { TryDelete(stagingPath); }
    }

    internal static PreparedBackup Prepare(string archivePath)
    {
        var work = new WorkingDirectory();
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            var manifest = zip.GetEntry(ManifestName);
            var database = zip.GetEntry(DatabaseName);
            if (zip.Entries.Count != 2 || manifest is null || manifest.Length is < 1 or > 16_384 || database is null)
                throw new InvalidDataException("Choose a ZIP created by CalorieContext's Create backup command.");

            byte[] metadata = new byte[(int)manifest.Length];
            using (var entry = manifest.Open())
            {
                entry.ReadExactly(metadata);
                if (entry.ReadByte() != -1) throw new InvalidDataException("The backup details are damaged.");
            }
            var backup = JsonSerializer.Deserialize<Manifest>(metadata);
            if (backup is null || backup.Kind != Format || backup.Version != FormatVersion)
                throw new InvalidDataException("Use a version of CalorieContext that supports this backup.");
            if (backup.DatabaseBytes < 1 || database.Length != backup.DatabaseBytes || backup.CreatedAt == default)
                throw new InvalidDataException("The backup is incomplete or damaged.");

            ExtractDatabase(database, work.DatabasePath, backup);
            VerifyDiary(work.DatabasePath);
            return new PreparedBackup(work, backup.CreatedAt);
        }
        catch
        {
            work.Dispose();
            throw;
        }
    }

    private static void ExtractDatabase(ZipArchiveEntry database, string path, Manifest backup)
    {
        using var input = database.Open();
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[BufferSize];
        long remaining = backup.DatabaseBytes;
        while (remaining > 0)
        {
            var chunk = buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining));
            input.ReadExactly(chunk);
            output.Write(chunk);
            hash.AppendData(chunk);
            remaining -= chunk.Length;
        }

        if (input.ReadByte() != -1 || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), backup.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The backup's diary data failed its integrity check.");
    }

    private static void VerifyDiary(string databasePath)
    {
        using var diary = OpenDatabase(databasePath, SqliteOpenMode.ReadOnly);
        using var command = diary.CreateCommand();
        command.CommandText = "PRAGMA trusted_schema=OFF";
        command.ExecuteNonQuery();
        command.CommandText = "PRAGMA quick_check(1)";
        if (!Equals(command.ExecuteScalar(), "ok")) throw new InvalidDataException("The diary database in this backup is damaged.");

        command.CommandText = """
            SELECT count(*) FROM pragma_table_list WHERE schema='main' AND type='table' AND name IN
                ('entries','exercises','checkins','lab_results','medical_documents','health_events','health_profile',
                 'health_calendar_connections','health_calendar_pending_signin');
            """;
        if ((long)command.ExecuteScalar()! != 9) throw new InvalidDataException("The backup is missing CalorieContext diary or health data tables.");

        command.CommandText = """
            SELECT EXISTS(SELECT 1 FROM health_profile WHERE id=1 AND typeof(json)='text')
                AND NOT EXISTS(SELECT 1 FROM health_calendar_connections WHERE credentials IS NOT NULL)
                AND NOT EXISTS(SELECT 1 FROM health_calendar_pending_signin);
            """;
        if ((long)command.ExecuteScalar()! != 1) throw new InvalidDataException("This archive does not contain a portable health profile and calendar configuration.");
    }

    // The caller closes the diary and holds the exclusive diary lock before applying the backup.
    internal string? Restore(PreparedBackup backup)
    {
        if (!File.Exists(diaryPath))
        {
            string stagingPath = $"{diaryPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(diaryPath)!);
                File.Copy(backup.DatabasePath, stagingPath);
                File.Move(stagingPath, diaryPath);
            }
            finally { TryDelete(stagingPath); }
            return null;
        }

        Directory.CreateDirectory(RecoveryDirectory);
        string recoveryPath = Path.Combine(RecoveryDirectory, $"Before-restore-{DateTime.Now:yyyy-MM-dd-HHmmss}-{Guid.NewGuid():N}.zip");
        Create(recoveryPath);
        using var source = OpenDatabase(backup.DatabasePath, SqliteOpenMode.ReadOnly);
        using var destination = OpenDatabase(diaryPath, SqliteOpenMode.ReadWrite);
        source.BackupDatabase(destination);
        return recoveryPath;
    }

    private static SqliteConnection OpenDatabase(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 5
        }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed record Manifest(string Kind, int Version, DateTimeOffset CreatedAt, long DatabaseBytes, string Sha256);

    internal sealed class PreparedBackup(WorkingDirectory work, DateTimeOffset createdAt) : IDisposable
    {
        internal string DatabasePath => work.DatabasePath;
        internal DateTimeOffset CreatedAt { get; } = createdAt;
        public void Dispose() => work.Dispose();
    }

    internal sealed class WorkingDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("CalorieContext-");
        internal string DatabasePath => Path.Combine(directory.FullName, DatabaseName);

        public void Dispose()
        {
            try { directory.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
