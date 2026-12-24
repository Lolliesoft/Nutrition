using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileCheckInChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-checkins-");
        try
        {
            CheckRecords(Path.Combine(folder.FullName, "diary.sqlite"));
            CheckBodyProfile(folder.FullName);
            Console.WriteLine("Android check-ins passed for migration, unit conversion, edit and removal, and weekly coverage.");
            Console.WriteLine("Android body profile passed for first weigh-in, BMI, goal baselines, mixed units, and backup restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckBodyProfile(string root)
    {
        var diary = new DiaryStore(Path.Combine(root, "body-profile.sqlite"));
        var day = new DateOnly(2026, 12, 9);
        var starting = new WeightCheckIn(day, 200, WeightUnit.Pounds);
        var goal = starting with { Amount = 180 };
        var empty = diary.ReadBodyProfile();
        var profile = new BodyProfile(177.8, HeightUnit.FeetAndInches, WeightUnit.Pounds, BodySex.Male,
            goal.AmountIn(WeightUnit.Kilograms));
        diary.SaveBodyProfile(empty.Settings, profile, starting);
        var before = diary.ReadBodyProfile();
        Require(diary.ReadCheckInDay(day).Weight == starting && before.Settings.HeightText == "5 ft 10 in"
            && before.TargetText == "180 lb" && before.GoalFraction == 0 && before.Bmi is > 28.69 and < 28.70,
            "The initial weight creates the first check-in and supplies BMI and the goal's baseline.");
        RequireThrows<InvalidOperationException>(() => diary.SaveBodyProfile(before.Settings, profile, starting with { Amount = 202 }),
            "A late first weigh-in cannot overwrite an existing check-in.");
        var later = starting with { Day = day.AddDays(1), Amount = 190 };
        diary.SaveWeight(new(later.Day, later.AmountIn(WeightUnit.Kilograms), WeightUnit.Kilograms));
        var after = diary.ReadBodyProfile();
        Require(after.Current?.Day == later.Day && after.Bmi is > 27.25 and < 27.27 && Math.Abs(after.GoalFraction!.Value - .5) < 1e-10,
            "The latest check-in updates BMI and percentage across recorded weight units.");
        diary.SaveBodyProfile(after.Settings, after.Settings with { HeightUnit = HeightUnit.Centimeters, WeightUnit = WeightUnit.Kilograms }, null);
        Require(diary.ReadBodyProfile().Settings.BaselineKg == before.Settings.BaselineKg &&
            diary.ReadCheckInDay(day.AddDays(2)).PreferredUnit == WeightUnit.Kilograms,
            "Switching measurement units preserves the goal baseline and uses the preferred unit for a new check-in.");
        var edited = diary.ReadBodyProfile();
        diary.SaveBodyProfile(edited.Settings, edited.Settings with { TargetKg = 95 }, null);
        diary.SaveWeight(new(day.AddDays(2), 99, WeightUnit.Kilograms));
        Require(diary.ReadBodyProfile().GoalFraction == 1, "Progress supports weight gain and stops at 100 percent.");

        var pending = new DiaryStore(Path.Combine(root, "pending-weight.sqlite"));
        pending.SaveBodyProfile(new BodyProfile(), new BodyProfile(TargetKg: 75), null);
        Require(pending.ReadBodyProfile().GoalFraction is null, "A target before the first check-in has no progress yet.");
        pending.SaveWeight(new(day, 80, WeightUnit.Kilograms));
        pending.SaveWeight(new(day.AddDays(1), 83, WeightUnit.Kilograms));
        Require(pending.ReadBodyProfile() is { Settings.BaselineKg: 80, GoalFraction: 0 }, "The first check-in anchors a pending goal.");

        using var archive = new MemoryStream();
        diary.ExportBackup(archive, root, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, root);
        var restored = new DiaryStore(Path.Combine(root, "restored-body-profile.sqlite"));
        restored.RestoreAndroidBackup(backup, root, saveRecovery: null);
        Require(backup.Summary.HasBodyMeasurements && restored.ReadBodyProfile() == diary.ReadBodyProfile(),
            "Android backup restores measurements, the target and its starting weight.");
    }

    private static void CheckRecords(string path)
    {
        var first = new DateOnly(2026, 12, 29);
        var last = first.AddDays(6);
        var outside = last.AddDays(1);
        var targets = new DiaryTargets(2100, 110, 200, 70);
        var food = new DiaryEntry(0, last, "Breakfast", "Logged oats", null, null, new Nutrition(325, 18, 54, 6));
        var seeded = new DiaryStore(path) { PlanDay = () => last };
        seeded.Save(food);
        seeded.Save(food with { Name = "Tomorrow's oats", Day = outside }, EntryDestination.Draft);
        seeded.SaveTargetEdits(default, targets);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = MobileIterationChecks.RemoveIterationTables + """
                DROP TABLE open_food_facts_products;
                DROP TABLE water_entries;
                DROP TABLE activity_checkins;
                DROP TABLE weight_checkins;
                PRAGMA user_version = 5;
                """;
            command.ExecuteNonQuery();
        }

        var diary = new DiaryStore(path) { PlanDay = () => last };
        var empty = diary.ReadCheckInDay(last);
        Require(empty is { Weight: null, ActivityMinutes: 0, PreferredUnit: WeightUnit.Pounds }
            && empty.Activities.Count == 0 && diary.ReadTargets() == targets
            && diary.ReadMealPlan(outside).Draft.Single().Name == "Tomorrow's oats"
            && diary.ReadDay(last).Single().Name == food.Name,
            "A migrated diary with no saved unit or check-ins starts in pounds and preserves the diary, draft and targets.");

        var kilos = new WeightCheckIn(first, 80, WeightUnit.Kilograms);
        var pounds = new WeightCheckIn(last, 174.5, WeightUnit.Pounds);
        diary.SaveWeight(kilos with { Amount = 81 });
        Require(diary.ReadBodyProfile().Unit == WeightUnit.Kilograms &&
            diary.ReadCheckInDay(outside).PreferredUnit == WeightUnit.Kilograms,
            "An existing metric check-in takes priority over the new pounds default.");
        diary.SaveWeight(kilos);
        diary.SaveWeight(pounds);
        diary.SaveWeight(kilos with { Day = first.AddDays(-1), Amount = 82 });
        Require(diary.ReadCheckInDay(first).Weight == kilos
            && diary.ReadCheckInDay(outside).PreferredUnit == WeightUnit.Pounds
            && Math.Abs(kilos.AmountIn(WeightUnit.Pounds) - 176.3698097479) < 1e-9
            && Math.Abs(pounds.AmountIn(WeightUnit.Kilograms) - 79.151868565) < 1e-9,
            "One weight is kept per date in its recorded unit, with accurate conversion and a default from the newest dated weight.");
        RequireThrows<ArgumentOutOfRangeException>(() => diary.SaveWeight(kilos with { Amount = double.NaN }),
            "Invalid weights cannot replace a recorded amount.");

        diary.SaveActivity(new ActivityCheckIn(0, first, " Walking ", 30));
        diary.SaveActivity(new ActivityCheckIn(0, first, "Stretching", 10));
        diary.SaveActivity(new ActivityCheckIn(0, last, "Bike ride", 45));
        diary.SaveActivity(new ActivityCheckIn(0, outside, "Yoga", 25));
        var day = diary.ReadCheckInDay(first);
        Require(day.ActivityMinutes == 40 && day.Activities.First().Name == "Walking", "Activities keep their names and add up per day.");
        var walk = day.Activities.First();
        diary.SaveActivity(walk with { Minutes = 35 });
        RequireThrows<ArgumentOutOfRangeException>(() => diary.SaveActivity(walk with { Minutes = 0 }),
            "Invalid durations cannot replace recorded minutes.");
        RequireThrows<InvalidOperationException>(() => diary.SaveActivity(walk with { Day = last }),
            "An edit cannot change an activity on another date.");

        var reopened = new DiaryStore(path) { PlanDay = () => last };
        var week = reopened.ReadWeek(last);
        Require(week.CheckIns.Weights.SequenceEqual([kilos, pounds])
            && week.CheckIns.ActivityDays.SequenceEqual([new ActivityDayTotal(first, 45, 2), new ActivityDayTotal(last, 45, 1)])
            && week.CheckIns.ActivityMinutes == 90 && week.LoggedDays == 1 && week.Calories.Amount == 325
            && week.CalorieTarget == 2100 && reopened.ReadCheckInDays(last).SetEquals([last, outside]),
            "Weekly check-ins include both boundary dates, exclude other weeks, and leave food totals and targets intact.");
        var activityPage = reopened.ReadWeekCheckIns(last);
        Require(activityPage.Weights.SequenceEqual(week.CheckIns.Weights) &&
            activityPage.ActivityDays.SequenceEqual(week.CheckIns.ActivityDays) &&
            Math.Abs(kilos.AmountIn(pounds.Unit) - kilos.Amount / 0.45359237) < 0.00001,
            "Activity and Progress use the same check-ins, and earlier weights can be charted in the latest reported unit.");

        reopened.DeleteWeight(first);
        Require(reopened.ReadCheckInDays(first).Contains(first) && reopened.ReadCheckInDay(first).Weight is null,
            "An activity keeps a day's calendar mark when its weight is removed.");
        reopened.DeleteActivity(walk);
        reopened.DeleteActivity(day.Activities.Last());
        Require(!reopened.ReadCheckInDays(first).Contains(first) && reopened.ReadCheckInDay(last).Weight == pounds
            && reopened.ReadWeek(last).CheckIns.ActivityMinutes == 45,
            "Removing the last check-in clears that day's mark and preserves other dates.");
    }

    private static void RequireThrows<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
