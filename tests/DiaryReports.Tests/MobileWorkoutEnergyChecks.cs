using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileWorkoutEnergyChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Workout energy · " + reason);
    }

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("cc-workout-energy-");
        try
        {
            var end = new DateOnly(2027, 1, 3);
            DateOnly Day(int offset) => end.AddDays(offset);
            var store = new DiaryStore(Path.Combine(directory.FullName, "test.db")) { PlanDay = () => end };
            Check(store.ReadWeekWithBodyProfile(end).Workouts == null && store.ReadWeeklyReport(end).Energy == null,
                "Empty weeks have no summary.");
            store.SaveActivity(new(0, Day(-7), "Running", 25) { Energy = new(100, "manual-active") });
            store.SaveActivity(new(0, Day(-6), "Yoga", 20) { Energy = new(0, "manual-active") });
            store.SaveActivity(new(0, Day(-5), "Hockey", 30) { Energy = new(200, "device-active") });
            store.SaveActivity(new(0, Day(-5), "Walk", 10) { Energy = new(75, "manual-total") });
            store.SaveActivity(new(0, Day(-4), "Cycling", 25) { Energy = new(88, "unspecified") });
            store.SaveActivity(new(0, Day(-3), "Stretch", 20));
            store.SaveActivity(new(0, Day(-1), "Walking", 30) { Energy = new(110, "met", Weight: 170, Met: 3.8) });
            store.SaveActivity(new(0, end, "Running", 35) { Energy = new(99, "manual-active") });
            store.SaveActivity(new(0, Day(1), "Running", 30) { Energy = new(400, "manual-active") });
            void Link(DateOnly day, double? kcal)
            {
                var saved = store.ReadCheckInDay(day).Activities.Single();
                var start = HealthDay.For(day, TimeZoneInfo.Utc).Start.AddHours(10);
                var session = new ConnectedWorkout(saved.Name, new("test.watch", "Watch"), saved.Name,
                    start, start.AddMinutes(saved.Minutes));
                Check(store.TryImportWorkout(day, session, null, TimeZoneInfo.Utc, start.AddHours(1),
                    new("Watch", saved.Name, null, kcal, null), saved), "Link a saved session.");
            }
            Link(Day(-1), null);
            Link(end, 160);
            var summary = store.ReadWeekWithBodyProfile(end).Workouts!;
            Check(summary is { Days: 6, Minutes: 170, Sessions: 7, Known: 4, ActiveKcal: 470 } &&
                summary == store.ReadWeeklyReport(end).Energy && summary.Total.Contains("partial") &&
                summary.Coverage.Contains("4 of 7"), "Weekly views agree across the year boundary.");
            Check(summary.Sources.Contains("Health Connect · 160") && summary.Sources.Contains("Device · 200") &&
                summary.Sources.Contains("Estimated · 110") && summary.Sources.Contains("Manual · 0"),
                "A linked reading wins once. No watch energy retains the diary estimate.");
            var history = store.ReadWorkoutHistory(Day(-7), Day(1));
            WorkoutInsights Chart(string? category = null, DateOnly? today = null, int days = 7) =>
                WorkoutInsights.Create(history, end, days, WorkoutMeasure.ActiveCalories, category, today);
            var chart = Chart();
            Check(chart.Energy == summary && chart.Readings.Select(d => d.Value).SequenceEqual([0d, 200, 110, 160]) &&
                chart.PartialDays.SetEquals([Day(-5)]) && !chart.Comparison.Contains('%'),
                "Include explicit zero, skip unavailable days and flag partial days. No partial comparisons.");
            Check(Chart("Running").Comparison.Contains("60% more") && !Chart("Running", Day(-1)).Comparison.Contains('%') &&
                Chart("Running", days: 28).Energy?.ActiveKcal == 260 && Chart(days: 90).Energy?.ActiveKcal == 570,
                "Category and window filters work. In-progress calendar weeks suppress comparisons.");
            Check(Chart("Cycling").Energy is { Known: 0, ActiveKcal: null } && Chart("Cycling").Readings.Length == 0 &&
                Chart("Swimming").Energy?.Sessions == 0, "Distinguish missing energy from an empty period.");
            var priorOnly = new WorkoutHistory(history.Entries.Where(e => e.Activity.Day < Day(-6)).ToArray());
            Check(!WorkoutInsights.Create(priorOnly, end, 7, WorkoutMeasure.ActiveCalories).Comparison.Contains('%'),
                "No check-ins this week does not imply a 100 percent drop.");
            Console.WriteLine("Android weekly saved workout calories, sources, partial days and workout insights passed.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }
}
