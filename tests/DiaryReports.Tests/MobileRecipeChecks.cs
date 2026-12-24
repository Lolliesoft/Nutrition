using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileRecipeChecks
{
    internal const string RemoveRecipeTables = MobileJournalChecks.RemoveJournalTables + """
        DROP TABLE recipe_ingredients;
        DROP TABLE recipes;
        """;

    private static readonly DateOnly Day = new(2026, 12, 7);

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-recipes-");
        try
        {
            string path = Path.Combine(folder.FullName, "diary.sqlite");
            var previous = new DiaryStore(path);
            var priorFood = new DiaryEntry(0, Day, "Breakfast", "Prior diary entry", 30, null, new(110, 3, 20, 2));
            previous.Save(priorFood);
            RunSql(path, RemoveRecipeTables + "PRAGMA user_version = 9;");
            using var oldArchive = new MemoryStream();
            using (var oldDatabase = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(oldDatabase, oldArchive, DateTimeOffset.UtcNow);

            var diary = new DiaryStore(path);
            Require(diary.ReadRecipes().Count == 0 && diary.ReadDay(Day).Single().Name == priorFood.Name,
                "Schema nine upgrades with an empty recipe library and the prior diary.");
            var record = CheckRecipes(diary, path);

            using var archive = new MemoryStream();
            diary.ExportBackup(archive, folder.FullName, DateTimeOffset.UtcNow);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            Require(prepared.Summary.Recipes == 1, "The backup preview includes the number of recipes.");
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(prepared, folder.FullName, saveRecovery: null);
            var restoredRecipe = restored.ReadRecipes().Single();
            Require(restoredRecipe.Id == record.Id && restoredRecipe.Ingredients.SequenceEqual(record.Ingredients)
                && restoredRecipe.BatchNutrition == record.BatchNutrition && restoredRecipe.GramsPerServing == record.GramsPerServing,
                "Recipe yield, ingredients, label provenance, and nutrient values restore together.");
            restored.DeleteRecipe(restoredRecipe);
            Require(restored.ReadRecipes().Count == 0 && restored.ReadDay(Day).Count == 3,
                "Deleting a recipe removes its library row and retains logged snapshots.");
            CheckRecipePortionEdits(restored);

            oldArchive.Position = 0;
            using var oldBackup = DiaryStore.PrepareAndroidBackup(oldArchive, folder.FullName);
            var oldRestored = new DiaryStore(Path.Combine(folder.FullName, "old-restored.sqlite"));
            oldRestored.RestoreAndroidBackup(oldBackup, folder.FullName, saveRecovery: null);
            Require(oldBackup.SchemaVersion == 9 && oldBackup.Summary.Recipes == 0
                && oldRestored.ReadRecipes().Count == 0 && oldRestored.ReadDay(Day).Single().Name == priorFood.Name,
                "Version nine backups restore onto the recipe schema.");
            Console.WriteLine("Android recipes passed for yield, logged portions, missing nutrients, atomic edits, migration, and backup restore.");
            CheckMeasuredIngredients(folder.FullName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static Recipe CheckRecipes(DiaryStore diary, string path)
    {
        var oats = new RecipeIngredient("Oats", 100, null, 173904, new Nutrition(380, 12, 60, 7)
        {
            Details = default(NutritionDetails) with
            {
                Sodium = 2, AddedSugars = 0, Fiber = 10, Zinc = 3,
                VitaminC = 0, VitaminB12 = 0, TotalFolate = 10, Copper = 0.25, Manganese = 1
            }
        });
        var berries = new RecipeIngredient("Mixed berries", 2, "50 g cup", null, new Nutrition(120, 2, 30, 0)
        {
            Details = default(NutritionDetails) with
            {
                Sodium = 0, AddedSugars = 0, Fiber = 5,
                VitaminC = 20, VitaminB12 = 0, TotalFolate = 6, Manganese = 0.5,
                ProductSource = new ProductProvenance(ProductSource.MyLabels, "036000291452")
            }
        });
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Berry oat bake", 4, 400, [oats, berries]);
        diary.SaveRecipe(recipe, editing: false);
        var saved = diary.ReadRecipes().Single();
        Require(saved.Id == recipe.Id && saved.Ingredients.SequenceEqual([oats, berries]) && saved.GramsPerServing == 100,
            "Recipe ingredients and their measured portions round-trip with the yield.");
        var batch = saved.BatchNutrition;
        Require(batch.Calories == 500 && batch.Carbs == 90 && batch.Details.Fiber == 15
            && batch.Details.Zinc is null && batch.Details.AddedSugars == 0,
            "All reported values sum, missing amounts remain unknown, and reported zero is preserved.");
        Require(batch.Details is { VitaminC: 20, VitaminB12: 0, TotalFolate: 16, Copper: null, Manganese: 1.5 },
            "The new micronutrients participate in recipe totals with the same coverage rules.");

        var weighed = saved.ForDiary(Day, "Lunch", batch, 150, PortionUnit.Grams);
        var halfServing = saved.ForDiary(Day, "Snacks", batch, 0.5, PortionUnit.Servings);
        var legacy = weighed with
        {
            Serving = null,
            Nutrition = weighed.Nutrition with { Details = weighed.Nutrition.Details with { ServingMeasurements = null } }
        };
        Require(saved.MatchesPortion(legacy, batch) && saved.MatchesPortion(weighed, batch)
            && legacy.WithPortion(2, PortionUnit.Servings) == null
            && legacy.WithPortion(100, PortionUnit.Grams)?.Nutrition.Calories == 125,
            "Pre-380 drafts still match their recipe and allow gram edits without inventing a serving conversion.");
        Require(!(saved with { CookedGrams = 500 }).MatchesPortion(halfServing, batch),
            "A new cooked yield cannot silently replace the measured yield of a draft.");
        Require(weighed.Grams == 150 && weighed.Nutrition.Calories == 187.5 &&
            weighed.Nutrition.Details is { Fiber: 5.625, VitaminC: 7.5, VitaminB12: 0, TotalFolate: 6, Copper: null, Manganese: 0.5625 }
            && halfServing.Quantity == 0.5 && halfServing.Nutrition.Calories == 62.5 && halfServing.Nutrition.Details.Zinc is null,
            "Gram and fractional-serving logs scale a batch and its nutrients.");
        diary.Save(weighed);
        diary.Save(halfServing);
        var priorLogs = diary.ReadDay(Day).Skip(1).ToArray();
        Require(priorLogs.All(entry => entry.SourceName == "Recipe" && entry.Nutrition.Details.RecipeId == saved.Id)
            && priorLogs[1].PortionDescription == Recipe.DescribeServings(.5), "Diary snapshots keep the recipe identity and unit.");

        var edited = recipe with { Name = "Oat bake", CookedGrams = null, Servings = 2, Ingredients = [oats.ForPortion(50, PortionUnit.Grams)!, berries] };
        RunSql(path, """
            CREATE TRIGGER fail_recipe_item BEFORE INSERT ON recipe_ingredients
            WHEN NEW.position = 1 BEGIN SELECT RAISE(ABORT, 'Recipe test failure'); END;
            """);
        try
        {
            diary.SaveRecipe(edited, editing: true);
            throw new InvalidOperationException("A failed recipe edit was committed.");
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 19) { }
        Require(diary.ReadRecipes().Single().Ingredients.SequenceEqual([oats, berries])
            && diary.ReadRecipes().Single().Name == recipe.Name, "Failed edits roll back recipe details and all ingredients.");
        RunSql(path, "DROP TRIGGER fail_recipe_item;");

        diary.SaveRecipe(edited, editing: true);
        var revised = diary.ReadRecipes().Single();
        Require(revised.CookedGrams is null && revised.BatchNutrition.Calories == 310 && revised.EnergyPerServing.StartsWith("155"),
            "A recipe can use serving-based yield alone and recomputes totals after an ingredient change.");
        Require(revised.ForDiary(Day, "Lunch", revised.BatchNutrition, 1, PortionUnit.Servings)
            .WithPortion(100, PortionUnit.Grams) == null, "Recipes without a cooked weight still use servings alone.");
        Require(priorLogs.SequenceEqual(diary.ReadDay(Day).Skip(1)), "Recipe edits preserve earlier diary entries.");
        return revised;
    }

    private static void CheckRecipePortionEdits(DiaryStore diary)
    {
        var logged = diary.ReadDay(Day);
        var grams = logged[1];
        var servings = logged[2];
        Require(ScanPortion.Ingredient(grams).Measurements.Weight == 100 &&
            ScanPortion.Ingredient(servings).Measurements.Weight == 100,
            "Both original portion units keep the cooked yield across a recipe edit, backup, restore and recipe deletion.");
        var two = grams.WithPortion(2, PortionUnit.Servings)!;
        var quarter = servings.WithPortion(25, PortionUnit.Grams)!;
        Require(two is { Quantity: 2, Grams: null, Nutrition.Calories: 250, Nutrition.Details.Fiber: 7.5 }
            && quarter is { Quantity: null, Grams: 25, Nutrition.Calories: 31.25, Nutrition.Details.VitaminC: 1.25,
                Nutrition.Details.Zinc: null, Nutrition.Details.VitaminB12: 0 }
            && two.WithPortion(150, PortionUnit.Grams) == grams,
            "Switching between grams and servings scales recorded nutrients without replacing known zeros or missing values.");
        int generation = diary.EntryGeneration;
        Require(!diary.TryChangeEntry(grams, two with { Day = Day.AddDays(1) }, EntryDestination.Diary, generation)
            && diary.TryChangeEntry(grams, two, EntryDestination.Diary, generation)
            && !diary.TryChangeEntry(grams, null, EntryDestination.Diary, generation)
            && diary.ReadDay(Day).SequenceEqual([logged[0], two, servings]),
            "A recipe edit affects only the selected row on its original date and invalidates old editors.");
    }

    private static void CheckMeasuredIngredients(string directory)
    {
        var diary = new DiaryStore(Path.Combine(directory, "measured-recipes.sqlite"));
        var oats = new RecipeIngredient("Quick oats", 1, "1/2 cup", null, new Nutrition(150, 5, 27, 3)
        {
            Details = default(NutritionDetails) with
            {
                ServingMeasurements = new(40, null), Fiber = 4, VitaminB12 = 0
            }
        });
        var beanLabel = new SavedProduct("00036000291452", "Canned beans", "1/2 cup", new Nutrition(120, 7, 20, 1)
        {
            Details = default(NutritionDetails) with
            {
                ServingMeasurements = new(null, 2.5), Fiber = 6, VitaminB12 = 0, Sodium = 55
            }
        });
        Require(diary.SaveProduct(beanLabel, editing: false), "The packaged ingredient has a saved barcode label.");
        var beans = diary.ReadBarcodeProducts("036000291452").Single().ForRecipe();
        Require(beans.Nutrition.Details.ProductSource == beanLabel.Provenance && beans.Serving == beanLabel.Serving,
            "Selecting a barcode as an ingredient carries its saved serving and provenance.");

        var byWeight = oats.ForPortion(60, PortionUnit.Grams)!;
        var wholePackage = beans.ForPortion(beans.Measurements.PackageCount!.Value, PortionUnit.Servings)!;
        Require(byWeight is { Unit: PortionUnit.Grams, Amount: 60, Serving: "1/2 cup", Portion: "60 g", Nutrition.Calories: 225 }
            && byWeight.ForPortion(1.5, PortionUnit.Servings)?.Nutrition == byWeight.Nutrition,
            "A 60 g ingredient and 1.5 servings carry the same nutrients with their original label basis.");
        Require(wholePackage is { Unit: PortionUnit.Servings, Amount: 2.5, Nutrition.Calories: 300 }
            && beans.ForPortion(80, PortionUnit.Grams) is null && oats.ForPortion(0, PortionUnit.Grams) is null
            && oats.ForPortion(double.PositiveInfinity, PortionUnit.Servings) is null,
            "A fractional package can be used without a weight, and conversions reject unsupported or invalid portions.");

        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Measured oats and beans", 2, null, [byWeight, wholePackage]);
        diary.SaveRecipe(recipe, editing: false);
        var batch = recipe.BatchNutrition;
        Require(batch is { Calories: 525, Details: { Fiber: 21, VitaminB12: 0, Sodium: null } }
            && recipe.ForPortion(batch, 1, PortionUnit.Servings).Calories == 262.5,
            "The measured ingredients update the batch and per-serving nutrition.");

        using var archive = new MemoryStream();
        diary.ExportBackup(archive, directory, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "measured-recipes-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, saveRecovery: null);
        var saved = restored.ReadRecipes().Single();
        Require(saved.Ingredients.SequenceEqual(recipe.Ingredients) && saved.BatchNutrition == batch,
            "Android backup and restore preserve the ingredient units, serving references, and nutrition snapshots.");

        var resized = saved.Ingredients[0].ForPortion(1, PortionUnit.Servings)!;
        Require(resized is { Nutrition.Calories: 150, Unit: PortionUnit.Servings } && resized.Measurements.Weight == 40,
            "A restored gram ingredient can still be edited in servings.");
        restored.SaveRecipe(saved with { Ingredients = [resized, saved.Ingredients[1]] }, editing: true);
        Require(restored.ReadRecipes().Single().Ingredients[0] == resized,
            "Changing a saved gram ingredient to servings replaces the stored unit and preserves its serving basis.");
        Console.WriteLine("Measured recipe ingredients passed for gram conversions, whole packages, preview totals, and Android backup restore.");
        CheckScaledRecipe(directory, oats.ForPortion(200, PortionUnit.Grams)!, wholePackage);
    }

    private static void CheckScaledRecipe(string directory, RecipeIngredient weighed, RecipeIngredient packaged)
    {
        var source = new Recipe(Guid.NewGuid().ToString("N"), "Meal prep batch", 4, 520, [weighed, packaged]);
        var scaled = source.ScaleToServings(6)!;
        Require(scaled is { Servings: 6, CookedGrams: 780, GramsPerServing: 130 }
            && scaled.Ingredients[0] is { Amount: 300, Unit: PortionUnit.Grams, Nutrition.Calories: 1125 }
            && scaled.Ingredients[1] is { Amount: 3.75, Unit: PortionUnit.Servings, Nutrition.Calories: 450 },
            "A four-to-six serving scale adjusts the batch weight and amounts in each ingredient's recorded unit.");
        Require(scaled.Ingredients[0].Measurements == weighed.Measurements && scaled.Ingredients[0].Serving == weighed.Serving
            && scaled.Ingredients[1].Nutrition.Details.ProductSource == packaged.Nutrition.Details.ProductSource
            && scaled.Ingredients[1].Measurements == packaged.Measurements,
            "Scaled ingredients retain their serving basis, package size, and barcode.");
        Require(scaled.BatchNutrition is { Calories: 1575, Details: { Fiber: 52.5, VitaminB12: 0, Sodium: null } }
            && scaled.ForPortion(scaled.BatchNutrition, 1, PortionUnit.Servings).Calories == 262.5,
            "The scaled batch keeps known zeros and missing values and has the same per-serving nutrition.");
        var partial = (source with { CookedGrams = null }).ScaleToServings(1.5)!;
        Require(partial.CookedGrams is null && partial.Ingredients[0].Amount == 75 && partial.Ingredients[1].Amount == 0.9375,
            "Fractional serving targets retain precise quantities and an unavailable cooked weight.");
        var extreme = weighed with { Nutrition = weighed.Nutrition with { Details = weighed.Nutrition.Details with { Fiber = double.MaxValue } } };
        Require(source.ScaleToServings(0) is null && source.ScaleToServings(double.NaN) is null
            && source.ScaleToServings(double.MaxValue) is null
            && (source with { Ingredients = [extreme] }).ScaleToServings(8) is null,
            "An invalid yield or overflowing nutrition is rejected before editing or saving a recipe.");

        var diary = new DiaryStore(Path.Combine(directory, "scaled-recipes.sqlite"));
        diary.SaveRecipe(source, editing: false);
        var copy = scaled with { Id = Guid.NewGuid().ToString("N"), Name = "Meal prep batch (scaled)" };
        diary.SaveRecipe(copy, editing: false);
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, directory, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "scaled-recipes-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, saveRecovery: null);
        var recipes = restored.ReadRecipes();
        var restoredSource = recipes.Single(item => item.Id == source.Id);
        var restoredCopy = recipes.Single(item => item.Id == copy.Id);
        Require(recipes.Count == 2 && restoredSource is { Servings: 4, CookedGrams: 520 }
            && restoredSource.Ingredients.SequenceEqual(source.Ingredients)
            && restoredCopy is { Servings: 6, CookedGrams: 780 }
            && restoredCopy.Ingredients.SequenceEqual(copy.Ingredients) && restoredCopy.BatchNutrition == copy.BatchNutrition,
            "Android backup and restore preserve the scaled copy and the separate original.");
        Console.WriteLine("Android recipe scaling passed for mixed portions, fractional yields, batch nutrition, and backup restore.");
    }

    private static void RunSql(string path, string statement)
    {
        using var db = new SqliteConnection($"Data Source={path};Pooling=False");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = statement;
        command.ExecuteNonQuery();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
