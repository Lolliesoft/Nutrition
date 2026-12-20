using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobilePlanComparisonChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Planned vs. actual: " + message);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-planned-actual-");
        try
        {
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
