using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileRecipeImportChecks
{
    internal static async Task RunAsync()
    {
        CheckShare();
        CheckAmounts();
        var folder = Directory.CreateTempSubdirectory("CalorieContext-imports-");
        try
        {
            await CheckDraftsAsync(folder.FullName);
            CheckInvalidRecords(folder.FullName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckShare()
    {
        var shared = RecipeShare.Read("My favourite recipe\n(https://example.org/cake?type=3&utm_source=foo#recipe).");
        Require(shared.Link == "https://example.org/cake?type=3&utm_source=foo#recipe" && shared.Ingredients == "", "Browser share");
        Require(RecipeShare.SourceKey(shared.Link) == RecipeShare.SourceKey("https://EXAMPLE.org/cake/?fbclid=abc&type=3") &&
            RecipeShare.SourceKey(shared.Link) != RecipeShare.SourceKey("https://example.org/cake?type=4"), "Keep recipe IDs");
        Require(RecipeShare.Read(" 1 egg\n200 g oats ").Ingredients == "1 egg\n200 g oats" &&
            RecipeShare.Read(new string('X', RecipeShare.MaxText + 1)).Ingredients == "", "Bounded pasted lines");
        foreach (string url in new[] { "http://example.org", "https://localhost", "https://192.168.0.1/data", "https://me@example.org" })
            Require(RecipeShare.Read(url) is { Link: "", Ingredients: "", Hint: not null } && RecipeShare.SourceKey(url) is null,
                "Reject unsupported URL");
        Console.WriteLine("Android recipe sharing passed for browser titles, tracking links, recipe IDs, raw text and unsupported links.");
    }

    private static void CheckAmounts()
    {
        const string original = "1½ cups finely diced onions (about 2 onions)";
        var line = ImportedLine.Parse(original);
        var food = new CatalogFood(1, "Onions", default) { Portions = [new("1 cup, diced", 160), new("1 cup, sliced", 115)] };
        Require(line.Original == original && line.Query == "onions" && line.Grams(food) == 240 &&
            ImportedLine.Parse("¾ cup onions, sliced").Grams(food) == 86.25 &&
            ImportedLine.Parse("1 cup onions").Grams(food) is null, "Preparation-specific measures");
        Require(ImportedLine.Parse("2 cloves minced garlic").Query == "garlic" &&
            ImportedLine.Parse("1-1/2 tbsp coarsely chopped cooked broccoli").Query == "cooked broccoli" &&
            ImportedLine.Parse("2 tbsp ground cumin").Query == "ground cumin", "Keep relevant food descriptors");
        var oats = food with { Portions = [new("1 cup", 96)] };
        Require(ImportedLine.Parse("1-1/2 tbsp oats").Grams(oats) == 9 && ImportedLine.Parse("⅓ cup oats").Grams(oats) == 32 &&
            ImportedLine.Parse("½ tsp oats").Grams(oats) == 1 && ImportedLine.Parse("2 fl oz oats").Grams(oats) == 24 &&
            ImportedLine.Parse("1 tsp butter").Grams(food with { Portions = [new("2 tbsp", 30)] }) == 5 &&
            ImportedLine.Parse("1 cup rice").Grams(food with { Portions = [new("½ cup", 90)] }) == 180 &&
            ImportedLine.Parse(".25 l milk").Grams(food with { Portions = [new("125 ml", 130)] }) == 260,
            "Fractional US measures, non-unit portions and metric volumes");
        Require(ImportedLine.Parse("2 fl oz milk").Grams(null) is null && ImportedLine.Parse("2 ml milk").Grams(oats) is null &&
            ImportedLine.Parse("2 tsp salt").Grams(food with { Portions = [new("1 tbsp", 16), new("1 tbsp", 20)] }) is null &&
            ImportedLine.Parse("1 to 2 cups oats").Grams(oats) is null, "Avoid ambiguous estimates");
        Console.WriteLine("Android ingredient matching passed for preparation, fractions, household measures and uncertain quantities.");
    }

    private static async Task CheckDraftsAsync(string folder)
    {
        var store = new DiaryStore(Path.Combine(folder, "diary.sqlite"));
        Require(!store.ReadRecipeMatches().Remember && store.ReadRecipeDrafts().Count == 0, "Opt in only");
        var catalog = new FoodCatalog(asset => Task.FromResult<Stream>(
            File.OpenRead(Path.Combine(AppContext.BaseDirectory, "CatalogData", asset))));
        var apple = new RecipeIngredient("Apple", 100, "one apple", 2709215, new(52, 0.3, 14, 0)
        {
            Details = new NutritionDetails { Sodium = 0, VitaminC = 5, ServingMeasurements = new(100, 2) }
        }) { Unit = PortionUnit.Grams };
        var missing = apple with { Nutrition = new Nutrition(null, null, 14, 0) };
        Require(apple.Incomplete && !apple.MissingNutrition!.Contains("fat") && missing.MissingNutrition!.Contains("protein") &&
            RecipeCoverage.Describe([apple, missing], 1) is string text && text.Contains("1 skipped") && text.Contains("Calories"),
            "Zero versus missing, skip notice");
        var source = new RecipeReference("https://example.org/recipe?id=123", "Chop the apple.");
        var link = new RecipeImportDraft(Id(), "", "", null, [], Link: source.Link);
        var pending = new RecipeImportDraft(Id(), "Fruit", "", source, [
            new("100 g chopped apple", apple, false, apple.FoodId), new("1 tbsp spice", null, true, null),
            new("25 g berries", null, false, 11)]);
        var review = pending with { Id = Id(), Servings = "2", CookedWeight = "110", Edited = [apple],
            Lines = [pending.Lines[0], pending.Lines[1]] };
        store.SaveRecipeDraft(link);
        store.SaveRecipeDraft(pending);
        store.SaveRecipeDraft(review);
        store.SaveRecipeDraft(pending with { Name = "Fruit bowl" });
        Require(store.ReadRecipeDrafts().Count == 3 && store.ReadRecipes().Count == 0, "Save in place outside recipe list");
        store.RememberRecipeMatches(true);
        var recipe = new Recipe(Id(), "Apple", 2, 110, [apple]) { Reference = source };
        store.SaveRecipe(recipe, false, review);
        Require(store.ReadRecipeDrafts().Count == 2 && store.ReadRecipeMatches().Foods.Count == 1 &&
            store.FindImportedRecipe("https://example.org/recipe/?utm_source=hi&id=123#steps")?.Id == recipe.Id &&
            store.FindImportedRecipe("https://example.org/recipe?id=987") is null, "Commit, learn and identify duplicate URLs");
        store.SaveRecipeDraft(review);
        using var archive = new MemoryStream();
        store.ExportBackup(archive, folder, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var preview = DiaryStore.PrepareAndroidBackup(archive, folder);
        Require(preview.Summary is { RecipeDrafts: 3, RecipeMatches: 1, RememberMatches: true }, "Backup preview");
        var copy = new DiaryStore(Path.Combine(folder, "restored.sqlite"));
        copy.RestoreAndroidBackup(preview, folder, null);
        var restored = copy.ReadRecipeDrafts();
        var reviewed = restored.Single(d => d.Id == review.Id);
        Require(restored.Count == 3 && restored.Single(d => d.Id == link.Id).Link == source.Link &&
            restored.Single(d => d.Id == pending.Id) is { Name: "Fruit bowl", Lines: [{ Confirmed: not null }, { Skipped: true }, { SuggestionId: 11 }] } &&
            reviewed.Source == source && reviewed.CookedWeight == "110" && reviewed.Edited!.Single() == apple &&
            reviewed.Lines[0].Confirmed == apple, "Raw link, partial review and edited snapshot with units and nutrient details");
        var next = ImportedLine.Parse("50 g diced apple");
        var suggestion = await copy.ReadRecipeMatches().SuggestAsync(next, catalog);
        Require(suggestion.Remembered && suggestion.Food?.Id == apple.FoodId && next.Grams(suggestion.Food) == 50, "Reuse food only");
        copy.RememberRecipeMatches(false);
        copy.DeleteRecipeDraft(link.Id);
        copy.SaveRecipe(recipe with { Id = Id() }, false, reviewed);
        Require(copy.ReadRecipeDrafts().Single().Id == pending.Id && copy.ReadRecipeMatches() is { Remember: false, Foods.Count: 0 },
            "Forget, delete or finish individual draft");
        Console.WriteLine("Android recipe drafts passed for all three stages, incomplete totals, duplicates, opt-in matches, backup and restore.");
    }

    private static void CheckInvalidRecords(string folder)
    {
        var path = Path.Combine(folder, "invalid.sqlite");
        var store = new DiaryStore(path);
        store.ReadRecipeDrafts();
        using var db = new SqliteConnection($"Data Source={path}");
        db.Open();
        foreach (string key in new[] { "recipe_import_draft_" + Id(), "recipe_food_matches" })
        {
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO settings(key, value) VALUES($key, '{}');";
            command.Parameters.AddWithValue("$key", key);
            command.ExecuteNonQuery();
            try
            {
                if (key == "recipe_food_matches") store.ReadRecipeMatches();
                else store.ReadRecipeDrafts();
                throw new InvalidOperationException($"Invalid {key} accepted");
            }
            catch (InvalidDataException) { }
        }
        Console.WriteLine("Android recipe import validation passed for damaged draft and match records.");
    }

    private static string Id() => Guid.NewGuid().ToString("N");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
