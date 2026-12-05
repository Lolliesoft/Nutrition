using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileNutrientChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-advisor-");
        try
        {
            CheckDiary(Path.Combine(folder.FullName, "diary.sqlite"));
            Console.WriteLine("Android sodium, saturated fat, and meal carb checks passed for opt-in, targets, coverage, and edits.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckDiary(string path)
    {
        var diary = new DiaryStore(path);
        var day = new DateOnly(2026, 12, 4);
        diary.Save(Entry(day, "Soup", 1820, 6.5));
        diary.Save(Entry(day, "Reported zero", 0, 0));
        diary.Save(Entry(day.AddDays(-1), "Other day", 5000, 20));

        Require(diary.ReadHealthAdvisorSettings() == default, "The advisor starts off with no target.");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO settings (key, value) VALUES ('health_advisor_enabled', 1), ('health_sodium_target_mg', 2000);";
            command.ExecuteNonQuery();
        }
        var reopened = new DiaryStore(path);
        Require(reopened.ReadHealthAdvisorSettings() == new HealthAdvisorSettings(new(true, 2000), default),
            "Older sodium settings still load, with saturated fat and meal carb checks initially disabled.");

        HealthAdvisorSettings settings = new(new(true, 2000), new(true, 10.25), new(true, 40));
        diary.SaveHealthAdvisorSettings(settings);
        Require(reopened.ReadHealthAdvisorSettings() == settings, "All check toggles and targets persist together.");

        var entries = reopened.ReadDay(day);
        var logged = LoggedNutrient.ForDay(entries, AdvisorNutrient.Sodium);
        Require(logged == new LoggedNutrient(1820, 2, 2), "Sodium counts reported zero and uses the selected diary date.");
        var review = new NutrientCheck(logged, 150, 2000);
        Require(review.Projected == 1970 && review.Comparison == new PortionBudget(1970, 30, PortionHealthStatus.Review),
            "The review matches the existing desktop comparison.");
        var over = review with { Portion = 200 };
        Require(over.Comparison == new PortionBudget(2020, -20, PortionHealthStatus.OverTarget),
            "Changing a portion updates the projected total and comparison.");
        var withoutTarget = review with { Target = null };
        Require(withoutTarget.Projected == 1970 && withoutTarget.Comparison is null,
            "Users can view sodium totals without choosing a target.");
        var unknownPortion = review with { Portion = null };
        Require(unknownPortion.Projected is null && unknownPortion.Comparison is null,
            "A missing portion amount yields no projected total.");

        long originalId = entries.Single(entry => entry.Name == "Soup").Id;
        var replacing = new NutrientCheck(LoggedNutrient.ForDay(entries, AdvisorNutrient.Sodium, originalId), 1000, 2000);
        Require(replacing.Logged.Subtotal == 0 && replacing.Logged.EntryCount == 1 && replacing.Projected == 1000
            && replacing.Comparison?.Status == PortionHealthStatus.WithinTarget,
            "Editing an entry substitutes the selected portion for the original.");

        CheckSaturatedFat(diary, day, entries, originalId);

        diary.Save(Entry(day, "Older entry without nutrient details", null, null));
        var updatedEntries = diary.ReadDay(day);
        var partial = review with { Logged = LoggedNutrient.ForDay(updatedEntries, AdvisorNutrient.Sodium) };
        Require(partial.Logged == new LoggedNutrient(1920, 3, 4) && partial.Projected == 2070 && partial.Comparison is null,
            "Incomplete days have a known subtotal and no target result.");
        var missing = LoggedNutrient.ForDay(updatedEntries.Where(entry => entry.Name == "Older entry without nutrient details"), AdvisorNutrient.Sodium);
        Require(!missing.IsComplete && missing.Subtotal is null && (review with { Logged = missing }).Projected == 150,
            "No known logged values remain distinct from reported zero.");
        var empty = LoggedNutrient.ForDay(diary.ReadDay(day.AddDays(1)), AdvisorNutrient.Sodium);
        Require(empty.IsComplete && empty.Subtotal == 0, "An empty day starts at zero.");

        var backup = new WindowsBackup([], new DiaryTargets(2100, 100, 200, 80));
        diary.Import(backup, useTargets: true);
        Require(diary.ReadHealthAdvisorSettings() == settings
            && diary.ReadTargets() == backup.Targets, "Windows target imports preserve the local advisor settings.");
        var disabled = settings with { Sodium = new(false, 2000) };
        diary.SaveHealthAdvisorSettings(disabled);
        Require(diary.ReadHealthAdvisorSettings() == disabled,
            "Turning off sodium checks preserves its target and leaves saturated fat enabled.");
        var cleared = disabled with { SaturatedFat = new(true, null) };
        diary.SaveHealthAdvisorSettings(cleared);
        Require(diary.ReadHealthAdvisorSettings() == cleared
            && diary.ReadTargets() == backup.Targets, "Clearing the saturated fat target preserves the other goals.");
        Require(diary.ReadDay(day).Count == 4, "Preferences do not modify diary entries.");
        CheckMealCarbs(diary, day, settings.MealCarbs.Target);
    }

    private static void CheckSaturatedFat(DiaryStore diary, DateOnly day, IReadOnlyList<DiaryEntry> entries, long originalId)
    {
        var logged = LoggedNutrient.ForDay(entries, AdvisorNutrient.SaturatedFat);
        Require(logged == new LoggedNutrient(6.5, 2, 2), "Saturated fat uses the saved grams on the selected day.");

        var portion = entries.Single(entry => entry.Id == originalId).Nutrition.ForGrams(75);
        var check = new NutrientCheck(logged, AdvisorNutrient.SaturatedFat.Read(portion), 10.25);
        Require(check.KnownPortion == 4.875 && check.Comparison == new PortionBudget(11.375, -1.125, PortionHealthStatus.OverTarget),
            "The scaled portion is compared with the daily saturated fat target in grams.");
        Require((check with { Target = null }).Comparison is null && (check with { Target = null }).Projected == 11.375,
            "Saturated fat totals are available without a personal target.");

        var editing = check with { Logged = LoggedNutrient.ForDay(entries, AdvisorNutrient.SaturatedFat, originalId) };
        Require(editing.Logged.Subtotal == 0 && editing.Projected == 4.875 && editing.Comparison?.Status == PortionHealthStatus.WithinTarget,
            "Editing the portion replaces its own saturated fat amount.");

        diary.Save(Entry(day, "Sodium only", 100, null));
        var updatedEntries = diary.ReadDay(day);
        var partial = check with { Logged = LoggedNutrient.ForDay(updatedEntries, AdvisorNutrient.SaturatedFat) };
        Require(partial.Logged == new LoggedNutrient(6.5, 2, 3) && partial.Projected == 11.375 && partial.Comparison is null,
            "Missing saturated fat is excluded and the projected amount is only a subtotal.");
        Require(LoggedNutrient.ForDay(updatedEntries, AdvisorNutrient.Sodium).IsComplete,
            "Coverage for each nutrient is independent.");
    }

    private static void CheckMealCarbs(DiaryStore diary, DateOnly day, double? target)
    {
        diary.Save(new(0, day, "Breakfast", "Oats", null, null, new(160, 5, 24, 3)));
        diary.Save(new(0, day, "After workout", "Plain tea", null, null, new(0, 0, 0, 0)));
        diary.Save(new(0, day, "After workout", "Imported snack", null, null, new(100, null, null, null)));
        var entries = diary.ReadDay(day);

        var breakfast = LoggedNutrient.ForMealCarbs(entries, "Breakfast");
        var check = new NutrientCheck(breakfast, 20, target);
        Require(breakfast == new LoggedNutrient(24, 1, 1)
            && check.Comparison == new PortionBudget(44, -4, PortionHealthStatus.OverTarget),
            "A meal check compares only the selected group even when the daily target is different.");
        var dinner = check with { Logged = LoggedNutrient.ForMealCarbs(entries, "Dinner") };
        Require(dinner.Projected == 20 && dinner.Comparison?.Status == PortionHealthStatus.WithinTarget,
            "Switching to an empty destination starts its total at zero.");
        long oatsId = entries.Single(entry => entry.Name == "Oats").Id;
        var editing = check with { Logged = LoggedNutrient.ForMealCarbs(entries, "Breakfast", oatsId) };
        Require(editing.Projected == 20, "Editing replaces the original amount in the destination group.");
        var snack = check with { Logged = LoggedNutrient.ForMealCarbs(entries, "After workout", oatsId) };
        Require(snack.Logged == new LoggedNutrient(0, 1, 2) && snack.Projected == 20 && snack.Comparison is null,
            "A custom meal retains known zero while an unknown entry blocks its target comparison.");
        long importedId = entries.Single(entry => entry.Name == "Imported snack").Id;
        var corrected = snack with { Logged = LoggedNutrient.ForMealCarbs(entries, "After workout", importedId) };
        Require(corrected.Logged.IsComplete && corrected.Comparison is not null
            && (corrected with { Portion = null }).Comparison is null
            && (corrected with { Target = null }).Comparison is null,
            "Filling in an unknown carb amount can complete the total, and the target remains optional.");
    }

    private static DiaryEntry Entry(DateOnly day, string name, double? sodium, double? saturatedFat)
    {
        var nutrition = new Nutrition(100, 2, 15, 10)
        {
            Details = default(NutritionDetails) with { Sodium = sodium, SaturatedFat = saturatedFat }
        };
        return new DiaryEntry(0, day, "Lunch", name, null, null, nutrition);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition)
            throw new InvalidOperationException(detail);
    }
}
