using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileSmartPlanChecks
{
    private static void Check(bool value, string scenario)
    {
        if (!value) throw new InvalidOperationException("Plan my day · " + scenario);
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("cc-smartplan-");
        try
        {
            var store = new DiaryStore(Path.Combine(dir.FullName, "test.db"));
            var day = new DateOnly(2026, 12, 16);
            string Id() => Guid.NewGuid().ToString("N");
            Recipe Dish(string category) => new(Id(), category + " bowl", 2, null,
                [new("Oats", 100, null, 321, new Nutrition(400, 10, 60, 10)
                    { Details = new NutritionDetails { Sodium = 100 } })]) { Info = new(true, category) };
            store.SaveRecipe(Dish("Lunch"), false);
            store.SaveRecipe(Dish("Dinner"), false);
            store.SaveTargetEdits(default, new(850, 50, 100, 70));
            store.Save(new(0, day, "Breakfast", "Apple", 100, null, new(100, 0, 25, 0)));
            store.AppendMealDrafts([new(0, day, "Morning snack", "Fruit", 100, null, new(100, 0, 25, 0))]);
            var pantry = new PantryItem(Id(), "Oats", 75, "g", PantryLocation.Cupboard);
            Check(store.TrySavePantryItem(null, pantry), "pantry setup");
            var plan = store.ReadSmartPlan(day, day);
            var ideas = plan.Suggest();
            Check(plan.OpenMeals.SequenceEqual(["Lunch", "Dinner"]) && ideas.Length == 2 &&
                ideas.All(c => c.Recipe.Info.Category == c.Meal) && ideas.Any(c => c.Servings != 1), "open meals, portion fit");
            Check(plan.Preview(ideas).Totals.Calories.Logged.KnownTotal <= 850, "calories include existing foods");
            Check((plan with { Marked = new HashSet<string> { "Usda:321" } }).Suggest().Length == 0 &&
                (plan with { Advisor = new(new(true, 1), default) }).Suggest().Length == 0, "ingredient flags and checks");
            var portions = ideas.Select(c => c with { Servings = 1 }).ToArray();
            var match = plan.Preview(portions).Supplies.Single(c => c.Name == "Oats");
            Check(match.Required == 100 && match.Missing == 25 && store.ReadMealPlan(day).Draft.Count == 1,
                "one shared supply, no preview writes");
            Check(!store.TrySaveSmartPlan(plan, [], day) &&
                store.TrySaveSmartPlan(plan, portions, day) && !store.TrySaveSmartPlan(plan, portions, day),
                "atomic append and stale check");
            var saved = store.ReadMealPlan(day);
            Check(saved.Logged.Count == 1 && saved.Draft.Count == 3 && saved.Project().Calories.Logged.KnownTotal == 600,
                "preserve existing snapshot");
            Check(store.ReadShoppingList(MealPlanWeek.Containing(day)).Items.Single(i => i.Name == "Oats").Amount == 100 &&
                store.ReadSmartPlan(day, day).Preview([]).Supplies.Single(c => c.Name == "Oats").Missing == 25,
                "scaled list without consuming pantry");
            var next = store.ReadSmartPlan(day.AddDays(1), day);
            var nextPicks = next.Suggest();
            store.TrySavePantryItem(pantry, pantry with { Amount = 0 });
            Check(!store.TrySaveSmartPlan(next, nextPicks, day) && store.ReadMealPlan(next.Day).Draft.Count == 0,
                "changed supply stops save");
            Console.WriteLine("Android Plan my day passed for portions, food alerts, shared stock, groceries and draft-only writes.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }
}
