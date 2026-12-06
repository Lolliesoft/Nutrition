using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileBackupExportChecks
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("CalorieContext-android-backup-");
        try
        {
            CheckExport(directory.FullName);
            Console.WriteLine("Android backup export passed for snapshot consistency, data coverage, and archive validation.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }

    private static void CheckExport(string directory)
    {
        string sourcePath = Path.Combine(directory, "original.sqlite");
        string cache = Directory.CreateDirectory(Path.Combine(directory, "cache")).FullName;
        var day = new DateOnly(2026, 12, 5);
        var createdAt = new DateTimeOffset(2026, 12, 5, 15, 23, 0, TimeSpan.Zero);
        var targets = new DiaryTargets(2000, 110, 260, 70);
        var advisor = new HealthAdvisorSettings(new(true, 2000), new(true, 18), default);
        var food = new DiaryEntry(0, day, "Lunch", "Test salad", 175, 1234, new Nutrition(151, null, 22, 0)
        {
            Details = default(NutritionDetails) with { Sodium = 91 }
        });
        var weight = new WeightCheckIn(day, 175.5, WeightUnit.Pounds);
        const string deletedName = "Deleted activity fixture 41bda1d64f";
        const string barcode = "036000291452";
        var source = new DiaryStore(sourcePath);
        source.Save(food);
        source.Save(food with { Day = day.AddDays(1), Name = "Draft salad" }, EntryDestination.Draft);
        source.SaveMeal(day, food.Meal, "Test lunch");
        source.SaveTargetEdits(default, targets);
        source.SaveHealthAdvisorSettings(advisor);
        source.SaveProduct(new SavedProduct(barcode, "Test snack", "1 packet", new Nutrition(100, 2, 18, 3)), editing: false);
        source.SaveWeight(weight);
        source.SaveActivity(new ActivityCheckIn(0, day, "Walking", 25));

        using var archive = new MemoryStream();
        using (var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Pooling = false }.ToString()))
        {
            writer.Open();
            Execute(writer, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; PRAGMA secure_delete=OFF;");
            Execute(writer, $"""
                UPDATE settings SET value = 2100 WHERE key = 'calorie_target';
                INSERT INTO windows_imports (fingerprint) VALUES ('export-test');
                INSERT INTO activity_checkins (day, name, minutes) VALUES ('2026-12-05','{deletedName}',15);
                DELETE FROM activity_checkins WHERE name = '{deletedName}';
                """);
            var marker = Encoding.UTF8.GetBytes(deletedName);
            using (var wal = new FileStream(sourcePath + "-wal", FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var journalBytes = new byte[checked((int)wal.Length)];
                wal.ReadExactly(journalBytes);
                Require(journalBytes.AsSpan().IndexOf(marker) >= 0, "The WAL contains the deleted test record.");
            }

            using (var pending = writer.BeginTransaction())
            {
                using var command = writer.CreateCommand();
                command.Transaction = pending;
                command.CommandText = "UPDATE entries SET name = 'Pending change';";
                command.ExecuteNonQuery();
                source.ExportBackup(archive, cache, createdAt);
                pending.Rollback();
            }
            using var journal = writer.CreateCommand();
            journal.CommandText = "PRAGMA journal_mode;";
            Require(Equals(journal.ExecuteScalar(), "wal") && source.ReadDay(day).Single().Name == food.Name,
                "Export leaves the source diary and journal mode intact.");
        }

        string copyPath = Path.Combine(directory, "exported.sqlite");
        var bytes = ReadArchive(archive, createdAt);
        Require(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(deletedName)) == -1, "The archive excludes freed SQLite pages with deleted data.");
        File.WriteAllBytes(copyPath, bytes);
        var copy = new DiaryStore(copyPath);
        var copiedFood = copy.ReadDay(day).Single();
        Require(copiedFood == food with { Id = copiedFood.Id }, "The snapshot preserves diary entries and Nutrition Facts, excluding the uncommitted edit.");
        Require(copy.ReadProfileSettings() == new ProfileSettings(targets with { Calories = 2100 }, advisor),
            "The snapshot includes committed targets from WAL and Health Advisor preferences.");
        Require(copy.ReadSavedMeals().Single().Name == "Test lunch" && copy.ReadSavedProduct(barcode)?.Name == "Test snack"
            && copy.ReadMealPlan(day.AddDays(1)).Draft.Single().Name == "Draft salad",
            "Saved meals, meal drafts, and barcode labels are preserved.");
        var checkIns = copy.ReadCheckInDay(day);
        Require(checkIns.Weight == weight && checkIns.Activities.Single().Name == "Walking" && checkIns.ActivityMinutes == 25,
            "Weight and activity check-ins are preserved.");
        var imported = new WindowsBackup([new BackupEntry("export-test", food)], default);
        Require(copy.PreviewImport(imported).AlreadyImported == 1, "The snapshot preserves Windows import history.");

        archive.Position = 0;
        using var windowsOutput = new MemoryStream();
        try
        {
            DiaryBackupArchive.Extract(archive, windowsOutput);
            throw new InvalidOperationException("The Windows importer accepted an Android ZIP.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("Android backup", StringComparison.Ordinal)) { }
        Require(windowsOutput.Length == 0, "The Android archive is identified before a Windows import writes any contents.");

        using var readOnly = new MemoryStream([], writable: false);
        try
        {
            source.ExportBackup(readOnly, cache, createdAt);
            throw new InvalidOperationException("Export succeeded with a read-only destination.");
        }
        catch (ArgumentException) { }
        Require(!Directory.EnumerateFileSystemEntries(cache).Any(), "Successful and failed exports clean up their private snapshot files.");
    }

    private static byte[] ReadArchive(MemoryStream archive, DateTimeOffset createdAt)
    {
        archive.Position = 0;
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        Require(zip.Entries.Select(entry => entry.FullName).SequenceEqual(["backup.json", "diary.sqlite"]), "The ZIP has the two expected files.");
        using var metadata = zip.GetEntry("backup.json")!.Open();
        using var manifest = JsonDocument.Parse(metadata);
        using var snapshot = zip.GetEntry("diary.sqlite")!.Open();
        using var bytes = new MemoryStream();
        snapshot.CopyTo(bytes);
        byte[] database = bytes.ToArray();
        var root = manifest.RootElement;
        Require(root.GetProperty("Kind").GetString() == "CalorieContext.AndroidBackup" && root.GetProperty("Version").GetInt32() == 1
            && root.GetProperty("CreatedAt").GetDateTimeOffset() == createdAt && root.GetProperty("DatabaseBytes").GetInt64() == database.Length
            && root.GetProperty("Sha256").GetString() == Convert.ToHexString(SHA256.HashData(database)),
            "The Android-format manifest identifies the snapshot and verifies its bytes.");
        return database;
    }

    private static void Execute(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
