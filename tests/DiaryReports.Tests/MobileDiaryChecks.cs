using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileDiaryChecks
{
    internal static void Run()
    {
        CheckDailyProgress();
        CheckOverTargetBars();
        CheckLoggedDays();
        Console.WriteLine("Android Diary checks passed for meal groups, nutrition coverage, and calendar dates.");
    }

    private static void CheckDailyProgress()
    {
        var day = new DateOnly(2026, 12, 4);
        var lunch = new DiaryEntry(1, day, "Lunch", "Sandwich", null, null, new Nutrition(400, 20, 50, 12));
        var custom = new DiaryEntry(2, day, "After workout", "Imported meal", null, null, new Nutrition(100, null, 0, null));
        var snack = new DiaryEntry(3, day, "Morning snack", "Imported snack", null, null, new Nutrition(null, 0, null, 0));
        var targets = new DiaryTargets(500, 50, 100, 40);

        var complete = DiaryDaySummary.Create([lunch, custom], targets);
        Require(complete.Calories.Remaining == 0 && complete.Calories.Fraction == 1, "A complete diary can exactly meet a target.");
        Require(complete.Carbs.Logged.Subtotal == 50 && complete.Carbs.Fraction == 0.5, "Recorded zero counts as a known value.");
        Require(complete.Protein.Logged.Subtotal == 20 && complete.Protein.Logged.KnownEntries == 1
            && complete.Protein.Fraction is null, "Partial values show a known subtotal without progress against the target.");

        var mixed = DiaryDaySummary.Create([lunch, custom, snack], targets with { Calories = 900 });
        Require(mixed.Calories.Logged.Subtotal == 500 && mixed.Calories.Logged.KnownEntries == 2
            && mixed.Calories.Fraction is null && mixed.Calories.Remaining is null, "Calories left requires all entries to have calories.");
        Require(mixed.Meals.Select(group => group.Name).SequenceEqual(["Breakfast", "Morning snack", "Lunch", "Dinner", "Snacks", "After workout"])
            && mixed.Meals[^1].Single() == custom, "Empty main meals and exact imported meal names are available for logging.");

        var above = DiaryDaySummary.Create([lunch, custom], targets with { Calories = 250 });
        Require(above.Calories.Fraction == 1 && above.Calories.Remaining == -250, "An over-target day fills the ring and reports the difference.");
        var unknown = DiaryDaySummary.Create([snack], default);
        Require(unknown.Calories.Logged.Subtotal is null && unknown.Protein.Logged.Subtotal == 0
            && unknown.Protein.Fraction is null, "Unknown, recorded zero, and an unset target remain distinct.");
        var empty = DiaryDaySummary.Create([], targets);
        Require(empty.Calories.Remaining == 500 && empty.Calories.Fraction == 0 && empty.Calories.Logged.EntryCount == 0,
            "An empty day starts at zero and still has main meal groups.");
    }

    private static void CheckOverTargetBars()
    {
        var day = new DateOnly(2026, 12, 23);
        var targets = new DiaryTargets(1605, 80, 201, 54);
        var meal = new DiaryEntry(1, day, "Lunch", "Plate", null, null, new Nutrition(1400, 80, 191, 53)
        {
            Details = default(NutritionDetails) with { Sodium = 1000, Fiber = 25 }
        });
        var draft = meal with { Id = 2, Nutrition = new Nutrition(1042, 38.8, 119.2, 26.2)
        {
            Details = default(NutritionDetails) with { Sodium = 50, Fiber = 1 }
        } };
        var selected = DiaryNutrient.Optional.Where(n => n.Name is "Sodium" or "Fibre").ToArray();
        var goals = selected.Select(n => new PersonalGoal(NutritionField.Additional.Single(f => f.Name == n.Name).Index,
            n.Name == "Sodium" ? 1000 : 25, n.Name == "Sodium")).ToArray();

        var consumed = DiaryDaySummary.Create([meal], targets, selected, [draft]).WithGoals(goals);
        var projected = DiaryDaySummary.Totals([meal, draft], targets, selected).WithGoals(goals);
        Require(!consumed.Protein.OverTarget && !consumed.Carbs.OverTarget && !consumed.Fat.OverTarget
            && projected.Protein.OverTarget && projected.Carbs.OverTarget && projected.Fat.OverTarget,
            "Only the totals above the selected view’s macro targets use red, even when the bar is full at equality.");
        Require(consumed.ExtraNutrients.Count == 2
            && consumed.ExtraNutrients.All(n => !DiaryProgress.From(n.Balance!.Value).OverTarget)
            && projected.ExtraNutrients.All(n => DiaryProgress.From(n.Balance!.Value).OverTarget),
            "Both personal goals and limits turn red only above the amount, independent of whether a goal was met.");
        var partial = DiaryDaySummary.Totals([meal, draft, meal with { Nutrition = default }], targets, selected).WithGoals(goals);
        Require(!partial.Protein.OverTarget && partial.ExtraNutrients.All(n => !DiaryProgress.From(n.Balance!.Value).OverTarget)
            && !new DiaryProgress(new(.1 + .2, 2, 2), .3).OverTarget
            && new double?[] { null, 0, -1, double.NaN, double.PositiveInfinity }
                .All(target => !new DiaryProgress(new(10, 1, 1), target).OverTarget),
            "Partial data, round-off and missing or invalid targets do not trigger over-target colouring.");
    }

    private static void CheckLoggedDays()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-calendar-");
        try
        {
            var diary = new DiaryStore(Path.Combine(folder.FullName, "diary.sqlite"));
            var first = new DateOnly(2024, 2, 1);
            var leap = new DateOnly(2024, 2, 29);
            var item = new DiaryEntry(0, leap, "Lunch", "Imported item", null, null, default);
            foreach (var day in new[] { first.AddDays(-1), first, leap, leap, leap.AddDays(1), DateOnly.MaxValue })
                diary.Save(item with { Day = day });

            Require(diary.ReadLoggedDays(leap).SetEquals([first, leap]), "Calendar markers are unique and bounded by the selected month.");
            Require(diary.ReadLoggedDays(first.AddMonths(1)).SetEquals([leap.AddDays(1)])
                && diary.ReadLoggedDays(DateOnly.MaxValue).SetEquals([DateOnly.MaxValue]), "The next month and the final representable month load safely.");
            var entries = diary.ReadDay(leap);
            diary.Delete(entries[0]);
            Require(diary.ReadLoggedDays(leap).Contains(leap), "A remaining entry keeps the calendar mark even with unknown nutrition.");
            diary.Delete(entries[1]);
            Require(diary.ReadLoggedDays(leap).SetEquals([first]), "Removing the last entry removes the calendar mark.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
