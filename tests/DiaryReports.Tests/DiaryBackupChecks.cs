using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

internal static class DiaryBackupChecks
{
    private const string SourceProfile = """{"Hyperlipidemia":true,"Ibs":true}""";
    private const string PreviousProfile = """{"Ibd":true}""";
    private const string Credential = "fixture-encrypted-desktop-credential";

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("CalorieContext-backup-test-");
        try { CheckRoundTrip(directory.FullName); }
        finally { directory.Delete(recursive: true); }
        Console.WriteLine("Portable diary backup, health/profile recovery, archive validation, and restore locking checks passed.");
    }

    private static void CheckRoundTrip(string directory)
    {
        string sourcePath = Path.Combine(directory, "source.sqlite");
        string legacyProfile = Path.Combine(directory, "health-profile.json");
        string archive = Path.Combine(directory, "backup.zip");
        byte[] attachment = Encoding.UTF8.GetBytes("%PDF-1.7 synthetic lab attachment");

        using (var source = CreateDiary(sourcePath, "Breakfast"))
        {
            Execute(source, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;");
            File.WriteAllText(legacyProfile, SourceProfile);
            using var insert = source.CreateCommand();
            insert.CommandText = "INSERT INTO medical_documents VALUES (1,$file); INSERT INTO lab_results VALUES (1,'Lab panel');";
            insert.Parameters.AddWithValue("$file", attachment);
            insert.ExecuteNonQuery();
            Execute(source, $"""
                INSERT INTO health_events VALUES ('appointment-1','Follow-up');
                INSERT INTO health_calendar_connections VALUES (1,'dedicated-calendar',CAST('{Credential}' AS BLOB));
                INSERT INTO health_calendar_pending_signin VALUES (1,CAST('{Credential}' AS BLOB));
                INSERT INTO health_calendar_links VALUES ('appointment-1',1,'remote-event-id');
                """);

            new DiaryBackup(sourcePath).Create(archive);
            Require((long)Read(source, "SELECT count(*) FROM health_calendar_connections WHERE credentials IS NOT NULL") == 1,
                "Creating a backup preserves the current calendar sign-in");
            Require((string)Read(source, "PRAGMA journal_mode") == "wal", "Creating a backup preserves the current journal mode");
            Require(File.ReadAllText(legacyProfile) == SourceProfile, "Creating a backup leaves the legacy health profile intact");
        }

        string restoredPath = Path.Combine(directory, "existing", "diary.sqlite");
        Directory.CreateDirectory(Path.GetDirectoryName(restoredPath)!);
        using (var previous = CreateDiary(restoredPath, "Previous lunch"))
        {
            Execute(previous, "PRAGMA journal_mode=WAL");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(restoredPath)!, "health-profile.json"), PreviousProfile);
        }

        var restore = new DiaryBackup(restoredPath);
        using (var prepared = DiaryBackup.Prepare(archive))
        {
            Require(!Encoding.UTF8.GetString(File.ReadAllBytes(prepared.DatabasePath)).Contains(Credential, StringComparison.Ordinal),
                "Portable snapshots omit credentials even in freed pages");
            string recovery;
            using (DiaryBackup.LockDiary(Path.GetDirectoryName(restoredPath)!, FileShare.None)) recovery = restore.Restore(prepared)!;
            Require(File.Exists(recovery), "A recovery backup is available for the previous diary");

            using (var restored = OpenDiary(restoredPath))
            {
                Require((string)Read(restored, "SELECT name FROM entries") == "Breakfast", "Restore replaces the entire diary");
                Require((string)Read(restored, "SELECT result FROM lab_results") == "Lab panel", "Laboratory results round-trip");
                Require(((byte[])Read(restored, "SELECT contents FROM medical_documents")).SequenceEqual(attachment), "Attachments in WAL pages round-trip");
                Require((string)Read(restored, "SELECT title FROM health_events") == "Follow-up", "Appointments round-trip");
                Require((string)Read(restored, "SELECT remote_id FROM health_calendar_links") == "remote-event-id", "Calendar links round-trip");
                Require((long)Read(restored, "SELECT count(*) FROM health_calendar_pending_signin") == 0, "Unfinished calendar sign-ins are excluded");
                Require(HealthProfileStorage.Load(restored, restoredPath) == SourceProfile, "Previous legacy profiles cannot overwrite a restored profile");
                HealthProfileStorage.Save(restored, "{}");
                Require(HealthProfileStorage.Load(restored, restoredPath) == "{}", "Profile edits save in the diary");
            }

            using (var recovered = DiaryBackup.Prepare(recovery))
            using (var previous = OpenDiary(recovered.DatabasePath))
            {
                Require((string)Read(previous, "SELECT name FROM entries") == "Previous lunch", "The recovery archive contains the previous diary");
                Require(HealthProfileStorage.Load(previous, recovered.DatabasePath) == PreviousProfile, "The recovery archive contains the previous health profile");
            }

            string freshPath = Path.Combine(directory, "new", "diary.sqlite");
            Require(new DiaryBackup(freshPath).Restore(prepared) is null, "A new installation needs no recovery backup");
            using var fresh = OpenDiary(freshPath);
            Require((string)Read(fresh, "SELECT name FROM entries") == "Breakfast", "The backup opens on a new installation");
            Require(HealthProfileStorage.Load(fresh, freshPath) == SourceProfile, "Health profile works on a new installation");
        }

        File.Copy(archive, Path.Combine(directory, "damaged.zip"));
        string damaged = Path.Combine(directory, "damaged.zip");
        using (var zip = ZipFile.Open(damaged, ZipArchiveMode.Update))
        using (var database = zip.GetEntry("diary.sqlite")!.Open())
        {
            database.Position = database.Length - 1;
            int last = database.ReadByte();
            database.Position--;
            database.WriteByte((byte)(last ^ 1));
        }
        try
        {
            using var rejected = DiaryBackup.Prepare(damaged);
            throw new InvalidOperationException("A ZIP with altered diary contents was accepted.");
        }
        catch (InvalidDataException) { }

        using var unchanged = OpenDiary(restoredPath);
        Require((string)Read(unchanged, "SELECT name FROM entries") == "Breakfast", "Invalid backup leaves current data intact");
        CheckExclusiveAccess(Path.GetDirectoryName(restoredPath)!);
    }

    private static void CheckExclusiveAccess(string directory)
    {
        using (DiaryBackup.LockDiary(directory, FileShare.ReadWrite))
        {
            using var reader = DiaryBackup.LockDiary(directory, FileShare.ReadWrite);
            try
            {
                using var restore = DiaryBackup.LockDiary(directory, FileShare.None);
                throw new InvalidOperationException("A restore acquired the diary while the app was open.");
            }
            catch (IOException) { }
        }
        using var exclusive = DiaryBackup.LockDiary(directory, FileShare.None);
        try
        {
            using var reader = DiaryBackup.LockDiary(directory, FileShare.ReadWrite);
            throw new InvalidOperationException("A new app instance acquired the diary during a restore.");
        }
        catch (IOException) { }
    }

    private static SqliteConnection CreateDiary(string path, string entry)
    {
        var diary = OpenDiary(path);
        Execute(diary, """
            CREATE TABLE entries(id INTEGER PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE exercises(id INTEGER PRIMARY KEY);
            CREATE TABLE checkins(day TEXT PRIMARY KEY);
            CREATE TABLE lab_results(id INTEGER PRIMARY KEY, result TEXT);
            CREATE TABLE medical_documents(id INTEGER PRIMARY KEY, contents BLOB NOT NULL);
            CREATE TABLE health_events(uid TEXT PRIMARY KEY, title TEXT NOT NULL);
            CREATE TABLE health_calendar_connections(provider INTEGER PRIMARY KEY, calendar_id TEXT, credentials BLOB);
            CREATE TABLE health_calendar_pending_signin(provider INTEGER PRIMARY KEY, credentials BLOB NOT NULL);
            CREATE TABLE health_calendar_links(local_uid TEXT PRIMARY KEY, provider INTEGER REFERENCES health_calendar_connections, remote_id TEXT);
            """);
        using var command = diary.CreateCommand();
        command.CommandText = "INSERT INTO entries VALUES (1,$entry)";
        command.Parameters.AddWithValue("$entry", entry);
        command.ExecuteNonQuery();
        return diary;
    }

    private static SqliteConnection OpenDiary(string path)
    {
        var diary = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        diary.Open();
        return diary;
    }

    private static void Execute(SqliteConnection diary, string sql)
    {
        using var command = diary.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object Read(SqliteConnection diary, string sql)
    {
        using var command = diary.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()!;
    }

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }
}
