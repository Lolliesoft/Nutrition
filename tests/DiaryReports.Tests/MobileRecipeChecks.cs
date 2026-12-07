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

            oldArchive.Position = 0;
            using var oldBackup = DiaryStore.PrepareAndroidBackup(oldArchive, folder.FullName);
            var oldRestored = new DiaryStore(Path.Combine(folder.FullName, "old-restored.sqlite"));
            oldRestored.RestoreAndroidBackup(oldBackup, folder.FullName, saveRecovery: null);
            Require(oldBackup.SchemaVersion == 9 && oldBackup.Summary.Recipes == 0
                && oldRestored.ReadRecipes().Count == 0 && oldRestored.ReadDay(Day).Single().Name == priorFood.Name,
                "Version nine backups restore onto the recipe schema.");
            Console.WriteLine("Android recipes passed for yield, logged portions, missing nutrients, atomic edits, migration, and backup restore.");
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
            Details = default(NutritionDetails) with { Sodium = 2, AddedSugars = 0, Fiber = 10, Zinc = 3 }
        });
        var berries = new RecipeIngredient("Mixed berries", 2, "50 g cup", null, new Nutrition(120, 2, 30, 0)
        {
            Details = default(NutritionDetails) with
            {
                Sodium = 0, AddedSugars = 0, Fiber = 5,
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

        var weighed = saved.ForDiary(Day, "Lunch", batch, 150, RecipePortionUnit.Grams);
        var halfServing = saved.ForDiary(Day, "Snacks", batch, 0.5, RecipePortionUnit.Servings);
        Require(weighed.Grams == 150 && weighed.Nutrition.Calories == 187.5 && weighed.Nutrition.Details.Fiber == 5.625
            && halfServing.Quantity == 0.5 && halfServing.Nutrition.Calories == 62.5 && halfServing.Nutrition.Details.Zinc is null,
            "Gram and fractional-serving logs scale a batch and its nutrients.");
        diary.Save(weighed);
        diary.Save(halfServing);
        var priorLogs = diary.ReadDay(Day).Skip(1).ToArray();
        Require(priorLogs.All(entry => entry.SourceName == "Recipe" && entry.Nutrition.Details.RecipeId == saved.Id)
            && priorLogs[1].PortionDescription == Recipe.DescribeServings(.5), "Diary snapshots keep the recipe identity and unit.");

        var edited = recipe with { Name = "Oat bake", CookedGrams = null, Servings = 2, Ingredients = [oats.Resize(50), berries] };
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
        Require(priorLogs.SequenceEqual(diary.ReadDay(Day).Skip(1)), "Recipe edits preserve earlier diary entries.");
        return revised;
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
