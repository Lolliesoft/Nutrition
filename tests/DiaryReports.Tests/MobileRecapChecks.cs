using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileRecapChecks
{
    private static void Check(bool result, string name)
    {
        if (!result) throw new InvalidOperationException("Recap · " + name);
    }

    internal static void Run()
    {
        var tmp = Directory.CreateTempSubdirectory("cc-recaps-");
        try
        {
            Dates();
            Summaries(tmp.FullName);
            Plans(tmp.FullName);
            Console.WriteLine("Android v0.7.171–176 passed for daily recaps, calendar weeks, history, monthly coverage, PDF choices, planning and restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            tmp.Delete(true);
        }
    }

    private static void Dates()
    {
        var newYear = new DateOnly(2027, 1, 1);
        Check(ReviewPeriod.Week(newYear, ReviewWeek.Monday) == new ReviewPeriod(new(2026, 12, 28), new(2027, 1, 3))
            && ReviewPeriod.Week(newYear, ReviewWeek.Sunday).First == new DateOnly(2026, 12, 27)
            && ReviewPeriod.Week(newYear, ReviewWeek.Rolling).Last == newYear, "week preferences cross years");
        foreach (var start in Enum.GetValues<ReviewWeek>())
        {
            for (int i = 0; i < 14; i++)
            {
                var today = newYear.AddDays(i);
                var prior = ReviewPeriod.Completed(today, start, today);
                var next = ReviewPeriod.Upcoming(today, start);
                Check(prior.Count == 7 && prior.Last < today && prior.Last.AddDays(7) >= today &&
                    next.Count == 7 && next.First > today && next.First <= today.AddDays(7),
                    "only completed weeks, next period in future");
            }
        }
        Check(ReviewPeriod.Month(new(2024, 2, 1), newYear).Count == 29 &&
            ReviewPeriod.Month(newYear.AddMonths(1), newYear).Count == 1 &&
            ReviewPeriod.Month(new(2026, 2, 28), newYear).Count == 28, "month bounds and leap days");
    }

    private static void Summaries(string root)
    {
        DateOnly first = new(2024, 2, 1);
        var today = first;
        var store = new DiaryStore(Path.Combine(root, "summary.db")) { PlanDay = () => today };
        store.SaveTargetEdits(default, new(2200, 95, null, null));
        store.SaveWaterGoal(1800);
        store.SaveWaterUnit(WaterUnit.Litres);
        store.SaveWater(new(0, first, 1800, 600));
        store.Save(new DiaryEntry(0, first, "Breakfast", "First", 50, null, new Nutrition(250, 95, 30, 10)));
        today = first.AddDays(27);
        store.SaveTargetEdits(store.ReadTargets(), new(2000, 110, null, null));
        store.Save(new DiaryEntry(0, today, "Lunch", "Partial", 50, null, new Nutrition(150, null, 0, 4)));
        store.SaveActivity(new ActivityCheckIn(0, today, "Hockey", 50));
        store.SaveActivity(new ActivityCheckIn(0, today, "Walk", 10));
        today = first.AddDays(28);
        store.Save(new DiaryEntry(0, today, "Lunch", "Third", 50, null, new Nutrition(350, 100, 30, 14)));
        store.Save(new DiaryEntry(0, today.AddDays(1), "Lunch", "March", 50, null, new Nutrition(500, 5, 30, 4)));
        var data = store.ReadRecap(ReviewPeriod.Month(first, today));
        Check(data.Logged == 3 && data.Days.Count == 29 && data.Consistency(ReviewWeek.Monday).Contains("1 of 5"), "monthly activity");
        var stats = data.Stats();
        var protein = stats.Single(s => s.Name == "Protein");
        Check(protein.Days[0].Target == 95 && protein.Days[^1].Target == 110 && protein.Days[^2].Amount == null &&
            protein.Days[^2].Detail.Contains("Incomplete") && protein.Days[^1].Mark == GoalMark.Below &&
            protein.Goal.Contains("1/2") && protein.Coverage == "2/29 days" && stats[0].Value == Nutrition.FormatCalories(250),
            "daily targets, exclude incomplete values and out-of-range foods");
        Check(stats.Single(s => s.Name == "Water").Value == WaterUnit.Litres.Format(1800)
            && stats.Last().Days[^2].Detail.Contains("2 sessions") && stats.Last().Value == "60 min", "unit and session aggregation");

        var info = ConnectedOverview.Info(HealthMeasure.Steps);
        var goals = new ActivityGoalHistory(new(Steps: 1000), [new(today, new(Steps: 8000))]);
        int calls = 0;
        var watch = ActivityWeek.LoadRangeAsync(first, today, today, goals, [info], (day, _, _) =>
        {
            calls++;
            HealthRead result = day == today ? new(info, HealthReadState.Available, new(8000, [])) :
                day == today.AddDays(-1) ? new(info, HealthReadState.Available, new(0, [])) :
                new(info, HealthReadState.Failed);
            return Task.FromResult(new[] { result });
        }, default).GetAwaiter().GetResult();
        var steps = data.Stats(watch).Single(s => s.Name == "Steps");
        Check(calls == 28 && steps.Goal.Contains("1/2") && steps.Days[0].Amount == null && steps.Days[1].Detail.Contains("failed")
            && steps.Days[^2].Amount == 0 && steps.Days[^1].Target == 8000 && steps.Value == ActivityGoals.Format(HealthMeasure.Steps, 4000),
            "28-day boundary, real zero, failures and source data");
        var prior = store.ReadRecap(new(first, first.AddDays(6))).Stats();
        var later = store.ReadRecap(new(today.AddDays(-6), today)).Stats();
        Check(later[1].ChangeFrom(prior[1]) == (100.0 / 95 * 100 - 100).ToString("+0.#") + "%" &&
            later.Last().ChangeFrom(prior.Last()) == "" && later[4].ChangeFrom(prior[4]) == "",
            "change uses complete averages, with no invented percentage when the baseline is zero or a reading is missing");
        var training = ReviewDocument.Build(data, RecapSections.Workouts, mode: ReviewWeek.Monday);
        Check(training.Tables[1].Rows.Length == 5 && training.Tables[1].Rows.Last()[2] == "2"
            && training.Tables[1].Rows.Last()[3] == "60", "monthly weekly totals include partial weeks");
        var doc = ReviewDocument.Build(data, RecapSections.Connected, connected: watch, source: "Demo tracker");
        Check(doc.Subtitle == "" && doc.Tables is [{ Rows.Length: 1 }] && doc.Tables[0].Rows[0][0] == "Steps" &&
            doc.Tables[0].Note.Contains("Demo tracker"), "connected-only monthly PDF");
        var report = store.ReadWeeklyReport(today);
        var privateDoc = ReviewDocument.Build(report.Summary, RecapSections.Water, report, connected: watch, source: "Demo tracker");
        Check(privateDoc.Subtitle == "" && privateDoc.Tables.Length == 2 && privateDoc.Tables[0].Rows is [{ Length: 4 }] &&
            privateDoc.Tables[0].Rows[0][0] == "Water" && privateDoc.Tables[1].Name == "Water" &&
            !privateDoc.Tables.Any(t => t.Note.Contains("Demo tracker")), "no food, workouts, weight or watch data in water-only PDF");
        var exported = ReviewDocument.Build(report.Summary, RecapSections.All, report);
        Check(exported.Tables.All(t => t.Widths.Sum() == 528 && t.Labels.Length == t.Widths.Length &&
            t.Rows.All(row => row.Length == t.Widths.Length)), "PDF column widths and rows");
        try { ReviewDocument.Build(data, 0); throw new Exception("Empty export permitted"); }
        catch (InvalidOperationException) { }
    }

    private static void Plans(string root)
    {
        var path = Path.Combine(root, "goals.db");
        var today = new DateOnly(2026, 12, 31);
        var store = new DiaryStore(path) { PlanDay = () => today };
        store.SaveTargetEdits(default, new(2100, 95, 200, 70));
        store.SaveWaterGoal(2000);
        Check(store.ReadOverviewSettings().Week == ReviewWeek.Rolling, "existing diary keeps default");
        store.ChangeOverview(o => o with { Week = ReviewWeek.Monday });
        var plan = store.ReadWeekPlanning();
        var start = plan.Period.First;
        Check(start == new DateOnly(2027, 1, 4) && store.ReadRecapWeek(today).End == start.AddDays(-1)
            && store.ReadRecapWeek(today.AddDays(-1), completed: true).End == start.AddDays(-8), "dashboard and reminders align");
        var food = new DiaryTargets(2200, 115, 230, 69);
        store.SaveWeekTargets(plan, new(food, 2400));
        Check(store.ReadDayWithTargets(start.AddDays(-1)).Targets == plan.Profile.Targets &&
            store.ReadDayWithTargets(start).Targets == food && store.ReadDayWithTargets(start.AddDays(6)).Targets == food &&
            store.ReadDayWithTargets(start.AddDays(7)).Targets == plan.Profile.Targets &&
            store.ReadDailyOverview(start, today).CustomWeek == plan.Period && store.ReadTargets() == plan.Profile.Targets,
            "exact dates, profile and dashboard");
        try { store.SaveWeekTargets(plan, new(food, null)); throw new Exception("Stale plan saved"); }
        catch (InvalidOperationException) { }
        var edit = store.ReadWeekPlanning();
        store.SaveWeekTargets(edit, new(default, 2250));
        Check(store.ReadWeek(start).Days[^1].Plan is { Water: 2250 } next && next.Targets == plan.Profile.Targets, "water only");
        store.SaveWeekTargets(store.ReadWeekPlanning(), null);
        Check(store.ReadWeek(start).Days[^1].Plan.Water == 2000, "remove planned week");
        store.SaveWeekTargets(store.ReadWeekPlanning(), new(food, null));
        using var backup = new MemoryStream();
        store.StageVerifiedBackup(backup, root, DateTimeOffset.Now);
        using var prepared = DiaryStore.PrepareAndroidBackup(backup, root);
        var restored = new DiaryStore(Path.Combine(root, "restored.db")) { PlanDay = () => today };
        restored.RestoreAndroidBackup(prepared, root, null);
        Check(prepared.Summary.PlannedWeeks == 1 && restored.ReadWeekPlanning().Saved?.Values.Targets == food &&
            restored.ReadOverviewSettings().Week == ReviewWeek.Monday, "backup of preferences and weekly plans");
        today = start.AddDays(2);
        restored.SaveWaterGoal(1800);
        Check(restored.ReadWeek(today).Days[^1].Plan is { Water: 1800 } now && now.Targets == food &&
            restored.ReadWeekPlanning().Active?.Period == plan.Period, "independent changes in active week");
        restored.ChangeOverview(o => o with { Week = ReviewWeek.Sunday });
        var shifted = restored.ReadWeekPlanning();
        Check(shifted.Period.First == start.AddDays(13), "skip Sunday inside active Monday week");
        restored.SaveWeekTargets(shifted, new(default, 2500));
        Check(restored.ReadWeekPlanning().Saved?.Period == shifted.Period, "reopen a plan past next calendar week");
        restored.ChangeOverview(o => o with { Week = ReviewWeek.Rolling });
        var reopened = restored.ReadWeekPlanning();
        Check(reopened.Period == shifted.Period && reopened.Saved?.Values.Water == 2500, "week choice preserves saved dates");
        restored.SaveWeekTargets(reopened, null);
        Check(restored.ReadWeekPlanning().Saved == null, "cancel after changing week start");
        today = start.AddDays(9);
        Check(restored.ReadWeek(today).Days[^1].Plan.Targets == plan.Profile.Targets &&
            restored.ReadWeek(start).Days[^1].Plan.Targets == food, "temporary plan expires, history kept");
        using var db = new SqliteConnection($"Data Source={path}");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO settings SELECT 'week_targets_2027-01-06', value FROM settings WHERE key='week_targets_2027-01-04';";
        cmd.ExecuteNonQuery();
        try { using var bytes = new MemoryStream(); store.StageVerifiedBackup(bytes, root, DateTimeOffset.Now);
            throw new Exception("Overlapping weeks accepted in a backup"); }
        catch (InvalidDataException) { }
    }
}
