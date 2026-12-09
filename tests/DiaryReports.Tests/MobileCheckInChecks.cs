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
            Console.WriteLine("Android check-ins passed for migration, unit conversion, edit and removal, and weekly coverage.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckRecords(string path)
    {
        var first = new DateOnly(2026, 12, 29);
        var last = first.AddDays(6);
        var outside = last.AddDays(1);
        var targets = new DiaryTargets(2100, 110, 200, 70);
        var food = new DiaryEntry(0, last, "Breakfast", "Logged oats", null, null, new Nutrition(325, 18, 54, 6));
        var seeded = new DiaryStore(path);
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

        var diary = new DiaryStore(path);
        var empty = diary.ReadCheckInDay(last);
        Require(empty is { Weight: null, ActivityMinutes: 0, PreferredUnit: WeightUnit.Kilograms }
            && empty.Activities.Count == 0 && diary.ReadTargets() == targets
            && diary.ReadMealPlan(outside).Draft.Single().Name == "Tomorrow's oats"
            && diary.ReadDay(last).Single().Name == food.Name,
            "Updating the v5 database starts with empty check-ins and preserves the diary, draft, and targets.");

        var kilos = new WeightCheckIn(first, 80, WeightUnit.Kilograms);
        var pounds = new WeightCheckIn(last, 174.5, WeightUnit.Pounds);
        diary.SaveWeight(kilos with { Amount = 81 });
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

        var reopened = new DiaryStore(path);
        var week = reopened.ReadWeek(last);
        Require(week.CheckIns.Weights.SequenceEqual([kilos, pounds])
            && week.CheckIns.ActivityDays.SequenceEqual([new ActivityDayTotal(first, 45), new ActivityDayTotal(last, 45)])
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
