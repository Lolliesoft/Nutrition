using CalorieContext.Mobile;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

internal static class MobilePlanComparisonChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Planned vs. actual: " + message);
    }

    private static void CheckMonthlyDiary(string path)
    {
        var selected = new DateOnly(2024, 2, 29);
        var comparison = new DateOnly(2026, 12, 31);
        var diary = new DiaryStore(path) { PlanDay = () => comparison };
        var body = new Nutrition(80, 0, 10, 3)
        {
            Details = new NutritionDetails(0, 0, 12, 70, 2.4, 7, 1, 5, 80, 6, 200, 60, 32, 1, 10)
                { VitaminB12 = .6, VitaminC = 15, Copper = .2, Manganese = 1.5, TotalFolate = 12 }
        };
        var food = new DiaryEntry(0, selected, "Breakfast", "Report-only cereal", 100, null, body);
        diary.Save(food);
        diary.Save(food with { Name = "Report-only sauce", Meal = "Dinner", Nutrition = body with
            { Details = body.Details with { Sodium = null, VitaminD = null } } });
        var next = selected.AddDays(1);
        diary.Save(food with { Day = next, Nutrition = body with { Details = body.Details with { Sodium = 0 } } });
        diary.Save(food with { Day = comparison, Nutrition = body.Scale(2) });
        diary.Save(food with { Day = next.AddDays(90), Name = "Outside both ranges" });
        diary.SaveWater(new(0, comparison, 550, 480));
        var window = CalorieContext.Core.MonthWindow.Custom(selected, next, comparison, comparison);
        var report = diary.ReadNutritionReport(window);
        Check(report.Days.Length == 2 && report.ComparisonDays.Length == 1 && report.Metrics.Length == 25,
            "Disjoint dates work in either order without reading the intervening years");
        var row = report.Metrics.Single(x => x.Name == "Sodium");
        Check(row is { Logged: 0, LoggedDays: 1, MissingDays: 1, Previous: 140, ComparisonMissingDays: 0 } &&
            report.Metrics.Single(x => x.Name == "Protein") is { Logged: 0, LoggedDays: 2, MissingDays: 0 } &&
            report.Metrics.Single(x => x.Name == "Water") is { Previous: 550, Logged: null, HasGaps: false },
            "A zero counts, a missing value excludes only that nutrient and water counts independently");
        Check(report.Metrics.Single(x => x.Name == "Vitamin D") is { LoggedDays: 1, MissingDays: 1 } &&
            report.Metrics.Single(x => x.Name == "Vitamin C").Logged == 22.5 &&
            report.Metrics.Single(x => x.Name == "Total folate").Logged == 18 &&
            report.Metrics.Single(x => x.Name == "Cholesterol").Logged == 18 &&
            report.Metrics.Single(x => x.Name == "Saturated fat").Logged == 0 &&
            report.Metrics.Single(x => x.Name == "Selenium").Logged == 15,
            "Nutrient totals use recorded portions by day before averaging");
        var missing = report.GapDays("Sodium", false).Single();
        Check(missing.Date == selected && !report.GapDays("Sodium", true).Any() &&
            missing.Gaps is [{ Meal: "Dinner", Name: "Report-only sauce" }] && missing.Gaps[0].Missing.Length == 2,
            "Identify only the food, day and meal missing the amount");
        var doc = ReviewDocument.Monthly(report);
        Check(doc.Tables[0].Rows.Single(r => r[0] == "Sodium (mg)")[4] == "1 / 0" &&
            !doc.Tables.SelectMany(t => t.Rows).SelectMany(x => x).Any(s => s.Contains("Report-only")) &&
            doc.Title == "Nutrition comparison" && doc.Subtitle.Contains("2026") && doc.Dates.Contains("2024"),
            "PDF includes gaps and both date ranges without food names");
        var reversed = diary.ReadNutritionReport(CalorieContext.Core.MonthWindow.Custom(next, next, selected, next));
        Check(reversed.ComparisonDays.Length == 2 && reversed.GapDays("Sodium", true).Single().Date == selected &&
            reversed.Metrics.Single(x => x.Name == "Sodium") is { PreviousDays: 1, LoggedDays: 1, ComparisonMissingDays: 1 },
            "Overlapping periods do not double count entries");
        var update = diary.ReadDay(selected).Single(e => e.Meal == "Dinner");
        diary.Save(update with { Nutrition = body });
        var fresh = diary.ReadNutritionReport(window);
        Check(!fresh.GapDays("Sodium", false).Any() && fresh.Metrics.Single(x => x.Name == "Sodium") is
            { Logged: 70, LoggedDays: 2, MissingDays: 0 }, "Reopening a report reflects the edited food");
        Console.WriteLine("Android v0.7.208–211 diary dates, food gaps, recorded nutrients, PDF privacy, overlapping ranges and changes passed.");
    }


    private static void CheckCorrections(string folder)
    {
        var day = new DateOnly(2026, 11, 12);
        var diary = new DiaryStore(Path.Combine(folder, "edits.db")) { PlanDay = () => day };
        var body = new Nutrition(230, 12, 34, 6)
        {
            Details = new NutritionDetails { VitaminC = 5, VitaminB12 = .7, TotalFolate = 33, Copper = .125, Manganese = .75 }
        };
        var food = new DiaryEntry(0, day, "Lunch", "Test soup", 125, null, body);
        diary.Save(food);
        diary.Save(food with { Day = day.AddDays(-1), Meal = "Dinner" });
        diary.Save(food with { Day = day.AddDays(-2) });
        diary.Save(food with { Day = day.AddDays(-3), Grams = 95 });
        diary.Save(food with { Day = day.AddDays(-4), Nutrition = body with { Details = body.Details with { Sodium = 0 } } });
        diary.Save(food with { Day = day.AddDays(-5), Nutrition = body with { Calories = 120 } });
        diary.Save(food with { Day = day.AddDays(-5), Name = "Bread", Nutrition = body with { Details = body.Details with { Sodium = 50 } } });
        var field = NutritionField.Food.Single(f => f.Name == "Sodium");
        var window = MonthWindow.Custom(day.AddDays(-5), day, day.AddDays(-11), day.AddDays(-6));
        var before = diary.ReadNutritionReport(window);
        var info = NutrientInsights.For(before.Days, field);
        Check(NutritionField.Food.Select(f => f.Index).SequenceEqual(Enumerable.Range(0, 24)) &&
            info.Coverage is { Complete: 1, Logged: 6, MissingEntries: 5 } &&
            info.FrequentGaps.Single() is { Name: "Test soup", Entries: 5, Days: 5 } &&
            info.Readings.Single().Amount == 0 && info.Contributors.Single() is { Name: "Bread", Share: 1 },
            "Missing and zero differ, including a partially logged day");
        Check(!DiaryCorrections.TryAmount("-1", out _) && !DiaryCorrections.TryAmount("NaN", out _) &&
            DiaryCorrections.TryAmount("0", out _) && !DiaryCorrections.TryAmount("", out _), "Validate amounts");
        long id = diary.ReadDay(day).Single().Id;
        var current = diary.WithCorrections(c => c.Read(id));
        Check(diary.WithCorrections(c => c.Review(current, field, 120, false)).Candidates.Length == 0, "Opt in only");
        var preview = diary.WithCorrections(c => c.Review(current, field, 120, true));
        Check(preview.Candidates.Length == 2, "Exact matches only");
        try { diary.WithCorrections(c => c.Apply(preview, [id])); Check(false, "Invalid selection accepted"); }
        catch (ArgumentException) { }
        var undo = diary.WithCorrections(c => c.Apply(preview, [preview.Candidates[0].Id], remember: true));
        var after = diary.ReadNutritionReport(window);
        var updated = NutrientInsights.For(after.Days, field);
        Check(updated.Coverage.Percent == 50 && updated.KnownTotal == 290 && updated.Contributors[0].Amount == 240 &&
            updated.LimitSummary(100)!.Contains("2 of 3") && updated.LimitSummary(null) == null &&
            NutrientInsights.CoverageFor(after.Days).Single(x => x.Field == field).MissingEntries == 3 &&
            diary.ReadDay(day.AddDays(-2)).Single().Nutrition.Details.Sodium == null, "Selected rows and complete days only");
        var transferPath = Path.Combine(folder, "corrected.json");
        using (var stream = File.Create(transferPath)) diary.ReadDiaryTransfer(day, day).Write(stream);
        var expected = body.Details with { Corrections = field.Flag, Sodium = 120 };
        var file = AndroidDiaryFile.Read(transferPath);
        Check(WindowsBackup.ToNutrition(file.Entries.Single().Nutrition).Details == expected &&
            diary.ReadDay(day).Single().Nutrition.Scale(.5).Details.Corrections == field.Flag, "Transfer and scale");
        var prefs = diary.WithReports(x => x.Read());
        Check(prefs.Saved.Length == 1 && diary.WithReports(x => x.History()).Length == 2, "Record only approved rows");
        var saved = prefs.WithGoal(4, "100", true).WithGoal(19, "15", false).WithGoal(20, "1.4", false);
        diary.WithReports(x => x.Save(saved, prefs));
        diary.WithReports(x => { x.Remember(10, 19); return true; });
        saved = diary.WithReports(x => x.Read());
        try { diary.WithReports(x => x.Save(prefs, prefs)); Check(false, "Stale preferences accepted"); }
        catch (InvalidOperationException) { }
        Check(saved.View == 10 && saved.Measure == 19 && saved.WithoutGoal(4).Goals.Length == 2, "Remember reports and units");
        var offers = diary.SavedOffers(food);
        Check(offers.Length == 1 && diary.SavedOffers(food with { Grams = 126 }).Length == 0 &&
            diary.SavedOffers(food with { Name = "Other" }).Length == 0 &&
            diary.SavedOffers(food with { Nutrition = body with { Carbs = 2 } }).Length == 0 &&
            diary.SavedOffers(diary.ReadDay(day).Single()).Length == 0, "Only exact, uncorrected portions match");
        Check(DiaryStore.WithCorrections(food, offers).Nutrition.Details == expected, "Reapply saved value with correction marker");
        for (int i = 0; i < NutritionField.Food.Count; i++)
        {
            var result = (offers[0] with { Field = i, Amount = 505 }).Apply(file.Entries.Single().Nutrition);
            Check(PortionFix.Values(result)[i] == 505 && (result.Additional.Corrections & (1 << i)) != 0,
                "Remembered field " + i);
        }
        var stats = GoalReview.Week(after.Days, saved.Goals);
        Check(stats[0] is { Met: 1, Complete: 3, Logged: 6, Days: 6 } && stats[1].Complete == 6, "Zero vs missing");
        var blank = GoalReview.On(after.ComparisonDays[0], saved.Goals);
        Check(blank.All(g => g.Success == null && !g.Logged), "Unlogged days are unrated");
        var daily = GoalReview.On(after.Days.Last(), saved.Goals);
        Check(daily[0].Success == false && daily[0].Status.Contains("over limit") && daily[1].Success == false,
            "Daily minimums and maximums");
        var ideas = GoalReview.Ideas(after.Days, day, daily[1]);
        Check(ideas.Length == 2 && ideas[0].Name == "Test soup" && ideas[0].Portion == "125 g" && ideas[0].Day < day &&
            GoalReview.Ideas(after.Days, day, daily[0]).Length == 0 && GoalReview.Ideas(after.Days, day, blank[1]).Length == 0 &&
            GoalReview.Ideas(after.Days, day, daily[1] with { Amount = 15 }).Length == 0, "Ideas require an unmet and complete daily minimum");
        var weeks = after.ComparisonDays.Concat(after.Days).ToArray();
        Check(GoalPeriod.Select(weeks, 0, true).Days.Length == 7 && GoalPeriod.Select(weeks, 1, true).Days.Length == 5,
            "Weeks clipped to report range");
        var summary = ReviewDocument.Monthly(after, saved.Goals);
        Check(summary.Tables.Length == 7 && !summary.Tables.SelectMany(t => t.Rows).SelectMany(r => r).Contains(food.Name),
            "Summary tables exclude individual foods");
        foreach (var source in new[] { DiaryTransferSource.Windows, DiaryTransferSource.Android })
        {
            const string pass = "report-test-only";
            using var encrypted = new MemoryStream();
            saved.Export(encrypted, source, pass);
            encrypted.Position = 0;
            var incoming = ReportPreferences.Import(encrypted, source, pass);
            Check(incoming.Describe() == saved.Describe() && incoming.Saved[0].SameSlot(saved.Saved[0]), "Report settings exchange");
            encrypted.Position = 0;
            try { ReportPreferences.Import(encrypted, source, "not-the-right-pass"); Check(false, "Wrong passphrase accepted"); }
            catch (InvalidDataException) { }
        }
        foreach (var bad in new[] { saved with { Measure = 28 }, saved with { Goals = [saved.Goals[0], saved.Goals[0]] },
            saved with { Saved = [offers[0] with { Before = [] }] }, saved with { View = -1 } })
        {
            try { bad.Validate(); Check(false, "Invalid settings accepted"); }
            catch (InvalidDataException) { }
        }
        using var copy = new MemoryStream();
        diary.ExportBackup(copy, folder, DateTimeOffset.UtcNow);
        copy.Position = 0;
        using var prepared = DiaryStore.PrepareAndroidBackup(copy, folder);
        var restored = new DiaryStore(Path.Combine(folder, "recovered.db"));
        restored.RestoreAndroidBackup(prepared, folder, null);
        Check(restored.ReadDay(day).Single().Nutrition.Details == expected, "Restored all five fields and correction");
        Check(prepared.Summary is { NutrientGoals: 3, CorrectionRules: 1, CorrectionEdits: 2 } &&
            restored.WithReports(x => x.Read()).Describe() == saved.Describe() &&
            restored.SavedOffers(food).Length == 1 && restored.WithReports(x => x.History()).Length == 2,
            "Restored preferences, rules and correction history");
        restored.WithReports(x => { x.Forget(x.History()[0]); return true; });
        Check(restored.WithReports(x => x.History()).Length == 1 && restored.ReadDay(day).Single().Nutrition.Details == expected,
            "Removing history does not change food");
        diary.WithCorrections(c => { c.Revert(undo); return true; });
        Check(diary.WithReports(x => x.History()).Length == 0 && diary.SavedOffers(food).Length == 0 &&
            diary.WithReports(x => x.Read()).Goals.Length == 3, "Undo removes only this edit and its remembered rule");
        Console.WriteLine("v0.7.221–230 nutrient targets, complete days, ideas, correction reuse, exchange and restore passed.");
        Check(diary.ReadDay(day).Single().Nutrition == body, "Undo restores unknowns and metadata");
        diary.Save(diary.ReadDay(day.AddDays(-1)).Single() with { Name = "Changed soup" });
        try { diary.WithCorrections(c => c.Apply(preview, [preview.Candidates[0].Id])); Check(false, "Stale update accepted"); }
        catch (InvalidOperationException error) when (error.Message.StartsWith("The diary changed")) { }
        Check(diary.ReadDay(day).Single().Nutrition == body, "Stale preview rolls back even the first row");
        var protein = NutritionField.Food[1];
        var changed = diary.WithCorrections(c => c.Apply(c.Review(current, protein, 0, false), []));
        Check(diary.ReadDay(day).Single().Nutrition.Protein == 0, "Real zero correction in a column");
        diary.Save(diary.ReadDay(day).Single() with { Meal = "Breakfast" });
        try { diary.WithCorrections(c => { c.Revert(changed); return true; }); Check(false, "Stale undo accepted"); }
        catch (InvalidOperationException error) when (error.Message.StartsWith("The diary changed")) { }
        Console.WriteLine("Nutrient corrections, review, undo, reports, transfer and Android restore passed.");
    }

    private static void CheckReportUpgrade(string folder)
    {
        var path = Path.Combine(folder, "old-report.db");
        var stamp = new DateOnly(2026, 12, 15);
        var source = new DiaryStore(path);
        source.Save(new DiaryEntry(0, stamp, "Lunch", "Legacy entry", 80, null, new(80, 1, null, 2)));
        void Alter(string sql)
        {
            SqliteConnection.ClearAllPools();
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        PreparedAndroidBackup Preview()
        {
            using var db = File.OpenRead(path);
            using var archive = new MemoryStream();
            DiaryBackupArchive.WriteAndroid(db, archive, DateTimeOffset.UtcNow);
            archive.Position = 0;
            return DiaryStore.PrepareAndroidBackup(archive, folder);
        }

        Alter("DROP TABLE nutrient_correction_history; DROP TABLE nutrient_report_preferences; PRAGMA user_version=41;");
        using (var older = Preview())
        {
            var restored = new DiaryStore(Path.Combine(folder, "legacy-restore.db"));
            restored.RestoreAndroidBackup(older, folder, null);
            Check(restored.ReadDay(stamp).Single().Name == "Legacy entry" &&
                restored.WithReports(x => x.Read()).Goals.Length == 0, "Restore previous Android format");
        }
        Check(source.ReadDay(stamp).Single().Name == "Legacy entry" && source.WithReports(x => x.History()).Length == 0,
            "Upgrade without changing previous entries");
        Alter("INSERT INTO nutrient_report_preferences VALUES(1, '{}')");
        try { using var invalid = Preview(); Check(false, "Damaged report settings accepted"); }
        catch (InvalidDataException) { }
        Alter("DELETE FROM nutrient_report_preferences; INSERT INTO nutrient_correction_history(id) VALUES(1)");
        try { using var invalid = Preview(); Check(false, "Damaged history accepted"); }
        catch (InvalidDataException) { }
        Console.WriteLine("Previous Android format, report upgrade and damaged backup checks passed.");
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-planned-actual-");
        try
        {
            CheckCorrections(folder.FullName);
            CheckReportUpgrade(folder.FullName);
            CheckMonthlyDiary(Path.Combine(folder.FullName, "nutrition.db"));
            string path = Path.Combine(folder.FullName, "diary.db");
            var diary = new DiaryStore(path) { PlanDay = () => new DateOnly(2026, 12, 31) };
            var week = MealPlanWeek.Containing(new(2026, 12, 17));
            var date = week.First;
            var tomorrow = date.AddDays(1);
            PlanComparison Report() => diary.ReadPlanComparison(week);
            var rice = new DiaryEntry(0, date, "Lunch", "Rice", 200, 168878, new(260, 5, 56, .6));
            var egg = new DiaryEntry(0, date, "Breakfast", "Egg", 50, 173424, new(78, 6, .6, 5));
            diary.AppendMealDrafts([rice, egg, egg with { Day = tomorrow }, rice with { Day = date.AddDays(2) }]);
            Check(Report().Averages().All(m => m is { Count: 0, Old: null, New: null }), "No comparisons without logs");
            var draft = diary.ReadMealPlan(date).Draft;
            var breakfast = draft.Where(f => f.Meal == "Breakfast").ToArray();
            diary.FinishPlannedMeal(date, "Breakfast", breakfast, true);
            var partial = Report();
            var month = diary.ReadMonthReport(date);
            Check(month.Metrics[0] is { Pairs: 1, Plan: 338, Actual: 78, LoggedDays: 1 } &&
                month.Days.Single(d => d.Date == date).Saved, "Monthly totals use the saved plan, not the remaining draft");
            var document = ReviewDocument.Monthly(month);
            Check(document.Tables.Length == 4 && document.Tables.All(table =>
                table.Widths.Sum() == 528 && table.Labels.Length == table.Widths.Length &&
                table.Rows.All(row => row.Length == table.Labels.Length)), "All monthly PDF columns fit the report");
            Check(document.Tables[3].Rows[0].Skip(1).Take(3).SequenceEqual(new[] { "Saved", "338", "78" }),
                "Monthly daily detail does not double count drafts");
            Check(partial.Days[0].Saved.SequenceEqual(draft) && partial.Days[0].Actual.Count == 1 &&
                partial.Days[0].Meals().Select(m => m.Status).SequenceEqual(new[] { "As planned", "Not logged" }) &&
                partial.Averages()[0] is { Old: 338, New: 78, Count: 1 }, "First meal freezes the full day without projecting unlogged food");
            Check(diary.TryUndoMealLog(diary.ReadDailyOverview(date, date).Undo!) && Report().Days[0].Saved.SequenceEqual(draft)
                && Report().Days[0].Actual.Count == 0, "Undo the actual meal while retaining the original comparison");
            diary.FinishPlannedMeal(date, "Breakfast", breakfast, true);
            var left = diary.ReadMealPlan(date).Draft.Single();
            diary.Save(left with { Grams = 100, Nutrition = left.Nutrition.Scale(.5) }, EntryDestination.Draft);
            diary.AddPlanToDiary(date, diary.ReadMealPlan(date).Draft);
            diary.Save(egg with { Meal = "Snacks", Nutrition = new(52, null, 13, 0), Name = "Apple" });
            var logged = Report();
            Check(logged.Days[0].Saved.SequenceEqual(draft) && logged.Days[0].Draft.Count == 0 &&
                logged.Days[0].Meals().Select(m => m.Status).SequenceEqual(new[] { "As planned", "Changed", "Extra" }) &&
                logged.Averages()[0] is { Count: 1, Old: 338, New: 260 } && logged.Averages()[1].Count == 0,
                "Preserve the original portions across edits, later logs, incomplete protein and extra foods");
            diary.AppendMealDrafts([rice with { Day = date.AddDays(2) }]);
            Check(!diary.TrySaveComparison(logged) && Report().Days[1].CanSave, "Roll back every day on a stale week");
            Check(diary.TrySaveComparison(Report(), tomorrow) && !diary.TrySaveComparison(logged, tomorrow) &&
                diary.TrySaveComparison(Report()) && !diary.TrySaveComparison(Report()), "Day and week saves never overwrite a comparison");
            diary.Save(egg with { Day = tomorrow, Nutrition = new(0, 0, 0, 0) });
            diary.Save(egg with { Day = date.AddDays(4) });
            var saved = Report();
            Check(diary.ReadMonthReport(date).Metrics[0] is { Pairs: 2, Plan: 208, Actual: 130 },
                "Monthly means include measured zero on both comparable days");
            Check(saved.Averages()[0] is { Count: 2, Old: 208, New: 130 } &&
                saved.Averages()[1] is { Count: 1, Old: 6, New: 0 } && !saved.Days[4].Paired,
                "Real zeros count and dates without a plan or diary stay out of paired averages");
            using var copy = new MemoryStream();
            diary.ExportBackup(copy, folder.FullName, DateTimeOffset.UtcNow);
            copy.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(copy, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.db"));
            restored.RestoreAndroidBackup(prepared, folder.FullName, null);
            var result = restored.ReadPlanComparison(week);
            Check(prepared.Summary.ComparisonDays == 3 && result.Days[0].Saved.SequenceEqual(draft) &&
                result.Averages().SequenceEqual(saved.Averages()) && restored.TryForgetComparison(result, date) &&
                restored.ReadPlanComparison(week).Days[0].Saved.Count == 0 &&
                restored.ReadDay(date).SequenceEqual(diary.ReadDay(date)), "Backup and remove only the comparison copy");
            SqliteConnection.ClearAllPools();
            using (var db = new SqliteConnection($"Data Source={path}"))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "DROP TABLE plan_reference_entries; PRAGMA user_version=40;";
                command.ExecuteNonQuery();
            }
            var migrated = Report();
            Check(migrated.Days.All(d => d.Saved.Count == 0) && !migrated.Days[0].Paired &&
                migrated.Days[1].Draft.SequenceEqual(saved.Days[1].Draft) && migrated.Days[0].Actual.SequenceEqual(saved.Days[0].Actual),
                "Upgrade old diaries without inventing historical plans");
            var matching = new MealComparison("Lunch", [rice, rice, egg], [egg, rice, rice]);
            Check(matching.Status == "As planned" && (matching with { Actual = [rice, egg] }).Status == "Changed",
                "Food order does not matter, but duplicates do");
            var future = date.AddDays(5);
            diary.AppendMealDrafts([egg with { Day = future }]);
            var beforeSave = Report();
            Check(diary.TrySaveComparison(beforeSave, future), "Keep a plan before making edits");
            var newer = diary.ReadMealPlan(future).Draft.Single();
            diary.Save(newer with { Grams = 25, Nutrition = newer.Nutrition.Scale(.5) }, EntryDestination.Draft);
            diary.AddPlanToDiary(future, diary.ReadMealPlan(future).Draft);
            Check(Report().Days[5].Compare(saved.Fields)[0] is { Old: 78, New: 39 },
                "Logging an edited day never replaces an explicit saved copy");
            Console.WriteLine("Android plan comparisons passed for per-meal capture, immutable portions, paired days, missing values, save, migration and restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }
}
