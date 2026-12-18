using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileMealSwapChecks
{
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("Meal swaps: " + why);
    }

    private static string Id() => Guid.NewGuid().ToString("N");

    internal static void Seed(DiaryStore diary, DateOnly day)
    {
        var rice = new DiaryEntry(0, day, "Lunch", "Rice", 200, 168878, new Nutrition(260, 5.4, 56, .6)
        {
            Details = new() { Sodium = 200, SaturatedFat = .2, Fiber = .8 }
        });
        var egg = rice with { Name = "Boiled egg", Grams = 50, FoodId = 173424, Nutrition = new(78, 6.3, .6, 5.3)
            { Details = new() { Sodium = 62, SaturatedFat = 1.6, Fiber = 0 } } };
        diary.AppendMealDrafts([rice, egg, egg with { Day = day.AddDays(1) }, rice with { Day = day.AddDays(1) },
            rice with { Day = day.AddDays(8) }, egg with { Day = day.AddDays(8) }]);
        diary.Save(new(0, day, "Lunch", "Orange", 100, null, new(47, .9, 12, .1)));
        var lentils = new RecipeIngredient("Lentils", 800, null, 172421, new Nutrition(928, 72, 160, 3.2)
        {
            Details = new() { Sodium = 16, SaturatedFat = .4, Fiber = 64, Ingredients = "Lentils" }
        });
        var broccoli = new RecipeIngredient("Broccoli", 400, null, null, new Nutrition(140, 9.6, 28, 1.6)
        {
            Details = new() { Sodium = 160, SaturatedFat = .4, Fiber = 12, Ingredients = "Broccoli" }
        });
        var recipe = new Recipe(Id(), "Lentil bowl", 4, 1200, [lentils, broccoli]);
        diary.SaveRecipe(recipe, false);
        var peanuts = new RecipeIngredient("Peanuts", 60, null, null, new Nutrition(340, 15, 10, 29)
        {
            Details = new() { Ingredients = "Peanuts, salt" }
        });
        diary.SaveRecipe((recipe with { Ingredients = [lentils, peanuts], CookedGrams = 860 })
            .AsVariation("Peanut lentil salad"), false);
        DateOnly earlier = day.AddDays(-12);
        diary.Save(egg with { Day = earlier });
        diary.Save(new(0, earlier, "Lunch", "Avocado", 100, null, new(160, 2, 9, 15)));
        diary.SaveMeal(earlier, "Lunch", "Avocado & egg");
        Check(diary.TrySavePantryItem(null, new(Id(), "Lentils", .4, "kg", PantryLocation.Cupboard, null, day.AddDays(10)))
            && diary.TrySavePantryItem(null, new(Id(), "Broccoli", 500, "g", PantryLocation.Cupboard, null, day.AddDays(5))),
            "Stock two servings and a perishable batch");
        var week = MealPlanWeek.Containing(day);
        diary.ReadShoppingList(week);
        Check(diary.TrySaveShoppingItem(week, -1, null, ShoppingItem.Manual("Tea", new(1, "box"))),
            "Seed a manual grocery");
    }

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("cc-meal-swaps-");
        try
        {
            var diary = new DiaryStore(Path.Combine(directory.FullName, "meals.db"));
            var week = MealPlanWeek.Containing(new(2026, 12, 17));
            DateOnly today = week.First, tomorrow = today.AddDays(1), other = today.AddDays(2), later = today.AddDays(8);
            Seed(diary, today);
            var lunch = PlannedMeal.Groups(diary.ReadMealPlan(today).Draft).Single();
            var first = lunch.Foods[0] with { Id = 0 };
            var last = lunch.Foods[1] with { Id = 0 };
            diary.AppendMealDrafts([first with { Day = other }, first with { Day = other }, last with { Day = other }]);
            var log = diary.ReadDay(today).Single();
            var stock = diary.ReadPantry();
            var groceries = diary.ReadShoppingList(week).Items;
            MealSwapMenu Menu() => diary.ReadMealSwapMenu(lunch, today)!;
            var menu = Menu();
            var protein = SwapGoal.All.Single(g => g.Title == "Higher protein");
            var compare = SwapGoal.All[^1];
            Check(menu.Repeats.Select(r => r.Day).SequenceEqual([tomorrow, later]) &&
                PlannedMeal.Groups([first, last with { LeftoverId = "held" }]).Length == 0 &&
                !lunch.SamePortions([first, last with { Grams = 40 }]) && !lunch.SamePortions([first, first]),
                "Matches require all portions including multiplicity, independent of order and without reserved leftovers");
            foreach (var goal in SwapGoal.All)
                Check(menu.Rank(goal, 1).First().Name == "Lentil bowl", "Stock and goal ranking for " + goal.Title);
            Check(menu.Rank(protein, .5).Length == 0 && menu.Rank(protein, double.NaN).Length == 0 &&
                menu.Rank(compare, 2).Single(c => c.Key.StartsWith("m:")).Foods.Length == 2,
                "Scale recipes while preserving the original saved meal");
            var replacement = menu.Rank(protein, 1).First();
            Check(replacement.Ready && replacement.Ingredients.Length == 2 &&
                diary.PreviewMealSwap(menu, replacement, protein, 1, [other]) == null, "Only include offered matches");
            var preview = diary.PreviewMealSwap(menu, replacement, protein, 1, [tomorrow, later])!;
            Check(preview.Changes.Length == 3 && preview.Weeks.Length == 2 &&
                preview.Compare(MealSwapScope.Meal, today)[0] is { Old.Subtotal: 338, New.Subtotal: 267, Change: "−71" } &&
                preview.Compare(MealSwapScope.Day, today)[0] is { Old.Subtotal: 385, New.Subtotal: 314 } &&
                preview.Compare(MealSwapScope.Week, tomorrow)[0] is { Old.Subtotal: 1321, New.Subtotal: 1179 } &&
                preview.Compare(MealSwapScope.Week, later)[0] is { Old.Subtotal: 338, New.Subtotal: 267 },
                "Project logged + planned amounts once per scope, including unchanged meals");
            Check(preview.Compare(MealSwapScope.Day, today).Single(s => s.Name == "Sodium") is
                { Incomplete: true, Change: "—" }, "Partial nutrition is never presented as a precise difference");
            Check(preview.Weeks[0].Supplies.Single(s => s.Name == "Lentils") is { Ready: true, Required: 400 } &&
                preview.Weeks[1].Supplies.Single(s => s.Name == "Lentils").Missing == 200 &&
                preview.Weeks[1].Supplies.Single(s => s.Name == "Broccoli").Missing == 100 &&
                preview.Weeks[0].ShoppingChanges(menu.Recipes).Contains("Lentils"),
                "Split actual stock across dates and weeks and ignore stock past its date");
            Console.WriteLine("Android meal swaps passed for repeated portions, seven comparisons, projected totals, missing data and shared stock.");

            Check(diary.TrySwapMeal(preview, today, true), "Apply every selected meal and refresh lists");
            var undo = diary.LastMealSwap!;
            Check(undo.Meals.Length == 3 && undo.Lists.Length == 2 && diary.ReadDay(today).Single() == log &&
                diary.ReadPantry().SequenceEqual(stock) && diary.ReadMealPlan(other).Draft.Count == 3 &&
                diary.ReadShoppingList(week).Items.Any(i => i.Name == "Tea" && i.IsManual) &&
                !diary.ReadShoppingList(week).PlanChanged, "Only selected drafts and opted-in lists change");
            using var archive = new MemoryStream();
            diary.ExportBackup(archive, directory.FullName, DateTimeOffset.UtcNow);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, directory.FullName);
            var restored = new DiaryStore(Path.Combine(directory.FullName, "restored.db"));
            restored.RestoreAndroidBackup(prepared, directory.FullName, null);
            Check(restored.ReadMealPlan(later).Draft.SequenceEqual(diary.ReadMealPlan(later).Draft) &&
                restored.ReadShoppingList(week).Items.SequenceEqual(diary.ReadShoppingList(week).Items) &&
                restored.ReadDay(today).Single() == log && restored.LastMealSwap == null,
                "Restored drafts and groceries survive independently of session Undo");
            Check(diary.TryUndoMealSwap(undo) && !diary.TryUndoMealSwap(undo) &&
                diary.ReadMealPlan(today).Draft.SequenceEqual(lunch.Foods) &&
                diary.ReadMealPlan(tomorrow).Draft.SequenceEqual(menu.Repeats[0].Foods) &&
                diary.ReadShoppingList(week).Items.SequenceEqual(groceries), "Undo restores original IDs and order once");
            var saved = menu.Rank(compare, 2).Single(c => c.Name == "Avocado & egg");
            var single = diary.PreviewMealSwap(menu, saved, compare, 2, [])!;
            Check(diary.TrySwapMeal(single, today, false) &&
                diary.ReadMealPlan(today).Draft.Select(f => f.Name).SequenceEqual(["Boiled egg", "Avocado"]) &&
                diary.ReadMealPlan(tomorrow).Draft.SequenceEqual(menu.Repeats[0].Foods) &&
                diary.ReadShoppingList(week).PlanChanged && diary.ReadShoppingList(week).Items.SequenceEqual(groceries) &&
                diary.TryUndoMealSwap(diary.LastMealSwap!), "Single date with saved portions and no grocery refresh");
            Console.WriteLine("Android meal swaps passed for recipe and saved meal writes, list opt-in, exact Undo and Android backup restore.");

            diary.SaveHealthAdvisorSettings(new(new(true, 25), default, Labels: new(FoodAllergens.Peanut, false)));
            Check(!diary.TrySwapMeal(preview, today, true), "Reject changed Health Advisor settings");
            var active = Menu();
            var options = active.Rank(compare, 1);
            Check(options.All(c => c.Name != "Peanut lentil salad") &&
                options.Single(c => c.Name == "Lentil bowl").HasNotice &&
                options.Single(c => c.Name == "Avocado & egg").HasNotice,
                "Respect detected allergens and flag nutrition and label gaps");
            var pending = diary.PreviewMealSwap(active, options.Single(c => c.Name == "Lentil bowl"), compare, 1, [later])!;
            var problem = new ProblemFood("Usda:172421", "Lentils");
            diary.SetProblemFood(problem, true);
            Check(!diary.TrySwapMeal(pending, today, false) && Menu().Rank(compare, 1).All(c => c.Name != "Lentil bowl"),
                "Reject blocked ingredients added after preview");
            diary.SetProblemFood(problem, false);
            Check(diary.TrySaveShoppingItem(week, -1, null, ShoppingItem.Manual("Milk", new(2, "L"))) &&
                !diary.TrySwapMeal(pending, today, true) && diary.ReadMealPlan(today).Draft.SequenceEqual(lunch.Foods),
                "Do not overwrite an updated shopping list");
            var updated = diary.PreviewMealSwap(active, pending.Choice, compare, 1, [later])!;
            Check(diary.TrySwapMeal(updated, today, true), "Apply new review");
            var after = diary.ReadShoppingList(week).Items;
            diary.Save(first with { Day = later }, EntryDestination.Draft);
            Check(!diary.TryUndoMealSwap(diary.LastMealSwap!) &&
                diary.ReadMealPlan(today).Draft.Single().Name == "Lentil bowl" && diary.ReadMealPlan(later).Draft.Count == 2 &&
                diary.ReadShoppingList(week).Items.SequenceEqual(after), "A later edit rolls back all of Undo");
            Console.WriteLine("Android meal swaps passed for ingredient checks, stale reviews, changed lists and all-or-nothing rollback.");

            var planned = PlannedMeal.Groups(restored.ReadMealPlan(today).Draft).Single();
            var recipeMenu = restored.ReadMealSwapMenu(planned, today)!;
            var bowl = recipeMenu.Recipes.Values.Single(r => r.Name == "Lentil bowl");
            Check(recipeMenu.Rank(compare, 1).All(c => c.Name != bowl.Name),
                "Exclude unchanged recipes at the same portion");
            var half = recipeMenu.Rank(compare, .5).Single(c => c.Name == bowl.Name);
            var portionReview = restored.PreviewMealSwap(recipeMenu, half, compare, .5, [])!;
            Check(half.Ingredients[0].Grams == 100 &&
                portionReview.Compare(MealSwapScope.Meal, today)[0] is { Old.Subtotal: 267, New.Subtotal: 133.5 },
                "Scale recipe ingredients and totals together");
            restored.SaveRecipe(bowl with { Servings = 2 }, true, source: bowl);
            Check(!restored.TrySwapMeal(portionReview, today, true) &&
                restored.ReadMealPlan(today).Draft.SequenceEqual(planned.Foods),
                "Reject a recipe edited after preview without changing its planned snapshot");
            Console.WriteLine("Android meal swaps passed for recipe portions, unchanged alternatives and stale recipe yields.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }
}
