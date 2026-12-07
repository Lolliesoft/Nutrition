using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileDailyOverviewChecks
{
    private static readonly DateOnly Today = new(2026, 12, 6);
    private static readonly DiaryEntry Lunch = new(0, Today, "Lunch", "Soup", 100, null, new Nutrition(120, 4, 10, 3)
    {
        Details = default(NutritionDetails) with { Sodium = 200, SaturatedFat = 0 }
    });

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-daily-");
        try
        {
            CheckLocation();
            CheckDailyOverview(Path.Combine(folder.FullName, "overview.sqlite"));
            CheckWaterUpgradeAndRestore(folder.FullName);
            Console.WriteLine("Android daily overview passed for restart location, water edits, streaks, health coverage, and both backup generations.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckLocation()
    {
        var fresh = DiaryLocation.Restore("42", "bad date");
        Require(fresh.Tab == DailyTab.Diary && fresh.Day(Today) == Today, "Invalid preferences open Diary on Today.");
        var pinned = DiaryLocation.Restore("Health", "2026-12-05");
        Require(pinned.Tab == DailyTab.Health && pinned.Day(Today.AddDays(1)) == Today.AddDays(-1),
            "A saved calendar date stays pinned when reopening on the next day.");
        var followToday = pinned.SelectDay(Today, Today);
        Require(followToday.SavedDay is null && followToday.Day(Today.AddDays(1)) == Today.AddDays(1),
            "Returning to Today clears the stored date so it follows the local day.");
        Require(followToday.SelectDay(Today.AddDays(-2), Today).SavedDay == "2026-12-04",
            "Pinned dates use a stable storage format.");
    }

    private static void CheckDailyOverview(string path)
    {
        var store = new DiaryStore(path);
        Require(store.IsStreakVisible() && store.ReadDailyOverview(Today, Today).Streak == new DiaryStreak(0, 0),
            "A fresh diary shows a zero-day streak on Today.");
        foreach (int offset in new[] { -5, -4, -2, -1, 0, 3 })
            store.Save(Lunch with { Day = Today.AddDays(offset) });
        store.Save(Lunch with { Name = "Unknown package", Nutrition = new Nutrition(90, null, null, null) });
        store.Save(Lunch with { Day = Today.AddDays(-3) }, EntryDestination.Draft);
        store.SaveWater(new WaterEntry(0, Today.AddDays(-3), 150, 514));
        store.SaveWeight(new WeightCheckIn(Today.AddDays(-3), 75, WeightUnit.Kilograms));
        store.SaveActivity(new ActivityCheckIn(0, Today, "Walk", 25));
        store.SaveWater(new WaterEntry(0, Today, 250, 525));
        store.SaveWater(new WaterEntry(0, Today, 500, 730));
        store.SaveWaterGoal(1800);

        var reopened = new DiaryStore(path);
        var current = reopened.ReadDailyOverview(Today, Today);
        Require(current.Water.Goal == 1800 && current.Water.Millilitres == 750,
            "Water survives reopening.");
        var first = current.Water.Entries[0];
        reopened.SaveWater(first with { Millilitres = 350 });
        reopened.DeleteWater(current.Water.Entries[1]);
        Require(reopened.ReadWaterDay(Today).Entries.Single() == first with { Millilitres = 350 },
            "Editing and removing individual water entries preserves the time and leaves the correct volume.");
        Reject<ArgumentOutOfRangeException>(() => reopened.SaveWater(first with { Millilitres = 0 }));
        Reject<InvalidOperationException>(() => reopened.SaveWater(first with { Day = Today.AddDays(-3) }));
        Reject<ArgumentOutOfRangeException>(() => reopened.SaveWaterGoal(WaterEntry.MaxMillilitres + 1));
        Require(reopened.ReadWeek(Today).Water.SequenceEqual([new WaterDayTotal(Today.AddDays(-3), 150), new WaterDayTotal(Today, 350)]),
            "Weekly water reports total each recorded date.");
        reopened.SaveWaterGoal(null);
        Require(reopened.ReadWaterDay(Today).Goal is null && reopened.ReadWaterDay(Today).Millilitres == 350,
            "Removing the goal keeps the recorded water.");

        Require(current.Streak == new DiaryStreak(3, 3)
            && reopened.ReadDailyOverview(Today.AddDays(-1), Today).Streak == current.Streak
            && reopened.ReadDailyOverview(Today.AddDays(3), Today).Streak == current.Streak,
            "The streak counts each eligible food day once and displays the current streak on every selected date.");
        var tomorrow = Today.AddDays(1);
        Require(reopened.ReadDailyOverview(tomorrow, tomorrow).Streak == new DiaryStreak(3, 3),
            "Yesterday's streak stays active until the local day has passed.");
        var missed = Today.AddDays(2);
        Require(reopened.ReadDailyOverview(missed, missed).Streak == new DiaryStreak(0, 3),
            "After a missed day, the longest streak remains available.");
        reopened.SetStreakVisible(false);
        var optedOut = new DiaryStore(path);
        Require(!optedOut.IsStreakVisible() && optedOut.ReadDailyOverview(Today, Today).Streak is null
            && optedOut.ReadDailyOverview(Today.AddDays(-1), Today).Streak is null,
            "Hiding the streak persists across sessions.");
        optedOut.SetStreakVisible(true);
        Require(reopened.IsStreakVisible() && reopened.ReadDailyOverview(Today, Today).Streak == new DiaryStreak(3, 3),
            "A hidden streak can be shown again.");

        var health = store.ReadHealthOverview(Today);
        var intake = health.Nutrients.ToDictionary(item => item.Goal.Nutrient, item => item.Logged);
        Require(health.FoodCount == 2 && intake[AdvisorNutrient.Sodium] == new LoggedNutrient(200, 1, 2)
            && intake[AdvisorNutrient.SaturatedFat] == new LoggedNutrient(0, 1, 2)
            && intake[AdvisorNutrient.MealCarbs] == new LoggedNutrient(10, 1, 2),
            "Health distinguishes partial coverage, known zero, and unavailable fields.");
        Require(health.History[0] == new HealthHistoryDay(Today, 2, null, 25)
            && health.History.Any(day => day.Day == Today.AddDays(-3) && day.Weight?.Amount == 75 && day.FoodCount == 0),
            "Health history includes food, activity, and weight-only days.");
        Require(store.ReadHealthDays(Today).Contains(Today.AddDays(-3)),
            "The Health calendar marks check-in dates without food entries.");
    }

    private static void CheckWaterUpgradeAndRestore(string root)
    {
        string oldPath = Path.Combine(root, "v6.sqlite");
        var old = new DiaryStore(oldPath);
        old.Save(Lunch);
        Execute(oldPath, MobileIterationChecks.RemoveIterationTables +
            "DROP TABLE open_food_facts_products; DROP TABLE water_entries; PRAGMA user_version = 6;");
        using var legacyZip = new MemoryStream();
        using (var snapshot = File.Open(oldPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            DiaryBackupArchive.WriteAndroid(snapshot, legacyZip, DateTimeOffset.UnixEpoch);
        legacyZip.Position = 0;
        using var legacy = DiaryStore.PrepareAndroidBackup(legacyZip, root);
        Require(legacy.SchemaVersion == 6 && legacy.Summary.Entries == 1 && legacy.Summary.WaterEntries == 0,
            "An older Android ZIP previews successfully without water tables.");
        Require(old.ReadDay(Today).Single().Name == Lunch.Name && old.ReadWaterDay(Today).Entries.Count == 0,
            "Upgrading an installed schema 6 diary adds water storage without losing food.");

        string path = Path.Combine(root, "restore.sqlite");
        var diary = new DiaryStore(path);
        diary.SaveWater(new WaterEntry(0, Today, 350, 610));
        Require(diary.HasBackupData(), "A water-only diary requires a recovery copy.");
        diary.SaveWaterGoal(1800);
        diary.SetStreakVisible(false);
        Execute(path, "UPDATE sqlite_sequence SET seq=110 WHERE name='water_entries';");
        Reject<InvalidDataException>(() => diary.RestoreAndroidBackup(legacy, root, saveRecovery: null));
        using var saved = new MemoryStream();
        diary.RestoreAndroidBackup(legacy, root, archive => archive.CopyTo(saved));
        Require(diary.ReadDay(Today).Single().Name == Lunch.Name && diary.ReadWaterDay(Today) is { Goal: null, Millilitres: 0 }
            && diary.IsStreakVisible(), "An earlier backup without a streak preference uses the visible default after restore.");

        saved.Position = 0;
        using var recovery = DiaryStore.PrepareAndroidBackup(saved, root);
        Require(recovery.Summary is { Entries: 0, WaterEntries: 1, WaterGoal: 1800 } && recovery.Summary.LatestDiaryDay == Today,
            "A new water-only ZIP reports its entries, goal, and most recent day.");
        diary.RestoreAndroidBackup(recovery, root, archive => archive.CopyTo(Stream.Null));
        Require(diary.ReadWaterDay(Today).Entries.Single() == new WaterEntry(1, Today, 350, 610)
            && diary.ReadWaterDay(Today).Goal == 1800 && !diary.IsStreakVisible(), "Recovery restores water metadata and the explicit hidden preference.");
        diary.SaveWater(new WaterEntry(0, Today, 200, 720));
        Require(diary.ReadWaterDay(Today).Entries.Last().Id == 111, "Restore keeps the water entry ID counter.");

        Execute(path, "UPDATE water_entries SET day='2026-02-30';");
        using var invalid = new MemoryStream();
        diary.ExportBackup(invalid, root, DateTimeOffset.UnixEpoch);
        invalid.Position = 0;
        Reject<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(invalid, root));
    }

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action check) where T : Exception
    {
        try { check(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
