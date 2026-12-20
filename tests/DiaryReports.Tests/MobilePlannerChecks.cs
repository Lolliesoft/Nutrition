using CalorieContext.Mobile;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

internal static class MobilePlannerChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Weekly planner · " + reason);
    }

    private static void Invalid(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Planner accepted invalid data.");
    }

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("cc-weekly-groceries-");
        try { Verify(root.FullName); }
        finally
        {
            SqliteConnection.ClearAllPools();
            root.Delete(true);
        }
        Console.WriteLine("Weekly meal planning, workout history, swaps, batch yields, reservations, package costs and backup checks passed.");
    }

    // Independent reference calculation over both counts, including unpriced,
    // zero-cost and equal-cost combinations, in both size orders.
    private static void CheckPackageChoices()
    {
        foreach (int a in new[] { 1, 3, 7, 13, 23, 100 })
        foreach (int b in new[] { 2, 5, 11, 17, 55, 80 })
        foreach (decimal? price in new decimal?[] { null, 0m, 0.01m, 1.50m, 3.99m })
        foreach (int amount in new[] { 1, 3, 7, 10, 19, 35, 51, 100, 242 })
        {
            decimal? other = price == null ? null : 2.59m;
            var packs = new PackageOptions(new(a, price), new(b, other));
            var purchase = packs.Cover(amount)!;
            var exhaustive = from i in Enumerable.Range(0, (amount + a - 1) / a + 1)
                             from j in Enumerable.Range(0, (amount + b - 1) / b + 1)
                             where a * i + b * j >= amount
                             select (Cost: (i * price + j * other) ?? 0m, Amount: (decimal)(i * a + j * b), Packs: (decimal)(i + j));
            Check(exhaustive.Min() == (purchase.Cost ?? 0m, purchase.Amount, purchase.Count + purchase.Others),
                $"Package optimum for {amount} using {packs}");
        }
    }

    private static void Verify(string root)
    {
        CheckPackageChoices();
        var today = new DateOnly(2028, 1, 10);
        var week = new MealPlanWeek(today, today.AddDays(6));
        var db = new DiaryStore(Path.Combine(root, "planner.db")) { PlanDay = () => today };
        var rice = new RecipeIngredient("Rice", 200, null, null, new Nutrition(800, 16, 140, 8));
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Pilaf", 4, 800, [rice]);
        db.SaveRecipe(recipe, false);
        foreach (int n in new[] { 1, 7, 14, 29 })
        {
            var d = today.AddDays(-n);
            if (n != 1) db.SaveActivity(new(0, d, "Running", 25));
            db.Save(recipe.ForPlannedMeal(d, "Dinner", recipe.BatchNutrition, 1)!);
        }
        db.SaveTargetEdits(default, new(2000, 120, 200, 75));
        var prefs = ReportPreferences.Empty.WithGoal(4, "1600", true);
        db.WithReports(r => r.Save(prefs, r.Read()));
        var stock = new PantryItem(Guid.NewGuid().ToString("N"), "Rice", 600, "g", PantryLocation.Cupboard);
        Check(db.TrySavePantryItem(null, stock), "Seeding pantry");
        var (_, pantry, _) = db.ReadPantryRecipes(today);
        var cook = db.TryCookRecipe(PantryCookPreview.Create(recipe, 4, today, pantry), [0], today,
            new(3, PantryLocation.Fridge, today.AddDays(2)))!;
        LeftoverBatch Batch() => db.ReadLeftover(cook.Leftovers!.Id)!;
        Check(db.TryPlanLeftovers(Batch(), 1, PortionUnit.Servings, today, "Dinner"), "Seed one reservation");
        SmartWeek Read() => db.ReadSmartWeek(week, today);
        var initial = Read();
        Check(initial.Days[0].Hints?.Pattern is { Name: "Running", Dates: 2 } &&
            initial.Suggest().All(s => s.Leftover == null), "Detect pattern without opting in");
        var dates = initial.Settings.Dates.ToArray();
        dates[0] = new(PlanActivity.Workout, MealPriority.Protein, "Running");
        dates[1] = new(PlanActivity.Rest, MealPriority.Carbs);
        var settings = new WeekSettings(new(true, true, true), dates);
        Check(db.SaveWeekSettings(week, initial.Settings, settings) && !db.SaveWeekSettings(week, initial.Settings, settings),
            "Save settings with conflict detection");
        Invalid(() => db.SaveWeekSettings(week, settings, new(new(), [new()])));
        var source = Read();
        var hints = source.Days[0].Hints!;
        Check(source.Settings.Matches(settings) && hints.Frequency(recipe, "Dinner") == 2 &&
            source.Days[1].Hints!.Frequency(recipe, "Dinner") == 1 && hints.Weight(PlanMetric.Protein) > hints.Weight(PlanMetric.Carbs),
            "Use matching workouts or rest over the previous 28 days");
        var limits = hints.Baselines([]);
        Check(limits.Length == 1 && PlanningHints.NutrientScore(limits,
            new Nutrition(100, 3, 12, 4) { Details = default(NutritionDetails) with { Sodium = 2000 } }) < 0, "Personal limit");
        var suggestions = source.Suggest();
        var surplus = suggestions.Where(s => s.Leftover != null).ToArray();
        Check(surplus.Length == 2 && Batch().Reserved == 1 && surplus.All(s => s.Day <= today.AddDays(2)),
            "Preview excludes reserved portions and expired dates");
        var locked = surplus.Last() with { Locked = true };
        var regenerated = source.Suggest([locked]);
        Check(regenerated.Contains(locked) && regenerated.Count(s => s.Leftover != null) == 2, "Keep future lock");
        var pick = new MealChoice("Breakfast", source.Days[0].Recipes.Single(), 2);
        var changed = pick with { Changes = [rice with { Name = "Quinoa" }] };
        WeekSlot[] final = [..surplus, new(today, "Breakfast", changed), new(today.AddDays(3), "Breakfast", pick),
            new(today.AddDays(4), "Breakfast", pick with { Servings = 1 })];
        var review = source.Preview(final);
        Check(review.Additions.Any(e => e.Name == "Quinoa" && e.Grams == 100 && !e.HasRecipe) &&
            review.Supplies.Any(i => i.Name == "Quinoa"), "Single-meal swap reaches shopping and preview");
        Check(db.TrySaveSmartWeek(source, final, today) && !db.TrySaveSmartWeek(source, final, today),
            "Draft commits once");
        Check(Batch().Reserved == 3 && Read().Pantry.Single().Amount == 400, "Reserve exact leftovers without consuming stock");
        var prep = PrepBatch.From(Read()).Single();
        Check(prep.Meals.Length == 2 && prep.Scaled is { Servings: 3 } && prep.Scaled.Ingredients.Single().Amount == 150,
            "Group saved recipe drafts and scale once");
        var packs = new PackageOptions(new(400, 3.20m), new(700, 4.50m));
        var item = ShoppingItem.Manual("Rice", new(1050, "g"));
        ShoppingItem[] items = [item, ShoppingItem.Manual("rice", new(50, "g")), item.Toggled,
            item with { State = ShoppingState.Have }, ShoppingItem.Manual("Rice", new(1, "bag"))];
        var line = db.ShoppingEstimate(week, items).Lines.Single(l => l.Unit == "g");
        Check(line.Amount == 1100 && db.SaveGroceryPacks(line, packs) && !db.SaveGroceryPacks(line, null),
            "Aggregate matching shopping units only and reject stale offers");
        var sheet = db.ShoppingEstimate(week, items);
        Check(db.TrySaveShoppingItem(week, 0, null, item), "Add a real manual grocery row");
        var update = item with { Amount = 1100 };
        Check(db.TrySaveShoppingItem(week, 0, item, update) && !db.TrySaveShoppingItem(week, 0, item, item.Toggled),
            "Confirm a rounded amount and reject stale shopping changes");
        Check(PrepBatch.From(Read()).Single().Scaled?.Servings == 3 && Read().Pantry.Single().Amount == 400,
            "No side effects from a shopping edit");
        Check(sheet.Lines.Count(l => l.Packs != null) == 1 && sheet.Lines.Single(l => l.Unit == "g").Purchase is
            { Amount: 1100, Cost: 7.70m } && GrocerySheet.Decode(sheet.Encode()).Lines.SequenceEqual(sheet.Lines),
            "Exact mixed package purchase survives Windows exchange");
        Check(new PackageOptions(new(300, null), new(500, null)).Cover(720) is { Amount: 800, Cost: null } &&
            new PackageOptions(new(300, 0)).Cover(940) is { Cost: 0 } && packs.Cover(null) == null &&
            packs.Cover(100000000) == null, "Unpriced, free, missing and excessive inputs");
        Check(new PackageOptions(new(200, 2.65m), new(455, 4.89m)).Cover(300) is { Cost: 4.89m, Amount: 455 },
            "Prefer a cheaper single package when it has extra food");
        Check(new PackageOptions(new(200, null), new(455, null)).Cover(300) is { Cost: null, Amount: 400 },
            "Minimize surplus when neither price is known");
        Check(new PackageOptions(new(200, 1), new(400, 2)).Cover(400) is { Count: 1, Others: 0 },
            "Break ties by package count");
        Check(new PackageOptions(new(250, 2), new(500, 3)).Cover(300) is { Cost: 3, Amount: 500 },
            "Handle size order independently");
        Invalid(() => PackageOptions.Parse("250", "2", "500", ""));
        Invalid(() => PackageOptions.Parse("0", "", "", ""));
        Invalid(() => GrocerySheet.Decode("{}"u8.ToArray()));
        Invalid(() => GrocerySheet.Decode(new byte[GrocerySheet.ByteLimit + 1]));
        Invalid(() => (sheet with { Lines = [line with { Name = "Rice\nAnother line" }] }).Encode());
        Invalid(() => (sheet with { Lines = [line with { Packs = new(new(-1, 3)) }] }).Encode());
        Invalid(() => (sheet with { Lines = [line, line] }).Encode());
        Invalid(() => (sheet with { Version = 2 }).Encode());
        using var bytes = new MemoryStream();
        db.StageVerifiedBackup(bytes, root, DateTimeOffset.Now);
        using var prepared = DiaryStore.PrepareAndroidBackup(bytes, root);
        var restored = new DiaryStore(Path.Combine(root, "restored.db")) { PlanDay = () => today };
        restored.RestoreAndroidBackup(prepared, root, null);
        Check(restored.ReadSmartWeek(week, today).Settings.Matches(settings) &&
            restored.ReadLeftover(cook.Leftovers!.Id)!.Reserved == 3 &&
            restored.ShoppingEstimate(week, items).Lines.SequenceEqual(sheet.Lines), "Android backup and restore");
        Check(restored.ReadShoppingList(week).Items.Contains(update), "Retain edited purchase quantity");
        Check(restored.SaveGroceryPacks(line with { Packs = packs }, null) &&
            restored.ShoppingEstimate(week, items).Lines.All(l => l.Packs == null), "Clear defaults");
    }
}
