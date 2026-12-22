using System.Diagnostics;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileFoodCatalogChecks
{
    // Opt in explicitly. Machine-dependent timings aren't pass/fail criteria.
    internal static async Task BenchmarkAsync()
    {
        var catalog = new FoodCatalog(asset => Task.FromResult<Stream>(
            File.OpenRead(Path.Combine(AppContext.BaseDirectory, "CatalogData", asset))));
        string[] terms = ["banana", "egg", "rice cooked", "chicken breast", "appl", "frozen yogourt",
            "brown rice", "apple raw", "granny smith raw", "oat", "broccoli raw", "blueberries"];
        long initial = GC.GetTotalMemory(true);
        var clock = Stopwatch.StartNew();
        await catalog.SearchAsync("");
        double suggestions = clock.Elapsed.TotalMilliseconds;
        long afterSuggestions = GC.GetTotalMemory(true);
        clock.Restart();
        await catalog.SearchAsync("apple");
        double first = clock.Elapsed.TotalMilliseconds;
        var ids = new List<int>();
        foreach (string term in terms)
            ids.AddRange((await catalog.SearchAsync(term)).Select(food => food.Id));
        long afterSearch = GC.GetTotalMemory(true);
        const int repeats = 10;
        int queries = repeats * terms.Length;
        long allocated = GC.GetTotalAllocatedBytes(true);
        clock.Restart();
        for (int i = 0; i < repeats; i++)
            foreach (string term in terms)
                await catalog.SearchAsync(term);
        clock.Stop();
        allocated = GC.GetTotalAllocatedBytes(true) - allocated;
        Console.WriteLine($"Suggestions {suggestions:F1} ms, retained {afterSuggestions - initial:N0} bytes");
        Console.WriteLine($"First named search {first:F1} ms, total retained {afterSearch - initial:N0} bytes");
        Console.WriteLine($"{queries} warm searches, mean {clock.Elapsed.TotalMilliseconds / queries:F3} ms, {allocated / queries:N0} bytes allocated per query");
        var results = System.Text.Encoding.UTF8.GetBytes(string.Join(",", ids));
        Console.WriteLine($"Ordered result IDs ({ids.Count}) SHA256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(results))}");

        var branded = new BrandedCatalog(Path.Combine(AppContext.BaseDirectory, BrandedCatalog.FileName));
        allocated = GC.GetTotalAllocatedBytes(true);
        clock.Restart();
        var hits = branded.Search("Wesson vegetable oil");
        clock.Stop();
        allocated = GC.GetTotalAllocatedBytes(true) - allocated;
        Console.WriteLine($"Branded search {hits.Length} groups, {clock.Elapsed.TotalMilliseconds:F1} ms, {allocated:N0} bytes allocated");
        clock.Restart();
        Require(branded.Barcode("027000612323").Length >= 2, "Expected label versions.");
        clock.Stop();
        Console.WriteLine($"First barcode lookup {clock.Elapsed.TotalMilliseconds:F2} ms");
        allocated = GC.GetTotalAllocatedBytes(true);
        clock.Restart();
        for (int i = 0; i < repeats; i++)
            Require(branded.Barcode("027000612323").Length >= 2, "Expected label versions.");
        clock.Stop();
        allocated = GC.GetTotalAllocatedBytes(true) - allocated;
        Console.WriteLine($"Repeat barcode lookup mean {clock.Elapsed.TotalMilliseconds / repeats:F4} ms, {allocated / repeats:N0} bytes allocated");
    }

    internal static void Run()
    {
        var workspace = Directory.CreateTempSubdirectory("CalorieContext-mobile-catalog-");
        try
        {
            CheckLazySearchAsync().GetAwaiter().GetResult();
            CheckFoodDiscoveryAsync().GetAwaiter().GetResult();
            Console.WriteLine("Android food discovery passed for search history, completions, exact names, favorites, frequency and marked foods.");
            CheckCatalogAsync(workspace.FullName).GetAwaiter().GetResult();
            Console.WriteLine("Android offline catalogs passed for ranked search, published servings, nutrient coverage, favorites, and backup restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            workspace.Delete(recursive: true);
        }
    }

    private static async Task CheckLazySearchAsync()
    {
        var opened = new System.Collections.Concurrent.ConcurrentBag<string>();
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var catalog = new FoodCatalog(async asset =>
        {
            opened.Add(asset);
            loading.TrySetResult();
            await resume.Task;
            return File.OpenRead(Path.Combine(AppContext.BaseDirectory, "CatalogData", asset));
        });
        using var obsolete = new CancellationTokenSource();
        var first = catalog.SearchAsync("ap", CatalogSource.UsdaSrLegacy, obsolete.Token);
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var suggestions = catalog.SearchAsync("");
        obsolete.Cancel();
        try
        {
            await first.WaitAsync(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("An obsolete catalog query should stop waiting.");
        }
        catch (OperationCanceledException) when (obsolete.IsCancellationRequested) { }
        finally { resume.SetResult(); }
        Require((await suggestions).Count == 4 && opened.Count == 3 &&
            opened.All(file => file.StartsWith("usda-sr-legacy", StringComparison.Ordinal)),
            "Suggestions share the legacy load and leave the other catalogs closed.");
        var shortTerms = await catalog.SearchAsync("ap", CatalogSource.UsdaSrLegacy);
        Require(shortTerms.Count > 0 && opened.Count == 3,
            "Two-letter prefixes work without opening unrelated sources.");
        var broccoli = await catalog.SearchAsync("raw brocc", CatalogSource.UsdaFoundation);
        Require(broccoli is [{ Id: 747447 }] && opened.Count == 5 && opened.Distinct().Count() == 5,
            "A filtered search opens just its own food and portions files once.");
    }

    private static async Task CheckFoodDiscoveryAsync()
    {
        string recent = "";
        foreach (string query in new[] { "peas", "brown  rice", "pear", "milk", "berries", "bread", "  Brown\tRice " })
            recent = FoodSearchHistory.Remember(recent, query);
        string[] history = FoodSearchHistory.Read(recent);
        Require(history.SequenceEqual(["Brown Rice", "bread", "berries", "milk", "pear"]),
            "Remember five normalized names, newest first, merging duplicate searches.");
        foreach (string ignored in new[] { "", "x", "027000612323", "0-27000-61232-3", "FDC 1105904",
            "1234", "https://example.com", new string('x', 65) })
            Require(FoodSearchHistory.Remember(recent, ignored) == recent, "Only food names belong in history.");
        Require(FoodSearchHistory.Completions("br", history, ["Bread", "Broccoli", "br", "Bran", "Brown roll"])
            .SequenceEqual(["Brown Rice", "bread", "Broccoli", "Bran"]) &&
            FoodSearchHistory.Completions("027000612323", history, ["Oil"]).Length == 0 &&
            FoodSearchHistory.Completions("", [], ["Broccoli"]).Length == 0,
            "Prefix history precedes four distinct completions. Cleared history and barcodes have no chips.");

        // The last entries don't fit the normal top 60. Personalization must run
        // before the limit, but never displace an exact name with a prefix match.
        var foods = string.Join("\n", Enumerable.Range(1, 75).Select(id =>
            $"{id}\tRice type {id:D2}\t100\t2\t20\t1")) + "\n76\tRice\t100\t2\t20\t1\n77\tRicecake\t100\t2\t20\t1";
        var catalog = new FoodCatalog(asset => Task.FromResult<Stream>(new MemoryStream(
            System.Text.Encoding.UTF8.GetBytes("headers\n" + (asset == "usda-sr-legacy.tsv" ? foods : "")))));
        var day = new DateOnly(2026, 12, 17);
        DiaryEntry Logged(int id, int daysAgo) => new(0, day.AddDays(-daysAgo), "Lunch", $"Rice type {id}", 100, id, new(100, 2, 20, 1));
        var stars = new HashSet<FoodFavorite> { FoodFavorite.ForCatalog(75), FoodFavorite.ForCatalog(73), FoodFavorite.ForCatalog(77) };
        var marked = new HashSet<string> { ProblemFood.KeyFor(FoodFavorite.ForCatalog(73)) };
        var picks = FoodSuggestion.Rank([Logged(74, 1), Logged(74, 2), Logged(72, 2), Logged(72, 2), Logged(73, 1)],
            "Lunch", stars, marked);
        var discovery = new FoodDiscovery(picks, stars, marked);
        var plain = await catalog.SearchAsync("rice", CatalogSource.UsdaSrLegacy);
        var ranked = await catalog.SearchAsync("rice", CatalogSource.UsdaSrLegacy, discovery: discovery);
        Require(plain.Count == 60 && !plain.Any(row => row.Id == 75) &&
            ranked.Take(4).Select(row => row.Id).SequenceEqual([76, 75, 74, 72]) &&
            discovery.Interest(FoodFavorite.ForCatalog(73)) == default &&
            (await catalog.SearchAsync("rice", CatalogSource.UsdaSrLegacy)).SequenceEqual(plain),
            "Exact names, favorites and distinct days lead the interactive results without changing ordinary searches.");
        var strength = FoodCatalog.MatchStrength("creme brulee");
        Require(strength("Crème brûlée") > strength("Brûlée, crème")
            && strength("Brûlée, crème") > strength("Chocolate crème brûlée"),
            "Use the same full-name and accent rules when merging custom and saved foods.");
    }

    private static async Task CheckCatalogAsync(string directory)
    {
        var catalog = new FoodCatalog(asset => Task.FromResult<Stream>(
            File.OpenRead(Path.Combine(AppContext.BaseDirectory, "CatalogData", asset))));
        await CheckSearchRankingAsync(catalog);
        var surveyMatches = await catalog.SearchAsync("apple raw", CatalogSource.UsdaFndds);
        var canadaMatches = await catalog.SearchAsync("Granny Smith raw", CatalogSource.CanadianNutrientFile);
        var canadianSpelling = await catalog.SearchAsync("frozen yogourt", CatalogSource.CanadianNutrientFile);
        var alternative = await catalog.SearchAsync("frozen yogurt", CatalogSource.CanadianNutrientFile);
        Require(canadianSpelling.Count > 0 && canadianSpelling.Select(food => food.Id).SequenceEqual(alternative.Select(food => food.Id)),
            "Canadian and US spellings find the same CNF results in the same order.");
        var foundationMatches = await catalog.SearchAsync("broccoli raw", CatalogSource.UsdaFoundation);
        var survey = surveyMatches.Single(food => food.Id == 2709215);
        var canadian = canadaMatches.Single(food => food.Id == CatalogSources.CanadianIdBase + 7215);
        var broccoli = foundationMatches.Single(food => food.Id == 747447);
        var legacy = await catalog.GetAsync(173944);
        Require(surveyMatches.All(food => food.Source == CatalogSource.UsdaFndds) &&
            canadaMatches.All(food => food.Source == CatalogSource.CanadianNutrientFile) &&
            foundationMatches.All(food => food.Source == CatalogSource.UsdaFoundation) &&
            (await catalog.SearchAsync("apple raw")).Any(food => food.Id == canadian.Id) &&
            (await catalog.SearchAsync("apple raw")).Any(food => food.Id == survey.Id) &&
            (await catalog.SearchAsync("broccoli raw")).Any(food => food.Id == broccoli.Id),
            "Foods can search the combined catalog or a single source.");
        Require(legacy is { Name: "Bananas, raw", Source: CatalogSource.UsdaSrLegacy } &&
            (await catalog.GetByIdsAsync(new HashSet<int> { legacy.Id, survey.Id, canadian.Id, broccoli.Id })).Count == 4,
            "Existing USDA food IDs and new source IDs coexist for favorites and reopen.");

        Require(survey is { Name: "Apple, raw", Per100Grams: { Calories: 61, Details.Potassium: 104, Details.Selenium: 0, Details.AddedSugars: null } } &&
            survey.Portions.Any(portion => portion is { Name: "1 small", Grams: 165 }),
            "The survey food keeps the reported amounts, unknown added sugars, and its published portion weight.");
        Require(canadian is { Per100Grams: { Calories: 58, Details.Potassium: 120, Details.Sodium: 1, Details.VitaminD: null } } &&
            canadian.Portions.Any(portion => portion is { Name: "1 medium", Grams: 167 }),
            "The Health Canada apple keeps its reported nutrients and edible medium weight.");
        var applesauce = await catalog.GetAsync(CatalogSources.CanadianIdBase + 1700);
        Require(applesauce is not null && applesauce.Portions.Any(portion => portion is { Name: "250 ml", Grams: 257.819 }) &&
            applesauce.Portions.All(portion => !portion.Name.Contains("refuse", StringComparison.OrdinalIgnoreCase)),
            "The Canadian 2026 measure is already in grams, and inedible weight is excluded from serving choices.");
        Require(await catalog.GetAsync(2705383) is { Per100Grams.Calories: null },
            "A survey record with no reported calories stays searchable with an unknown calorie amount.");
        Require(legacy!.Per100Grams.Details is { VitaminC: 8.7, VitaminB12: 0, TotalFolate: 20 } &&
            survey.Per100Grams.Details is { VitaminC: 4.6, VitaminB12: 0, Copper: 0.03, Manganese: null } &&
            canadian.Per100Grams.Details is { VitaminC: null, TotalFolate: 3, Copper: 0.031, Manganese: 0.044 },
            "The original three offline sources include newly supported nutrients in compatible units where available.");

        Require(broccoli is { Name: "Broccoli, raw", Per100Grams: { Calories: 31,
                Details: { VitaminC: 91.3, VitaminB12: null, TotalFolate: 65, Copper: 0.059, Manganese: 0.197 } } } &&
            broccoli.Portions is [{ Name: "1 cup, chopped", Grams: 76 }, { Name: "Reference amount (RACC)", Grams: 85 }],
            "Foundation broccoli keeps the measured amounts and published household and reference weights.");
        Require(await catalog.GetAsync(2346411) is { Per100Grams.Calories: 57.4 } &&
            await catalog.GetAsync(2727566) is { Per100Grams: { Calories: 130, Carbs: null } } &&
            await catalog.GetAsync(328637) is { Per100Grams.Details.VitaminB12: 1.06 } cheddar &&
            cheddar.Portions.Any(portion => portion is { Name: "1 cup, shredded", Grams: 105 }),
            "Foundation prefers specific energy, treats negative calculated carbohydrate as unavailable, and keeps the household unit.");
        var butter = await catalog.GetAsync(790508);
        Require(butter is { Per100Grams: { Calories: null, Details.VitaminB12: 0 } },
            "Foundation preserves a reported zero while leaving unpublished calories unknown.");

        var day = new DateOnly(2026, 12, 14);
        var store = new DiaryStore(Path.Combine(directory, "diary.sqlite"));
        foreach (var food in new[] { survey, canadian })
            store.Save(new(0, day, "Lunch", food.Name, 167, food.Id, food.Per100Grams.ForGrams(167)));
        store.SetFoodFavorite(FoodFavorite.ForCatalog(canadian.Id), true);
        var foundationDay = day.AddDays(1);
        var grams = broccoli.Portions[0].Grams;
        var portion = broccoli.Per100Grams.ForGrams(grams);
        store.Save(new(0, foundationDay, "Breakfast", broccoli.Name, grams, broccoli.Id, portion));
        store.Save(new(0, foundationDay, "Breakfast", butter!.Name, 100, butter.Id, butter.Per100Grams));
        var selected = DiaryNutrient.Optional.Where(nutrient => nutrient.Id is 16 or 17 or 18).ToArray();
        store.SaveDiaryNutrients(selected);

        using var archive = new MemoryStream();
        store.ExportBackup(archive, directory, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "restored.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, saveRecovery: null);
        var entries = restored.ReadDay(day);
        var restoredSurvey = entries.Single(entry => entry.FoodId == survey.Id);
        var restoredCanadian = entries.Single(entry => entry.FoodId == canadian.Id);
        Require(restoredSurvey.Grams == 167 && restoredSurvey.SourceName == "USDA · FNDDS 2021–2023" &&
            Math.Abs(restoredSurvey.Nutrition.Details.Potassium.GetValueOrDefault() - 173.68) < 0.0001 &&
            restoredCanadian.Grams == 167 && restoredCanadian.SourceName == "Health Canada · CNF 2026" &&
            Math.Abs(restoredCanadian.Nutrition.Details.Potassium.GetValueOrDefault() - 200.4) < 0.0001 &&
            restored.ReadFoodFavorites().Contains(FoodFavorite.ForCatalog(canadian.Id)),
            "The same logged weight from each catalog keeps its own source, amount, and nutrition after restore.");
        Require(NutritionFactsLayout.For(restoredCanadian.Nutrition).Canadian
            && !NutritionFactsLayout.For(restoredSurvey.Nutrition).Canadian,
            "Restored CNF and USDA apples select their own Nutrition Facts references.");

        var restoredFoods = restored.ReadDay(foundationDay);
        Require(restoredFoods.Single(entry => entry.FoodId == broccoli.Id) is { Grams: 76, SourceName: "USDA · Foundation Foods" } saved &&
            saved.Nutrition == portion && restored.ReadDiaryNutrients().SequenceEqual(selected),
            "Backup restore retains the measured serving, nutrient snapshot, Foundation source and selected diary columns.");
        var totals = restored.ReadDailyOverview(foundationDay, foundationDay).Food;
        var dayNutrients = totals.ExtraNutrients;
        var mealNutrients = totals.Meals.Single(meal => meal.Name == "Breakfast").ExtraNutrients;
        Require(dayNutrients.SequenceEqual(mealNutrients) &&
            dayNutrients[0].Logged is { KnownEntries: 1, EntryCount: 2, Subtotal: > 69.38 and < 69.40 } &&
            dayNutrients[1].Logged is { KnownEntries: 1, EntryCount: 2, Subtotal: 0 } &&
            dayNutrients[2].Logged is { IsComplete: true, Subtotal: > 54.39 and < 54.41 },
            "Daily and meal totals scale the published serving and keep incomplete amounts separate from reported zero.");
    }

    private static async Task CheckSearchRankingAsync(FoodCatalog catalog)
    {
        var cooked = await catalog.SearchAsync("cooked brown rice");
        Require(cooked.Count >= 4 && cooked.Take(4).All(food =>
                food.Name.StartsWith("Rice, brown, cooked", StringComparison.OrdinalIgnoreCase)) &&
            cooked.All(food => !food.Name.Contains("uncooked", StringComparison.OrdinalIgnoreCase)),
            "A reversed preparation query puts plain cooked brown rice ahead of products made with it.");

        var broccoli = await catalog.SearchAsync("broccoli, raw");
        Require(broccoli.Count >= 4 && broccoli.Take(4).All(food => food.Name == "Broccoli, raw") &&
            broccoli.Take(4).Select(food => food.Source).Distinct().Count() == 4,
            "An exact food and preparation lists the distinct source records together at the top.");

        var prefix = await catalog.SearchAsync("raw, brocc", CatalogSource.UsdaFoundation);
        var dessert = await catalog.SearchAsync("crème brûlée", CatalogSource.UsdaFndds);
        var berries = await catalog.SearchAsync("raw strawberry", CatalogSource.UsdaFoundation);
        Require(prefix is [{ Id: 747447 }] && dessert.FirstOrDefault() is { Id: 2705684 } &&
            berries.FirstOrDefault() is { Id: 2346409 },
            "Catalog search accepts unfinished words, punctuation, accents and common singular food names.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
