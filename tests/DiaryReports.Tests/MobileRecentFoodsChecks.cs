using System.Diagnostics;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileRecentFoodsChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-recents-");
        try
        {
            CheckRecentFoods(new DiaryStore(Path.Combine(folder.FullName, "diary.sqlite")));
            CheckEntryPreviews(Path.Combine(folder.FullName, "preview.sqlite"));
            CheckQuickLogs(new DiaryStore(Path.Combine(folder.FullName, "quick-log.sqlite")), folder.FullName);
            Console.WriteLine("Android Recent foods checks passed for diary ordering, saved portions, and calorie previews.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckRecentFoods(DiaryStore diary)
    {
        Require(diary.ReadRecentFoods().Count == 0, "An empty diary has no recent foods.");

        var day = new DateOnly(2026, 12, 4);
        var eggNutrition = new Nutrition(155, 12.58, 1.12, 10.61)
        {
            Details = default(NutritionDetails) with { Sodium = 124, Fiber = 0 }
        };
        var egg = new DiaryEntry(0, day, "Lunch", "Egg, hard-boiled", 100, 173424, eggNutrition);
        diary.Save(egg with { Grams = 50, Nutrition = eggNutrition.Scale(0.5) });
        diary.Save(egg);
        diary.Save(egg with { Day = day.AddDays(-5), Name = "Egg", Grams = 200, Nutrition = eggNutrition.Scale(2) });
        diary.Save(new DiaryEntry(0, day.AddDays(-2), "Dinner", "Épinards", null, null, new Nutrition(70, null, null, null)));
        diary.Save(new DiaryEntry(0, day, "Dinner", "épinards", null, null, new Nutrition(90, null, null, null)));

        var soup = new DiaryEntry(0, day.AddDays(-1), "After workout", "Soup", null, null, new Nutrition(null, 0, null, 3.5))
        {
            Serving = "1 cup",
            Quantity = 0.5
        };
        diary.Import(new WindowsBackup([new("earlier Windows soup", soup)], default), useTargets: false);

        var recent = diary.ReadRecentFoods();
        Require(recent.Select(entry => entry.Name).SequenceEqual(["épinards", "Egg, hard-boiled", "Soup"]),
            "Recent foods use the latest diary date, then entry order, and group catalog IDs and case-insensitive manual names.");
        Require(recent[1].Grams == 100 && recent[1].Meal == "Lunch" && recent[1].Nutrition == eggNutrition,
            "The recent catalog food retains its last portion, meal, and nutrition snapshot.");
        Require(recent[2] == soup with { Id = recent[2].Id },
            "The recent Windows entry retains its original serving, meal, and unknown values.");

        var resized = recent[1].Nutrition.Scale(1.5);
        Require(resized.Calories == 232.5 && resized.Details.Sodium == 186
            && resized.Details.Fiber == 0 && resized.Details.AddedSugars is null,
            "Resizing a repeat portion preserves known zero and missing amounts.");
        var entries = diary.ReadDay(day);
        var adding = new NutrientCheck(LoggedNutrient.ForDay(entries, item => item.Calories), resized.Calories, null);
        var replacing = new NutrientCheck(LoggedNutrient.ForDay(entries, item => item.Calories, recent[1].Id), resized.Calories, null);
        Require(adding.Projected == 555 && replacing.Projected == 400,
            "A repeat adds to the selected day, while editing replaces the original portion.");

        diary.Save(recent[2] with { Id = 0, Day = day });
        var partial = LoggedNutrient.ForDay(diary.ReadDay(day), item => item.Calories);
        Require(partial == new LoggedNutrient(322.5, 3, 4)
            && new NutrientCheck(partial, 0, null).Projected == 322.5
            && new NutrientCheck(partial, null, null).Projected is null,
            "A partial day keeps a known subtotal, counts a zero portion, and leaves an unknown portion unprojected.");
        Require(diary.ReadDay(soup.Day).Single() == recent[2], "Logging a repeat leaves the original imported entry intact.");

        for (int index = 0; index < 35; index++)
        {
            diary.Save(new DiaryEntry(0, day.AddDays(-7), "Breakfast", $"Manual food {index}", null, null, new Nutrition(10, null, null, null)));
        }
        var bounded = diary.ReadRecentFoods();
        Require(bounded.Count == 30 && bounded[0].Name == "Soup",
            "The list is bounded after grouping and keeps the newest distinct foods.");
    }

    private static void CheckEntryPreviews(string path)
    {
        var store = new DiaryStore(path);
        var day = new DateOnly(2026, 12, 23);
        var favorite = FoodFavorite.ForCatalog(42);
        var key = ProblemFood.KeyFor(favorite);
        var egg = new DiaryEntry(0, day, "Lunch", "Egg", 100, 42,
            new Nutrition(150, 12, 1, 10) { Details = new() { Sodium = 120 } });
        var advisor = new HealthAdvisorSettings(new(true, 1800), default);
        store.SaveHealthAdvisorSettings(advisor);
        store.SetFoodFavorite(favorite, true);
        store.SetProblemFood(new(key, egg.Name), true);
        store.Save(egg);
        store.Save(egg with { Name = "Planned egg" }, EntryDestination.Draft);
        var meal = store.ReadMealPlan(day);
        long id = meal.Draft.Single().Id;
        Require(id == meal.Logged.Single().Id, "The fixture must overlap diary and plan IDs.");

        var pending = new DiaryEntry(0, day, "Lunch", "Bread", 50, null, new(90, 3, 17, 1));
        var draft = store.ReadEntryPreview(day, EntryDestination.Draft, id, favorite, key, [pending]);
        Require(draft.Entries.SequenceEqual([meal.Logged.Single(), pending]) && draft.Advisor == advisor &&
            draft.Favorite == true && draft.ProblemFood, "A draft edit keeps the logged food and reads the matching flags.");
        var sodium = draft.Goals.Single(goal => goal.Nutrient.Name == "Sodium").Balance;
        Require(sodium is { Known: 120, Reported: 1, Count: 2, Total: null, Target.Amount: 1800 },
            "Pending food counts toward coverage, with unknown sodium kept separate from zero.");
        store.SetFoodFavorite(favorite, false);
        store.SetProblemFood(new(key, egg.Name), false);
        var edit = store.ReadEntryPreview(day, EntryDestination.Diary, id, favorite, key, null);
        Require(edit.Entries.Count == 0 && edit.Favorite == false && !edit.ProblemFood,
            "A logged edit excludes its original and all drafts, and refreshes both flags.");
        var adding = store.ReadEntryPreview(day, EntryDestination.Draft, null, null, null, null);
        Require(adding.Entries.SequenceEqual(meal.Logged.Concat(meal.Draft)) && adding.Favorite == null,
            "Adding a draft includes both saved portions and never persists a pending scan.");

        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                WITH RECURSIVE history(n) AS (VALUES(1) UNION ALL SELECT n + 1 FROM history WHERE n < 2000)
                INSERT INTO entries(day, meal, name, grams, calories)
                SELECT date('2026-12-23', '-' || n || ' days'), column1, 'Past meal', 120, 150
                FROM history CROSS JOIN (VALUES('Breakfast'), ('Lunch'), ('Dinner'), ('Snacks'));
                """;
            command.ExecuteNonQuery();
        }
        var clock = Stopwatch.StartNew();
        var preview = store.ReadEntryPreview(day, EntryDestination.Diary, null, favorite, key, [pending]);
        clock.Stop();
        Require(preview.Entries.SequenceEqual([meal.Logged.Single(), pending]) &&
            store.ReadDay(day.AddDays(-2000)).Count == 4, "History outside the selected day stays out of a portion preview.");
        Console.WriteLine($"Android entry preview passed with 8,000 older foods. One read took {clock.Elapsed.TotalMilliseconds:F2} ms.");
        var overview = store.ReadDailyOverview(day, day);
        Require(overview.Food.Meals.SelectMany(meal => meal).Single() == meal.Logged.Single() &&
            overview.Streak == new DiaryStreak(2001, 2001),
            "The dashboard keeps the full multi-year streak while loading only one day's entries.");

        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                WITH RECURSIVE foods(n) AS (VALUES(1) UNION ALL SELECT n + 1 FROM foods WHERE n < 130)
                INSERT INTO entries(day, meal, name, grams, calories)
                SELECT '2026-12-23', 'Lunch', 'Test food ' || n, 10, 15 FROM foods;
                """;
            command.ExecuteNonQuery();
        }
        store.SetProblemFood(new("Manual:TEST FOOD 130", "Test food 130"), true);
        store.SetProblemFood(new(key, egg.Name), true);
        var flagged = store.ReadDailyOverview(day, day).Food.Meals.SelectMany(group => group)
            .Where(food => food.IsProblemFood).Select(food => food.Name);
        Require(flagged.SequenceEqual(["Egg", "Test food 130"]), "Flags remain accurate across multiple batches of food keys.");
    }

    private static void CheckQuickLogs(DiaryStore store, string directory)
    {
        var day = new DateOnly(2026, 12, 23);
        var label = new SavedProduct("036000291452", "Oats", "1 pack",
            new Nutrition(160, 4, 30, 2) { Details = new() { ServingMeasurements = new(40, null), Sodium = 8, Fiber = 0 } });
        var basis = label.ForRecipe();
        var changed = FoodPreferences.AmountOnce(basis, "1.25");
        Require(changed is { Amount: 1.25, Unit: PortionUnit.Servings, Nutrition.Calories: 200, Nutrition.Protein: 5,
                Nutrition.Details.Sodium: 10, Nutrition.Details.Fiber: 0, Nutrition.Details.AddedSugars: null } &&
            basis == label.ForRecipe() && label.Nutrition.Calories == 160,
            "A one-time serving amount scales energy and nutrients without rewriting the original label.");
        var grams = basis.ForPortion(40, PortionUnit.Grams)!;
        Require(FoodPreferences.AmountOnce(grams, "12.5") is { Unit: PortionUnit.Grams, Amount: 12.5, Nutrition.Calories: 50 },
            "A decimal gram amount keeps the selected unit.");
        foreach (string? text in new[] { null, "", "  ", "0", "-1", "NaN", "Infinity" })
            Require(FoodPreferences.AmountOnce(basis, text) == null, "Empty, invalid or non-positive amounts must not be logged.");

        var measured = new ScanDefaults(label.Source, label.Key, label.Serving, 30, PortionUnit.Grams);
        var servings = measured with { Amount = 1.25, Unit = PortionUnit.Servings };
        Require(measured.DescribeFor(label) == $"{measured.Description} · {Nutrition.FormatCalories(120)}" &&
            servings.DescribeFor(label) == $"{servings.Description} · {Nutrition.FormatCalories(200)}",
            "The barcode shortcut shows energy for the remembered portion.");
        Require(measured.DescribeFor(label with { Serving = "1 bowl" }) == measured.Description &&
            measured.DescribeFor(label with { Source = ProductSource.OpenFoodFacts }) == measured.Description &&
            measured.DescribeFor(label with { Nutrition = label.Nutrition with { Calories = null } }) == measured.Description,
            "A changed label, another source or missing calories cannot supply a misleading calorie preview.");

        var food = label.ForDiary(day, "Breakfast", 1.25);
        var single = store.LogReviewedFoods(store.ReviewScans([food], EntryDestination.Diary))!;
        Require(store.CanEditQuickLog(single), "An unchanged single quick log can open its portion editor.");
        var edited = label.ForDiary(day, "Breakfast", 2) with { Id = single.Added.Single().Id };
        var original = single.Added.Single();
        var generation = store.EntryGeneration;
        Require(!store.TryChangeEntry(original, edited, EntryDestination.Diary, generation + 1) &&
            !store.TryChangeEntry(original, null, EntryDestination.Draft, generation) &&
            store.TryChangeEntry(original with { IsProblemFood = true }, edited, EntryDestination.Diary, generation),
            "Only an unchanged row in the same diary can be edited, even when highlighted as a problem food.");
        Require(!store.TryChangeEntry(original, original, EntryDestination.Diary, generation) &&
            !store.TryChangeEntry(original, null, EntryDestination.Diary, generation),
            "A stale editor cannot overwrite or delete a more recent edit.");
        Require(!store.CanEditQuickLog(single) && store.ReadDay(day).Single() == edited,
            "An earlier receipt cannot reopen or overwrite a corrected portion.");
        var batch = store.LogReviewedFoods(store.ReviewScans([food, food with { Name = "Second portion" }], EntryDestination.Diary))!;
        Require(!store.CanEditQuickLog(batch) && store.UndoQuickLog(batch) && store.ReadDay(day).Single() == edited,
            "A batch supports undo without offering a single-food edit.");

        var beforeRestore = store.ReviewScans([food], EntryDestination.Diary);
        using var archive = new MemoryStream();
        store.ExportBackup(archive, directory, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
        using var recovery = new MemoryStream();
        store.RestoreAndroidBackup(backup, directory, stream => stream.CopyTo(recovery));
        Require(recovery.Length > 0 && store.EntryGeneration != generation && store.ReadDay(day).Single() == edited &&
            !store.TryChangeEntry(edited, original, EntryDestination.Diary, generation) &&
            store.LogReviewedFoods(beforeRestore) == null && !store.TrySaveScans(beforeRestore),
            "An identical backup still invalidates pending portion edits, quick adds and scan reviews.");
        var current = store.LogReviewedFoods(store.ReviewScans([food], EntryDestination.Diary));
        Require(current != null && store.CanEditQuickLog(current) && store.UndoQuickLog(current) &&
            store.ReadDay(day).Single() == edited, "Fresh reviews and undo work immediately after restore.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
