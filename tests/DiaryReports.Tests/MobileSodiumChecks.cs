using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileSodiumChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-sodium-");
        try
        {
            CheckDiary(Path.Combine(folder.FullName, "diary.sqlite"));
            Console.WriteLine("Android sodium checks passed for opt-in, saved targets, coverage, and edited portions.");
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
        diary.Save(Entry(day, "Soup", 1820));
        diary.Save(Entry(day, "Reported zero", 0));
        diary.Save(Entry(day.AddDays(-1), "Other day", 5000));

        Require(diary.ReadHealthAdvisorSettings() == default, "The advisor starts off with no target.");
        diary.SaveHealthAdvisorSettings(new(true, 2000));
        var reopened = new DiaryStore(path);
        Require(reopened.ReadHealthAdvisorSettings() == new HealthAdvisorSettings(true, 2000),
            "The toggle and target persist together.");

        var entries = reopened.ReadDay(day);
        var logged = LoggedSodium.ForDay(entries);
        Require(logged == new LoggedSodium(1820, 2, 2), "Sodium counts reported zero and uses the selected diary date.");
        var review = new SodiumCheck(logged, 150, 2000);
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
        var replacing = new SodiumCheck(LoggedSodium.ForDay(entries, originalId), 1000, 2000);
        Require(replacing.Logged.Subtotal == 0 && replacing.Logged.EntryCount == 1 && replacing.Projected == 1000
            && replacing.Comparison?.Status == PortionHealthStatus.WithinTarget,
            "Editing an entry substitutes the selected portion for the original.");

        diary.Save(Entry(day, "Older entry without sodium", null));
        var partial = review with { Logged = LoggedSodium.ForDay(diary.ReadDay(day)) };
        Require(partial.Logged == new LoggedSodium(1820, 2, 3) && partial.Projected == 1970 && partial.Comparison is null,
            "Incomplete days have a known subtotal and no target result.");
        var missing = LoggedSodium.ForDay(diary.ReadDay(day).Where(entry => entry.Name == "Older entry without sodium"));
        Require(!missing.IsComplete && missing.Subtotal is null && (review with { Logged = missing }).Projected == 150,
            "No known logged values remain distinct from reported zero.");
        var empty = LoggedSodium.ForDay(diary.ReadDay(day.AddDays(1)));
        Require(empty.IsComplete && empty.Subtotal == 0, "An empty day starts at zero.");

        var backup = new WindowsBackup([], new DiaryTargets(2100, 100, 200, 80));
        diary.Import(backup, useTargets: true);
        Require(diary.ReadHealthAdvisorSettings() == new HealthAdvisorSettings(true, 2000)
            && diary.ReadTargets() == backup.Targets, "Windows target imports preserve the local advisor settings.");
        diary.SaveHealthAdvisorSettings(new(false, 2000));
        Require(diary.ReadHealthAdvisorSettings() == new HealthAdvisorSettings(false, 2000),
            "Turning off checks preserves the optional target.");
        diary.SaveHealthAdvisorSettings(new(true, null));
        Require(diary.ReadHealthAdvisorSettings() == new HealthAdvisorSettings(true, null)
            && diary.ReadTargets() == backup.Targets, "Clearing the sodium target preserves the other goals.");
        Require(diary.ReadDay(day).Count == 3, "Preferences do not modify diary entries.");
    }

    private static DiaryEntry Entry(DateOnly day, string name, double? sodium)
    {
        var nutrition = new Nutrition(100, 2, 15, 3) { Details = default(NutritionDetails) with { Sodium = sodium } };
        return new DiaryEntry(0, day, "Lunch", name, null, null, nutrition);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition)
            throw new InvalidOperationException(detail);
    }
}
