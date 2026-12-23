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
            CheckActivityBudget(folder.FullName);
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

    private static void CheckActivityBudget(string folder)
    {
        var store = new DiaryStore(Path.Combine(folder, "budget.db")) { PlanDay = () => Today };
        DailyOverview Read() => store.ReadDailyOverview(Today, Today);
        var watch = new HealthRead(HealthMeasureInfo.All.Single(i => i.Metric == HealthMeasure.ActiveEnergy),
            HealthReadState.Available, new HealthValue(420_500, [new("test.watch", "Watch")]));
        var initial = Read();
        Require(initial.Activity is { Goals.Allowance: null } &&
            !initial.Activity.Balance(initial.Food.Calories, Today, null).Visible, "Empty days have no exercise credit or card.");
        store.SaveTargetEdits(default, new(2000, 110, 220, 70));
        store.Save(Lunch);
        store.Save(Lunch, EntryDestination.Draft);
        store.SaveActivity(new(0, Today, "Walking", 30) { Energy = new(95, "manual-active") });
        var logged = Read();
        var food = logged.Food.Calories;
        Require(food.Target == 2000 && logged.Projection?.Calories.Logged.Subtotal == 240 &&
            logged.Activity!.Balance(food, Today, null) is { Active: 95, Net: 25, Credit: null } &&
            logged.Activity.Balance(food, Today, watch) is { Active: 420.5, Net: -300.5, Credit: null },
            "Net uses only consumed calories and one source. No opt-in means no adjustment.");
        var rule = new ActivityAllowance(30, 100);
        store.SaveActivityGoals(new(Allowance: rule));
        var connected = Read().Activity!;
        Require(connected.Balance(food, Today, watch).Credit == 100 &&
            connected.Balance(food, Today, watch with { State = HealthReadState.NoPermission }) is { Active: null, Net: null, Credit: null },
            "A watch rule never falls back to a diary estimate after access is revoked.");
        store.SaveActivityGoals(new(Allowance: rule with { UseSavedWorkouts = true }));
        var saved = Read().Activity!;
        Require(saved.Balance(food, Today, watch) is { Credit: 65, Net: 25 } &&
            saved.Balance(food, Today.AddDays(1), watch).Credit == null &&
            saved.Balance(food with { Target = null }, Today, null).Credit == null &&
            saved.Balance(food with { Logged = new(120, 1, 2) }, Today, null).Net == null &&
            saved.Balance(food with { Logged = default }, Today, null).Net == null &&
            store.ReadTraining(Today, 7).Adjustment(Today, Today, watch).StartsWith("+65 ") &&
            Read().Food.Calories.Target == 2000, "One capped workout credit today. Stored targets and incomplete intake stay untouched.");
        using (var zip = new MemoryStream())
        {
            store.StageVerifiedBackup(zip, folder, DateTimeOffset.Now);
            using var prepared = DiaryStore.PrepareAndroidBackup(zip, folder);
            var reopened = new DiaryStore(Path.Combine(folder, "budget-restored.db")) { PlanDay = () => Today };
            reopened.RestoreAndroidBackup(prepared, folder, null);
            Require(reopened.ReadDailyOverview(Today, Today).Activity!.Balance(food, Today, null).Credit == 65,
                "Backup restores the saved workout source and limits.");
        }
        store.SaveActivity(new(0, Today, "Cycling", 20) { Energy = new(70, "manual-total") });
        Require(Read().Activity!.Balance(food, Today, watch) is { Credit: null, Active: null, Net: null, Issue: not null },
            "Missing active energy prevents a misleading total and adjustment.");
        var start = HealthDay.For(Today, TimeZoneInfo.Utc).Start.AddHours(8);
        var manual = new WorkoutEntry(new(1, Today, "Walking", 30) { Energy = new(95, "manual-active") }, null, null, null, null);
        var linked = new WorkoutEntry(manual.Activity with { Id = 2 }, "k", start, start.AddMinutes(30),
            new("Watch", "Walking", null, 102, null));
        Require(SavedActivityDay.From([linked]).CompleteKcal == 102 &&
            SavedActivityDay.From([manual, linked]) is { PossibleOverlap: true, CompleteKcal: null },
            "A linked reading replaces the estimate. A possible separate copy requires review.");
        Console.WriteLine("Android daily activity, net calories, budget sources, caps, coverage and restore passed.");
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
