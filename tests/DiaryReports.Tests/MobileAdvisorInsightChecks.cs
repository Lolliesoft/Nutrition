using CalorieContext.Mobile;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

internal static class MobileAdvisorInsightChecks
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Advisor insights · " + message);
    }

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("cc-advisor-insights-");
        try
        {
            Verify(root.FullName);
            CheckBoundaries();
            CheckRates();
            CheckObservations();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            root.Delete(true);
        }
        Console.WriteLine("Advisor insights, personal meal observations, food contrasts, gaps, projections, backup restore and period boundaries passed.");
    }

    private static void Verify(string root)
    {
        var end = new DateOnly(2026, 12, 20);
        var db = new DiaryStore(Path.Combine(root, "review.db")) { PlanDay = () => end };
        AdvisorInsights Read(int days = 7) => db.ReadAdvisorInsights(end, days).Report;
        db.SaveHealthAdvisorSettings(new(new(false, 1500), default, new(false, 30)));
        Require(Read() is { Patterns.Length: 0, LoggedDays: 0, Gaps.Length: 0, Outlook.Length: 0 }, "Disabled checks");
        var prefs = ReportPreferences.Empty.WithGoal(4, "500", true).WithGoal(11, "500", false);
        db.WithReports(s => s.Save(prefs, s.Read()));
        var advisor = new HealthAdvisorSettings(new(true, 500), default, new(true, 35));
        db.SaveHealthAdvisorSettings(advisor);
        Require(Read().Patterns.Length == 3 && Read().Patterns.All(p => p.Dates.All(d => !d.Logged)), "Empty with configured goals");

        DiaryEntry Add(int age, string food, double? salt, double? calcium = 250, string meal = "Lunch", bool draft = false)
        {
            var row = new DiaryEntry(0, end.AddDays(-age), meal, food, 100, null, new Nutrition(200, 7, 20, 3)
            { Details = new NutritionDetails { Sodium = salt, Calcium = calcium } });
            db.Save(row, draft ? EntryDestination.Draft : EntryDestination.Diary);
            return row;
        }

        Add(0, "Private soup", 450);
        Add(1, "Private soup", 280);
        Add(1, "Private soup", 270);
        Add(1, "Something else", 0, meal: "Dinner");
        Add(1, "Something else", 0, meal: "Dinner");
        Add(2, "Private soup", 600);
        Add(3, "Salad", 0);
        Add(4, "Sandwich", 500);
        Add(5, "Plate", 650);
        Add(6, "Unknown values", null, null);
        Add(6, "Toast", 670, meal: "Breakfast");
        Add(7, "Prior", 0);
        Add(13, "Prior", 500);
        Add(14, "Earlier", 700);
        Add(29, "Unknown values", null, null);
        Add(30, "Earlier", 600);
        Add(59, "Earlier", 0);
        Add(60, "Excluded", 800);
        Add(-1, "Tomorrow", 640);
        var draft = Add(0, "Marked draft", 120, draft: true);
        db.SetProblemFood(new(ProblemFood.KeyFor(draft)!, draft.Name), true);
        Add(-1, "Bread", null, meal: "Dinner", draft: true);
        Add(-6, "Last plan", 0, draft: true);
        Add(-7, "Excluded plan", 610, draft: true);

        var week = Read();
        var salt = week.Patterns.Single(p => p.Rule.Field.Name == "Sodium");
        var highlights = AdvisorObservation.Highlights(week);
        Require(week.Routine is { Meal: "Lunch", Days: 7, Food: "Private soup", FoodDays: 3 } && week.Routine.Latest == end &&
            highlights.Length == 3 && highlights.Single(x => x.Pattern == salt).Example.Day == end.AddDays(-1),
            "Personal examples exclude plans, use the latest matching date and count repeated servings once per date");
        Require(week.LoggedDays == 7 && salt is { Current: { Complete: 6, Outside: 3 }, Previous: { Complete: 2, Outside: 0 },
            Incomplete: 1, PartialOver: 1, WeekSplit: not null, Meal: { Days: 3, Total: 3 } }
            && salt.Comparison.Contains("50 percentage") && salt.Rule.Source == (ReviewSource.Personal | ReviewSource.Advisor),
            "Counts, differences, merged limits, incomplete overage and meal contribution");
        var soup = salt.Foods.Single(x => x.Name == "Private soup");
        Require(soup.With == new DateRate(3, 2) && soup.Other == new DateRate(3, 1) && soup.Dates.Distinct().Count() == 3,
            "Repeated portions count only once per date, incomplete days are excluded");
        var carbs = week.Patterns.Single(p => p.Rule.PerMeal);
        Require(carbs.Current == new DateRate(7, 1) && carbs.Dates[5].Readings.Count(r => r.Over) == 2,
            "Two over-limit meals on a date count once");
        Require(week.Gaps is [{ Name: "Unknown values", Days: 1, Portions: [{ Rules.Length: 2 }] }]
            && week.Gaps[0].Fields.Contains("Calcium"), "One missing portion, two amounts");
        var month = Read(30);
        var monthly = month.Patterns.Single(p => p.Rule.Field.Name == "Sodium");
        Require(month.LoggedDays == 11 && monthly.Previous == new DateRate(2, 1) && month.Gaps.Single().Days == 2
            && monthly.Dates.Count(d => !d.Logged) == 19 && monthly.Dates[^1].Day == end, "Windows of exactly 30 days");
        Require(week.Outlook.Length == 3 && week.Outlook[0].NewLimits == 2 && week.Outlook[0].Checks.Single(c => !c.Rule.Target.Maximum).ReachesGoal
            && week.Outlook[1].NewLimits == 0 && week.Outlook[1].Incomplete == 1 && week.Outlook[1].Checks.Any(c => c.After.Over)
            && week.Outlook[1].Checks.Single(c => c.Rule.PerMeal).After.Meal == "Dinner" && week.Outlook[2].Day == end.AddDays(6),
            "New, existing and incomplete projections with an inclusive seven-date horizon");
        Require(db.ReadAdvisorInsights(end, 7).Reviews[end].Alerts.Any(a => a.Contains("Marked draft") && a.Contains("problem food")),
            "Problem food checks remain visible beside projections");
        var text = week.Summary();
        Require(!text.Contains("Private soup") && !text.Contains("Marked draft") && !text.Contains("Unknown values") &&
            text.Contains("Sodium") && text.Contains("3/6"), "Only aggregate data in preview");
        db.SaveHealthAdvisorSettings(advisor with { Sodium = new(true, 800) });
        Require(Read().Patterns.Take(2).All(p => p.Rule.Difference != null) && Read().Gaps.Single().Portions.Single().Rules.Length == 2,
            "Distinct ceilings flagged, missing field counted once");
        db.SaveHealthAdvisorSettings(advisor);
        var portion = week.Gaps.Single().Portions.Single();
        var change = db.WithCorrections(c => c.Review(c.Read(portion.Id), salt.Rule.Field, 30, false));
        db.WithCorrections(c => c.Apply(change, []));
        var fixedReport = Read();
        Require(fixedReport.Gaps.Single().Fields == "Calcium" && fixedReport.Patterns.Single(p => p.Rule.Field.Name == "Sodium").Current == new DateRate(7, 4)
            && salt.Current.Complete == 6 && db.ReadDailyGoals().SequenceEqual(prefs.Goals), "Refresh corrected value without changing targets");

        using var stream = new MemoryStream();
        db.ExportBackup(stream, root, DateTimeOffset.UtcNow);
        stream.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(stream, root);
        var restored = new DiaryStore(Path.Combine(root, "restored.db")) { PlanDay = () => end };
        restored.RestoreAndroidBackup(backup, root, null);
        var restoredData = restored.ReadAdvisorInsights(end, 7);
        Require(restoredData.Report.Summary() == fixedReport.Summary() && restoredData.Report.Outlook.Length == 3 &&
            restoredData.Report.Routine == fixedReport.Routine && AdvisorObservation.Highlights(restoredData.Report)
                .Select(x => x.Detail).SequenceEqual(AdvisorObservation.Highlights(fixedReport).Select(x => x.Detail)) &&
            restoredData.Report.Gaps.Single().Fields == "Calcium" && restoredData.Reviews[end].Alerts.Any(a => a.Contains("Marked draft")),
            "Restore regenerates insights from the diary, checks, flagged food, corrections and plans");
    }

    private static void CheckObservations()
    {
        var end = new DateOnly(2028, 3, 1);
        RecordedPortion Meal(string meal, double? amount, string food = "Private item")
        {
            var values = new double?[NutritionField.Food.Count];
            values[2] = values[4] = amount;
            return new(1, meal, food, values, 0);
        }
        Dictionary<DateOnly, RecordedPortion[]> logged = new()
        {
            [end] = [Meal("Lunch", 90), Meal("Dinner", null)],
            [end.AddDays(-1)] = [Meal("Lunch", 6), Meal("Lunch", 8), Meal("Dinner", 15)],
            [end.AddDays(-2)] = [Meal("Lunch", 18), Meal("Dinner", 5)],
            [end.AddDays(-3)] = [Meal("Lunch", 0)],
            [end.AddDays(-4)] = [Meal("Lunch", 8)],
            [end.AddDays(-5)] = [Meal("Breakfast", 2)],
            [end.AddDays(-6)] = [Meal("Dinner", 16)],
            [end.AddDays(-7)] = [Meal("Lunch", 80)],
            [end.AddDays(1)] = [Meal("Lunch", 100)]
        };
        var unconfigured = new AdvisorInsights(end, 7, [], [], null, logged, []);
        Require(AdvisorObservation.Highlights(unconfigured).Length == 0 &&
            unconfigured.Routine is { Meal: "Lunch", Days: 5, FoodDays: 5 } &&
            !unconfigured.Summary().Contains("Private item"), "Meal routine without any unrequested numeric checks or exported names");
        var report = new AdvisorInsights(end, 7, [new(4, 10, true)], [], 10, logged, []);
        var observations = AdvisorObservation.Highlights(report);
        var daily = observations.Single(o => !o.Pattern.Rule.PerMeal);
        var perMeal = observations.Single(o => o.Pattern.Rule.PerMeal);
        Require(daily.Detail.Contains("Lunch averaged 16 mg on 2 days") && daily.Detail.Contains("4 mg on 2 days") &&
            daily.Example.Day == end.AddDays(-1) && daily.Pattern.PartialOver == 1,
            "Compare the same logged meal, zero included, without unlogged meals, incomplete dates or out-of-period values");
        Require(perMeal.Detail.Contains("Dinner exceeded") && perMeal.Detail.Contains("2 of 3 dates") &&
            perMeal.Example.Day == end.AddDays(-1), "Meal checks count only the specific meal exceeding its own limit");
        var conflict = new AdvisorInsights(end, 7, [new(4, 10, true)], [new(4, 15, true)], null, logged, []);
        Require(AdvisorObservation.Highlights(conflict).Length == 0, "Conflicting settings do not generate interpretations");
        var sparse = new Dictionary<DateOnly, RecordedPortion[]> { [end] = [Meal("Lunch", 12)] };
        AdvisorObservation[] ForGoal() => AdvisorObservation.Highlights(new(end, 7, [new(4, 10, false)], [], null, sparse, []));
        Require(ForGoal().Length == 0, "A single day is not a pattern");
        sparse[end.AddDays(-2)] = [Meal("Lunch", 14)];
        sparse[end.AddDays(-1)] = [Meal("Lunch", null)];
        Require(!ForGoal().Single().Detail.Contains("consecutive"), "Incomplete data breaks a run");
        sparse[end.AddDays(-1)] = [Meal("Lunch", 10)];
        sparse[end.AddDays(-4)] = [Meal("Lunch", 11)];
        Require(ForGoal().Single().Detail.Contains("3 consecutive days"), "The exact goal counts, an unlogged day interrupts the run");
    }

    private static void CheckBoundaries()
    {
        foreach (var edge in new[] { DateOnly.MinValue, DateOnly.MaxValue })
        {
            var report = new AdvisorInsights(edge, 30, [new(4, 12, true)], [], null, [], []);
            Require(report.Patterns.Single().Dates[^1].Day == edge && report.Patterns[0].Current.Percent == null,
                "Empty dates do not become measured zeros.");
        }
        try { AdvisorInsights.Earliest(DateOnly.MaxValue, 14); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException("Unexpected period accepted.");
    }

    private static void CheckRates()
    {
        // A separate reference implementation for randomly missing measurements, duplicate names
        // and meal groupings. Include out-of-range dates on both sides of the snapshot.
        var random = new Random(271);
        var end = new DateOnly(2028, 3, 1);
        foreach (int length in new[] { 7, 30 })
        for (int trial = 0; trial < 30; trial++)
        {
            var logs = new Dictionary<DateOnly, RecordedPortion[]>();
            for (int i = -3; i <= 63; i++)
            {
                var foods = new List<RecordedPortion>();
                for (int n = random.Next(0, 12); n > 0; n--)
                {
                    var values = new double?[NutritionField.Food.Count];
                    values[4] = random.Next(6) == 0 ? null : random.Next(250);
                    values[2] = random.Next(8) == 0 ? null : random.Next(25);
                    foods.Add(new(n, n % 2 == 0 ? "Dinner" : "Lunch", $"Sample {n % 4}", values, 0));
                }
                logs[end.AddDays(-i)] = foods.ToArray();
            }
            var report = new AdvisorInsights(end, length, [new(4, 600, true)], [], 40, logs, []);
            foreach (var pattern in report.Patterns)
            {
                int field = pattern.Rule.Target.Field;
                foreach (var (start, computed) in new[] { (0, pattern.Current), (length, pattern.Previous) })
                {
                    var known = Enumerable.Range(start, length).Select(age => logs[end.AddDays(-age)])
                        .Where(rows => rows.Length > 0 && rows.All(r => r.Amounts[field].HasValue)).ToArray();
                    int outside = known.Count(rows => field == 4 ? rows.Sum(r => r.Amounts[field]) > 600 :
                        rows.GroupBy(r => r.Meal).Any(g => g.Sum(r => r.Amounts[field]) > 40));
                    Require(computed == new DateRate(known.Length, outside), "Reference day comparison failed");
                }
            }
        }
    }
}
