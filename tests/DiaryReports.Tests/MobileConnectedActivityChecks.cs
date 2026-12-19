using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using System.Globalization;

internal static class MobileConnectedActivityChecks
{
    private static readonly HealthSource Origin = new("example.fitness", "Fitness");
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static readonly ActivityGoals Goals = new(8000, 5.5, 300, 450, new ActivityAllowance(100, 50));

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Connected activity failed · {name}");
    }

    private static HealthRead Reading(HealthMeasure measure, double value) =>
        new(HealthMeasureInfo.All.Single(t => t.Metric == measure), HealthReadState.Available, new HealthValue(value, [Origin]));

    internal static async Task RunAsync()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            Check(ActivityGoals.TryRead("8000", "5,5", "300", "7", "30", true, "100", "50", out var parsed, out _) &&
                parsed == Goals, "localized activity goals and sleep");
            Check(ActivityGoals.TryRead(null, "", null, null, null, false, "", "", out parsed, out _) && parsed == new ActivityGoals(),
                "all targets optional");
            Check(!ActivityGoals.TryRead("0", "NaN", "", "24", "1", true, "0", "0", out _, out _) &&
                !ActivityGoals.TryRead(null, "", null, "7", "60", false, "", "", out _, out _) &&
                !ActivityGoals.TryRead(null, "", null, "", "", true, "", "20", out _, out _) &&
                !ActivityGoals.TryRead(null, "NaN", null, "", "", false, "", "", out _, out _), "invalid input");
        }
        finally { CultureInfo.CurrentCulture = culture; }
        var rule = Goals.Allowance!;
        var active = Reading(HealthMeasure.ActiveEnergy, 171000);
        Check(rule.Extra(active, Today, Today) == 50 &&
            rule.Extra(Reading(HealthMeasure.ActiveEnergy, 114999), Today, Today) == 14 &&
            rule.Extra(Reading(HealthMeasure.ActiveEnergy, 90000), Today, Today) == 0 &&
            rule.Extra(null, Today, Today) == null && rule.Extra(active, Today.AddDays(-1), Today) == null &&
            rule.Extra(Reading(HealthMeasure.Steps, 999999), Today, Today) == null &&
            rule.Extra(active with { State = HealthReadState.NoPermission }, Today, Today) == null,
            "one source, baseline, floor, cap, date, revocation");
        var summary = new DiaryDaySummary([], new(new(600, 1, 1), 2000), new(default, 120), default, default, []);
        var adjusted = ActivityAllowance.Apply(summary, 50);
        Check(summary.Calories.Target == 2000 && adjusted.Calories.Remaining == 1450 && adjusted.Protein.Target == 120 &&
            ActivityAllowance.Apply(summary with { Calories = default }, 50).Calories.Target == null,
            "display-only adjustment and no invented target");

        int calls = 0;
        var history = new ActivityGoalHistory(Goals, []);
        var week = await ActivityWeek.LoadAsync(Today, Today, history, HealthMeasureInfo.Dashboard, (date, types, _) =>
        {
            calls++;
            int ago = Today.DayNumber - date.DayNumber;
            if (ago > 2) return Task.FromResult(Array.Empty<HealthRead>());
            return Task.FromResult(new[] { Reading(HealthMeasure.Steps, ago == 0 ? 0 : 9000),
                Reading(HealthMeasure.Sleep, (6 + ago) * 3600000), Reading(HealthMeasure.Distance, 2000),
                Reading(HealthMeasure.ActiveEnergy, 100000) });
        }, default);
        var sleep = week.Series.Single(s => s.Metric == HealthMeasure.Sleep);
        var steps = week.Series.Single(s => s.Metric == HealthMeasure.Steps);
        var report = week.Report();
        Check(calls == 7 && steps.Count == 3 && steps.Average == 6000 && sleep.Display(sleep.Average) == 7 &&
            sleep.GoalSummary(history).Contains("Met 1 of 3") && report[1].Value == "6 km" &&
            report[2].Value == "300 kcal" && report[3].Coverage == "3 / 7 days", "weekly totals, zero vs missing, hours");
        TrendDay Food(int ago, LoggedNutrient calories) => new(Today.AddDays(-ago), calories, default, default, default);
        TrendDay[] days = [Food(0, new(0, 1, 1)), Food(1, new(200, 1, 2)), Food(2, new(800, 1, 1)), Food(3, new(600, 1, 1))];
        var pairs = HealthFoodComparison.Compare(steps, days, ComparisonFood.Calories, history);
        Check(pairs.Days.Length == 2 && pairs.Days[0].HealthFraction == 1 && pairs.Days[1].FoodFraction == 0 &&
            pairs.Summary.Contains("400 kcal") && pairs.Groups.Contains("800 kcal") &&
            HealthFoodComparison.Compare(steps, days, ComparisonFood.Protein, history).Days.Length == 0,
            "same date complete nutrition and health pairs only");
        MobileActivityGoalHistoryChecks.Run();
        MobileWeeklyProgressChecks.Run();
        MobileRecapChecks.Run();
        Workouts();
        await MobileWorkoutHistoryChecks.RunAsync();
        await MobileFitnessChecks.RunAsync();
        Console.WriteLine("Connected goals, exercise imports, budgets, weekly summaries, comparisons and restore passed.");
    }

    private static void Workouts()
    {
        var zone = TimeZoneInfo.Utc;
        var window = HealthDay.For(Today, zone);
        var now = window.End;
        var run = new ConnectedWorkout("r1", Origin, "Running", window.Start.AddHours(8), window.Start.AddMinutes(510));
        var walk = run with { Id = "w1", Name = "Walking", Start = run.Start.AddHours(1), End = run.End.AddHours(1) };
        var mirrored = run with { Source = new HealthSource("example.mirror", "Fitness"), Id = "r2", Start = run.Start.AddMinutes(1) };
        var batch = new WorkoutBatch([run, run, walk, mirrored, run with { Id = "old", Start = window.Start.AddMinutes(-1) },
            run with { Id = "unfinished", End = now.AddMinutes(1) }, run with { Id = "invalid", End = run.Start }], false);
        Check(batch.Completed(window, now, null).Length == 3 && batch.Completed(window, now, Origin.Id).Length == 2 &&
            !batch.Completed(window, now, "other").Any() && !batch.Completed(window, run.Start, null).Any(),
            "completed sessions, date range, source filter and revalidation");
        var folder = Directory.CreateTempSubdirectory("CalorieContext-workouts-");
        try
        {
            var path = Path.Combine(folder.FullName, "source.sqlite");
            var diary = new DiaryStore(path);
            Check(diary.ReadActivityGoals() == new ActivityGoals(), "adjustment off by default");
            using (var old = new SqliteConnection($"Data Source={path}"))
            {
                old.Open();
                using var command = old.CreateCommand();
                command.CommandText = "DROP TABLE connected_workouts; PRAGMA user_version=36;";
                command.ExecuteNonQuery();
            }
            diary = new DiaryStore(path);
            diary.SaveActivityGoals(Goals);
            bool Import(DiaryStore store, ConnectedWorkout w) => store.TryImportWorkout(Today, w, null, zone, now);
            Check(Import(diary, run) && !Import(diary, run) && !Import(diary, mirrored) && Import(diary, walk),
                "schema upgrade, duplicates and overlapping sources");
            var entry = diary.ReadCheckInDay(Today).Activities.Single(a => a.Name == "Running");
            Check(entry.Minutes == 30 && entry.Energy == null && diary.ReadDay(Today).Count == 0, "no invented calories or food");
            diary.SaveActivity(entry with { Name = "Edited" });
            using var archive = new MemoryStream();
            diary.ExportBackup(archive, folder.FullName, DateTimeOffset.Now);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(prepared, folder.FullName, null);
            Check(restored.ReadActivityGoals() == Goals && !Import(restored, run) && !Import(restored, mirrored) &&
                restored.SavedWorkouts([run, walk]).Count == 2, "backup restores goals and duplicate prevention");
            restored.DeleteActivity(restored.ReadCheckInDay(Today).Activities.Single(a => a.Name == "Edited"));
            Check(Import(restored, run) && restored.ReadCheckInDay(Today).Activities.Count == 2, "delete allows re-import");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }
}
