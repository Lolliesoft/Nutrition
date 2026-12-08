using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileHealthRecordChecks
{
    internal const string RemoveHealthRecordTables = "DROP TABLE problem_foods; DROP TABLE lab_results;";

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-health-records-");
        try
        {
            var day = new DateOnly(2026, 12, 8);
            string path = Path.Combine(folder.FullName, "legacy.sqlite");
            var diary = new DiaryStore(path);
            var food = new DiaryEntry(0, day, "Breakfast", "QA rye toast", null, null, new(90, 2, 14, 3));
            diary.Save(food);
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = RemoveHealthRecordTables + "PRAGMA user_version = 13;";
                command.ExecuteNonQuery();
            }
            using var legacyArchive = new MemoryStream();
            using (var snapshot = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                DiaryBackupArchive.WriteAndroid(snapshot, legacyArchive, DateTimeOffset.UnixEpoch);
            legacyArchive.Position = 0;
            using var oldBackup = DiaryStore.PrepareAndroidBackup(legacyArchive, folder.FullName);
            Require(oldBackup.SchemaVersion == 13 && oldBackup.Summary is { LabResults: 0, ProblemFoods: 0 }
                && diary.ReadLabResults().Count == 0 && diary.ReadProblemFoods().Count == 0 && diary.ReadDay(day).Count == 1,
                "A v13 diary and its backup upgrade with existing diary data.");

            var input = new HealthLabResult(0, day, "  QA reading ", "<0.50", " mmol/L ", "0.4–1.0", " QA Lab ");
            long id = diary.SaveLabResult(input);
            var original = diary.ReadLabResults().Single();
            Require(original == new HealthLabResult(id, day, "QA reading", "<0.50", "mmol/L", "0.4–1.0", "QA Lab"),
                "Lab results preserve qualified values, units, reported ranges, dates, and sources.");
            Reject<ArgumentException>(() => diary.SaveLabResult(input with { Test = " " }));
            diary.SaveLabResult(original with { Result = "0.62" }, original);
            Reject<InvalidOperationException>(() => diary.SaveLabResult(original with { Result = "0.68" }, original));
            var changed = diary.ReadLabResults().Single();
            Require(changed.Id == id && changed.Result == "0.62", "A stale lab edit leaves the current saved result intact.");
            long deletedId = diary.SaveLabResult(input with { Result = "Not detected", Unit = "" });
            var deleted = diary.ReadLabResults().First();
            Require(deleted.Id == deletedId && deleted.ReportedValue == "Not detected", "Qualitative results can use a blank reported unit.");
            diary.DeleteLabResult(deleted);

            string key = ProblemFood.KeyFor(food)!;
            Require(ProblemFood.KeyFor(food with { Name = " qa RYE toast " }) == key
                && ProblemFood.KeyFor(food with { FoodId = 123 }) != key, "Problem foods use a distinct identity for known catalog foods.");
            diary.SetProblemFood(new(key, food.Name), marked: true);
            diary.SetProblemFood(new(key, food.Name), marked: true);
            Require(diary.ReadProblemFoods().Count == 1 && diary.ReadFoodFavorites().Count == 0
                && diary.ReadDailyOverview(day, day).Food.Meals.SelectMany(meal => meal).Single().IsProblemFood,
                "The saved problem food appears in the dashboard and stays separate from Favorites.");

            using var archive = new MemoryStream();
            diary.ExportBackup(archive, folder.FullName, DateTimeOffset.UnixEpoch);
            archive.Position = 0;
            using var backup = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(backup, folder.FullName, saveRecovery: null);
            Require(backup.Summary is { LabResults: 1, ProblemFoods: 1 } && restored.ReadLabResults().Single() == changed
                && restored.IsProblemFood(key) && restored.SaveLabResult(input) > deletedId,
                "The Android backup preserves lab values, problem foods and the next lab record ID.");
            restored.SetProblemFood(new(key, food.Name), marked: false);
            Require(!restored.IsProblemFood(key), "A food can be unmarked from the Problem Foods list.");
            restored.RestoreAndroidBackup(oldBackup, folder.FullName, saveRecovery: recovery => recovery.CopyTo(Stream.Null));
            Require(restored.ReadLabResults().Count == 0 && restored.ReadProblemFoods().Count == 0 && restored.ReadDay(day).Count == 1,
                "Replacing a diary with a v13 backup clears the newer lists and restores the prior diary.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
        Console.WriteLine("Android Health Records and Problem Foods passed for migration, editing, diary flags, backup and restore.");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
