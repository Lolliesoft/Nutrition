using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileRecipeBookChecks
{
    private static string Id() => Guid.NewGuid().ToString("N");
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-RecipeBook-");
        try
        {
            var recipe = new Recipe(Id(), "Morning bowl", 2, null, [
                new RecipeIngredient("Rolled oats", 120, null, 123,
                    new Nutrition(240, 8, 40, 6) { Details = new NutritionDetails { Sodium = 50 } })])
            {
                Reference = new("https://example.org/bowl", "Original"),
                Info = new(false, "Quick meals", "Try cold", "Stir.\r\n\n Chill.")
            };
            CheckLibrary(recipe);
            CheckPhotos(recipe, folder.FullName);
            CheckSuggestions(recipe);
            CheckGroceries();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }

    private static void CheckLibrary(Recipe recipe)
    {
        var copy = recipe.ScaleToServings(4)!;
        Check(copy.Info == recipe.Info && copy.Ingredients.Single().Amount == 240, "Scaled copy");
        Check(RecipeInfo.Matches(recipe, " bowl  OATs", "quick meals", false, true) &&
            !RecipeInfo.Matches(recipe, "oats", null, true, false) &&
            !RecipeInfo.Matches(recipe, "banana", null, false, false) &&
            !RecipeInfo.Matches(recipe with { Reference = null }, "", null, false, true) &&
            RecipeInfo.Choices([recipe, copy]).Count(c => c == recipe.Info.Category) == 1, "Search and category filters");
        var steps = new CookingSession(recipe);
        steps.Checked[0] = true;
        steps.Move(-1);
        Check(steps.Index == 0 && steps.HasNext, "Start of recipe");
        steps.Move(1);
        Check(!steps.HasNext && steps.Steps[steps.Index] == "Chill." && steps.Checked[0] &&
            new CookingSession(recipe).Checked.All(v => !v), "Per-session checklist");
        Check((recipe with { Info = RecipeInfo.Empty }).Directions == "Original" &&
            (recipe with { Info = new(Directions: "") }).Directions == "", "Source fallback and explicit clearing");
        Console.WriteLine("Android recipe library passed for search, categories, scaling, steps and ingredient checklist.");
    }

    private static void CheckPhotos(Recipe recipe, string folder)
    {
        // 2 x 2 black JPEG, with no external file dependency.
        byte[] bytes = Convert.FromBase64String("/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wAARCAACAAIDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD8qqKKKAP/2Q==");
        var photo = new RecipePhoto(bytes, bytes);
        Check(photo.IsValid && !RecipePhoto.ValidImage(bytes, bytes.Length, 1) &&
            !RecipePhoto.ValidImage(bytes[..^2], bytes.Length, 2) &&
            !RecipePhoto.ValidImage(bytes, bytes.Length - 1, 2), "Bound photo size and dimensions");
        var path = Path.Combine(folder, "recipes.sqlite");
        var diary = new DiaryStore(path);
        diary.SaveRecipe(recipe, false, photo: photo);
        diary.SaveRecipe(recipe with { Name = "New bowl" }, true);
        diary.SetRecipeFavorite(recipe.Id, true);
        var draft = new RecipeImportDraft(Id(), "Another", "2", recipe.Reference,
            [new("120 g oats", recipe.Ingredients[0], false, 123)], Edited: [.. recipe.Ingredients], Info: recipe.Info, Photo: photo);
        diary.SaveRecipeDraft(draft);
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var preview = DiaryStore.PrepareAndroidBackup(archive, folder);
        Check(preview.Summary is { RecipeDrafts: 1, RecipePhotos: 1, RecipeFavorites: 1 }, "Recipe backup counts");
        var restored = new DiaryStore(Path.Combine(folder, "restored.sqlite"));
        restored.RestoreAndroidBackup(preview, folder, null);
        var read = restored.ReadRecipes().Single();
        var resumed = restored.ReadRecipeDrafts().Single();
        Check(read.Name == "New bowl" && read.Info == (recipe.Info with { Favorite = true }) &&
            read.Reference == recipe.Reference && resumed.Info == draft.Info && resumed.Photo!.Jpeg.SequenceEqual(bytes) &&
            restored.ReadRecipePhoto(read.Id)!.Jpeg.SequenceEqual(bytes) &&
            restored.ReadRecipeThumbnails()[read.Id].SequenceEqual(bytes), "Image, thumbnail and metadata round trip");
        var variation = read.AsVariation("New bowl with fruit");
        restored.SaveRecipe(variation, false, source: read);
        Check(restored.ReadRecipePhoto(variation.Id)!.Jpeg.SequenceEqual(bytes) &&
            restored.ReadRecipeThumbnails()[variation.Id].SequenceEqual(bytes), "Copy unopened recipe photo and thumbnail");
        restored.DeleteRecipe(variation);
        Check(restored.ReadRecipePhoto(read.Id)!.Jpeg.SequenceEqual(bytes), "Variation and original own separate photos");
        restored.SaveRecipe(read, true, removePhoto: true);
        Check(restored.ReadRecipePhoto(read.Id) == null && restored.ReadRecipeThumbnails().Count == 0, "Remove both images");
        restored.SaveRecipe(read, true, photo: photo);
        restored.DeleteRecipe(read);
        Check(restored.ReadRecipePhoto(read.Id) == null && restored.ReadRecipeThumbnails().Count == 0, "Delete image with recipe");

        // Simulate the settings available in v0.7.92 before a favorite was ever saved.
        using var db = new SqliteConnection($"Data Source={path}");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM settings WHERE key GLOB 'recipe_info_*' OR key GLOB 'recipe_photo_*' OR key GLOB 'recipe_thumb_*';";
        cmd.ExecuteNonQuery();
        Check(diary.ReadRecipes().Single().Directions == "Original", "Existing recipe without new fields");
        diary.SetRecipeFavorite(recipe.Id, true);
        Check(diary.ReadRecipes().Single().Info.Favorite, "Star a legacy recipe");
        diary.SaveRecipe(recipe, true, photo: photo);
        cmd.CommandText = "DELETE FROM settings WHERE key GLOB 'recipe_thumb_*';";
        cmd.ExecuteNonQuery();
        using var corrupt = new MemoryStream();
        diary.ExportBackup(corrupt, folder, DateTimeOffset.UtcNow);
        corrupt.Position = 0;
        try
        {
            using var invalid = DiaryStore.PrepareAndroidBackup(corrupt, folder);
            throw new InvalidOperationException("Accepted an incomplete recipe image");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("Android recipe photos passed for backups, drafts, legacy favorites, removals and incomplete photo rejection.");
    }

    private static void CheckSuggestions(Recipe recipe)
    {
        var day = new DateOnly(2026, 12, 16);
        var snack = recipe with { Id = Id(), Name = "Snack", Ingredients = [new("Apple", 100, null, 321, new(100, 1, 25, 0))] };
        var pantry = new PantryRecipeIndex([new(Id(), "Rolled oats", 60, "g", PantryLocation.Cupboard)], day);
        var plan = new MealPlan([new(1, day, "Dinner", "Rice", null, null, new(150, 5, 20, 2))],
            [new(2, day, "Lunch", "Egg", null, null, new(100, 8, 1, 6))], new(400, 40, 60, 25));
        RecipeSuggestion[] Rank(HealthAdvisorSettings settings, params string[] marked) =>
            RecipeSuggestion.Rank([snack, recipe], day, "Lunch", plan, pantry, settings, marked.ToHashSet());
        var first = Rank(default)[0];
        Check(first.Recipe == recipe && first.Reason.Contains("On hand") && first.Explanation.Contains("370 kcal") &&
            first.Explanation.Contains("30 kcal left"), "One serving plus logged and planned foods");
        Check(Rank(default, ProblemFood.RecipeKey(recipe.Id))[1].Review &&
            Rank(default, "Usda:123")[1].Review && Rank(new(new(true, 20), default))[1].Review &&
            Rank(new(default, default, new(true, 20)))[1].Explanation.Contains("Lunch carbs"), "Compare labels, marked foods and limits");
        var partial = plan with { Logged = [plan.Logged[0] with { Nutrition = default }] };
        Check(!RecipeSuggestion.Rank([recipe], day, "Lunch", partial, pantry, default, new HashSet<string>())
            .Single().Reason.Contains("Fits calories"), "Unknown food data should not grant a calorie fit");
        Check(pantry.Match(recipe, 1).Ready && plan.ProjectedEntries().Count == 2, "No side effects");
        Console.WriteLine("Android recipe suggestions passed for pantry, targets, draft meals, partial nutrition and Health Advisor alerts.");
    }

    private static void CheckGroceries()
    {
        var oats = ShoppingItem.Manual("Oats", new(2, "bags"));
        ShoppingItem milk = new("Test", "Milk", 300, "ml", null, Adjustment: new(1, "L"));
        var apple = ShoppingItem.Manual("Apples", new(5, "each"));
        ShoppingItem[] list = [oats, milk, apple.Toggled, apple with { State = ShoppingState.Have }];
        Check(ShoppingList.Matches(milk, " daIRy ") && ShoppingList.Matches(oats, "oat") &&
            !ShoppingList.Matches(oats, "Dairy"), "Search by name and aisle");
        Check(ShoppingList.ToBuyText(list, false) == "Milk\nOats" && ShoppingList.ToBuyText(list, true) == "1 L Milk\n2 bags Oats" &&
            ShoppingList.ToBuyText(list, true, ShoppingCategory.Dairy) == "1 L Milk" &&
            ShoppingList.ToBuyText([new("Test", "Fresh\r\nmint", null, null, "Check quantity")]) == "Fresh mint",
            "Export selected outstanding items one per line without inventing quantities");
        Console.WriteLine("Android grocery handoff passed for quantities, aisle, item search, single lines and purchased or stocked exclusions.");
    }
}
