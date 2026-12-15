using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static partial class MobileMealPlanChecks
{
    private static async Task CheckDashboardMealsAsync(string folder)
    {
        var path = Path.Combine(folder, "dashboard.sqlite");
        var db = new DiaryStore(path);
        var day = new DateOnly(2027, 1, 6);
        var tomorrow = day.AddDays(1);
        var stock = new PantryItem(Guid.NewGuid().ToString("N"), "Rice", 500, "g", PantryLocation.Cupboard);
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Pilaf", 4, 800,
            [new RecipeIngredient("Rice", 200, null, null, new Nutrition(800, 16, 140, 8))]);
        Require(db.TrySavePantryItem(null, stock), "Seed Dashboard pantry.");
        db.SaveRecipe(recipe, editing: false);
        var (_, pantry, _) = db.ReadPantryRecipes(day);
        var cook = db.TryCookRecipe(PantryCookPreview.Create(recipe, 4, day, pantry), [0], day,
            new(4, PantryLocation.Fridge, tomorrow))!;
        LeftoverBatch Batch() => db.ReadLeftover(cook.Leftovers!.Id)!;
        Require(db.TryPlanLeftovers(Batch(), 1, PortionUnit.Servings, day, "Lunch")
            && db.TryPlanLeftovers(Batch(), 2, PortionUnit.Servings, day, "Dinner"), "Reserve lunch and dinner.");
        DailyOverview Dashboard() => db.ReadDailyOverview(day, day);
        IReadOnlyList<DiaryEntry> Foods(string name) => Dashboard().Food.Meals.Single(m => m.Name == name).Draft;
        var before = Dashboard();
        Require(db.ReadMealIdeas(day, day).Ideas[0] is { Batch.Available: 1, Preview.Portion.Calories: 200 }
            && db.ReadMealIdeas(day, tomorrow.AddDays(1)).Ideas.All(i => i.Batch == null)
            && db.ReadKitchenDates(day).Single().Batch?.Reserved == 3,
            "Use only unreserved servings in ideas, retain reservations in date review and exclude past dates.");
        Require(before.Streak?.Current == 0 && before.Food.Calories.Logged.EntryCount == 0 &&
            before.Projection?.Calories.Logged.Subtotal == 600 && Batch() is { Remaining: 4, Reserved: 3 },
            "A plan never adds calories or a streak to the consumed view.");
        var stale = Foods("Lunch");
        var apple = new DiaryEntry(0, day, "Lunch", "Apple", 100, null, new Nutrition(50, 1, 15, 0));
        db.AppendMealDrafts([apple, apple with { Meal = "Pre-run" }]);
        RequireThrows<InvalidOperationException>(() => db.FinishPlannedMeal(day, "Lunch", stale, true),
            "Do not log a changed lunch.");
        Require(!db.TryMovePlannedMeal(stale, tomorrow, "Snacks") && Foods("Pre-run").Count == 1,
            "Reject stale moves and surface nonstandard meal names.");
        var lunch = Foods("Lunch");
        var dinner = Foods("Dinner");
        RunSql(path, "CREATE TRIGGER prevent_skip BEFORE DELETE ON planned_entries BEGIN SELECT RAISE(ABORT, 'test'); END;");
        RequireThrows<SqliteException>(() => db.FinishPlannedMeal(day, "Lunch", lunch, true), "Roll back a failed meal log.");
        RunSql(path, "DROP TRIGGER prevent_skip;");
        Require(db.ReadDay(day).Count == 0 && Foods("Lunch").SequenceEqual(lunch) && Batch().Reserved == 3,
            "A failed log changes neither ledger nor reservations.");
        var logs = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Task.Run(() => db.FinishPlannedMeal(day, "Lunch", lunch, true))));
        var after = Dashboard();
        Require(logs.Order().SequenceEqual([0, 2]) && after.Streak?.Current == 1 &&
            after.Food.Calories.Logged.Subtotal == 250 && after.Projection?.Calories.Logged.Subtotal == 700
            && Foods("Dinner").SequenceEqual(dinner) && Batch() is { Remaining: 3, Reserved: 2 }
            && db.ReadPantry().Single().Amount == 300, "Log lunch exactly once and preserve dinner and stock.");
        var transfer = db.ReadDiaryTransfer(day, day, includeDiary: false, includeMealDrafts: true);
        Require(transfer.MealDrafts.Single().Draft.Foods.Select(f => f.Meal).Order().SequenceEqual(["Dinner", "Pre-run"]),
            "A partial day remains a draft for transfer.");
        using var backup = new MemoryStream();
        db.ExportBackup(backup, folder, DateTimeOffset.UtcNow);
        backup.Position = 0;
        using var preview = DiaryStore.PrepareAndroidBackup(backup, folder);
        var copy = new DiaryStore(Path.Combine(folder, "dashboard-copy.sqlite"));
        copy.RestoreAndroidBackup(preview, folder, saveRecovery: null);
        Require(copy.ReadDailyOverview(day, day).Projection?.Calories.Logged.Subtotal == 700 &&
            copy.ReadLeftovers().Single().Reserved == 2, "Backup restores both views and remaining links.");
        Require(db.TryMovePlannedMeal(dinner, tomorrow, "Breakfast") && Batch().Reserved == 2 &&
            db.FinishPlannedMeal(day, "Pre-run", Foods("Pre-run"), false) == 1 && Dashboard().Projection is null,
            "Move and skip affect only the selected meal.");
        var moved = db.ReadMealPlan(tomorrow).Draft;
        Require(db.TryPlanLeftovers(Batch(), 1, PortionUnit.Servings, tomorrow, "Lunch")
            && db.ReadMealIdeas(day, tomorrow).Ideas.All(i => i.Batch == null),
            "Fully reserved prepared stock cannot be suggested.");
        db.FinishPlannedMeal(tomorrow, "Lunch", db.ReadMealPlan(tomorrow).Draft.Where(f => f.Meal == "Lunch").ToArray(), false);
        Require(moved is [{ HasLeftover: true, Meal: "Breakfast" }] &&
            db.FinishPlannedMeal(tomorrow, "Breakfast", moved, false) == 1 && db.ReadDay(tomorrow).Count == 0
            && Batch() is { Remaining: 3, Reserved: 0 }, "Skipping releases a reservation without consuming it.");
        Console.WriteLine("Android Dashboard passed for projections, concurrency, rollback, reservations, moves, skips, backup and transfer.");
    }

    private static void CheckKitchenIdeas(string folder)
    {
        var db = new DiaryStore(Path.Combine(folder, "suggestions.sqlite"));
        var day = new DateOnly(2027, 2, 1);
        PantryItem Stock(string name, double amount, int offset) =>
            new(Guid.NewGuid().ToString("N"), name, amount, "g", PantryLocation.Fridge, null, day.AddDays(offset));
        var items = new[] { Stock("Rice", 300, 1), Stock("Oil", 9, 3), Stock("Milk", 10, -1),
            Stock("Empty", 0, 0), Stock("Flour", 80, 7), Stock("Carrots", 60, 8) };
        foreach (var item in items)
            Require(db.TrySavePantryItem(null, item), "Save dated pantry stock.");
        var rows = db.ReadKitchenDates(day);
        Require(rows.Select(r => r.Name).SequenceEqual(["Milk", "Rice", "Oil", "Flour"])
            && KitchenDate.ReminderCount(rows, day) == 2, "Show past and seven-day dates, remind only for in-stock days zero to three.");
        RecipeIngredient Ingredient(string name) => new(name, 30, null, null, new Nutrition(120, 4, 15, 1));
        void RecipeFor(string name, params string[] ingredients) => db.SaveRecipe(
            new Recipe(Guid.NewGuid().ToString("N"), name, 1, null, ingredients.Select(Ingredient).ToArray()), editing: false);
        RecipeFor("Mixed", "Rice", "Oil");
        RecipeFor("Porridge", "Rice");
        RecipeFor("Toast", "Flour");
        RecipeFor("Unavailable", "Milk");
        db.SaveTargetEdits(default, new DiaryTargets(200, null, null, null));
        var ideas = db.ReadMealIdeas(day, day).Ideas;
        var later = db.ReadPantryRecipes(day, day.AddDays(4));
        Require(!later.Stock.Match(later.Recipes.Single(r => r.Name == "Porridge"), 1).Ready
            && PantryRecipeIndex.StockDate(day, day.AddDays(-1)) == day,
            "The opened recipe and suggestions use the same stock date for future plans.");
        Require(ideas.Select(i => i.Name).SequenceEqual(["Porridge", "Toast", "Mixed"])
            && ideas[0].Preview.FitsCalories && !ideas[^1].Ready && !ideas[^1].Preview.FitsCalories,
            "Rank recipes by readiness and dates and show calorie fit and one shortage.");
        db.AppendMealDrafts([new DiaryEntry(0, day, "Lunch", "Bread", 40, null, new Nutrition(105, null, null, null))]);
        Require(!db.ReadMealIdeas(day, day).Ideas[0].Preview.FitsCalories
            && db.ReadMealIdeas(day, day.AddDays(4)).Ideas is [{ Name: "Toast" }]
            && db.ReadPantry().Count == 6 && db.ReadDay(day).Count == 0,
            "Plans affect fit, later dates exclude old batches and preview changes no stock.");
        Console.WriteLine("Android pantry reminders and meal ideas passed for eligibility, future dates, ranking and portions.");
    }

    private static void CheckPlanAdvisor(string folder)
    {
        var db = new DiaryStore(Path.Combine(folder, "advice.sqlite"));
        var day = new DateOnly(2027, 2, 8);
        var meal = new DiaryEntry(0, day, "Lunch", "Soup", 200, null, new Nutrition(150, 8, 21, 4)
            { Details = new NutritionDetails { Sodium = 200, Potassium = 150 } });
        db.Save(meal);
        db.AppendMealDrafts([meal, meal with { Meal = "Dinner", Name = "Salad", Nutrition = new Nutrition(100, 2, 12, 3) }]);
        Require(db.ReadReviewedPlan(day).Review.Report.Length == 0, "Do not invent checks or targets.");
        db.SetProblemFood(new(ProblemFood.KeyFor(meal)!, meal.Name), true);
        db.SaveHealthAdvisorSettings(new(new(true, 350), new(true, null), new(true, 40), new(true, 250, null, null)));
        var report = db.ReadReviewedPlan(day).Review;
        Require(report.Alerts.Count == 4 && report.Report.Contains("2/3 foods reported") && report.Report.Contains("Unavailable")
            && report.Report.Contains("Lunch carbs") && report.Report.Contains("Dinner carbs") && report.Report.Contains("problem food")
            && !db.ReadReviewedPlan(day, "Dinner").Review.BeforeLogging.Contains("Lunch") && db.ReadDay(day).Count == 1,
            "Use enabled daily checks, one meal for carbs, problem foods and incomplete data without mutating the diary.");
        Console.WriteLine("Android plan review passed for opt-in checks, missing data, marked foods and meal scope.");
    }

    private static void CheckWeekComparison(string folder)
    {
        var db = new DiaryStore(Path.Combine(folder, "insights.sqlite"));
        var day = new DateOnly(2027, 1, 4);
        db.SaveTargetEdits(default, new DiaryTargets(200, null, null, null));
        db.SaveDiaryNutrients([DiaryNutrient.Optional.Single(n => n.Name == "Sodium")]);
        DiaryEntry Food(int offset, double calories, double? sodium) =>
            new(0, day.AddDays(offset), "Lunch", "Test", 50, null, new Nutrition(calories, null, 10, 2)
                { Details = new NutritionDetails { Sodium = sodium } });
        db.Save(Food(-14, 700, 600));
        db.Save(Food(-13, 100, 30));
        db.Save(Food(-7, 200, 70));
        db.Save(Food(-6, 100, 0));
        db.Save(Food(0, 250, 20));
        db.Save(Food(0, 50, null));
        db.AppendMealDrafts([Food(0, 200, 40)]);
        var report = db.ReadWeeklyReport(day);
        Require(report.LoggedDays == 2 && report.Changes[0] is { Difference: 50, Previous.Days: 2, Current.Days: 2 }
            && report.Changes[1].Difference is null && report.Changes[^1] is { Difference: -50, Current.Days: 1 }
            && report.TargetSummary?.Contains("1 above") == true && db.ReadWeeklyReport(DateOnly.MinValue).Changes.All(c => c.Difference is null),
            "Use adjacent weeks, independent complete-day denominators, measured zero, no drafts, and safe minimum dates.");
        Console.WriteLine("Android weekly insights passed for date boundaries, targets, missing values, partial days and known zeroes.");
    }
}
