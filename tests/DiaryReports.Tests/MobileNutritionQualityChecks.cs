using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileNutritionQualityChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Data quality. " + message);
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("cc-quality-");
        try
        {
            var store = new DiaryStore(Path.Combine(dir.FullName, "metrics.db"));
            DateOnly end = new(2026, 12, 18);
            var iron = DiaryNutrient.Optional.Single(f => f.Name == "Iron");
            var food = new DiaryEntry(0, end, "Lunch", "Rice", 100, null, new(125, 3, 25, 1));
            var zero = food.Nutrition with { Details = new() { Iron = 0, Calcium = 4 } };
            Check(store.ReadNutritionQuality(end, 7).Coverage().All(r => r.Percent == "—"), "Empty diary");
            store.Save(food);
            store.Save(food with { Nutrition = zero });
            store.Save(food with { Day = end.AddDays(-6), Nutrition = zero });
            store.Save(food with { Day = end.AddDays(-7) });
            store.Save(food, EntryDestination.Draft);
            var week = store.ReadNutritionQuality(end, 7);
            Check(week.Coverage().Single(r => r.Field == iron) is { Reported: 2, Total: 3, Days: 2, Complete: 1 },
                "Count known zero and omit unlogged dates, drafts and prior period");
            Check(store.ReadNutritionQuality(end, 1).Coverage().Single(r => r.Field.Name == "Sodium").Percent == "0%", "Unknown is not zero");
            var gap = week.Gaps(iron).Single();
            var context = store.ReadSwap(new(gap.Entry, EntryDestination.Diary))!;
            var goal = SwapGoal.ForGap(iron);
            FoodChoice Option(int id, Nutrition value) => new(new CatalogFood(id, $"Rice {id}", value));
            var choices = context.Rank([Option(1001, food.Nutrition), Option(1002, zero),
                Option(1003, zero with { Details = zero.Details with { Potassium = 80 } })], goal, new HashSet<FoodFavorite>());
            Check(choices.Length == 2 && choices[0].Name == "Rice 1003" && choices.All(c => c.Difference.Contains("Iron")),
                "Only alternatives reporting iron, ordered by coverage");
            Check(context.Compare(choices[0].Portion.Entry(end, "Lunch"), false, iron).First().Name == "Iron",
                "Missing nutrient appears in review even if not tracked");
            Check(store.ReadNutritionQuality(end, 1).Gaps(iron).Length == 1 && store.TrySwapFood(context, choices[0].Portion)
                && store.ReadNutritionQuality(end, 1).Gaps(iron).Length == 0 && store.TryUndoSwap(store.LastSwap!)
                && store.ReadNutritionQuality(end, 1).Gaps(iron).Length == 1, "Review, replace and undo one gap");
            Console.WriteLine("Android nutrient coverage passed for empty and mixed labels, date ranges, missing fields, ranked swaps and undo.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }
}
