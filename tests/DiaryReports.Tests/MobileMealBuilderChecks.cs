using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileMealBuilderChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-meals-");
        var day = new DateOnly(2026, 12, 17);
        try
        {
            var store = new DiaryStore(Path.Combine(folder.FullName, "diary.db"));
            var oats = new DiaryEntry(0, day, "Breakfast", "Oats", 50, 1,
                new Nutrition(150, 5, 26, 3) { Details = new() { Sodium = 90, Potassium = 120 } });
            var yogurt = new DiaryEntry(0, day, "Breakfast", "Café yogurt", null, null, new(60, 5, 5, 2));
            store.Save(oats);
            store.Save(yogurt);
            var original = store.ReadDay(day);
            store.SaveMeal(day, "Breakfast", "My bowl");
            var saved = store.ReadSavedMeals().Single();
            var items = store.SavedPortions(saved, day);
            var edit = MealEdit.Capture(saved, items);
            Check(items[1].Entry(day, "Lunch") is { Quantity: 1, Grams: null, Nutrition.Calories: 60 },
                "A calorie-only legacy entry reuses one portion without assuming a weight");
            var list = new ScanMeal(day, "Breakfast", EntryDestination.Diary) { Editing = edit };
            store.UpdateScans(list, items);
            var more = new ScanPortion(items[0].Food!.ForPortion(75, PortionUnit.Grams)!);
            store.UpdateScans(list, [more, items[1]], "Lunch", day.AddDays(1));
            var resumed = store.ReadScanner(list.Destination).Pending!;
            Check(resumed.Editing == edit && resumed.Day == day.AddDays(1) && resumed.Meal == "Lunch"
                && resumed.Items[0].Food!.Nutrition.Calories == 225, "Editing, date and portions restored");
            var backupItem = new PantryItem(Guid.NewGuid().ToString("N"), "Cereal", 1, "box",
                PantryLocation.Cupboard, 1, day.AddDays(5), "00016000275263");
            Check(backupItem.IsValid && !((backupItem with { Barcode = "123" }).IsValid)
                && store.TrySavePantryItem(null, backupItem), "Store a canonical barcode and reject invalid ones");
            using var archive = new MemoryStream();
            store.ExportBackup(archive, folder.FullName, DateTimeOffset.UtcNow);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.db"));
            restored.RestoreAndroidBackup(prepared, folder.FullName, null);
            var copy = restored.ReadScanner(list.Destination).Pending!;
            Check(restored.ReadPantry().Single() == backupItem && copy.Editing == edit && copy.Token != resumed.Token,
                "Backup keeps pantry barcode and editing identity and rotates the queue token");
            ScanReview Review(DiaryStore db, ScanMeal meal) => db.ReviewScans(meal.Entries(), meal.Destination)
                with { ScanToken = meal.Token };
            restored.SaveScannedMeal(Review(restored, copy), "Lunch bowl", copy.Editing);
            var updated = restored.ReadSavedMeals().Single();
            Check(updated.Id == saved.Id && updated.Name == "Lunch bowl" && updated.SourceMeal == "Lunch"
                && restored.ReadSavedMealEntries(updated, day)[0].Grams == 75 && restored.ReadDay(day).SequenceEqual(original)
                && restored.ReadDay(day.AddDays(1)).Count == 0, "Update in place without changing history");
            var stale = new ScanMeal(day, "Breakfast", list.Destination) { Editing = edit };
            restored.UpdateScans(stale, items);
            try { restored.SaveScannedMeal(Review(restored, stale), "Changed", edit); throw new Exception("Stale edit succeeded"); }
            catch (InvalidOperationException) { }
            Check(restored.ReadScanner(stale.Destination).Pending?.Token == stale.Token, "Stale update rolls back");
            restored.SaveScannedMeal(Review(restored, stale), "My other bowl");
            Check(restored.ReadSavedMeals().Count == 2, "Duplicate as an independent meal");
            Console.WriteLine("Android Meal Builder passed for retargeting, editing, backup, conflicts, copies and history.");

            store.Save(oats with { Day = day.AddDays(-1) });
            store.Save(oats with { Day = day.AddDays(-1) });
            store.Save(oats with { Day = day.AddDays(-30) });
            store.Save(oats with { Day = day.AddDays(1) });
            store.Save(oats with { FoodId = 2, Name = "Milk", Meal = "Dinner" });
            store.SetProblemFood(new(ProblemFood.KeyFor(yogurt)!, yogurt.Name), true);
            var picks = store.ReadSuggestions(day, "Breakfast", new HashSet<FoodFavorite> { FoodFavorite.ForCatalog(2) });
            Check(picks.Length == 2 && picks[0] is { Days: 2, MealDays: 2, Food.Name: "Oats" } && picks[1].Favorite
                && store.ReadSuggestions(day, null, new HashSet<FoodFavorite> { FoodFavorite.ForCatalog(2) })[0].Favorite
                && FoodCatalog.MatchesWords("Café yogurt", ["yogourt", "cafe"]), "Context, favorites, accents and exclusion");
            Console.WriteLine("Android food suggestions passed for 30-day local history, distinct dates, favorites and Problem Foods.");
            store.SaveDiaryNutrients([DiaryNutrient.Optional.Single(n => n.Name == "Potassium")]);
            store.SaveHealthAdvisorSettings(new(new(true, 100), default));
            var meal = store.ReadMealImpacts(day).Single(m => m.Meal == "Breakfast");
            var sodium = meal.Rows.Single(r => r.Name == "Sodium");
            Check(sodium is { Target: 100, Before.KnownTotal: 90, Portion.KnownTotal: 90, After.KnownTotal: 180,
                    After.IsComplete: false, HasGaps: true } && sodium.Comparison.Contains("Incomplete")
                && sodium.Missing.Single() == yogurt.Name && sodium.TopFood!.Contains(oats.Name)
                && meal.Checks.Alerts.Count >= 2, "Distinct meal contribution, unknown values, checks, day limits and problem food");
            var preview = Review(store, resumed);
            Check(preview.Nutrients.Contains("Potassium") && preview.Nutrients.Contains("—")
                && preview.Impact.Rows[0].After.KnownTotal == 435 && preview.Impact.Rows[0].Portion.KnownTotal == 285,
                "Before and after uses selected day and unrounded portions");
            Console.WriteLine("Android meal impact passed for selected nutrients, alert scope, coverage and contributor details.");

            using var previous = MobileLabelScanChecks.AlterBackup(prepared, folder.FullName, """
                ALTER TABLE pantry_items DROP COLUMN barcode;
                ALTER TABLE pantry_last_cook DROP COLUMN barcode;
                PRAGMA user_version=39;
                """);
            var legacy = new DiaryStore(Path.Combine(folder.FullName, "legacy.db"));
            legacy.RestoreAndroidBackup(previous, folder.FullName, null);
            Check(legacy.ReadPantry().Single() == (backupItem with { Barcode = null })
                && legacy.ReadScanner(list.Destination).Pending!.Items.Count == 2, "Older pantry and queue restore");
            try
            {
                using var broken = MobileLabelScanChecks.AlterBackup(prepared, folder.FullName, "UPDATE pantry_items SET barcode='invalid';");
                throw new Exception("Invalid pantry code restored");
            }
            catch (InvalidDataException) { }
            Console.WriteLine("Android pantry barcode passed for current and older backups and invalid label rejection.");
            TestShopping(store, day, oats, backupItem);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }

    private static void TestShopping(DiaryStore store, DateOnly day, DiaryEntry oats, PantryItem cereal)
    {
        var week = MealPlanWeek.Containing(day);
        var bag = new PantryItem(Guid.NewGuid().ToString("N"), "Oats", 0.05, "kg", PantryLocation.Cupboard);
        store.TrySavePantryItem(null, bag);
        store.TrySavePantryItem(null, bag with { Id = Guid.NewGuid().ToString("N"), Amount = 20, Unit = "g" });
        store.TrySavePantryItem(null, bag with { Id = Guid.NewGuid().ToString("N"), BestBefore = day.AddDays(-1) });
        store.Save(oats with { Grams = 100 }, EntryDestination.Draft);
        GroceryReview Current() => new(week, day, store.ReadPantry(), store.ReadShoppingList(week).Items);
        var review = Current();
        var rows = review.Suggestions();
        Check(rows.Length == 2 && rows.Single(r => r.Name == "Oats") is { OnHand: 70, Buy: 30 }
            && rows.Single(r => r.Name == "Cereal") is { Buy: 1, Planned: null }, "Batch and unit math excludes past dates");
        var changes = rows.ToDictionary(r => r, r => r.Name == "Cereal" ? 2d : r.Buy);
        Check(store.TrySavePantryItem(cereal, cereal with { Location = PantryLocation.Other })
            && !store.TryApplyGroceries(review, changes) && store.ReadShoppingList(week).Items.Count == 1, "Stale stock rolls back");
        var current = Current();
        Check(store.TryApplyGroceries(current, changes) && !store.TryApplyGroceries(current, changes), "Apply only once");
        var updated = Current();
        Check(updated.Suggestions().Length == 0 && updated.Items.Single(i => i.IsManual).Amount == 2
            && updated.Items.Single(i => !i.IsManual) is { Amount: 100, Adjustment.Amount: 30 }
            && store.ReadMealPlan(day).Draft.Single().Grams == 100 && updated.Stock.SequenceEqual(current.Stock),
            "Shopping edits never consume pantry or change planned foods");
        var covered = new GroceryReview(week, day, [bag with { Amount = 0.1 }], [updated.Items.Single(i => !i.IsManual).PlanItem]);
        Check(covered.Suggestions().Single().Covered, "A fully covered plan can move to Have");
        Console.WriteLine("Android pantry review passed for restocking, partial and covered plans, units, dates and stale edits.");
    }
}
