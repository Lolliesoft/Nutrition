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
            Check(store.ReadWeekWithBodyProfile(end) is { Workouts: null, Insights: null } &&
                store.ReadWeeklyReport(end) is { Energy: null, Insights: null },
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
            Check(store.ReadWeeklyReport(end).Insights is { Net.Value: "—", Protein.Value: "—" },
                "A workout without food is not a zero-calorie day.");
            void Log(int offset, double? kcal, double? protein) =>
                store.Save(new DiaryEntry(0, Day(offset), "Lunch", "Test meal", null, null, new(kcal, protein, 15, 3)));
            Log(-6, 0, 0);
            Log(-5, 500, 10);
            Log(-2, 999, 99);
            Log(-1, 120, 20);
            Log(-1, null, 5);
            Log(0, 1160, null);
            Log(1, 500, 40);
            var report = store.ReadWeeklyReport(end);
            var insight = report.Insights!;
            Check(insight.Net.Value == Nutrition.FormatCalories(500) && insight.Net.Coverage.StartsWith("2 of 6") &&
                insight.Days.Select(d => d.Net).SequenceEqual(new double?[] { 0, null, null, null, null, 1000 }) &&
                insight.Days.SequenceEqual(store.ReadWeekWithBodyProfile(end).Insights!.Days),
                "Daily net pairs full food and workout days. Explicit zero counts, duplicate sources and rest days do not.");
            Check(insight.Days[1] is { Saved.Energy: { Known: 1, Sessions: 2 }, Active: null } &&
                insight.Days[^2] is { Food: null, Active: 110, Protein: 25 } &&
                insight.Protein.Value == Nutrition.FormatGrams(35d / 3) && insight.Protein.Coverage.StartsWith("3 of 6"),
                "Partial food and exercise calories are excluded independently of protein.");
            var shifted = WorkoutDayInsights.Create(store.ReadWeek(Day(1)), history.Entries, end)!;
            Check(shifted.Days.Length == 5 && shifted.Days[^1].Day.Date == end && shifted.Net.Value == Nutrition.FormatCalories(1000),
                "Respect both the selected week boundary and today's cutoff.");
            var timed = history.Entries.Single(e => e.Activity.Day == end);
            var overlap = WorkoutDayInsights.Create(store.ReadWeek(end), [timed, timed with { Key = "second" }], end)!;
            Check(overlap.Days.Single() is { Saved.PossibleOverlap: true, Active: null, Net: null } &&
                overlap.Net.Detail.Contains("overlap") && overlap.Days.Single().Saved.Energy.Coverage.Contains("overlap"),
                "A possible overlap excludes the day and asks for review.");
            bool IncludesInsight(RecapSections sections) => ReviewDocument.Build(report.Summary, sections, report)
                .Tables.Any(t => t.Name == WorkoutDayInsights.Title && t.Rows.Length == 6);
            Check(IncludesInsight(RecapSections.Nutrition | RecapSections.Workouts) &&
                !IncludesInsight(RecapSections.Nutrition) && !IncludesInsight(RecapSections.Workouts),
                "Workout food totals require both export sections.");
            Console.WriteLine("Android weekly food and exercise matches, per-nutrient coverage and report privacy passed.");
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
