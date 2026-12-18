using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileRecipeSwapChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Recipe swaps: " + message);
    }

    private static string Id() => Guid.NewGuid().ToString("N");

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("cc-recipe-swaps-");
        try
        {
            var diary = new DiaryStore(Path.Combine(directory.FullName, "recipes.db"));
            DateOnly today = new(2026, 12, 17);
            var rice = new RecipeIngredient("Rice", 400, null, 168878, new Nutrition(520, 10.76, 112, 1.2)
            {
                Details = new() { Fiber = 1.6, Sodium = 200, SaturatedFat = 1 }
            });
            var recipe = new Recipe(Id(), "Rice bowl", 4, 780, [rice, rice with { }])
            {
                Info = new(true, "Lunch", "Test notes", "Stir and serve."),
                Reference = new RecipeReference("https://example.org/bowl", "Mix.")
            };
            diary.SaveRecipe(recipe, false);
            diary.Save(recipe.ForDiary(today, "Lunch", recipe.BatchNutrition, 1, PortionUnit.Servings));
            var logged = diary.ReadDay(today).Single();
            var draft = logged with { Id = 0, Meal = "Dinner" };
            diary.Save(draft, EntryDestination.Draft);
            draft = diary.ReadMealPlan(today).Draft.Single();
            var batch = new RecipeSwapBatch(recipe.Ingredients.ToArray(), 1, 4, recipe.Id);
            var target = batch.Target(today);
            var facts = new Nutrition(116, 9.02, 20, .4)
            {
                Details = new() { Fiber = 7.9, Sodium = 3, SaturatedFat = .05 }
            };
            var lentils = new FoodChoice(new CatalogFood(172421, "Lentils", facts));
            var other = new FoodChoice(new CatalogFood(456, "Other", facts with { Protein = 15 }));
            var favorites = new HashSet<FoodFavorite> { other.Key };
            var protein = SwapGoal.All.Single(g => g.Title == "Higher protein");
            var supply = new PantryItem(Id(), "lentils", .4, "kg", PantryLocation.Cupboard, null, today);
            Check(diary.TrySavePantryItem(null, supply), "Set up pantry");
            var context = diary.ReadSwap(target)!;
            foreach (var goal in SwapGoal.All)
            {
                var ranked = context.Rank([other, lentils], goal, favorites);
                Check(ranked.Length == 2 && ranked[0].OnHand && ranked[0].Choice == lentils
                    && ranked[0].Portion.Amount == 400, "Prefer a matching in-stock amount for " + goal.Title);
            }
            var portion = context.Rank([lentils], protein, favorites).Single().Portion;
            var next = portion.Entry(today, target.Original.Meal);
            var per = context.Compare(next, false);
            var whole = context.Compare(next, true);
            var p = per.Single(r => r.Name == "Protein");
            Check(per[0] is { Old.Subtotal: 260, New.Subtotal: 246 }
                && whole[0] is { Old.Subtotal: 1040, New.Subtotal: 984 }
                && Math.Abs(p.New.KnownTotal - p.Old.KnownTotal - 6.33) < 1e-8,
                "Per serving and whole batch ignore today's existing log and plan");
            var gap = context.Compare(next with { Nutrition = facts with { Protein = null } }, false)
                .Single(r => r.Name == "Protein");
            Check(gap.New.Subtotal == null && gap.After == "—", "Unknown contributions stay unknown");
            Check(!diary.TrySwapFood(context, portion) && diary.LastSwap == null, "Editor cannot write to a meal");
            var changed = diary.ReviewRecipeReplacement(context, portion)!;
            var edits = recipe.Ingredients.ToArray();
            Check(batch.CanReplace(edits, 4) && !batch.CanReplace(edits, 2), "Reject a changed yield");
            edits[1] = changed;
            Check(!batch.CanReplace(edits, 4) && edits[0] == rice && changed.Name == "Lentils"
                && diary.ReadRecipes().Single().Ingredients[1] == rice, "Only second occurrence changes and only in memory");
            Console.WriteLine("Android recipe swaps passed for six goals, repeated rows, serving and batch totals, missing data and draft isolation.");

            var stock = new RecipeSwapStock([supply, supply with { Id = Id(), Amount = 5, BestBefore = today.AddDays(-1) },
                supply with { Id = Id(), Amount = 3, Unit = "L" }], today);
            Check(stock.For(next, []) is { Ready: true, Available: 400 }
                && stock.For(next, [next]) is { Ready: false, Required: 800, Available: 400 },
                "No double-counting, past-date quantities or incompatible units");
            const string code = "00000000000017";
            var product = new SavedProduct(code, "Alternate name", "1 cup", facts with
            {
                Details = new() { ProductSource = new(ProductSource.MyLabels, code), ServingMeasurements = new(40, null) }
            });
            var packaged = new ScanPortion(product, 400, PortionUnit.Grams);
            var labels = new RecipeSwapStock([supply with { Barcode = code }], today);
            Check(labels.For(packaged.Entry(today, "Lunch"), [])?.Ready == true,
                "A matching barcode can identify a renamed pantry batch");
            Check(diary.ReadPantry().Single() == supply, "Comparisons leave stock untouched");
            Console.WriteLine("Android recipe pantry ranking passed for available stock, units, expiry, barcode and repeated amounts.");

            diary.SaveHealthAdvisorSettings(new(new(true, 60), default, Labels: new(FoodAllergens.Peanut, false)));
            Check(diary.ReviewRecipeReplacement(context, portion) == null, "Reject a stale health review");
            var active = diary.ReadSwap(target)!;
            var peanut = new FoodChoice(new CustomFood(Id(), "Nut mix", "1 pouch", facts with
            {
                Details = new() { Ingredients = "Oats, peanuts and salt" }
            }));
            Check(active.Rank([peanut], SwapGoal.All[^1], favorites).Length == 0,
                "Reject labeled allergens");
            var checks = active.Checks(next);
            Check(checks.Alerts.Any(s => s.Contains("ingredient lists")) && !checks.Alerts.Any(s => s.Contains("above")),
                "Warn on missing labels and compare sodium for one serving, not all four");
            diary.SetProblemFood(new(ProblemFood.KeyFor(lentils.Key), lentils.Name), true);
            var guarded = diary.ReadSwap(target)!;
            Check(guarded.Rank([lentils], protein, favorites).Length == 0
                && diary.ReviewRecipeReplacement(active, portion) == null, "Recheck Problem Foods after ranking");
            var first = batch with { Ingredients = [changed, rice] };
            Check(diary.ReadSwap(first.Target(today))!.Checks(next).Alerts.Any(s => s.Contains("marked")),
                "Check the other ingredients as well");
            diary.SetProblemFood(new(ProblemFood.KeyFor(lentils.Key), lentils.Name), false);
            Console.WriteLine("Android recipe Health Advisor passed for serving scope, allergens, incomplete labels, marked foods and stale settings.");

            var edited = recipe with { Ingredients = edits };
            var copy = edited.AsVariation("Lentil bowl");
            diary.SaveRecipe(copy, false, source: recipe);
            Check(diary.ReadRecipes().Single(r => r.Id == recipe.Id).Ingredients.SequenceEqual(recipe.Ingredients)
                && copy.Id != recipe.Id && copy.BatchNutrition.Calories == 984, "Save a separate variation");
            var label = diary.ReviewRecipeReplacement(diary.ReadSwap(target)!, packaged)!;
            var updated = recipe with { Ingredients = new[] { rice, label } };
            diary.SaveRecipe(updated, true, source: recipe);
            try
            {
                diary.SaveRecipe(edited, true, source: recipe);
                throw new InvalidOperationException("Stale recipe overwrote the saved changes");
            }
            catch (InvalidDataException) { }
            using var archive = new MemoryStream();
            diary.ExportBackup(archive, directory.FullName, DateTimeOffset.UtcNow);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, directory.FullName);
            var restored = new DiaryStore(Path.Combine(directory.FullName, "restored.db"));
            restored.RestoreAndroidBackup(prepared, directory.FullName, null);
            var recipes = restored.ReadRecipes();
            Check(recipes.Count == 2 && recipes.All(r => r.Info == recipe.Info && r.Reference == recipe.Reference
                && r.CookedGrams == recipe.CookedGrams && r.Servings == 4)
                && recipes.Single(r => r.Id == copy.Id).Ingredients.SequenceEqual(edits)
                && recipes.Single(r => r.Id == recipe.Id).Ingredients.SequenceEqual(updated.Ingredients),
                "Backup keeps both versions, measurements, provenance, notes and directions");
            Check(restored.ReadDay(today).Single() == logged && restored.ReadMealPlan(today).Draft.Single() == draft
                && restored.ReadPantry().Single() == supply, "History, plans and stock remain unchanged");
            Console.WriteLine("Android recipe variations passed for save, edit, stale changes, history, label quantities and Android backup restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }
}
