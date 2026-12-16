using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static partial class MobileMealPlanChecks
{
    internal static async Task RunAsync()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-plans-");
        try
        {
            await CheckPlanAsync(Path.Combine(folder.FullName, "diary.sqlite"));
            Console.WriteLine("Android meal planner passed for migration, draft dates, projections, atomic logging, and concurrent retries.");
            CheckRecipeBatch(folder.FullName);
            await CheckWeekAndMoveAsync(folder.FullName);
            CheckShoppingLists(folder.FullName);
            CheckShoppingEdits(folder.FullName);
            CheckPantry(folder.FullName);
            CheckPantryRecipes(folder.FullName);
            CheckPlanNutrition(folder.FullName);
            CheckReusablePlans(folder.FullName);
            await CheckPantryCookingAsync(folder.FullName);
            await CheckLeftoversAsync(folder.FullName);
            await CheckLeftoverPlansAsync(folder.FullName);
            await CheckDashboardMealsAsync(folder.FullName);
            CheckDashboardPreferences(folder.FullName);
            CheckWeightComparison();
            CheckKitchenIdeas(folder.FullName);
            CheckPlanAdvisor(folder.FullName);
            CheckWeekComparison(folder.FullName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static async Task CheckPlanAsync(string path)
    {
        var day = new DateOnly(2026, 12, 31);
        var otherDay = day.AddDays(1);
        var targets = new DiaryTargets(2000, 120, 245, 60);
        var advisor = new HealthAdvisorSettings(new(true, 1800), default, new(true, 45));
        var existing = new DiaryEntry(0, day, "After workout", "Already logged", null, null, new Nutrition(400, 20, 34, 1));
        var product = new SavedProduct("036000291452", "Test snack", "packet", new Nutrition(80, null, 10, 0)
        {
            Details = default(NutritionDetails) with { Sodium = 50 }
        });
        var seeded = new DiaryStore(path);
        seeded.Save(existing);
        var originalServing = product.ForDiary(day.AddDays(-1), "Lunch", 1.5);
        seeded.Save(originalServing);
        seeded.SaveMeal(day.AddDays(-1), "Lunch", "Test lunch");
        seeded.SaveTargetEdits(default, targets);
        seeded.SaveHealthAdvisorSettings(advisor);
        seeded.SaveProduct(product, editing: false);
        RunSql(path, MobileIterationChecks.RemoveIterationTables + """
            DROP TABLE open_food_facts_products;
            DROP TABLE water_entries;
            DROP TABLE activity_checkins;
            DROP TABLE weight_checkins;
            DROP TABLE planned_entries;
            PRAGMA user_version = 4;
            """);

        var diary = new DiaryStore(path);
        var plan = diary.ReadMealPlan(day);
        var logged = plan.Logged.Single();
        Require(plan.Draft.Count == 0 && logged == existing with { Id = logged.Id }
            && plan.Targets == targets && diary.ReadHealthAdvisorSettings() == advisor
            && diary.ReadSavedProduct(product.Barcode)?.Name == product.Name,
            "Updating a v4 diary preserves existing entries, targets, checks, and barcode labels.");

        var oatmeal = new DiaryEntry(0, day, "Breakfast", "Draft oats", 75, 1234, new Nutrition(150, 0, null, 2));
        diary.Save(oatmeal, EntryDestination.Draft);
        diary.Save(oatmeal with { Day = otherDay, Name = "Other day" }, EntryDestination.Draft);
        var reopened = new DiaryStore(path);
        plan = reopened.ReadMealPlan(day);
        var draftOats = plan.Draft.Single();
        Require(draftOats == oatmeal with { Id = draftOats.Id }
            && reopened.ReadDraftDays(day).SetEquals([day])
            && reopened.ReadDraftDays(otherDay).SetEquals([otherDay])
            && reopened.ReadLoggedDays(otherDay).Count == 0
            && reopened.ReadWeek(day).Days[^1].Calories.Subtotal == 400,
            "Drafts persist by date without marking a diary day or changing weekly trends.");
        var projection = DiaryDaySummary.Create(plan.ProjectedEntries(), plan.Targets);
        Require(projection.Calories.Logged.Subtotal == 550 && projection.Calories.Remaining == 1450
            && projection.Carbs.Logged is { Subtotal: 34, KnownEntries: 1, EntryCount: 2 }
            && projection.Carbs.Remaining is null && projection.Protein.Logged is { Subtotal: 20, IsComplete: true },
            "Projected totals combine logged and draft food, count zero, and keep missing values visible.");
        Require(draftOats.Id == logged.Id
            && reopened.ReadEntryContext(day, EntryDestination.Draft, draftOats.Id).SequenceEqual([logged]),
            "Editing a draft excludes only that draft row when a diary ID matches.");

        var saved = reopened.ReadSavedMeals().Single();
        reopened.AddSavedMeal(saved.Id, day, logged.Meal, EntryDestination.Draft);
        var savedPortion = reopened.ReadMealPlan(day).Draft.Last();
        Require(savedPortion.Meal == logged.Meal && savedPortion.Serving == "packet" && savedPortion.Quantity == 1.5
            && savedPortion.Nutrition == originalServing.Nutrition,
            "Adding a saved meal preserves its serving amounts, nutrition, and selected destination.");
        reopened.Save(oatmeal with { Name = "Remove this food" }, EntryDestination.Draft);
        reopened.Delete(reopened.ReadMealPlan(day).Draft.Last(), EntryDestination.Draft);
        Require(reopened.ReadMealPlan(day).Draft.Count == 2 && reopened.ReadDay(day).SequenceEqual([logged]),
            "Removing a draft food leaves both the other draft foods and the diary intact.");

        var beforeEdit = reopened.ReadMealPlan(day).Draft;
        var edited = draftOats with { Grams = 150, Meal = "Dinner", Nutrition = draftOats.Nutrition.Scale(2) };
        reopened.Save(edited, EntryDestination.Draft);
        RequireThrows<InvalidOperationException>(() => reopened.AddPlanToDiary(day, beforeEdit),
            "Logging asks for another review when the draft changed after preview.");
        var reviewed = reopened.ReadMealPlan(day).Draft;
        Require(reviewed.First() == edited, "Edited draft food saves its meal, portion, and nutrition.");

        RunSql(path, """
            CREATE TRIGGER block_plan_removal BEFORE DELETE ON planned_entries BEGIN
                SELECT RAISE(ABORT, 'Test storage failure');
            END;
            """);
        RequireThrows<SqliteException>(() => reopened.AddPlanToDiary(day, reviewed),
            "A failure while clearing the plan rolls back the diary inserts.");
        Require(reopened.ReadDay(day).SequenceEqual([logged]) && reopened.ReadMealPlan(day).Draft.SequenceEqual(reviewed),
            "A failed transfer keeps both the original diary and the draft.");
        RunSql(path, "DROP TRIGGER block_plan_removal;");

        var added = await Task.WhenAll(Task.Run(() => diary.AddPlanToDiary(day, reviewed)),
            Task.Run(() => reopened.AddPlanToDiary(day, reviewed)));
        var result = reopened.ReadMealPlan(day);
        Require(added.Order().SequenceEqual([0, 2]) && result.Draft.Count == 0
            && result.Logged.Count == 3 && result.Logged.First() == logged
            && result.Logged.Skip(1).Zip(reviewed).All(pair => pair.First == pair.Second with { Id = pair.First.Id })
            && reopened.ReadDraftDays(day).Count == 0 && reopened.ReadMealPlan(otherDay).Draft.Count == 1
            && reopened.ReadWeek(day).Days[^1].Calories.Subtotal == 820,
            "Concurrent adds move each food once, consume only the reviewed draft, and update weekly totals.");
    }

    private static void RunSql(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void CheckRecipeBatch(string folder)
    {
        var day = new DateOnly(2026, 12, 27);
        string path = Path.Combine(folder, "recipe-meals.sqlite");
        var diary = new DiaryStore(path);
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Meal prep rice", 6, 900,
        [
            new RecipeIngredient("Rice and vegetables", 900, null, null, new Nutrition(1500, 60, 180, 30)
            {
                Details = default(NutritionDetails) with { Fiber = 18, AddedSugars = 0 }
            })
        ]);
        diary.SaveRecipe(recipe, editing: false);
        diary.Save(new DiaryEntry(0, day, "Breakfast", "Existing draft", 75, null, new Nutrition(100, 0, null, 1)),
            EntryDestination.Draft);

        var batch = recipe.BatchNutrition;
        var drafts = new[]
        {
            recipe.ForPlannedMeal(day, "Lunch", batch, 2)!,
            recipe.ForPlannedMeal(day.AddDays(1), "Lunch", batch, 2)!,
            recipe.ForPlannedMeal(day.AddDays(2), "Dinner", batch, 2)!
        };
        Require(drafts.All(entry => entry is
            { Quantity: 2, Serving: "1 serving", Nutrition: { Calories: 500, Protein: 20, Details: { Fiber: 6, AddedSugars: 0, Sodium: null } } })
            && drafts.All(entry => entry.Nutrition.Details.RecipeId == recipe.Id)
            && recipe.ForPlannedMeal(day, "Lunch", batch, 0) is null
            && recipe.ForPlannedMeal(day, "Lunch", batch, double.MaxValue) is null,
            "The planned portions use the recipe's serving nutrition and reject invalid amounts.");

        RunSql(path, """
            CREATE TRIGGER fail_recipe_plan BEFORE INSERT ON planned_entries
            WHEN NEW.day = '2026-12-28' BEGIN SELECT RAISE(ABORT, 'Test storage failure'); END;
            """);
        RequireThrows<SqliteException>(() => diary.AppendMealDrafts(drafts), "A write error rolls the entire recipe plan back.");
        Require(diary.ReadMealPlan(day).Draft.Single().Name == "Existing draft"
            && diary.ReadMealPlan(day.AddDays(1)).Draft.Count == 0 && diary.ReadMealPlan(day.AddDays(2)).Draft.Count == 0,
            "A failed multi-date save preserves existing drafts and leaves no partial recipe portions.");
        RunSql(path, "DROP TRIGGER fail_recipe_plan;");
        diary.AppendMealDrafts(drafts);
        Require(diary.ReadMealPlan(day).Draft.Count == 2 && diary.ReadDraftDays(day).SetEquals(drafts.Select(draft => draft.Day))
            && drafts.All(entry => diary.ReadDay(entry.Day).Count == 0),
            "Planning a recipe batch appends to existing drafts and leaves the diary for confirmation.");

        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "recipe-meals-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        Require(drafts.All(entry =>
        {
            var draft = restored.ReadMealPlan(entry.Day).Draft.Last();
            return draft == entry with { Id = draft.Id };
        }), "Android restore preserves the selected dates, meals, serving counts, and nutrition snapshots.");
        var reviewed = restored.ReadMealPlan(day.AddDays(1)).Draft;
        Require(restored.AddPlanToDiary(day.AddDays(1), reviewed) == 1
            && restored.ReadDay(day.AddDays(1)).Single().Nutrition == drafts[1].Nutrition
            && restored.ReadMealPlan(day.AddDays(2)).Draft.Count == 1,
            "Logging one restored meal consumes only that day's draft.");
        Console.WriteLine("Android recipe meal planning passed for multi-date saves, atomic rollback, nutrition, backup restore, and daily logging.");
    }

    private static async Task CheckWeekAndMoveAsync(string folder)
    {
        var friday = new DateOnly(2027, 1, 1);
        var thursday = friday.AddDays(-1);
        var saturday = friday.AddDays(1);
        var week = MealPlanWeek.Containing(friday, DayOfWeek.Sunday);
        Require(week == new MealPlanWeek(new(2026, 12, 27), saturday)
            && MealPlanWeek.Containing(friday, DayOfWeek.Monday) == new MealPlanWeek(new(2026, 12, 28), new(2027, 1, 3))
            && MealPlanWeek.Containing(DateOnly.MinValue, DayOfWeek.Sunday).First == DateOnly.MinValue
            && MealPlanWeek.Containing(DateOnly.MaxValue, DayOfWeek.Sunday).Last == DateOnly.MaxValue,
            "Meal planner weeks follow the calendar's first weekday and can cross years or reach the supported date limits.");

        string path = Path.Combine(folder, "weekly-meal-planner.sqlite");
        var diary = new DiaryStore(path);
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Meal prep bowl", 4, 600,
        [
            new RecipeIngredient("Bowl ingredients", 600, null, null, new Nutrition(800, 48, 100, 20)
            {
                Details = default(NutritionDetails) with { Fiber = 24, AddedSugars = 0 }
            })
        ]);
        diary.SaveRecipe(recipe, editing: false);
        var draft = recipe.ForPlannedMeal(friday, "Lunch", recipe.BatchNutrition, 1.5)!;
        var unknown = new DiaryEntry(0, thursday, "Dinner", "Unlabelled sauce", null, null, default);
        var later = draft with { Day = saturday, Meal = "Breakfast" };
        diary.AppendMealDrafts([draft, unknown, later, later with { Day = saturday.AddDays(1) }]);
        diary.Save(new DiaryEntry(0, thursday, "Breakfast", "Already eaten", 100, null, new Nutrition(125, 5, 14, 3)));

        var before = diary.ReadMealPlanWeek(week);
        var reviewed = before[5].Draft.Single();
        Require(before.Select(day => day.Day).SequenceEqual(Enumerable.Range(0, 7).Select(week.First.AddDays))
            && before[0].ProjectedCalories.Subtotal == 0
            && before[4].ProjectedCalories is { Subtotal: 125, IsComplete: false }
            && before[5].ProjectedCalories is { Subtotal: 300, IsComplete: true }
            && before[6].Draft.Single().Day == saturday,
            "The weekly overview includes empty days, combines logged and planned calories, and marks missing amounts as partial.");

        RunSql(path, """
            CREATE TRIGGER fail_plan_move BEFORE UPDATE OF day ON planned_entries BEGIN
                SELECT RAISE(ABORT, 'Test storage failure');
            END;
            """);
        RequireThrows<SqliteException>(() => diary.TryMoveMealDraft(reviewed, thursday, "Dinner"),
            "A database failure during a move leaves the original draft in place.");
        Require(diary.ReadMealPlan(friday).Draft.Single() == reviewed && diary.ReadMealPlan(thursday).Draft.Count == 1,
            "A failed move does not change either day's entries.");
        RunSql(path, "DROP TRIGGER fail_plan_move;");

        var edited = reviewed with { Quantity = 1.25, Nutrition = reviewed.Nutrition.Scale(1.25 / 1.5) };
        diary.Save(edited, EntryDestination.Draft);
        Require(!diary.TryMoveMealDraft(reviewed, thursday, "Dinner"), "Moving a stale draft does not overwrite a portion edit.");
        var results = await Task.WhenAll(Task.Run(() => diary.TryMoveMealDraft(edited, thursday, "Dinner")),
            Task.Run(() => diary.TryMoveMealDraft(edited, thursday, "Dinner")));
        var after = diary.ReadMealPlanWeek(week);
        var moved = edited with { Day = thursday, Meal = "Dinner" };
        Require(results.Count(success => success) == 1 && after[4].Draft.Contains(moved) && after[5].Draft.Count == 0
            && after[4].ProjectedCalories is { Subtotal: 375, IsComplete: false } && after[5].ProjectedCalories.Subtotal == 0
            && after[6].Draft.SequenceEqual(before[6].Draft) && diary.ReadDay(friday).Count == 0,
            "A move preserves the portion and recipe nutrition, updates both days, and cannot be repeated from a stale screen.");
        Require(diary.TryMoveMealDraft(moved, thursday, "Lunch"), "A draft can change its meal slot without changing dates.");

        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "weekly-meal-planner-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        var restoredWeek = restored.ReadMealPlanWeek(week);
        Require(restoredWeek[4].Draft.Contains(moved with { Meal = "Lunch" }) && restoredWeek[5].Draft.Count == 0
            && restoredWeek[4].ProjectedCalories == after[4].ProjectedCalories,
            "Restoring the backup preserves the destination date, meal, serving count, and full nutrition.");
        Require(restored.AddPlanToDiary(thursday, restoredWeek[4].Draft) == 2
            && restored.ReadMealPlan(thursday) is { Draft.Count: 0, Logged.Count: 3 }
            && restored.ReadMealPlan(saturday).Draft.SequenceEqual(before[6].Draft),
            "Logging the destination day consumes that day's drafts and leaves the rest of the week planned.");
        Console.WriteLine("Android weekly meal planner passed for date ranges, projections, guarded moves, backup restore, and daily logging.");
    }

    private static void CheckShoppingLists(string folder)
    {
        var week = MealPlanWeek.Containing(new DateOnly(2026, 12, 31), DayOfWeek.Sunday);
        var next = MealPlanWeek.Containing(week.Last.AddDays(1), DayOfWeek.Sunday);
        string path = Path.Combine(folder, "shopping.sqlite");
        var diary = new DiaryStore(path);
        var oats = new CustomFood(Guid.NewGuid().ToString("N"), "Oats", "1 scoop", new Nutrition(60, 2, 7, 1)
        {
            Details = new NutritionDetails { ServingMeasurements = new(40, 6) }
        });
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Rice bowl", 4, 800,
        [
            new("Rice", 400, null, 100, new Nutrition(500, 6, 90, 2)),
            oats.ForRecipe(),
            new("Eggs", 4, "1 egg", null, new Nutrition(270, 20, 4, 20))
        ]);
        diary.SaveRecipe(recipe, editing: false);
        var rice = new DiaryEntry(0, week.First, "Lunch", "Rice", 50, 100, new Nutrition(60, 1, 12, 0));
        diary.Save(rice);
        diary.AppendMealDrafts([
            recipe.ForPlannedMeal(week.First, "Lunch", recipe.BatchNutrition, 2.5)!,
            recipe.ForDiary(week.Last, "Dinner", recipe.BatchNutrition, 100, PortionUnit.Grams),
            oats.ForDiary(week.Last, "Breakfast", 10, PortionUnit.Grams),
            rice with { Day = next.First }
        ]);
        RunSql(path, "DROP TABLE shopping_list_items; PRAGMA user_version = 27;");
        using (var legacy = new MemoryStream())
        {
            using (var database = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(database, legacy, DateTimeOffset.UtcNow);
            legacy.Position = 0;
            using var prior = DiaryStore.PrepareAndroidBackup(legacy, folder);
            var upgrade = new DiaryStore(Path.Combine(folder, "shopping-v27.sqlite"));
            upgrade.RestoreAndroidBackup(prior, folder, saveRecovery: null);
            Require(prior.Summary.ShoppingLists == 0 && upgrade.ReadShoppingList(week).Items.Count == 3,
                "A v0.7.64 backup restores its drafts and can generate a first list without an existing shopping table.");
        }
        var list = diary.ReadShoppingList(week);
        Require(!list.PlanChanged && list.Items.Count == 3
            && list.Items.Single(item => item.Name == "Rice") is { Amount: 300, Serving: null }
            && list.Items.Single(item => item.Name == "Oats") is { Amount: 40, Serving: null }
            && list.Items.Single(item => item.Name == "Eggs") is { Amount: 3, Serving: "1 egg" }
            && diary.ReadDay(week.First).Count == 1 && diary.ReadMealPlan(week.Last).Draft.Count == 2,
            "Upgrade, fractional servings and cooked weights yield 300 g of rice, excluding logged and out-of-week foods.");
        for (int i = 0; i < list.Items.Count; i++)
            Require(diary.TryToggleShoppingItem(week, i, list.Items[i]), "Each row can be checked independently.");
        Require(!diary.TryToggleShoppingItem(week, 0, list.Items[0])
            && new DiaryStore(path).ReadShoppingList(week).Items.All(item => item.IsChecked)
            && diary.ReadShoppingList(next).Items.Single() is { Amount: 50, IsChecked: false },
            "The checklist persists across restarts, isolates weeks and rejects stale taps.");

        diary.Save(rice, EntryDestination.Draft);
        var snapshot = diary.ReadShoppingList(week);
        Require(snapshot.PlanChanged && snapshot.Items.Single(item => item.Name == "Rice") is { Amount: 300, IsChecked: true },
            "Changing a plan does not overwrite a checked snapshot.");
        RunSql(path, """
            CREATE TRIGGER fail_refresh BEFORE INSERT ON shopping_list_items
            WHEN NEW.position = 1 BEGIN SELECT RAISE(ABORT, 'Test storage failure'); END;
            """);
        RequireThrows<SqliteException>(() => diary.ReadShoppingList(week, refresh: true), "A failed refresh should roll back.");
        RunSql(path, "DROP TRIGGER fail_refresh;");
        Require(diary.ReadShoppingList(week).Items.SequenceEqual(snapshot.Items), "A failed refresh keeps every checkmark.");
        var updated = diary.ReadShoppingList(week, refresh: true);
        Require(!updated.PlanChanged && updated.Items.Single(item => item.Name == "Rice") is { Amount: 350, IsChecked: false }
            && updated.Items.Count(item => item.IsChecked) == 2, "Refresh only reopens increased amounts.");
        diary.AddPlanToDiary(week.First, diary.ReadMealPlan(week.First).Draft);
        diary.AddPlanToDiary(week.Last, diary.ReadMealPlan(week.Last).Draft);
        Require(diary.ReadShoppingList(week) is { PlanChanged: true, PlannedItemCount: 0, Items.Count: 3 },
            "Logging a week leaves the shopping list usable.");

        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "shopping-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        Require(backup.Summary.ShoppingLists == 2 && restored.ReadShoppingList(week).Items.SequenceEqual(updated.Items)
            && restored.ReadShoppingList(week, refresh: true).Items.Count == 0
            && restored.ReadShoppingList(next).Items.Single().Amount == 50,
            "Backup and restore keep snapshots independently of drafts, including checkmarks and week boundaries.");
        RunSql(path, "UPDATE shopping_list_items SET name = ' ' WHERE position = 0;");
        using var invalid = new MemoryStream();
        diary.ExportBackup(invalid, folder, DateTimeOffset.UtcNow);
        invalid.Position = 0;
        RequireThrows<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(invalid, folder),
            "Malformed shopping items are rejected before restore.");

        var loose = rice with { FoodId = null, Grams = null, Serving = "1 cup", Quantity = 0.5 };
        var mixed = ShoppingList.Build([
            loose, loose with { Name = " RICE ", Serving = "1 Cup" }, loose with { Serving = "1 bag" },
            rice, rice with { FoodId = 101 }, rice with { Name = "Unknown portion", Grams = null, FoodId = null },
            recipe.ForPlannedMeal(week.First, "Lunch", recipe.BatchNutrition, 1)!
        ], []);
        Require(mixed.Length == 6 && mixed.Count(item => item.NeedsReview) == 2
            && mixed.Count(item => item is { Amount: 50, Serving: null }) == 2
            && mixed.Single(item => item.Serving == "1 cup").Amount == 1
            && mixed.Single(item => item.Serving == "1 bag").Amount == 0.5,
            "Separate unknown units and distinct products, combine matching labels, and flag missing amounts and deleted recipes.");
        var gramDraft = recipe.ForDiary(week.First, "Lunch", recipe.BatchNutrition, 100, PortionUnit.Grams);
        Require(ShoppingList.Build([gramDraft], [recipe with { CookedGrams = null }]).Single().NeedsReview,
            "When cooked weight has since been removed, a weighed recipe draft needs review.");
        Console.WriteLine("Android shopping lists passed for scaling, units, review, offline checks, updates, logging, and backup restore.");
    }

    private static void CheckShoppingEdits(string folder)
    {
        string path = Path.Combine(folder, "shopping-edits.sqlite");
        var week = MealPlanWeek.Containing(new DateOnly(2026, 12, 31), DayOfWeek.Sunday);
        var diary = new DiaryStore(path);
        var rice = new DiaryEntry(0, week.First, "Lunch", "Rice", 300, 100, new Nutrition(400, 12, 60, 2));
        diary.AppendMealDrafts([rice, rice with { Name = "Chicken breast", FoodId = 200, Grams = 500 }]);
        var first = diary.ReadShoppingList(week);
        Require(diary.TryToggleShoppingItem(week, 0, first.Items[0]), "Seed a purchased item for upgrade.");
        // Simulate restarting the app. No pooled connection may retain the new schema
        // while a separate test connection reconstructs the v0.7.65 database.
        SqliteConnection.ClearAllPools();
        RunSql(path, """
            ALTER TABLE shopping_list_items DROP COLUMN purchase_unit;
            ALTER TABLE shopping_list_items DROP COLUMN purchase_amount;
            ALTER TABLE shopping_list_items DROP COLUMN category;
            ALTER TABLE shopping_list_items DROP COLUMN already_have;
            PRAGMA user_version = 28;
            """);
        using (var legacy = new MemoryStream())
        {
            using (var database = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(database, legacy, DateTimeOffset.UtcNow);
            legacy.Position = 0;
            using var prior = DiaryStore.PrepareAndroidBackup(legacy, folder);
            var imported = new DiaryStore(Path.Combine(folder, "shopping-legacy.sqlite"));
            imported.RestoreAndroidBackup(prior, folder, saveRecovery: null);
            Require(prior.Summary.ShoppingLists == 1 && imported.ReadShoppingList(week).Items[0] is
                { IsChecked: true, Category: ShoppingCategory.Meat, Adjustment: null },
                "Restoring a v0.7.65 backup preserves the purchased state.");
        }
        var upgraded = diary.ReadShoppingList(week);
        Require(!upgraded.PlanChanged && upgraded.Items[0].State == ShoppingState.Purchased
            && upgraded.Items[1].Category == ShoppingCategory.Pantry, "Upgrade preserves existing items and checks.");
        var milk = ShoppingItem.Manual("Milk", new(2, "L"));
        var coffee = ShoppingItem.Manual("Coffee", new(1, "bag")) with { State = ShoppingState.Have };
        var adjusted = upgraded.Items[1] with { Adjustment = new(1, "kg"), CategoryOverride = ShoppingCategory.Other };
        Require(diary.TrySaveShoppingItem(week, 1, upgraded.Items[1], adjusted)
            && !diary.TryToggleShoppingItem(week, 1, upgraded.Items[1])
            && !diary.TrySaveShoppingItem(week, 1, adjusted, null)
            && diary.TrySaveShoppingItem(week, -1, null, milk)
            && diary.TrySaveShoppingItem(week, -1, null, coffee)
            && !diary.TrySaveShoppingItem(week, -1, null, coffee),
            "Shopping edits reject stale changes, duplicate inserts, and deletion of generated rows.");
        RequireThrows<ArgumentException>(() => diary.TrySaveShoppingItem(week, -1, null,
            ShoppingItem.Manual("Milk", new(0, "L"))), "A zero quantity must not be saved.");
        var reopened = new DiaryStore(path).ReadShoppingList(week);
        Require(!reopened.PlanChanged && reopened.Items.Count == 4 && reopened.Items[1].Portion == "1 kg"
            && reopened.Items[1].PlanItem.Amount == 300 && reopened.Items[3] == coffee,
            "Shopping edits persist without modifying the plan or triggering a false update.");
        var groups = ShoppingList.Groups(reopened.Items, ShoppingState.ToBuy);
        Require(groups.Length == 2 && groups[0].Title == "Dairy" && groups[0].Single() == milk
            && groups[1].Title == "Other" && groups[1].Single() == adjusted,
            "Grouping honors the shopper’s category and separates already-owned and purchased items.");
        var remaining = ShoppingList.ShareText(week, reopened.Items, false);
        var full = ShoppingList.ShareText(week, reopened.Items, true);
        Require(remaining.Contains(week.DateRange) && remaining.Contains("Rice — 1 kg") && remaining.Contains("Milk — 2 L")
            && !remaining.Contains("Coffee") && !remaining.Contains("Chicken breast") && !remaining.Contains(milk.FoodKey)
            && full.Contains("Purchased") && full.Contains("Chicken breast") && full.Contains("Already have")
            && full.Contains("Coffee — 1 bag"), "The two share options include only the intended groceries and shopping amounts.");

        diary.Save(rice with { Grams = 100 }, EntryDestination.Draft);
        var refreshed = diary.ReadShoppingList(week, refresh: true);
        Require(!refreshed.PlanChanged && refreshed.Items[1] == adjusted with { Amount = 400 }
            && refreshed.Items[0].IsChecked && refreshed.Items.Skip(2).SequenceEqual([milk, coffee])
            && diary.ReadMealPlan(week.First).Draft.Count == 3 && diary.ReadDay(week.First).Count == 0,
            "Refresh recalculates planned amounts while preserving shopper overrides, statuses and extra items.");
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "shopping-edits-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        Require(restored.ReadShoppingList(week).Items.SequenceEqual(refreshed.Items)
            && restored.TryToggleShoppingItem(week, 3, coffee)
            && restored.ReadShoppingList(week).Items[3].State == ShoppingState.ToBuy,
            "All shopper changes survive backup and restore. An item at home can return to To buy.");
        var changedMilk = milk with { Name = "Whole milk", Amount = 3, State = ShoppingState.Purchased };
        Require(restored.TrySaveShoppingItem(week, 2, milk, changedMilk)
            && !restored.TrySaveShoppingItem(week, 2, milk, null)
            && restored.TrySaveShoppingItem(week, 2, changedMilk, null), "Manual items support editing and guarded removal.");
        restored.AddPlanToDiary(week.First, restored.ReadMealPlan(week.First).Draft);
        var extras = restored.ReadShoppingList(week, refresh: true);
        Require(extras.Items.Count == 2 && extras.Items.All(item => item.IsManual)
            && extras.Items.Single(item => item.Name == "Rice").Portion == "1 kg"
            && !restored.ReadShoppingList(week).PlanChanged, "Removing all drafts keeps manual and adjusted groceries.");
        var empty = MealPlanWeek.Containing(week.Last.AddDays(1), DayOfWeek.Sunday);
        var bananas = ShoppingItem.Manual("Bananas", new(6, "each"));
        Require(restored.TrySaveShoppingItem(empty, -1, null, bananas) && restored.ReadShoppingList(empty) is
            { PlanChanged: false, Items.Count: 1 } && bananas.Category == ShoppingCategory.Produce
            && ShoppingItem.SuggestCategory("Bread") == ShoppingCategory.Bakery,
            "Shoppers can create a standalone list in an empty week.");
        Console.WriteLine("Android shopping edits passed for categories, sharing, purchase states, refresh, legacy upgrade and backup restore.");
    }

    private static void CheckPantry(string folder)
    {
        string path = Path.Combine(folder, "pantry.sqlite");
        var today = new DateOnly(2026, 12, 21);
        var week = MealPlanWeek.Containing(today, DayOfWeek.Sunday);
        var next = MealPlanWeek.Containing(today.AddDays(7), DayOfWeek.Sunday);
        var diary = new DiaryStore(path);
        var milk = ShoppingItem.Manual("Milk", new(2, "L")) with { State = ShoppingState.Purchased };
        Require(diary.TrySaveShoppingItem(week, -1, null, milk), "Seed the v0.7.66 shopping list.");
        SqliteConnection.ClearAllPools();
        RunSql(path, "DROP TABLE pantry_items; PRAGMA user_version = 29;");
        using (var legacy = new MemoryStream())
        {
            using (var database = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(database, legacy, DateTimeOffset.UtcNow);
            legacy.Position = 0;
            using var prior = DiaryStore.PrepareAndroidBackup(legacy, folder);
            var imported = new DiaryStore(Path.Combine(folder, "pantry-legacy.sqlite"));
            imported.RestoreAndroidBackup(prior, folder, saveRecovery: null);
            Require(prior.Summary.PantryItems == 0 && imported.ReadPantry().Count == 0
                && imported.ReadShoppingList(week).Items.Single() == milk,
                "An older backup restores purchases without creating stock.");
        }
        Require(diary.ReadPantry().Count == 0 && diary.ReadShoppingList(week).Items.Single() == milk,
            "An upgrade leaves the list intact and starts an empty pantry.");
        var batch = PantryItem.FromShopping(week, milk) with
        {
            Location = PantryLocation.Fridge, LowAt = 0.5, BestBefore = today.AddDays(7)
        };
        Require(diary.TryToggleShoppingItem(week, 0, milk)
            && !diary.TrySavePantryItem(null, batch, week, milk)
            && !diary.TrySavePantryItem(null, batch, week, milk.Toggled)
            && diary.TryToggleShoppingItem(week, 0, milk.Toggled)
            && diary.TrySavePantryItem(null, batch, week, milk)
            && !diary.TrySavePantryItem(null, batch, week, milk),
            "Stock requires the reviewed purchase, and retrying cannot double the quantity.");
        var second = new PantryItem(Guid.NewGuid().ToString("N"), "milk", 500, "mL", PantryLocation.Freezer);
        var rice = ShoppingItem.Manual("Rice", new(1, "kg")) with { State = ShoppingState.Have };
        var riceBatch = PantryItem.FromShopping(week, rice) with { Amount = 750, Unit = "g" };
        Require(diary.TrySavePantryItem(null, second) && diary.TrySaveShoppingItem(week, -1, null, rice)
            && diary.TrySavePantryItem(null, riceBatch, week, rice), "Manual and Have items can be stocked.");
        var inventory = new PantryInventory(diary.ReadPantry());
        Require(inventory.OnHand(milk) == new ShoppingQuantity(2.5, "L")
            && inventory.OnHand(rice) == new ShoppingQuantity(0.75, "kg")
            && inventory.OnHand(ShoppingItem.Manual("Milk", new(1, "bag"))) is null
            && inventory.OnHand(ShoppingItem.Manual("Whole milk", new(1, "L"))) is null
            && inventory.Stocked(week, milk) && !inventory.Stocked(next, milk),
            "Match compatible quantities across batches, keeping the Stock action specific to each week.");
        var low = batch.ChangeAmount(1.5, add: false)!;
        var empty = low.ChangeAmount(0.5, add: false)!;
        Require(batch.IsDated(today) && !batch.IsDated(today.AddDays(-1)) && batch.IsDated(today.AddDays(8))
            && !batch.IsLow && low.IsLow && empty.IsLow && !empty.IsDated(today)
            && empty.ChangeAmount(2, add: true) == batch && low.ChangeAmount(0.6, add: false) is null
            && (batch with { Amount = 0.3 }).ChangeAmount(0.1, add: false)?.Amount == 0.2,
            "Date and low-stock boundaries, decimal usage and refilling an empty batch.");
        RequireThrows<ArgumentException>(() => diary.TrySavePantryItem(batch, batch with { Amount = double.NaN }),
            "Non-finite quantities must be rejected.");
        Require(diary.TrySavePantryItem(batch, low) && !diary.TrySavePantryItem(batch, empty)
            && !diary.TrySavePantryItem(batch, null) && diary.ReadShoppingList(week, refresh: true).Items.SequenceEqual([milk, rice])
            && diary.ReadDay(today).Count == 0 && diary.ReadMealPlan(today).Draft.Count == 0,
            "Stale writes cannot overwrite usage. Inventory is independent of the plan and diary.");
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "pantry-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        Require(backup.Summary.PantryItems == 3 && restored.ReadPantry().SequenceEqual(diary.ReadPantry())
            && !restored.TrySavePantryItem(null, batch, week, milk)
            && restored.TrySavePantryItem(second, null) && restored.ReadPantry().Count == 2,
            "Backup preserves quantities, dates, storage, thresholds and shopping links.");
        var standalone = new DiaryStore(Path.Combine(folder, "pantry-only.sqlite"));
        Require(standalone.TrySavePantryItem(null, second) && standalone.HasBackupData(),
            "A pantry is enough to require a recovery copy even with no diary entries.");
        RequireThrows<InvalidDataException>(() => standalone.RestoreAndroidBackup(backup, folder, saveRecovery: null),
            "Restore must protect a pantry-only database.");
        Require(standalone.ReadPantry().Single() == second, "A cancelled restore preserves the original batch.");
        var planned = new ShoppingItem("food:1", "Rice", 300, null, null, ShoppingState.Purchased,
            Adjustment: new(1, "kg"));
        var bag = PantryItem.FromShopping(week, planned);
        Require(bag is { Amount: 1, Unit: "kg" }
            && new PantryInventory([bag]).Stocked(week, planned with { Amount = 400 })
            && new PantryInventory([bag]).OnHand(planned.PlanItem) == new ShoppingQuantity(1000, "g"),
            "Stock the purchase quantity and keep its link across a change in planned grams.");
        RunSql(path, "UPDATE pantry_items SET best_before = '2030-02-30';");
        using var broken = new MemoryStream();
        diary.ExportBackup(broken, folder, DateTimeOffset.UtcNow);
        broken.Position = 0;
        RequireThrows<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(broken, folder),
            "Reject malformed pantry dates before replacing data.");
        Console.WriteLine("Android pantry passed for legacy upgrades, purchases, units, dates, usage, stale changes and backup restore.");
    }

    private static void CheckPantryRecipes(string folder)
    {
        var day = new DateOnly(2026, 12, 21);
        var week = MealPlanWeek.Containing(day, DayOfWeek.Sunday);
        var db = new DiaryStore(Path.Combine(folder, "pantry-recipes.sqlite"));
        var measured = new Nutrition(60, 2, 8, 1) { Details = new NutritionDetails { ServingMeasurements = new(50, null) } };
        var oats = new Recipe(Guid.NewGuid().ToString("N"), "Overnight oats", 2, 320,
        [
            new("Oats", 100, null, 45, new Nutrition(100, 5, 10, 1)),
            new("oats", 1, "1 scoop", null, measured),
            new("Milk", 200, "mL", null, new Nutrition(70, 1, 4, 2))
        ]);
        var milk = new PantryItem(Guid.NewGuid().ToString("N"), "milk", 0.1, "L", PantryLocation.Fridge,
            BestBefore: day.AddDays(7));
        var bag = new PantryItem(Guid.NewGuid().ToString("N"), "Oats", 0.05, "kg", PantryLocation.Cupboard);
        var spare = bag with { Id = Guid.NewGuid().ToString("N"), Amount = 25, Unit = "g" };
        var tea = new Recipe(Guid.NewGuid().ToString("N"), "Tea", 1, null, [new("Tea", 1, "bag", null, default)]);
        var porridge = oats with { Id = Guid.NewGuid().ToString("N"), Name = "Porridge",
            Ingredients = [oats.Ingredients[0], tea.Ingredients[0]] };
        var index = new PantryRecipeIndex([bag, spare, milk], day);
        var single = index.Match(oats, 1);
        Require(single.Ready && single.Covered == 2 && single.Earliest == day.AddDays(7)
            && single.Checks.Single(i => i.Name == "Oats") is { Required: 75, Available: 75 }
            && single.Checks.Single(i => i.Name == "Milk") is { Required: 100, Available: 100 },
            "Pool compatible stock and combine repeated ingredients before counting readiness.");
        var batch = index.Match(oats, 2);
        Require(batch.Short == 2 && batch.Checks.Single(i => i.Name == "Oats").Missing == 75
            && index.Match(oats, 1.5).Checks.Single(i => i.Name == "Milk").Missing == 50
            && index.Match(oats, 0.5).Ready && oats.Ingredients[0].Amount == 100,
            "A serving, a fractional portion, and a full batch leave the saved yield unchanged.");
        var ranked = index.Rank([tea, porridge, oats], false);
        Require(ranked[0].Recipe == oats && ranked[1].Recipe == porridge && ranked[1].OneShort
            && index.Rank([oats], true).Single().Short == 2, "Show ready recipes first, then closest matches.");
        var threeShort = oats with { Id = Guid.NewGuid().ToString("N"), Name = "All three",
            Ingredients = [.. oats.Ingredients, tea.Ingredients[0]] };
        Require(new PantryRecipeIndex([], day).Rank([threeShort, oats], false)[0].Recipe == oats,
            "At equal coverage prefer recipes with fewer missing ingredients.");
        var uncertain = new PantryRecipeIndex([bag with { Unit = "cups" }, milk with { BestBefore = day.AddDays(-1) }], day);
        var review = uncertain.Match(oats, 1);
        Require(!review.Ready && review.ToReview == 2 && RecipeGroceries.For(review, []).Additions.Length == 0
            && review.Checks.All(check => check.Available == 0) && !review.OneShort,
            "Incompatible units and past dates need review and cannot silently become purchases.");
        var atBoundary = new PantryRecipeIndex([bag, spare, milk with { BestBefore = day }], day);
        Require(atBoundary.Match(oats, 1).Ready && IngredientCheck.Difference(0.1 + 0.2, 0.3) == 0
            && new PantryRecipeIndex([], day).Match(oats, 1).Short == 2, "Date and decimal boundaries and empty pantry.");
        RequireThrows<ArgumentOutOfRangeException>(() => index.Match(oats, 0), "Zero servings must be rejected.");

        db.SaveRecipe(oats, editing: false);
        Require(db.TrySavePantryItem(null, bag) && db.TrySavePantryItem(null, spare) && db.TrySavePantryItem(null, milk),
            "Seed a persistent recipe and pantry.");
        var snapshot = db.ReadPantryRecipes(day);
        var match = snapshot.Stock.Match(snapshot.Recipes.Single(), 2);
        var draft = new DiaryEntry(0, day, "Lunch", "Oats", 25, 45, new Nutrition(25, 1, 2, 0));
        db.AppendMealDrafts([draft]);
        var first = db.PreviewRecipeGroceries(week, match);
        Require(first.Additions.Single(item => item.Name == "Oats").Quantity == new ShoppingQuantity(50, "g")
            && first.Additions.Single(item => item.Name == "Milk").Quantity == new ShoppingQuantity(100, "mL"),
            "Even a previously unopened shopping week includes planned quantities in the preview.");
        using (var before = new MemoryStream())
        {
            db.ExportBackup(before, folder, DateTimeOffset.UtcNow);
            before.Position = 0;
            using var untouched = DiaryStore.PrepareAndroidBackup(before, folder);
            Require(untouched.Summary.ShoppingLists == 0, "Cancelling a preview cannot create a shopping list.");
        }
        var newMilk = milk with { Amount = 0.15 };
        Require(db.TrySavePantryItem(milk, newMilk) && !db.TryAddRecipeGroceries(week, match, first, day)
            && db.TrySavePantryItem(newMilk, milk), "Reject pantry edits while reviewing a shortage.");
        db.SaveRecipe(oats with { Servings = 3 }, editing: true);
        Require(!db.TryAddRecipeGroceries(week, match, first, day), "Reject recipe edits while reviewing a shortage.");
        db.SaveRecipe(oats, editing: true);
        var plan = db.ReadShoppingList(week);
        var pending = ShoppingItem.Manual("MILK", new(0.025, "L"));
        var purchased = ShoppingItem.Manual("Coffee", new(2, "bags")) with { State = ShoppingState.Purchased };
        Require(db.TrySaveShoppingItem(week, -1, null, pending) && db.TrySaveShoppingItem(week, -1, null, purchased)
            && !db.TryAddRecipeGroceries(week, match, first, day), "Reject a stale shopping preview.");
        var preview = db.PreviewRecipeGroceries(week, match);
        Require(preview.Additions.Single(item => item.Name == "Milk").Quantity == new ShoppingQuantity(75, "mL")
            && db.TryAddRecipeGroceries(week, match, preview, day) && !db.TryAddRecipeGroceries(week, match, preview, day)
            && db.PreviewRecipeGroceries(week, match).Additions.Length == 0,
            "Deduct compatible pending purchases, add all shortfalls once and guard retries.");
        var list = db.ReadShoppingList(week);
        Require(list.Items.Count == 5 && list.Items.Take(3).SequenceEqual([plan.Items.Single(), pending, purchased])
            && db.ReadPantry().Count == 3 && db.ReadDay(day).Count == 0 && db.ReadMealPlan(day).Draft.Count == 1,
            "Adding shortages preserves saved rows, stock, logged meals and draft foods.");
        using var zip = new MemoryStream();
        db.ExportBackup(zip, folder, DateTimeOffset.UtcNow);
        zip.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(zip, folder);
        var copy = new DiaryStore(Path.Combine(folder, "recipe-pantry-restore.sqlite"));
        copy.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        var after = copy.ReadPantryRecipes(day);
        Require(after.Stock.Match(after.Recipes.Single(), 1).Ready
            && copy.ReadShoppingList(week, refresh: true).Items.SequenceEqual(list.Items),
            "Recipe matches and purchases survive Android restore and shopping list refresh.");
        Console.WriteLine("Android pantry recipes passed for serving sizes, ranking, dates, units, reviewed shopping, retries and backup restore.");
    }

    private static void CheckPlanNutrition(string folder)
    {
        var day = new DateOnly(2026, 12, 28);
        var week = MealPlanWeek.Containing(day, DayOfWeek.Monday);
        var db = new DiaryStore(Path.Combine(folder, "planner-targets.sqlite"));
        var targets = new DiaryTargets(500, 35, 50, null);
        db.SaveTargetEdits(default, targets);
        var logged = new DiaryEntry(0, day, "Breakfast", "Eggs", 100, null, new Nutrition(150, 12, 1, 10));
        var draft = new DiaryEntry(0, day, "Lunch", "Oats", 50, null, new Nutrition(200, 8, 35, 3));
        db.Save(logged);
        db.AppendMealDrafts([draft, draft with { Day = day.AddDays(1), Nutrition = new Nutrition(null, 10, 0, 0) },
            draft with { Day = day.AddDays(2), Nutrition = new Nutrition(0, null, 0, 0) },
            draft with { Day = day.AddDays(7) }]);
        db.Save(logged with { Day = day.AddDays(1) });
        var days = db.ReadMealPlanWeek(week);
        var first = days[0].Projection;
        Require(week.Last.Year == 2027 && first.Calories.Remaining == 150 && first.Protein.Remaining == 15
            && first.Carbs.Remaining == 14 && first.Fat.Remaining is null && first.Fat.Logged.Subtotal == 13,
            "Weekly targets include diary and draft foods on the selected dates, with optional targets.");
        Require(PlanMetric.Calories.Average(days) == new TrendAverage(175, 2)
            && PlanMetric.Protein.Average(days) == new TrendAverage(21, 2)
            && PlanMetric.Carbs.Average(days).Days == 3 && PlanMetric.Fat.Average(days).Days == 3
            && days[1].Projection.Calories is { Remaining: null, Logged.Subtotal: 150 }
            && days[2].Projection.Protein is { Remaining: null, Logged.Subtotal: null }
            && PlanMetric.Calories.Average(days.Skip(3)) == new TrendAverage(null, 0),
            "Each nutrient average excludes blank and incomplete dates independently, keeping known zeroes.");

        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Oat bake", 2, null,
            [new("Oats", 80, null, null, new Nutrition(300, 30, 40, 10))]);
        db.SaveRecipe(recipe, editing: false);
        var snapshot = db.ReadPantryRecipes(day, day);
        var one = snapshot.Stock.Rank(snapshot.Recipes, false, snapshot.Plan).Single();
        var full = snapshot.Stock.Rank(snapshot.Recipes, true, snapshot.Plan).Single();
        var half = snapshot.Stock.Match(recipe, 0.5, snapshot.Plan);
        Require(one.Preview is { FitsCalories: true } && full.Preview is { FitsCalories: false }
            && half.Preview is { FitsCalories: true, Portion.Calories: 75 }
            && one.Preview.Impact()[0].Balance == "At target" && one.Preview.Impact()[1].Balance == "At target"
            && one.Preview.Impact()[2].Balance == "6 g over" && one.Preview.Impact()[3].Balance == "No target"
            && half.Preview.Impact()[0].Balance == "75 kcal left" && one.OneShort,
            "One portion exactly fits remaining calories. Macro comparisons and pantry checks are independent.");
        Require(!new RecipePlanPreview(first, new Nutrition(null, 6, 5, 0)).FitsCalories
            && !new RecipePlanPreview(days[1].Projection, default(Nutrition) with { Calories = 0 }).FitsCalories
            && new RecipePlanPreview(days[2].Projection, recipe.BatchNutrition).Impact()[1].Balance == "Partial data"
            && new RecipePlanPreview(days[2].Projection, default).Impact()[1] is { Balance: "No data", Amount: "—" }
            && new RecipePlanPreview(days[3].Projection, new Nutrition(500, null, null, null)).FitsCalories
            && !new RecipePlanPreview(days[3].Projection, new Nutrition(500.01, null, null, null)).FitsCalories
            && snapshot.Stock.Rank(snapshot.Recipes, false).Single().Preview is null
            && PlanMetric.Balance(new DiaryProgress(new LoggedNutrient(0.1 + 0.2, 2, 2), 0.3)) == 0,
            "Missing inputs never qualify as a calorie match and fractional rounding does not create overages.");
        var before = db.ReadMealPlan(day);
        Require(before.Logged.Count == 1 && before.Draft.Count == 1 && db.ReadPantry().Count == 0,
            "Previewing recipe targets cannot save a draft, consume ingredients or log food.");
        db.SaveTargetEdits(targets, targets with { Calories = null });
        var noTarget = db.ReadPantryRecipes(day, day);
        Require(noTarget.Plan!.Calories.Remaining is null
            && !new RecipePlanPreview(noTarget.Plan, one.Preview!.Portion).FitsCalories,
            "Clearing a daily target makes the calorie filter unavailable.");
        db.SaveTargetEdits(targets with { Calories = null }, targets);
        var extra = recipe.ForPlannedMeal(day, "Dinner", recipe.BatchNutrition, 1)!;
        db.AppendMealDrafts([extra]);
        var updated = db.ReadMealPlanWeek(week);
        Require(updated[0].Projection.Calories.Remaining == 0 && updated[0].Projection.Protein.Remaining == 0
            && db.ReadDay(day).Count == 1 && db.AddPlanToDiary(day, updated[0].Draft) == 2
            && db.ReadMealPlanWeek(week)[0].Projection.Calories == updated[0].Projection.Calories,
            "Moving a reviewed draft into the diary counts each portion exactly once.");
        using var stream = new MemoryStream();
        db.ExportBackup(stream, folder, DateTimeOffset.UtcNow);
        stream.Position = 0;
        using var archive = DiaryStore.PrepareAndroidBackup(stream, folder);
        var restored = new DiaryStore(Path.Combine(folder, "planner-targets-restored.sqlite"));
        restored.RestoreAndroidBackup(archive, folder, saveRecovery: null);
        var restoredDays = restored.ReadMealPlanWeek(week);
        Require(restoredDays[0].Projection.Protein.Remaining == 0 && restoredDays[0].Plan.Targets == targets
            && PlanMetric.Calories.Average(restoredDays) == new TrendAverage(250, 2)
            && restoredDays[1].Projection.Calories.Remaining is null,
            "Android restore rebuilds target comparisons from diary foods, draft meals and profile targets.");
        Console.WriteLine("Android target planning passed for weekly averages, incomplete data, pantry portions, edits and restore.");
    }

    private static void CheckReusablePlans(string folder)
    {
        string path = Path.Combine(folder, "templates.sqlite");
        var db = new DiaryStore(path);
        var start = MealPlanWeek.Containing(new DateOnly(2026, 12, 31)).First;
        var destination = start.AddDays(7);
        var week = MealPlanWeek.Containing(destination);
        var targets = new DiaryTargets(800, 50, 100, 25);
        db.SaveTargetEdits(default, targets);
        var oats = new DiaryEntry(0, start, "Breakfast", "Oats", 50, 123, new Nutrition(200, 8, 35, 3)
        {
            Details = new NutritionDetails { Sodium = 12 }
        });
        var egg = new DiaryEntry(0, start, "Dinner", "Eggs", 50, null, new Nutrition(75, null, 0, 5));
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Lunch bowl", 2, null,
            [new("Rice", 200, null, 100, new Nutrition(250, 6, 40, 2))]);
        db.SaveRecipe(recipe, editing: false);
        var bowl = recipe.ForPlannedMeal(start.AddDays(6), "Lunch", recipe.BatchNutrition, 1.5)!;
        db.Save(egg);
        db.AppendMealDrafts([oats, oats, bowl]);
        RunSql(path, "DROP TABLE plan_template_foods; DROP TABLE plan_templates; PRAGMA user_version = 30;");
        using (var legacy = new MemoryStream())
        {
            using (var database = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(database, legacy, DateTimeOffset.UtcNow);
            legacy.Position = 0;
            using var prior = DiaryStore.PrepareAndroidBackup(legacy, folder);
            var upgrade = new DiaryStore(Path.Combine(folder, "plan-v30.sqlite"));
            upgrade.RestoreAndroidBackup(prior, folder, saveRecovery: null);
            Require(prior.Summary.PlanTemplates == 0 && upgrade.ReadPlanTemplates().Length == 0
                && upgrade.ReadMealPlan(start).Draft.Count == 2 && upgrade.ReadDay(start).Count == 1,
                "A v0.7.69 backup still restores drafts and diary foods without templates.");
        }
        var original = db.ReadPlanSource(start.AddDays(2), true, PlanOrigin.Both);
        var logged = db.ReadPlanSource(start, false, PlanOrigin.Logged);
        var selected = original.SelectMeals([new(start, "Breakfast"), new(start.AddDays(6), "Lunch")]);
        Require(db.ReadPlanTemplates().Length == 0 && original.Foods.Length == 4
            && selected.Foods.Length == 3 && logged.Foods.Single().Name == egg.Name
            && db.ReadPlanSource(start, false, PlanOrigin.Drafts).Foods.Length == 2,
            "Upgrade and day, week, logged and mixed sources keep the chosen meals only.");
        RequireThrows<InvalidOperationException>(() => db.PreviewPlanCopy(original.SelectMeals([]), destination, false),
            "An empty selection cannot produce an actionable preview.");
        db.SavePlanTemplate("  My week ", selected);
        db.SavePlanTemplate("Dinner", logged);
        RequireThrows<InvalidOperationException>(() => db.SavePlanTemplate("MY WEEK", selected),
            "Duplicate names cannot overwrite a saved template.");
        RequireThrows<InvalidOperationException>(() => db.SavePlanTemplate(" ", logged), "A name is required.");
        var template = db.ReadPlanTemplates().Single(t => t.Name == "My week");
        Require(template.IsWeek && template.Foods.SequenceEqual([oats, oats, bowl])
            && template.MapTo(destination, MealPlanWeek.Containing(destination, destination.AddDays(1).DayOfWeek))
                .All(row => row.Day.DayOfWeek == (row.Meal == "Lunch" ? bowl.Day : oats.Day).DayOfWeek),
            "Templates retain servings, nutrition, recipe links and weekdays when the local week boundary changes.");
        var staleSource = db.PreviewPlanCopy(selected, destination, false);
        db.AddPlanToDiary(start, db.ReadMealPlan(start).Draft);
        Require(!db.TryApplyPlanCopy(staleSource) && db.ReadMealPlan(destination).Draft.Count == 0,
            "Logging the original drafts invalidates an open preview based on those drafts.");
        var staleDestination = db.PreviewPlanCopy(template, destination, false);
        db.Save(oats with { Day = destination });
        Require(!db.TryApplyPlanCopy(staleDestination), "A changed destination requires a fresh preview.");
        db.AppendMealDrafts([egg with { Day = destination }]);
        var noList = db.PreviewPlanCopy(template, destination, false);
        Require(noList is { Count: 2, Skipped: 1, Shopping: null } && noList.Days.Length == 2
            && noList.Days[0].Projection.Calories.Remaining == 325
            && noList.Days[0].Totals[1].Balance == "Partial data"
            && noList.Days[1].Added.Single() == bowl with { Day = destination.AddDays(6) }
            && noList.Days[0].Foods.Contains("Already there") && db.ReadMealPlan(destination).Draft.Count == 1,
            "Project existing foods and only new portions across the year boundary. A preview does not save drafts.");
        db.SaveTargetEdits(targets, targets with { Calories = 700 });
        Require(!db.TryApplyPlanCopy(noList), "Changed nutrition targets invalidate the reviewed totals.");
        var oldList = db.PreviewPlanCopy(template, destination, true);
        var manual = ShoppingItem.Manual("Napkins", new(1, "box"));
        Require(db.TrySaveShoppingItem(week, -1, null, manual) && !db.TryApplyPlanCopy(oldList),
            "Unreviewed shopping edits prevent saving a stale list.");
        var reviewed = db.PreviewPlanCopy(template, destination.AddDays(3), true);
        Require(reviewed.Shopping!.After.Contains(manual)
            && reviewed.Shopping.Changes().Count() == 3
            && reviewed.Shopping.Changes().Contains("+ Rice · 150 g")
            && reviewed.Shopping.After.Single(row => row.Name == "Rice").Amount == 150
            && reviewed.Shopping.After.Single(row => row.Name == "Oats").Amount == 50,
            "Shopping includes all destination drafts and recipe ingredients, excludes logged servings and keeps extras.");
        var rice = reviewed.Shopping.After.Single(row => row.Name == "Rice");
        var increase = new PlanShoppingUpdate([rice.Toggled, manual], [rice with { Amount = 250 }]);
        Require(increase.Changes().SequenceEqual(["Rice · 150 g → 250 g"])
            && increase.After.Count == increase.Before.Count && !increase.After.Single(item => !item.IsManual).IsDone,
            "A quantity change is visible even if the number of shopping items stays the same.");
        var removed = new PlanShoppingUpdate([rice, manual], []);
        Require(removed.Changes().SequenceEqual(["Remove Rice · 150 g"]) && removed.After.Single() == manual,
            "Removed plan items are visible in the preview and manual items stay on the list.");
        RunSql(path, """
            CREATE TRIGGER block_refresh BEFORE INSERT ON shopping_list_items
            BEGIN SELECT RAISE(ABORT, 'Test storage failure'); END;
            """);
        RequireThrows<SqliteException>(() => db.TryApplyPlanCopy(reviewed), "A failed shopping update must abort the copy.");
        RunSql(path, "DROP TRIGGER block_refresh;");
        Require(db.ReadMealPlan(destination).Draft.Count == 1 && db.ReadShoppingList(week).Items.SequenceEqual([manual])
            && db.TryApplyPlanCopy(reviewed) && !db.TryApplyPlanCopy(reviewed)
            && db.ReadMealPlan(destination).Draft.Count == 2 && db.ReadDay(destination).Count == 1
            && db.ReadShoppingList(week).Items.SequenceEqual(reviewed.Shopping.After) && !db.ReadShoppingList(week).PlanChanged,
            "Drafts and shopping commit together exactly once and leave the diary alone.");
        var duplicate = db.PreviewPlanCopy(template, destination, true);
        Require(duplicate is { Count: 0, Skipped: 3 } && !db.TryApplyPlanCopy(duplicate),
            "Repeated portions are matched once each across both drafts and diary entries.");
        var day = destination.AddDays(4);
        var copyDay = db.PreviewPlanCopy(logged, day, false);
        Require(db.TryApplyPlanCopy(copyDay) && db.ReadMealPlan(day).Draft.Single().Name == egg.Name
            && db.ReadDay(day).Count == 0 && db.ReadShoppingList(week).Items.SequenceEqual(reviewed.Shopping.After),
            "A logged meal can be planned on a different weekday without altering the shopping list.");

        using var archive = new MemoryStream();
        db.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "templates-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        var restoredWeek = restored.ReadPlanTemplates().Single(t => t.IsWeek);
        var oneMeal = restoredWeek.SelectMeals([new(start.AddDays(6), "Lunch")]);
        var next = restored.PreviewPlanCopy(oneMeal, destination.AddDays(7), false);
        Require(backup.Summary.PlanTemplates == 2 && restoredWeek.Foods.SequenceEqual(template.Foods)
            && next.Count == 1 && !restored.TryDeletePlanTemplate(oneMeal) && restored.TryDeletePlanTemplate(restoredWeek)
            && !restored.TryApplyPlanCopy(next) && restored.ReadPlanTemplates().Single().Name == "Dinner"
            && restored.ReadMealPlan(destination).Draft.Count == 2,
            "Android backup restores reusable meals. Removing a template invalidates a preview and keeps all drafts.");
        RunSql(path, "UPDATE plan_template_foods SET position = 99 WHERE position = 0;");
        using var malformed = new MemoryStream();
        db.ExportBackup(malformed, folder, DateTimeOffset.UtcNow);
        malformed.Position = 0;
        RequireThrows<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(malformed, folder),
            "A broken template must fail before a backup can replace a diary.");
        Console.WriteLine("Android plan templates passed for selected meals, dates, duplicates, rollback, shopping and restore.");
    }

    private static async Task CheckPantryCookingAsync(string folder)
    {
        string path = Path.Combine(folder, "cooking.sqlite");
        var db = new DiaryStore(path);
        var day = new DateOnly(2026, 12, 31);
        var week = MealPlanWeek.Containing(day);
        PantryItem Batch(string name, double amount, string unit, PantryLocation where, int? offset = null) =>
            new(Guid.NewGuid().ToString("N"), name, amount, unit, where,
                BestBefore: offset is int days ? day.AddDays(days) : null);
        var oldest = Batch("Oats", 25, "g", PantryLocation.Freezer, 0);
        var next = Batch("OATS", 0.1, "kg", PantryLocation.Fridge, 3) with { LowAt = 0.05 };
        var undated = Batch("Oats", 100, "g", PantryLocation.Cupboard);
        var expired = Batch("Oats", 500, "g", PantryLocation.Cupboard, -1);
        var milk = Batch("Milk", 0.3, "L", PantryLocation.Fridge);
        var wrongUnit = Batch("Tea", 2, "cups", PantryLocation.Cupboard);
        var shortItem = Batch("Egg", 1, "each", PantryLocation.Fridge);
        var pastOnly = Batch("Apple", 200, "g", PantryLocation.Cupboard, -1);
        foreach (var batch in new[] { expired, undated, oldest, next, milk, wrongUnit, shortItem, pastOnly })
            Require(db.TrySavePantryItem(null, batch), "Seed a cooking batch.");
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Oat bowls", 2, 400,
        [
            new("Oats", 100, null, 43, new Nutrition(100, 2, 4, 1)),
            new("oats", 1, "scoop", null, new Nutrition(50, 1, 2, 0)
                { Details = new NutritionDetails { ServingMeasurements = new(50, null) } }),
            new("Milk", 200, "mL", null, default),
            new("Tea", 2, "bags", null, default),
            new("Apple", 100, null, null, default),
            new("Egg", 4, "each", null, default),
            new("Banana", 1, "each", null, default)
        ]);
        db.SaveRecipe(recipe, editing: false);
        var portion = recipe.ForPlannedMeal(day, "Lunch", recipe.BatchNutrition, 1)!;
        db.AppendMealDrafts([portion]);
        db.Save(portion with { Meal = "Dinner" });
        var originalList = db.ReadShoppingList(week).Items;
        var original = db.ReadPantry();
        RunSql(path, "DROP TABLE pantry_last_cook; PRAGMA user_version = 31;");
        using (var legacy = new MemoryStream())
        {
            using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(file, legacy, DateTimeOffset.UtcNow);
            legacy.Position = 0;
            using var prior = DiaryStore.PrepareAndroidBackup(legacy, folder);
            var old = new DiaryStore(Path.Combine(folder, "cooking-legacy.sqlite"));
            old.RestoreAndroidBackup(prior, folder, saveRecovery: null);
            Require(!prior.Summary.HasPantryCook && old.ReadPantryWithLastCook().LastCook is null
                && old.ReadPantry().SequenceEqual(original), "The v0.7.70 Android backup predates cooking receipts.");
        }
        PantryCookPreview Review(double servings)
        {
            var (recipes, stock, _) = db.ReadPantryRecipes(day);
            return PantryCookPreview.Create(recipes.Single(), servings, day, stock);
        }
        var one = Review(1);
        int oatsIndex = Array.FindIndex(one.Ingredients, row => row.Check.Name == "Oats");
        int milkIndex = Array.FindIndex(one.Ingredients, row => row.Check.Name == "Milk");
        int eggIndex = Array.FindIndex(one.Ingredients, row => row.Check.Name == "Egg");
        var oats = one.Ingredients[oatsIndex];
        Require(oats.Check.Required == 75 && oats.Uses.SequenceEqual([new PantryUse(oldest, 0), new PantryUse(next, 0.05)])
            && oats.Uses[1].Warning == "Low stock" && one.Ingredients[milkIndex].Uses.Single() == new PantryUse(milk, 0.2)
            && Review(2).Ingredients.Single(i => i.Check.Name == "Oats").Uses.Last() == new PantryUse(undated, 75)
            && Review(0.5).Ingredients.Single(i => i.Check.Name == "Milk").Uses.Single().Remaining == 0.25,
            "Pool repeated ingredients and serving weights, use earliest dates first, and preserve native quantities.");
        Require(one.Ingredients.Count(i => i.CanUse) == 3 && one.Ingredients[eggIndex].Check.Missing == 1
            && one.Ingredients[eggIndex].Uses.Single().Remaining == 0
            && one.Ingredients.Where(i => i.Check.Name is "Apple" or "Tea" or "Banana").All(i => !i.CanUse)
            && db.ReadPantry().SequenceEqual(original) && db.ReadPantryWithLastCook().LastCook is null,
            "Review leaves stock intact. Past dates, incompatible units and missing items cannot be deducted.");
        RequireThrows<ArgumentOutOfRangeException>(() => Review(0), "Reject an invalid serving count.");
        int[] selected = [oatsIndex, milkIndex];
        Require(db.TryCookRecipe(one, [], day) is null && db.TryCookRecipe(one, [oatsIndex, oatsIndex], day) is null
            && db.TryCookRecipe(one, [Array.FindIndex(one.Ingredients, i => !i.CanUse)], day) is null
            && db.TryCookRecipe(one, selected, day.AddDays(1)) is null, "Empty, repeated, uncertain and stale selections cannot cook.");
        db.SaveRecipe(recipe with { Name = "Changed" }, editing: true);
        Require(db.TryCookRecipe(one, selected, day) is null, "A changed recipe requires a new review.");
        db.SaveRecipe(recipe, editing: true);
        var moved = oldest with { Location = PantryLocation.Other };
        Require(db.TrySavePantryItem(oldest, moved) && db.TryCookRecipe(one, selected, day) is null
            && db.TrySavePantryItem(moved, oldest), "A batch move invalidates a preview even when totals match.");
        RunSql(path, """
            CREATE TRIGGER fail_cook BEFORE UPDATE OF amount ON pantry_items
            WHEN NEW.unit='L' BEGIN SELECT RAISE(ABORT, 'Test failure'); END;
            """);
        RequireThrows<SqliteException>(() => db.TryCookRecipe(one, selected, day), "A failed batch update aborts cooking.");
        RunSql(path, "DROP TRIGGER fail_cook;");
        Require(db.ReadPantry().SequenceEqual(original) && db.ReadPantryWithLastCook().LastCook is null,
            "A failed deduction leaves neither a partial receipt nor a changed batch.");
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Task.Run(() => db.TryCookRecipe(one, selected, day))));
        var cooked = outcomes.Single(result => result is not null)!;
        var pantry = db.ReadPantry();
        Require(cooked.Uses.Length == 3 && cooked.MatchesStock(pantry) && pantry.Contains(expired)
            && pantry.Contains(undated) && pantry.Contains(shortItem) && pantry.Contains(oldest with { Amount = 0 })
            && db.ReadMealPlan(day) is { Draft.Count: 1, Logged.Count: 1 }
            && db.ReadShoppingList(week).Items.SequenceEqual(originalList),
            "Concurrent confirmation deducts once and never logs, moves drafts, shops, or consumes skipped stock.");
        using var archive = new MemoryStream();
        db.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "cooking-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        var reloaded = restored.ReadPantryWithLastCook();
        Require(backup.Summary.HasPantryCook && reloaded.Items.SequenceEqual(pantry)
            && reloaded.LastCook?.Id == cooked.Id && restored.TryUndoCook(reloaded.LastCook)
            && !restored.TryUndoCook(cooked) && restored.ReadPantry().SequenceEqual(original),
            "A restored cook can be undone exactly once, including empty batches.");
        var partial = db.TryCookRecipe(Review(1), [eggIndex], day)!;
        Require(partial.Uses.Single().Before == shortItem && !db.TryUndoCook(cooked)
            && db.ReadPantry().Contains(shortItem with { Amount = 0 }), "Opt in to available stock only and replace the last undo.");
        Require(db.TrySavePantryItem(undated, undated with { Amount = 99 })
            && db.ReadPantryWithLastCook().LastCook?.Id == partial.Id
            && db.TrySavePantryItem(shortItem with { Amount = 0 }, shortItem with { Amount = 9 })
            && !db.TryUndoCook(partial) && db.ReadPantryWithLastCook().LastCook is null,
            "An unrelated edit keeps the undo. A restock retires it and cannot be overwritten.");
        Require(db.TryCookRecipe(Review(1), [milkIndex], day) is not null, "Prepare an invalid backup fixture.");
        RunSql(path, "UPDATE pantry_last_cook SET remaining = 0;");
        using var invalid = new MemoryStream();
        db.ExportBackup(invalid, folder, DateTimeOffset.UtcNow);
        invalid.Position = 0;
        RequireThrows<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(invalid, folder),
            "A receipt that disagrees with backup stock is rejected before restore.");
        Console.WriteLine("Android recipe cooking passed for dates, selection, conversion, rollback, retries, undo and restore.");
    }

    private static async Task CheckLeftoversAsync(string folder)
    {
        string path = Path.Combine(folder, "leftovers.sqlite");
        var db = new DiaryStore(path);
        var day = new DateOnly(2026, 12, 30);
        var tomorrow = day.AddDays(1);
        var food = new Nutrition(600, 30, null, 12)
        {
            Details = new NutritionDetails { Sodium = 300, VitaminC = 60, Iron = 0 }
        };
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Red lentils", 3, 600,
            [new RecipeIngredient("Lentils", 150, null, null, food)]);
        var stock = new PantryItem(Guid.NewGuid().ToString("N"), "Lentils", 400, "g", PantryLocation.Cupboard);
        Require(db.TrySavePantryItem(null, stock), "Seed the stock for a prepared recipe.");
        db.SaveRecipe(recipe, editing: false);
        PantryCookPreview Review()
        {
            var (recipes, inventory, _) = db.ReadPantryRecipes(day);
            return PantryCookPreview.Create(recipes.Single(), 3, day, inventory);
        }
        var oldCook = db.TryCookRecipe(Review(), [0], day)!;
        RunSql(path, "DROP TABLE leftovers; PRAGMA user_version = 32;");
        using (var legacy = new MemoryStream())
        {
            using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(file, legacy, DateTimeOffset.UtcNow);
            legacy.Position = 0;
            using var prior = DiaryStore.PrepareAndroidBackup(legacy, folder);
            var old = new DiaryStore(Path.Combine(folder, "leftovers-legacy.sqlite"));
            old.RestoreAndroidBackup(prior, folder, saveRecovery: null);
            Require(prior.Summary is { HasPantryCook: true, Leftovers: 0 } && old.ReadLeftovers().Count == 0
                && old.TryUndoCook(oldCook) && old.ReadPantry().Single() == stock,
                "A v0.7.71 backup has no prepared batches and keeps its stock undo.");
        }
        Require(db.ReadLeftovers().Count == 0 && db.TryUndoCook(oldCook), "In-place migration keeps existing cook history.");
        var request = new LeftoverRequest(2.5, PantryLocation.Fridge, tomorrow);
        var before = Review();
        Require(new[] { 0, -1, 4, double.NaN, double.PositiveInfinity }.All(value =>
                db.TryCookRecipe(before, [0], day, request with { Servings = value }) is null)
            && db.TryCookRecipe(before, [0], day, request with { BestBefore = day.AddDays(-1) }) is null
            && db.ReadPantry().Single() == stock && db.ReadLeftovers().Count == 0,
            "Invalid saved portions or dates must not deduct ingredients.");
        RunSql(path, "CREATE TRIGGER stop_stock BEFORE UPDATE ON pantry_items BEGIN SELECT RAISE(ABORT, 'Test'); END;");
        RequireThrows<SqliteException>(() => db.TryCookRecipe(before, [0], day, request), "Reject a failed stock update.");
        RunSql(path, "DROP TRIGGER stop_stock;");
        Require(db.ReadLeftovers().Count == 0, "A failed cook must not create a leftover batch.");
        var receipt = db.TryCookRecipe(before, [0], day, request)!;
        var batch = receipt.Leftovers!;
        var after = stock with { Amount = 250 };
        Require(db.ReadPantry().Single() == after && db.ReadDay(day).Count == 0
            && db.ReadLeftovers().Single() == batch && batch.Saved == 2.5 && batch.Measurements.Weight == 200
            && !db.TryUseLeftovers(batch, 501, PortionUnit.Grams, (day, "Lunch"))
            && !db.TryUseLeftovers(batch, 0, PortionUnit.Servings, null)
            && !db.TryUseLeftovers(batch, 1, PortionUnit.Servings, (day, "   ")),
            "Only explicitly saved servings appear. Empty, oversized and unassigned diary portions are invalid.");
        var separate = new LeftoverRequest(1, PantryLocation.Freezer, null);
        var second = db.TryCookRecipe(Review(), [], day, separate)!.Leftovers!;
        Require(db.TryCookRecipe(Review(), [], day, separate) is null && db.ReadLeftovers().SequenceEqual([batch, second])
            && db.ReadPantryWithLastCook().LastCook?.Leftovers == batch && db.ReadPantry().Single() == after,
            "An already prepared meal saves once, sorts after dated batches and leaves the last cook alone.");
        using (var archive = new MemoryStream())
        {
            db.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
            archive.Position = 0;
            using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
            var restored = new DiaryStore(Path.Combine(folder, "leftovers-restored.sqlite"));
            restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
            Require(backup.Summary.Leftovers == 2 && restored.ReadLeftovers().SequenceEqual([batch, second])
                && restored.TryUndoCook(receipt) && restored.ReadLeftovers().Single() == second
                && restored.ReadPantry().Single() == stock, "Undo after restore removes only the linked output.");
        }
        Require(db.TryMoveLeftovers(batch, PantryLocation.Freezer, null) && !db.TryUndoCook(receipt)
            && !db.TryUseLeftovers(batch, 1, PortionUnit.Servings, null), "Stale storage and undo previews must be rejected.");
        batch = db.ReadLeftovers().Single(item => item.Id == batch.Id);
        Require(batch.Location == PantryLocation.Freezer && batch.BestBefore is null, "Moving a batch can clear a date.");
        db.SaveRecipe(recipe with { Name = "Changed", Servings = 6, CookedGrams = null }, editing: true);
        var unweighed = db.TryCookRecipe(Review(), [], day, new(0.3, PantryLocation.Fridge, null))!.Leftovers!;
        db.DeleteRecipe(db.ReadRecipes().Single());
        Require(unweighed.Portion(1, PortionUnit.Grams) is null && db.TryUseLeftovers(unweighed, 0.1, PortionUnit.Servings, null)
            && db.TryUseLeftovers(db.ReadLeftovers().Single(b => b.Id == unweighed.Id), 0.2, PortionUnit.Servings, null)
            && db.ReadLeftovers().Count == 2 && db.ReadDay(day).Count == 0 && db.ReadPantryWithLastCook().LastCook is not null,
            "Fractional use elsewhere finishes an unweighed batch without affecting a different cook.");
        RunSql(path, "CREATE TRIGGER stop_log BEFORE INSERT ON entries BEGIN SELECT RAISE(ABORT, 'Test'); END;");
        RequireThrows<SqliteException>(() => db.TryUseLeftovers(batch, 100, PortionUnit.Grams, (tomorrow, "Lunch")),
            "Reject a failed diary write.");
        RunSql(path, "DROP TRIGGER stop_log;");
        Require(db.ReadLeftovers().Contains(batch) && db.ReadPantryWithLastCook().LastCook?.Leftovers == batch,
            "Failure to log preserves both the prepared portion and undo.");
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            db.TryUseLeftovers(batch, 100, PortionUnit.Grams, (tomorrow, "Lunch")))));
        var logged = db.ReadDay(tomorrow).Single();
        var left = db.ReadLeftovers().Single(item => item.Id == batch.Id);
        Require(outcomes.Count(result => result) == 1 && left.Remaining == 2 && logged is
            { Name: "Red lentils", Grams: 100, Meal: "Lunch", HasRecipe: false, Nutrition: { Calories: 100, Protein: 5,
              Carbs: null, Fat: 2, Details: { Sodium: 50, Iron: 0, VitaminC: 10 } } }
            && !db.TryUndoCook(receipt) && db.ReadPantryWithLastCook().LastCook is null && db.ReadPantry().Single() == after,
            "Simultaneous log attempts use one original portion, keep unknowns and zeroes, and retire only its cook.");
        Require(db.TryUseLeftovers(left, 2, PortionUnit.Servings, (day, "Dinner"))
            && db.ReadDay(day).Single() is { Quantity: 2, Grams: null, Nutrition.Calories: 400 }
            && db.ReadLeftovers().Single() == second && db.ReadPantry().Single() == after
            && db.ReadMealPlan(day).Draft.Count == 0 && db.ReadShoppingList(MealPlanWeek.Containing(day)).Items.Count == 0,
            "Finishing a batch logs its remaining servings without a pantry deduction, draft or shopping item.");
        RunSql(path, "UPDATE leftovers SET calories = 'bad';");
        using var invalid = new MemoryStream();
        db.ExportBackup(invalid, folder, DateTimeOffset.UtcNow);
        invalid.Position = 0;
        RequireThrows<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(invalid, folder),
            "Invalid leftover nutrition must be caught during backup preview.");
        Console.WriteLine("Android leftovers passed for serving and gram portions, snapshots, stale writes, undo, migration and restore.");
    }

    private static async Task CheckLeftoverPlansAsync(string folder)
    {
        string path = Path.Combine(folder, "reserved.sqlite");
        var db = new DiaryStore(path);
        var day = new DateOnly(2027, 1, 6);
        var next = day.AddDays(1);
        var week = MealPlanWeek.Containing(day);
        var stock = new PantryItem(Guid.NewGuid().ToString("N"), "Rice", 500, "g", PantryLocation.Cupboard);
        Require(db.TrySavePantryItem(null, stock), "Prepare rice stock.");
        var rice = new Nutrition(800, 16, 140, null) { Details = new NutritionDetails { Potassium = 240 } };
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Pilaf", 4, 800,
            [new RecipeIngredient("Rice", 200, null, null, rice)]);
        db.SaveRecipe(recipe, editing: false);
        PantryCookPreview Review()
        {
            var (recipes, pantry, _) = db.ReadPantryRecipes(day);
            return PantryCookPreview.Create(recipes.Single(), 4, day, pantry);
        }
        var cook = db.TryCookRecipe(Review(), [0], day, new(4, PantryLocation.Fridge, next))!;
        var batch = cook.Leftovers!;
        LeftoverBatch Current() => db.ReadLeftover(batch.Id)!;
        var fruit = new DiaryEntry(0, day, "Dinner", "Apple", 100, null, new Nutrition(50, 1, 15, 0));
        db.AppendMealDrafts([fruit]);
        var before = db.ReadShoppingList(week).Items;
        RunSql(path, """
            DROP INDEX planned_leftovers;
            ALTER TABLE planned_entries DROP COLUMN leftover_id;
            PRAGMA user_version = 33;
            """);
        using (var legacy = new MemoryStream())
        {
            using (var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(source, legacy, DateTimeOffset.UtcNow);
            legacy.Position = 0;
            using var prior = DiaryStore.PrepareAndroidBackup(legacy, folder);
            var old = new DiaryStore(Path.Combine(folder, "reserved-legacy.sqlite"));
            old.RestoreAndroidBackup(prior, folder, saveRecovery: null);
            Require(prior.Summary is { Leftovers: 1, PlannedLeftovers: 0, HasPantryCook: true }
                && old.ReadLeftovers().Single() == batch && !old.ReadMealPlan(day).Draft.Single().HasLeftover
                && old.TryUndoCook(cook), "Restore unlinked drafts and batches from v0.7.72.");
        }
        Require(Current() == batch && db.ReadMealPlan(day).Draft.Single().Name == fruit.Name
            && !db.TryPlanLeftovers(batch, 0, PortionUnit.Servings, day, "Lunch")
            && !db.TryPlanLeftovers(batch, 801, PortionUnit.Grams, day, "Lunch")
            && !db.TryPlanLeftovers(batch, 1, PortionUnit.Servings, day, "  "), "Upgrade and reject invalid plans.");
        var attempts = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Task.Run(() => db.TryPlanLeftovers(batch, 100, PortionUnit.Grams, day, "Lunch"))));
        var lunch = db.ReadMealPlan(day).Draft.Single(entry => entry.HasLeftover);
        var reserved = Current();
        var protectedCook = db.ReadPantryWithLastCook().LastCook!;
        Require(attempts.Count(ok => ok) == 1 && reserved is { Available: 3.5, Remaining: 4, PlanCount: 1 }
            && lunch is { Grams: 100, Nutrition: { Calories: 100, Fat: null, Details.Potassium: 30 } }
            && db.ReadMealPlan(day).Project().Calories.Logged.Subtotal == 150 && db.ReadDay(day).Count == 0
            && db.ReadPantry().Single().Amount == 300 && protectedCook.UndoBlocked
            && !db.TryUndoCook(protectedCook) && !db.TryUndoCook(cook) && !db.TryUseLeftovers(reserved, 4, PortionUnit.Servings, null)
            && !db.TryPlanLeftovers(reserved, 701, PortionUnit.Grams, next, "Dinner")
            && !db.ReadShoppingList(week).PlanChanged && db.ReadShoppingList(week, refresh: true).Items.SequenceEqual(before),
            "Two taps reserve one portion. Protect stock and undo, count projected nutrition and skip reserved groceries.");
        Require(db.TryMoveMealDraft(lunch, next, "Dinner") && !db.TryReleaseLeftovers(lunch)
            && !db.TryPlanLeftovers(reserved, 2, PortionUnit.Servings, day, "Lunch", lunch),
            "A moved reservation cannot be released or edited using its previous state.");
        var moved = db.ReadMealPlan(next).Draft.Single();
        Require(db.TryPlanLeftovers(Current(), 4, PortionUnit.Servings, day, "Lunch", moved)
            && Current() is { Available: 0, Reserved: 4 } && !db.TryUseLeftovers(Current(), 0.1, PortionUnit.Servings, null)
            && db.ReadMealPlan(next).Draft.Count == 0 && db.TryReleaseLeftovers(db.ReadMealPlan(day).Draft.Single(f => f.HasLeftover))
            && db.ReadPantryWithLastCook().LastCook is { UndoBlocked: false } && Current() == batch,
            "Edit can use its own reservation. Releasing frees the whole amount and leaves untouched cooks undoable.");

        Require(db.TryPlanLeftovers(Current(), 1.5, PortionUnit.Servings, day, "Lunch")
            && db.TryPlanLeftovers(Current(), 100, PortionUnit.Grams, day, "Dinner")
            && db.TryPlanLeftovers(Current(), 1, PortionUnit.Servings, next, "Lunch")
            && Current() is { Remaining: 4, Available: 1, Reserved: 3, PlanCount: 3 },
            "One cooked batch can supply two meals today and another tomorrow.");
        var sourcePlan = db.ReadPlanSource(next, false, PlanOrigin.Drafts);
        db.SavePlanTemplate("Pilaf lunch", sourcePlan);
        var template = db.ReadPlanTemplates().Single();
        var copy = db.PreviewPlanCopy(sourcePlan, next.AddDays(7), true);
        Require(!template.Foods.Single().HasLeftover && db.PreviewPlanCopy(template, next, false).Count == 0
            && !copy.Days.Single().Added.Single().HasLeftover && db.TryApplyPlanCopy(copy)
            && !db.ReadMealPlan(next.AddDays(7)).Draft.Single().HasLeftover && Current().Reserved == 3,
            "Plan copies and templates preserve nutrition without taking additional portions.");
        using (var archive = new MemoryStream())
        {
            db.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
            archive.Position = 0;
            using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
            var restored = new DiaryStore(Path.Combine(folder, "reserved-restored.sqlite"));
            restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
            Require(backup.Summary is { PlannedLeftovers: 3, HasPantryCook: false }
                && restored.ReadLeftovers().Single() == Current() && restored.ReadMealPlan(day).Draft.SequenceEqual(db.ReadMealPlan(day).Draft)
                && restored.AddPlanToDiary(next, restored.ReadMealPlan(next).Draft) == 1
                && restored.ReadLeftovers().Single() is { Remaining: 3, Reserved: 2, Available: 1 },
                "Restored reservations stay linked even when logging days out of order.");

            var outgoing = restored.ReadDiaryTransfer(day, day, includeDiary: false, includeMealDrafts: true);
            var sent = outgoing.MealDrafts.Single().Draft;
            var pilaf = sent.Foods.Single(item => item.Meal == "Lunch");
            var revised = sent with { Foods = [pilaf, pilaf] };
            using var incoming = WindowsBackup.FromDiaryTransfer(outgoing with { MealDrafts = [new(Guid.NewGuid(), revised)] });
            var changes = restored.PreviewImport(incoming).MealDraftChanges;
            var choices = changes.ToDictionary(item => item.Day, item => new CalorieContext.Core.MealDraftChoice(item, true));
            var applied = restored.Import(incoming, useTargets: false, sections: WindowsImportSections.MealDrafts,
                mealDraftChoices: choices);
            Require(applied.MealDrafts.Updated == 1 && restored.ReadMealPlan(day).Draft is
                [{ HasLeftover: true, Quantity: 1.5 }, { HasLeftover: false, Quantity: 1.5 }]
                && restored.ReadLeftovers().Single() is { Remaining: 3, Reserved: 1.5, PlanCount: 1 },
                "An accepted Windows draft keeps one exact local match, releases a removed meal and never doubles a reservation.");
        }
        var reviewed = db.ReadMealPlan(day).Draft;
        RunSql(path, "CREATE TRIGGER fail_use BEFORE UPDATE ON leftovers BEGIN SELECT RAISE(ABORT, 'Test'); END;");
        RequireThrows<SqliteException>(() => db.AddPlanToDiary(day, reviewed), "A failed deduction must abort the entire log.");
        RunSql(path, "DROP TRIGGER fail_use;");
        Require(db.ReadMealPlan(day).Draft.SequenceEqual(reviewed) && db.ReadDay(day).Count == 0
            && Current() is { Remaining: 4, Reserved: 3 } && db.ReadPantryWithLastCook().LastCook is not null,
            "Ordinary foods, reservations and pantry history survive a failed diary write.");
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => db.AddPlanToDiary(day, reviewed))));
        Require(results.Sum() == 3 && db.ReadDay(day).All(f => !f.HasLeftover)
            && db.ReadDay(day).Sum(f => f.Nutrition.Calories) == 450 && db.ReadPantry().Single().Amount == 300
            && Current() is { Remaining: 2, Reserved: 1, Available: 1 } && db.ReadPantryWithLastCook().LastCook is null
            && db.TryUseLeftovers(Current(), 200, PortionUnit.Grams, null) && Current() is { Remaining: 1, Available: 0 }
            && db.AddPlanToDiary(next, db.ReadMealPlan(next).Draft) == 1 && db.ReadLeftovers().Count == 0
            && db.ReadDay(next).Single().Nutrition.Calories == 200,
            "Logging a day consumes each reserved serving once. Direct use protects later meals. Final logging retires the batch.");
        var other = db.TryCookRecipe(Review(), [], day, new(1, PantryLocation.Freezer, null))!.Leftovers!;
        Require(db.TryPlanLeftovers(other, 1, PortionUnit.Servings, next, "Dinner"), "Seed a corrupt reservation.");
        RunSql(path, "UPDATE planned_entries SET quantity=2 WHERE leftover_id IS NOT NULL;");
        using var damaged = new MemoryStream();
        db.ExportBackup(damaged, folder, DateTimeOffset.UtcNow);
        damaged.Position = 0;
        RequireThrows<InvalidDataException>(() => DiaryStore.PrepareAndroidBackup(damaged, folder),
            "An inconsistent portion must fail preview before a restore.");
        Console.WriteLine("Android planned leftovers passed for migration, projections, reservations, shopping, copies, logging, rollback and restore.");
    }

    private static void RequireThrows<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
