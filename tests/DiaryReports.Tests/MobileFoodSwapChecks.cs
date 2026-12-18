using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileFoodSwapChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Food swaps: " + message);
    }

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("cc-swaps-");
        try
        {
            var day = new DateOnly(2026, 12, 17);
            var diary = new DiaryStore(Path.Combine(directory.FullName, "local.db"));
            var nutrition = new Nutrition(200, 10, 26, 4)
            {
                Details = new() { Sodium = 360, SaturatedFat = 2, Fiber = 2, Potassium = 8 }
            };
            var oats = new DiaryEntry(0, day, "Breakfast", "Oat cereal", 50, 12, nutrition);
            diary.Save(oats);
            diary.Save(oats with { Meal = "Dinner", Name = "Soup", FoodId = 7 });
            diary.Save(oats with { Meal = "Breakfast", Name = "Pear", FoodId = 11, Nutrition = new(50, 1, 10, 0) });
            diary.Save(oats with { Name = "Draft cereal", FoodId = 22 }, EntryDestination.Draft);
            diary.SaveDiaryNutrients([DiaryNutrient.Optional.Single(n => n.Name == "Potassium")]);
            var savedDay = diary.ReadDay(day);
            var original = savedDay[0];
            var draft = diary.ReadMealPlan(day).Draft.Single();
            var target = new SwapTarget(original with { IsProblemFood = true }, EntryDestination.Diary);
            var ctx = diary.ReadSwap(target)!;
            var lighter = new Nutrition(300, 25, 37, 3)
            {
                Details = new() { Sodium = 100, SaturatedFat = 1, Fiber = 10, Potassium = 12 }
            };
            var catalog = new FoodChoice(new CatalogFood(41, "Wheat cereal", lighter));
            var custom = new FoodChoice(new CustomFood(Guid.NewGuid().ToString("N"), "Oats", "25 grams",
                lighter.Scale(.25) with { Details = lighter.Details.Scale(.25) with { ServingMeasurements = new(25, null) } }));
            var missing = new FoodChoice(new CatalogFood(75, "Unknown cereal", new(1, 1, 1, 1)));
            var favorites = new HashSet<FoodFavorite> { custom.Key };
            foreach (var goal in SwapGoal.All)
            {
                var results = ctx.Rank([catalog, custom, catalog], goal, favorites);
                Check(results.Length == 2 && results[0].Favorite && results.All(r => r.Matched)
                    && results[0].Portion.Entry(day, "Breakfast") is { Grams: 50, Nutrition.Calories: 150 },
                    "All goals use portion nutrition, favorites and stable food IDs");
            }
            var sodium = SwapGoal.All.Single(g => g.Title == "Lower sodium");
            Check(ctx.Rank([missing], sodium, favorites).Length == 0
                && ctx.Rank([missing], SwapGoal.All[^1], favorites).Length == 1,
                "Missing amounts are never treated as a reduction");
            var select = ctx.Rank([catalog], sodium, favorites).Single();
            var portion = select.Portion;
            var next = portion.Entry(day, original.Meal);
            var totals = ctx.Compare(next, false);
            Check(totals[0] is { Old.Subtotal: 250, New.Subtotal: 200 }
                && totals.Single(r => r.Name == "Sodium") is { Incomplete: true, After: "50 mg*" }
                && ctx.Compare(next, true)[0].New.Subtotal == 400, "Meal vs day scope and missing data");
            var liquid = new SavedProduct("19", "Oat drink", "125 mL", lighter with
            {
                Details = lighter.Details with { ProductSource = new(ProductSource.UsdaBranded, null)
                    { FdcId = 19, MillilitresPerServing = 125 } }
            }) { Source = ProductSource.UsdaBranded };
            var drink = new FoodChoice(liquid);
            Check(ctx.Start(drink) == (1, PortionUnit.Servings, false)
                && SwapContext.Portion(drink, 100, PortionUnit.Grams) == null, "Never equate mL with grams");
            var glass = liquid.ForDiary(day, "Dinner", 2);
            var other = new FoodChoice(liquid with { Nutrition = lighter with
                { Details = lighter.Details with { ProductSource = liquid.Provenance with { MillilitresPerServing = 250 } } } });
            Check((ctx with { Target = new(glass, EntryDestination.Diary) }).Start(other) == (1, PortionUnit.Servings, true),
                "Scale matching liquid volumes");
            Console.WriteLine("Android swap ranking passed for six goals, units, coverage, favorites and meal totals.");

            Check(diary.TrySwapFood(ctx, portion), "Apply diary swap");
            Check(diary.ReadDay(day)[0] == (next with { Id = original.Id }) && diary.ReadMealPlan(day).Draft.Single() == draft,
                "Update only the correct diary row");
            var undo = diary.LastSwap!;
            Check(!diary.TrySwapFood(ctx, portion) && diary.TryUndoSwap(undo) && !diary.TryUndoSwap(undo)
                && savedDay.SequenceEqual(diary.ReadDay(day)), "Exact undo once, reject stale preview");
            var plan = diary.ReadSwap(new(draft, EntryDestination.Draft))!;
            Check(plan.Compare(next, true)[0] is { Old.Subtotal: 650, New.Subtotal: 600 }
                && diary.TrySwapFood(plan, portion) && diary.ReadDay(day).SequenceEqual(savedDay)
                && diary.TryUndoSwap(diary.LastSwap!) && diary.ReadMealPlan(day).Draft.Single() == draft,
                "Draft projections include logged foods with overlapping IDs, preserve history");
            Check(diary.ReadSwap(new(draft with { LeftoverId = "reserved" }, EntryDestination.Draft)) == null,
                "Cannot consume a reservation by changing the food");
            var list = new ScanMeal(day, "Breakfast", EntryDestination.Diary);
            var twice = new ScanPortion(ScanPortion.Ingredient(original));
            diary.UpdateScans(list, [twice, twice]);
            var builder = diary.ReadSwap(SwapTarget.ForBuilder(list, 1))!;
            Check(builder.Compare(next, false)[0] is { Old.Subtotal: 650, New.Subtotal: 600 }
                && diary.TrySwapFood(builder, portion) && diary.ReadDay(day).SequenceEqual(savedDay),
                "Builder adds pending portions only once");
            var reopened = diary.ReadScanner(EntryDestination.Diary).Pending!;
            Check(reopened.Items[0] == twice && reopened.Items[1] == portion && diary.TryUndoSwap(diary.LastSwap!, reopened)
                && reopened.Items.All(p => p == twice) && !diary.TrySwapFood(builder, portion), "Restore exact repeated portion");
            Check(diary.TrySwapFood(diary.ReadSwap(target)!, portion), "Apply second swap");
            var receipt = diary.LastSwap!;
            diary.Save(receipt.After with { Meal = "Snacks" });
            Check(!diary.TryUndoSwap(receipt), "Do not undo a later move");
            diary.Save(original);
            Console.WriteLine("Android swap apply and undo passed for diary, plan, repeated builder portions and stale changes.");

            var settings = new HealthAdvisorSettings(new(true, 100), default, Labels: new(FoodAllergens.Peanut, false));
            var stale = diary.ReadSwap(target)!;
            diary.SaveHealthAdvisorSettings(settings);
            Check(!diary.TrySwapFood(stale, portion), "Do not apply after Advisor settings change");
            var guarded = diary.ReadSwap(target)!;
            var peanut = new FoodChoice(new CustomFood(Guid.NewGuid().ToString("N"), "Nut cereal", "1 bowl",
                lighter with { Details = lighter.Details with { Ingredients = "Oats, peanuts, water." } }));
            Check(guarded.Rank([peanut], sodium, favorites).Length == 0 && guarded.NeedsLabel(next)
                && guarded.Checks(next).Alerts.Count > 0, "Label exclusions, unavailable ingredients and day limits");
            diary.SetProblemFood(new(ProblemFood.KeyFor(catalog.Key), catalog.Name), true);
            Check(!diary.TrySwapFood(guarded, portion) && diary.ReadSwap(target)!.Rank([catalog], sodium, favorites).Length == 0,
                "Problem Foods cannot be used even if marked after review");
            var ready = diary.ReadSwap(target)!;
            Check(diary.TrySwapFood(ready, SwapContext.Portion(custom, 2, PortionUnit.Servings)!), "Swap to custom serving");
            var beforeBackup = diary.LastSwap!;
            using var bytes = new MemoryStream();
            diary.ExportBackup(bytes, directory.FullName, DateTimeOffset.UtcNow);
            bytes.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(bytes, directory.FullName);
            diary.RestoreAndroidBackup(prepared, directory.FullName, _ => { });
            Check(diary.LastSwap == null && !diary.TryUndoSwap(beforeBackup) && diary.ReadDay(day)[0] == beforeBackup.After,
                "Back up replacement without bringing back undo");
            Console.WriteLine("Android swap safeguards passed for Advisor, allergens, Problem Foods, backups and restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }
}
