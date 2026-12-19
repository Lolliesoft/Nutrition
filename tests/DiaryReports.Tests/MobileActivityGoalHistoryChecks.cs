using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileActivityGoalHistoryChecks
{
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static DateOnly D(int offset) => Today.AddDays(offset);

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-activity-history-");
        try
        {
            Persistence(folder.FullName);
            Reporting();
            Console.WriteLine("Android v0.7.165 passed for legacy activity goals, dated changes, scheduling, mixed weeks, sleep, insights and backup.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException($"Activity goal history · {reason}");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Activity goal history · Expected {typeof(T).Name}");
    }

    private static void Persistence(string root)
    {
        var path = Path.Combine(root, "old.sqlite");
        var today = Today;
        var store = new DiaryStore(path) { PlanDay = () => today };
        var baseline = new ActivityGoals(7000, 5, 200, 420);
        var revised = new ActivityGoals(10000, 7, 275, 480, new(100, 180), new(150, 4, 8));
        Check(store.ReadActivityHistory().Changes.Length == 0, "empty diary");
        void Put(string key, string json)
        {
            using var db = new SqliteConnection($"Data Source={path}");
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO settings(key, value) VALUES($key, $json)";
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$json", json);
            cmd.ExecuteNonQuery();
        }
        Put("connected_activity_goals", """{"Steps":7000,"Kilometres":5,"ActiveKcal":200,"SleepMinutes":420}""");
        var old = store.ReadActivityHistory();
        Check(old.On(D(-20)) == baseline && old.Changes.Length == 0, "undated baseline");
        store.SaveActivityGoals(revised, D(2), old);
        var upcoming = store.ReadActivityHistory();
        Check(store.ReadActivityGoals() == (baseline with { Allowance = revised.Allowance, Weekly = revised.Weekly }) &&
            store.ReadActivityGoals(D(2)) == revised && upcoming.Changes.Length == 1, "future date and immediate settings");
        Reject<InvalidOperationException>(() => store.SaveActivityGoals(baseline, Today, old));
        Reject<ArgumentException>(() => store.SaveActivityGoals(new(SleepMinutes: 1441), Today));
        Check(store.ReadActivityGoals().Weekly == revised.Weekly, "no partial update on conflict");
        store.SaveActivityGoals(revised with { Steps = 8500 }, Today, upcoming);
        store.SaveActivityGoals(revised with { Steps = 8800 }, Today);
        store.SaveActivityGoals(revised with { Steps = 8800 }, D(1));
        Check(store.ReadActivityHistory().Changes.Length == 2 && store.ReadActivityGoals(D(1)).Steps == 8800 &&
            store.ReadActivityGoals(D(-1)).Steps == 7000 && store.ReadActivityGoals(D(2)).Steps == 10000,
            "same date replaces, no-op skipped, following change intact");
        store.SaveActivityGoals(new(Weekly: revised.Weekly, Allowance: revised.Allowance), D(-3));
        Check(store.ReadActivityGoals(D(-4)).Steps == 7000 && store.ReadActivityGoals(D(-1)).Steps == null &&
            store.ReadActivityGoals().Steps == 8800, "backdated clear affects only its interval");
        var range = store.ReadActivityHistory(D(-2), D(1));
        Check(range.Changes.Length == 2 && range.On(D(-1)).SleepMinutes == null && range.On(Today).SleepMinutes == 480,
            "range includes preceding change");
        store.SaveActivityGoals(revised with { Kilometres = 8 }, D(10));
        var saved = store.ReadActivityHistory();
        var restored = new DiaryStore(Path.Combine(root, "restored.sqlite")) { PlanDay = () => today };
        using (var bytes = new MemoryStream())
        {
            store.StageVerifiedBackup(bytes, root, DateTimeOffset.Now);
            using var prepared = DiaryStore.PrepareAndroidBackup(bytes, root);
            Check(prepared.Summary.ActivityGoalChanges == saved.Changes.Length, "restore preview includes scheduled goals");
            restored.RestoreAndroidBackup(prepared, root, null);
        }
        Check(saved.Baseline == restored.ReadActivityHistory().Baseline &&
            saved.Changes.SequenceEqual(restored.ReadActivityHistory().Changes), "complete backup history");
        Reject<InvalidOperationException>(() => restored.CancelScheduledActivityGoals(Today, saved));
        restored.CancelScheduledActivityGoals(D(2), saved);
        Check(restored.ReadActivityGoals(D(9)).Steps == 8800 && restored.ReadActivityGoals(D(10)).Kilometres == 8,
            "cancel one scheduled change");
        today = D(2);
        Check(store.ReadActivityGoals() == revised && restored.ReadActivityGoals().Steps == 8800, "local date activates schedule");
        Put("activity_goal_2026-12-16", """{"Steps":-1}""");
        void Verify()
        {
            using var archive = new MemoryStream();
            store.StageVerifiedBackup(archive, root, DateTimeOffset.Now);
        }
        Reject<InvalidDataException>(Verify);
        Put("activity_goal_2026-12-16", """{"Allowance":{"IncludedKcal":100,"MaxExtraKcal":180}}""");
        Reject<InvalidDataException>(Verify);
        Put("activity_goal_2026-12-16", "{}");
        Put("activity_goal_2026-02-30", "{}");
        Reject<InvalidDataException>(Verify);

        var fresh = new DiaryStore(Path.Combine(root, "fresh.sqlite")) { PlanDay = () => Today };
        fresh.SaveActivityGoals(baseline);
        Check(fresh.ReadActivityGoals(D(-1)) == new ActivityGoals() && fresh.ReadActivityGoals() == baseline,
            "first goal does not rewrite unconfigured days");
    }

    private static void Reporting()
    {
        var goals = new ActivityGoalHistory(new(7000, 5, 200, 420),
            [new(D(-4), new()), new(D(-2), new(7000, 6, 210, 420)), new(Today, new(10000, 7, 250, 480))]);
        ConnectedDay Day(int offset, double n, HealthMeasure measure = HealthMeasure.Steps) =>
            new(D(offset), new(ConnectedOverview.Info(measure), HealthReadState.Available, new(n, [])));
        var steps = new ConnectedSeries(HealthMeasure.Steps,
            [Day(-6, 0), new(D(-5), null), Day(-4, 10000), Day(-2, 7500), Day(-1, 8000), Day(0, 8500)]);
        var current = new ActivityWeek(Today, [steps], goals);
        var prior = new ActivityWeek(D(-7), [new(HealthMeasure.Steps, [Day(-7, 7100)])], goals);
        var row = current.Compare(prior).Single();
        Check(row.Goal.Contains("Met 2 of 4") && row.Goal.Contains("varied") && row.Previous.Contains("Met 1 of 1") &&
            row.Coverage == "5 / 7 days", "only measured goal days in denominator, zero and previous week");
        var week = DiaryWeek.Create(Today, [], default);
        var calendar = GoalRow.Create(week, current).Last();
        Check(calendar.Cells[1].Mark == GoalMark.Missing && calendar.Cells[2].Mark == GoalMark.NoGoal &&
            calendar.Cells[4].Target == 7000 && calendar.Cells[6].Target == 10000 &&
            calendar.Cells[6].Mark == GoalMark.Below && calendar.Reached == 2 && calendar.Compared == 4, "goal calendar");
        Check(goals.Goal(D(-1), HealthMeasure.Distance) == 6000 && goals.Goal(Today, HealthMeasure.Distance) == 7000 &&
            goals.Goal(Today, HealthMeasure.ActiveEnergy) == 250000 && goals.Goal(D(-2), HealthMeasure.Sleep) == 25200000,
            "provider units");
        TrendDay Meal(int offset, double kcal) => new(D(offset), new(kcal, 1, 1), default, default, default);
        var pairing = HealthFoodComparison.Compare(steps, [Meal(-4, 900), Meal(-1, 300), Meal(0, 200)], ComparisonFood.Calories, goals);
        Check(pairing.Groups.Contains("300 kcal") && pairing.Groups.Contains("200 kcal") && pairing.Days.Length == 3,
            "nutrition groups omit days without a target");
        var sleep = new ConnectedSeries(HealthMeasure.Sleep,
            [Day(-1, 27000000, HealthMeasure.Sleep), Day(0, 27000000, HealthMeasure.Sleep)]);
        var bedtime = HealthFoodComparison.Compare(sleep, [Meal(-2, 500), Meal(-1, 600)], ComparisonFood.Calories,
            goals, previousFoodDay: true);
        Check(bedtime.Groups.Contains("500 kcal") && bedtime.Groups.Contains("600 kcal") &&
            sleep.GoalSummary(goals).Contains("Met 1 of 2"), "use wake goals and previous food dates");
        InsightPair Pair(int offset, double n, double amount) => new(D(offset), new(n, "watch"), new(amount, "diary"));
        var insight = new InsightSummary(InsightMetric.Steps, InsightMetric.Calories, "kg",
            [Pair(-6, 6000, 100), Pair(-4, 9000, 900), Pair(-2, 7500, 200), Pair(-1, 7000, 400), Pair(0, 8500, 300)], goals);
        var message = insight.GroupComparison(out bool enough);
        Check(enough && message.Contains("300 kcal (2 days)") && message.Contains("200 kcal (2 days)"),
            "insights use each day’s target without counting an unconfigured day");
    }
}
