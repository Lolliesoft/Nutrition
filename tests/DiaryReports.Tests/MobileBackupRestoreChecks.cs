using System.IO.Compression;
using System.Text.Json.Nodes;
using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileBackupRestoreChecks
{
    private static readonly DateOnly Day = new(2026, 12, 5);
    private static readonly DateTimeOffset SavedAt = new(2026, 12, 7, 14, 0, 0, TimeSpan.Zero);
    private static readonly DiaryTargets Targets = new(2100, 110, null, 70);
    private static readonly HealthAdvisorSettings Advisor = new(new(true, 1800), default, new(true, 45));
    private static readonly DiaryEntry Food = new(0, Day, "Lunch", "Archived lunch", 160, 42, new Nutrition(240, null, 17, 0)
    {
        Details = default(NutritionDetails) with { Sodium = 95 }
    });
    private static readonly SavedProduct Product = new("036000291452", "Archived product", "1 package", new Nutrition(42, 3, 4, 5));
    private static readonly WeightCheckIn Weight = new(Day, 78, WeightUnit.Kilograms);

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-restore-");
        try
        {
            CheckRestore(folder.FullName);
            CheckDiaryLinks(folder.FullName);
            Console.WriteLine("Android backup restore passed for fresh and existing diaries, recovery files, rejected archives, and transactional rollback.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckRestore(string root)
    {
        string cache = Directory.CreateDirectory(Path.Combine(root, "cache #1")).FullName;
        string archivedPath = Path.Combine(root, "archived.sqlite");
        var archived = new DiaryStore(archivedPath);
        var imported = new WindowsBackup([new BackupEntry("archived-import", Food with { Day = Day.AddDays(-1), Name = "Imported dish" })], default);
        archived.Import(imported, useTargets: false);
        archived.Save(Food);
        archived.Save(Food with { Day = Day.AddDays(1), Name = "Planned lunch" }, EntryDestination.Draft);
        archived.SaveMeal(Day, "Lunch", "Archived saved meal");
        archived.SaveTargetEdits(default, Targets);
        archived.SaveHealthAdvisorSettings(Advisor);
        archived.SaveProduct(Product, editing: false);
        archived.SaveWeight(Weight);
        archived.SaveActivity(new ActivityCheckIn(0, Day, "Walk", 15));
        Execute(archivedPath, "UPDATE sqlite_sequence SET seq = 120 WHERE name = 'entries';");

        using var archive = new MemoryStream();
        archived.ExportBackup(archive, cache, SavedAt);
        using (var pickerStream = new NonSeekableArchive(archive.ToArray()))
        using (var prepared = DiaryStore.PrepareAndroidBackup(pickerStream, cache))
        {
            Require(prepared.Summary == new AndroidBackupSummary(SavedAt, Day.AddDays(-1), Day, 2, 1, 1, 1, 1, 1, Targets, true, 0, null, null, PlanCount: 1)
                { LastCheckInDay = Day },
                "Preview reports the exact dates, counts, and presence of settings in the archive.");

            var fresh = new DiaryStore(Path.Combine(root, "fresh.sqlite"));
            Require(!fresh.HasBackupData(), "A fresh diary does not need a recovery copy.");
            fresh.RestoreAndroidBackup(prepared, cache, saveRecovery: null);
            RequireRestored(fresh, imported);
            fresh.Save(Food with { Day = Day.AddDays(2) });
            Require(fresh.ReadDay(Day.AddDays(2)).Single().Id == 121, "Restore preserves the entry ID counter.");

            string originalPath = Path.Combine(root, "existing.sqlite");
            var existing = new DiaryStore(originalPath);
            var prior = Food with { Name = "Current dinner", Meal = "Dinner" };
            var priorTargets = new DiaryTargets(1750, 90, 160, 55);
            existing.Save(prior);
            existing.SaveTargetEdits(default, priorTargets);
            existing.SaveMeal(Day, "Dinner", "Current saved meal");
            Execute(originalPath, "PRAGMA journal_mode=WAL;");

            Reject<InvalidDataException>(() => existing.RestoreAndroidBackup(prepared, cache, saveRecovery: null), "recovery copy");
            Reject<IOException>(() => existing.RestoreAndroidBackup(prepared, cache, _ => throw new IOException("Write failed.")), "Write failed");
            Require(existing.ReadDay(Day).Single().Name == prior.Name && existing.ReadTargets() == priorTargets,
                "No changes are applied when a required recovery copy is missing or fails to save.");

            using var recovery = new MemoryStream();
            existing.RestoreAndroidBackup(prepared, cache, stream =>
            {
                Require(existing.ReadDay(Day).Single().Name == prior.Name, "The old diary remains available while saving recovery.");
                using var competing = new SqliteConnection($"Data Source={originalPath};Pooling=False;Default Timeout=0");
                competing.Open();
                using var write = competing.CreateCommand();
                write.CommandTimeout = 1;
                write.CommandText = "UPDATE entries SET name='Concurrent write';";
                try
                {
                    write.ExecuteNonQuery();
                    throw new InvalidOperationException("A concurrent writer bypassed the restore transaction.");
                }
                catch (SqliteException error) when (error.SqliteErrorCode == 5) { }
                stream.CopyTo(recovery);
            });
            RequireRestored(existing, imported);
            recovery.Position = 0;
            using var recovered = DiaryStore.PrepareAndroidBackup(recovery, cache);
            Require(recovered.Summary.Targets == priorTargets && recovered.Summary.Entries == 1,
                "The recovery ZIP preserves the live diary and its settings from before the restore.");
            using var secondRecovery = new MemoryStream();
            existing.RestoreAndroidBackup(recovered, cache, stream => stream.CopyTo(secondRecovery));
            Require(existing.ReadDay(Day).Single().Name == prior.Name &&
                existing.ReadSavedMeals().Single().Name == "Current saved meal" && existing.ReadTargets() == priorTargets,
                "The recovery ZIP can restore the prior diary, settings, and foods with their original IDs.");

            Execute(originalPath, """
                CREATE TRIGGER fail_restore BEFORE INSERT ON saved_products
                BEGIN SELECT RAISE(ABORT, 'Simulated restore failure'); END;
                """);
            Reject<SqliteException>(() => existing.RestoreAndroidBackup(prepared, cache, stream => stream.CopyTo(Stream.Null)),
                "Simulated restore failure");
            Require(existing.ReadDay(Day).Single().Name == prior.Name && existing.ReadSavedMeals().Single().Name == "Current saved meal"
                && existing.ReadTargets() == priorTargets, "An interrupted restore rolls back earlier deletes and inserts.");

            Execute(originalPath, """
                DROP TRIGGER fail_restore;
                CREATE TRIGGER skip_restore BEFORE INSERT ON entries WHEN NEW.id = 2
                BEGIN SELECT RAISE(IGNORE); END;
                """);
            Reject<InvalidDataException>(() => existing.RestoreAndroidBackup(prepared, cache, stream => stream.CopyTo(Stream.Null)),
                "records were not restored");
            Require(existing.ReadDay(Day).Single().Name == prior.Name && existing.ReadDay(Day.AddDays(-1)).Count == 0 &&
                existing.ReadTargets() == priorTargets && existing.ReadSavedMeals().Single().Name == "Current saved meal",
                "A silently skipped entry rolls back all restored days, settings, and saved meals.");
        }

        using var windowsZip = new MemoryStream();
        using (var snapshot = File.Open(archivedPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            DiaryBackupArchive.Write(snapshot, windowsZip, SavedAt);
        windowsZip.Position = 0;
        Reject<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(windowsZip, cache), "Import Windows backup");

        using (var zip = new ZipArchive(archive, ZipArchiveMode.Update, leaveOpen: true))
        {
            var metadata = zip.GetEntry("backup.json")!;
            JsonNode details;
            using (var input = metadata.Open())
                details = JsonNode.Parse(input)!;
            metadata.Delete();
            details["Sha256"] = new string('0', 64);
            using var output = zip.CreateEntry("backup.json").Open();
            System.Text.Json.JsonSerializer.Serialize(output, details);
        }
        archive.Position = 0;
        Reject<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(archive, cache), "integrity check");

        Execute(archivedPath, "UPDATE entries SET day='2026-02-30' WHERE day='2026-12-05';");
        using var invalidDates = new MemoryStream();
        archived.ExportBackup(invalidDates, cache, SavedAt);
        invalidDates.Position = 0;
        Reject<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(invalidDates, cache), "unreadable");

        Execute(archivedPath, "PRAGMA user_version = 999;");
        using var futureVersion = new MemoryStream();
        using (var snapshot = File.Open(archivedPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            DiaryBackupArchive.WriteAndroid(snapshot, futureVersion, SavedAt);
        futureVersion.Position = 0;
        Reject<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(futureVersion, cache), "cannot restore");
        Require(!Directory.EnumerateFileSystemEntries(cache).Any(), "Preview and recovery staging are cleaned up after use or rejection.");
    }

    private static void CheckDiaryLinks(string root)
    {
        string path = Path.Combine(root, "invalid-links.sqlite");
        var store = new DiaryStore(path);
        store.Save(Food);
        store.Save(Food with { Day = Day.AddDays(-1) });
        foreach (string expression in new[] { "NULL", "hex(zeroblob(16))", "'not-a-guid'" })
        {
            Execute(path, $"UPDATE entries SET transfer_id = {expression} WHERE id = 1;");
            using var archive = new MemoryStream();
            Reject<InvalidDataException>(() => store.StageVerifiedBackup(archive, root, SavedAt), "transfer ID");
        }
        // The unique index is case-sensitive. Both values still map to the same Windows ID.
        Execute(path, "UPDATE entries SET transfer_id = CASE id WHEN 1 THEN 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa' ELSE 'AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA' END;");
        using var duplicate = new MemoryStream();
        Reject<InvalidDataException>(() => store.StageVerifiedBackup(duplicate, root, SavedAt), "repeated diary transfer IDs");

        // A schema 18 backup predates transfer IDs entirely. Restoring it must still generate usable IDs.
        Execute(path, """
            DROP TRIGGER entries_transfer_identity;
            DROP INDEX entries_transfer_id;
            ALTER TABLE entries DROP COLUMN transfer_id;
            ALTER TABLE entries DROP COLUMN windows_origin;
            PRAGMA user_version = 18;
            """);
        using var legacy = new MemoryStream();
        using (var snapshot = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            DiaryBackupArchive.WriteAndroid(snapshot, legacy, SavedAt);
        legacy.Position = 0;
        using var preview = DiaryStore.PrepareAndroidBackup(legacy, root);
        var upgraded = new DiaryStore(Path.Combine(root, "restored-legacy.sqlite"));
        upgraded.RestoreAndroidBackup(preview, root, null);
        var entries = upgraded.ReadDiaryTransfer(Day.AddDays(-1), Day).Entries;
        Require(entries.Length == 2 && entries[0].Id != entries[1].Id, "Old archives get distinct IDs on restore.");
    }

    private static void RequireRestored(DiaryStore diary, WindowsBackup imported)
    {
        var restored = diary.ReadDay(Day).Single();
        Require(restored == Food with { Id = restored.Id } && restored.Id == 2, "Restore preserves entry IDs, portions, and nutrient data.");
        Require(diary.ReadProfileSettings() == new ProfileSettings(Targets, Advisor), "Restore preserves targets and Health Advisor preferences.");
        Require(diary.ReadMealPlan(Day.AddDays(1)).Draft.Single().Name == "Planned lunch", "Restore preserves drafts.");
        var meal = diary.ReadSavedMeals().Single();
        Require(meal.Name == "Archived saved meal" && diary.ReadSavedMealEntries(meal, Day).Single().Name == Food.Name,
            "Restore preserves saved meals, their items, and their relationship.");
        Require(diary.ReadSavedProduct(Product.Barcode)?.Name == Product.Name, "Restore preserves saved barcode labels.");
        var checkIns = diary.ReadCheckInDay(Day);
        Require(checkIns.Weight == Weight && checkIns.Activities.Single().Name == "Walk", "Restore preserves weight and activity check-ins.");
        Require(diary.PreviewImport(imported).AlreadyImported == 1, "Restore preserves Windows import history.");
    }

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Reject<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
            throw new InvalidOperationException($"Expected {typeof(T).Name} mentioning '{message}'.");
        }
        catch (T error) when (error.Message.Contains(message, StringComparison.OrdinalIgnoreCase)) { }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class NonSeekableArchive(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override bool CanSeek => false;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    }
}
