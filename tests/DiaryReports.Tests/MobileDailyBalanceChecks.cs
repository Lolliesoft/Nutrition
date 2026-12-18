using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileDailyBalanceChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Balance my day: " + message);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-day-balance-");
        try
        {
            var store = new DiaryStore(Path.Combine(folder.FullName, "balance.db"));
            var week = MealPlanWeek.Containing(new(2026, 12, 17));
            var day = week.First;
            MobileMealSwapChecks.Seed(store, day);
            var lunch = store.ReadMealPlan(day).Draft;
            var dinner = lunch[0] with { Id = 0, Meal = "Dinner" };
            store.AppendMealDrafts([dinner]);
            var original = store.ReadMealPlan(day);
            var others = store.ReadMealPlan(day.AddDays(1)).Draft;
            var pantry = store.ReadPantry();
            var list = store.ReadShoppingList(week).Items;
            var target = new DiaryTargets(450, null, null, null);
            store.SaveTargetEdits(default, target);
            DailyBalance Read(params long[] locks) => new(
                store.ReadWeeklyImprovements(week, day, WeekFocus.Calories, WeekMethod.AdjustPortions)!, day, locks.ToHashSet());
            var request = Read(lunch[1].Id);
            var picks = request.Suggest();
            var preview = request.Preview(picks);
            var meal = picks.Single(p => p.Meal.Meal == "Lunch");
            Check(picks.Length == 2 && meal.Choice.Foods[1] == (lunch[1] with { Id = 0 }) &&
                preview.Metrics[0] is { Old: 645, New: 450 } && preview.Block == null &&
                preview.Week.Changes.Length == 2 && preview.Week.Updated.Any(item => item.Name == "Tea"),
                "Include the 47 logged calories, keep the egg and split the 195 calorie reduction across two meals");
            Check(Read(lunch.Select(f => f.Id).ToArray()).Suggest().Single().Meal.Meal == "Dinner" &&
                Read(original.Draft.Select(f => f.Id).ToArray()).Suggest().Length == 0 &&
                request.Preview([]).Block != null && !store.TryBalanceDay(preview, day.AddDays(1), true),
                "Protect a full meal, empty selection and past date");
            var subset = request.Preview([meal]);
            Check(subset.Metrics[0].New == 515 && store.TryBalanceDay(subset, day, false) &&
                store.ReadMealPlan(day).Draft.Single(f => f.Meal == "Dinner") == original.Draft.Last() &&
                store.ReadShoppingList(week).Items.SequenceEqual(list) && store.TryUndoMealSwap(store.LastMealSwap!),
                "Recalculate a subset, keep groceries untouched and restore IDs");
            Check(!store.TryBalanceDay(preview with { Selected = [meal, meal] }, day, false) &&
                store.TryBalanceDay(preview, day, true) && store.ReadMealPlan(day).Project().Calories.Logged.Subtotal == 450 &&
                store.ReadDay(day).SequenceEqual(original.Logged) && store.ReadMealPlan(day.AddDays(1)).Draft.SequenceEqual(others) &&
                store.ReadPantry().SequenceEqual(pantry) && !store.ReadShoppingList(week).PlanChanged &&
                store.TryUndoMealSwap(store.LastMealSwap!) && store.ReadMealPlan(day).Draft.SequenceEqual(original.Draft) &&
                store.ReadShoppingList(week).Items.SequenceEqual(list), "Apply and undo both meals and the whole list atomically");
            var swaps = request with { Source = request.Source with { Method = WeekMethod.SwapMeals, Focus = WeekFocus.Sodium } };
            Check(swaps.Suggest().Single().Meal.Meal == "Dinner", "A protected side prevents a whole-meal swap");
            var variety = swaps with { Locked = new HashSet<long>() };
            var replacements = variety.Suggest();
            Check(replacements.Length > 0 && replacements.DistinctBy(x => x.Choice.Key).Count() == replacements.Length,
                "Do not suggest the same replacement at two meals");
            var overall = request with { Source = request.Source with { Method = WeekMethod.Balanced, Focus = WeekFocus.Balanced } };
            Check(overall.Preview(overall.Suggest()).Metrics[0].Closer > 0,
                "With a calorie-only target, balance should improve the full day");
            store.SaveHealthAdvisorSettings(new(new(true, 2000), default));
            var missing = Read();
            Check(missing.Preview(missing.Suggest()).Block != null && !store.TryBalanceDay(preview, day, false),
                "Recheck the day for active limits with missing logged values");
            store.SaveHealthAdvisorSettings(default);
            store.Save(original.Logged[0] with { Name = "Updated orange" });
            Check(!store.TryBalanceDay(preview, day, true) && store.ReadMealPlan(day).Draft.SequenceEqual(original.Draft),
                "Refuse to write after logged foods change");
            Console.WriteLine("Android daily balancing passed for protected foods, combined targets, selections, checks, stale data, shopping and undo.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }
}
