using System.Diagnostics;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileDiaryMaintenanceChecks
{
    private static readonly DateOnly Today = new(2026, 12, 22);
    private const int Days = 3650;
    private const int Entries = Days * 16;

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("CalorieContext-storage-");
        try
        {
            CheckUpgrade(Path.Combine(root.FullName, "upgrade.sqlite"));
            CheckLargeDiary(root.FullName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            root.Delete(recursive: true);
        }
    }

    private static void CheckUpgrade(string path)
    {
        var store = new DiaryStore(path);
        Require(store.ReadStorage(verify: true).FoodEntries == 0, "A new diary passes the database check.");
        store.Save(new(0, Today, "Lunch", "Before upgrade", 60, null, new Nutrition(140, 3, 21, 5)));
        var original = store.ReadDiaryTransfer(Today, Today).Entries.Single();
        // Simulate an orphan left by a legacy connection without foreign key enforcement.
        Execute(path, """
            INSERT INTO saved_meal_items(meal_id, position, name) VALUES(99, 0, 'Orphan');
            DROP TABLE nutrient_report_preferences;
            DROP TABLE nutrient_correction_history;
            PRAGMA user_version = 41;
            """);
        Reject<InvalidDataException>(() => store.ReadStorage());
        Require(Equals(Execute(path, "PRAGMA user_version;"), 41L) &&
            Execute(path, "SELECT 1 FROM sqlite_schema WHERE name='nutrient_report_preferences';") == null,
            "A broken record link must roll back both schema changes and the version.");
        Execute(path, "DELETE FROM saved_meal_items WHERE meal_id=99;");
        Require(store.ReadStorage(verify: true).FoodEntries == 1 &&
            store.ReadDiaryTransfer(Today, Today).Entries.Single() == original, "Retry preserves the entry and transfer ID.");
        Execute(path, "INSERT INTO saved_meal_items(meal_id, position, name) VALUES(99, 0, 'Orphan');");
        Reject<InvalidDataException>(() => store.CompactDiary());
        Require(Equals(Execute(path, "SELECT COUNT(*) FROM saved_meal_items;"), 1L),
            "Compaction refuses broken links without silently removing food records.");
        Execute(path, "PRAGMA user_version=999;");
        Reject<InvalidDataException>(() => store.CompactDiary());
        Require(Equals(Execute(path, "PRAGMA user_version;"), 999L), "A newer database must stay untouched.");
        Console.WriteLine("Android diary storage passed for failed migration rollback, retry, broken links and future versions.");
    }

    private static void CheckLargeDiary(string folder)
    {
        string path = Path.Combine(folder, "large.sqlite");
        var store = new DiaryStore(path) { PlanDay = () => Today };
        store.SaveTargetEdits(default, new(2000, 100, 200, 60));
        // Insert through the actual transfer trigger and day index, without a transaction per food.
        Execute(path, $"""
            WITH RECURSIVE dates(d) AS (VALUES(0) UNION ALL SELECT d + 1 FROM dates WHERE d < {Days - 1}),
                           portions(p) AS (VALUES(0) UNION ALL SELECT p + 1 FROM portions WHERE p < 15)
            INSERT INTO entries(day, meal, name, grams, calories, protein, carbs, fat)
                SELECT date('{Today:yyyy-MM-dd}', '-' || d || ' days'),
                       CASE p % 4 WHEN 0 THEN 'Breakfast' WHEN 1 THEN 'Lunch' WHEN 2 THEN 'Dinner' ELSE 'Snacks' END,
                       'Food ' || ((16 * d + p) % 55), 100, 100, 5, 11, 4
                FROM dates CROSS JOIN portions ORDER BY d DESC, p;
            """);
        store.Save(new(0, Today, "Dinner", "Draft", 90, null, new Nutrition(200, 10, 22, 8)), EntryDestination.Draft);
        store.SaveMeal(Today, "Breakfast", "Sample breakfast");
        store.SaveWater(new(0, Today, 450, 610));
        store.SaveDiaryNote(Today, "A sample note");
        store.SaveActivity(new(0, Today, "Walking", 20) { Energy = new(90, "manual-active") });
        var transfer = store.ReadDiaryTransfer(Today.AddDays(-6), Today).Entries;
        var clock = Stopwatch.StartNew();
        CheckViews(store);
        clock.Stop();

        byte[] attachment = [0, 5, 125, 255];
        store.AddHealthDocument(Today, "Keep", "keep.bin", null, new MemoryStream(attachment), folder);
        store.AddHealthDocument(Today, "Discard", "discard.bin", null, new MemoryStream(new byte[1024 * 1024]), folder);
        store.DeleteHealthDocument(store.ReadHealthDocuments().Single(item => item.Title == "Discard"));
        var initial = store.ReadStorage(verify: true);
        Require(initial is { FoodEntries: Entries, ReusableBytes: > 0 } && initial.AttachmentBytes == attachment.Length,
            "Unused pages are separate from the remaining document bytes.");
        Reject<IOException>(() => store.CompactDiary(() => initial.TemporaryBytes - 1));
        Require(store.ReadStorage() == initial, "Low storage leaves the file untouched.");
        var (before, after) = store.CompactDiary();
        Require(before == initial && after.ReusableBytes == 0 && after.DatabaseBytes < before.DatabaseBytes &&
                after.FoodEntries == Entries, "Compaction should reduce allocated space and preserve all rows.");
        var result = store.CompactDiary(() => 0);
        Require(result.Before == result.After, "No free pages should need no rewrite.");
        Require(store.ReadDiaryTransfer(Today.AddDays(-6), Today).Entries.SequenceEqual(transfer),
            "Compaction preserves transfer identities and order.");
        CheckViews(store);

        using var archive = AndroidBackupFile.Temporary(folder);
        var password = "Large diary test fixture".ToCharArray();
        var verified = store.StageVerifiedBackup(archive, folder, DateTimeOffset.UtcNow, password);
        Require(verified.Entries == Entries && archive.Length > AndroidBackupFile.BlockBytes,
            "Large protected backup must cross authenticated record boundaries.");
        using var locked = AndroidBackupFile.Open(archive, folder).Locked ??
            throw new Exception("Protected diary must prompt for a password.");
        using var preview = AndroidBackupFile.Unlock(locked, folder, password);
        Require(preview.Summary.Entries == Entries && preview.Summary.FirstDay == Today.AddDays(1 - Days) &&
                preview.Summary.LastDay == Today, "Backup includes every day.");
        var restored = new DiaryStore(Path.Combine(folder, "restored.sqlite")) { PlanDay = () => Today };
        restored.RestoreAndroidBackup(preview, folder, null);
        CheckViews(restored);
        Require(restored.ReadStorage(verify: true).FoodEntries == Entries &&
                restored.ReadDiaryTransfer(Today.AddDays(-6), Today).Entries.SequenceEqual(transfer),
            "Restored diary keeps transfer IDs and history.");
        using var copy = new MemoryStream();
        restored.CopyHealthDocument(restored.ReadHealthDocuments().Single(), copy);
        Require(copy.ToArray().SequenceEqual(attachment), "The original attachment survives compaction and restore.");
        Console.WriteLine($"Android large diary with protected restore passed with {Entries:N0} foods over {Days:N0} days. " +
            $"First set of reads took {clock.ElapsedMilliseconds:N0} ms. Compaction saved {before.DatabaseBytes - after.DatabaseBytes:N0} bytes.");
    }

    private static void CheckViews(DiaryStore store)
    {
        var day = store.ReadDailyOverview(Today, Today);
        Require(day.Food.Calories is { Remaining: 400, Logged.EntryCount: 16 } && day.Projection?.Calories.Remaining == 200 &&
            day.Food.Protein.Logged.Subtotal == 80 && day.Food.Meals.All(m => m.Count == 4) &&
            day.Streak == new DiaryStreak(Days, Days) && day.Note == "A sample note" && day.Water.Millilitres == 450 &&
            day.Activity?.Balance(day.Food.Calories, Today, null).Net == 1510, "Dashboard totals, projections, streak and net.");
        var report = store.ReadWeeklyReport(Today);
        Require(store.ReadWeek(Today).Calories == new TrendAverage(1600, 7) &&
            report is { LoggedDays: 7, WaterMillilitres: 450 } && report.Insights?.Days.Single().Net == 1510,
            "Weekly averages use only the selected dates.");
        var first = store.PastMeals(Today, null, 0);
        var second = store.PastMeals(Today, null, 25);
        Require(first.Length == 25 && second.Length == 25 && first[24] == new PastMeal(Today.AddDays(-6), "Breakfast", 4) &&
            second[0] == new PastMeal(Today.AddDays(-6), "Lunch", 4) &&
            store.PastMeals(Today.AddDays(-1), "Dinner", 25)[0] == new PastMeal(Today.AddDays(-26), "Dinner", 4),
            "Meal history paginates even when a day spans two pages.");
        var recent = store.ReadRecentFoods();
        Require(recent.Count == 30 && recent[0].Id == Entries && recent[^1].Id == Entries - 29 &&
            store.ReadSavedMeals().Single().FoodCount == 4, "Recent and saved foods remain available.");
    }

    private static object? Execute(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Pooling = false, ForeignKeys = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
