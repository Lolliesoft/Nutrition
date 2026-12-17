using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;

internal static class MobileWeekCatalogChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("cc-week-plan-");
        try
        {
            var store = new DiaryStore(Path.Combine(dir.FullName, "week.db"));
            var today = new DateOnly(2026, 12, 16);
            var range = MealPlanWeek.Containing(today);
            string Id() => Guid.NewGuid().ToString("N");
            var oats = new Recipe(Id(), "Oat bowl", 2, null,
                [new("Oats", 100, null, 321, new Nutrition(400, 10, 60, 10) { Details = new NutritionDetails { Sodium = 100 } })])
                { Info = new(true, "Lunch") };
            store.SaveRecipe(oats, false);
            var pantry = new PantryItem(Id(), "Oats", 75, "g", PantryLocation.Cupboard);
            Check(store.TrySavePantryItem(null, pantry), "Pantry");
            store.SaveTargetEdits(default, new(1800, 80, 220, 60));
            store.Save(new(0, today, "Breakfast", "Apple", 100, null, new(100, 1, 25, 0)));
            store.AppendMealDrafts([new(0, today, "Dinner", "Dinner plan", 100, null, new(400, 15, 15, 10))]);
            var week = store.ReadSmartWeek(range, today);
            var picks = week.Suggest();
            Check(picks.Where(p => p.Day < today).All(p => p.Pick == null) &&
                !picks.Any(p => p.Day == today && p.Meal is "Breakfast" or "Dinner"), "Protected dates and meals");
            Check(picks.Any(p => p.Pick != null), "Automatic ideas");
            var fixedSlots = picks.Select(p => p with
            {
                Locked = true, Pick = p.Meal == "Lunch" && (p.Day == today || p.Day == today.AddDays(1))
                    ? new MealChoice(p.Meal, week.Days[0].Recipes.Single(), 1) : null
            }).ToArray();
            Check(week.Suggest(fixedSlots).SequenceEqual(fixedSlots), "Locked picks and exclusions");
            var preview = week.Preview(fixedSlots);
            var supply = preview.Supplies.Single(s => s.Name == "Oats");
            Check(preview.Additions.Length == 2 && supply.Required == 100 && supply.Missing == 25, "Stock counted once");
            Check(!store.TrySaveSmartWeek(week, fixedSlots, today.AddDays(1)), "Recheck after midnight");
            store.Save(new(0, today.AddDays(1), "Breakfast", "Fruit", 100, null, new(100, 2, 20, 0)));
            Check(!store.TrySaveSmartWeek(week, fixedSlots, today) && store.ReadMealPlan(today).Draft.Count == 1,
                "Changed date blocks entire write");
            var fresh = store.ReadSmartWeek(range, today);
            fixedSlots = fixedSlots.Where(p => p.Pick != null).Select(p => p with
                { Pick = p.Pick! with { Recipe = fresh.Days[0].Recipes.Single() } }).ToArray();
            Check(store.TrySaveSmartWeek(fresh, fixedSlots, today) && !store.TrySaveSmartWeek(fresh, fixedSlots, today),
                "Only save once");
            Check(store.ReadMealPlan(today).Logged.Count == 1 && store.ReadMealPlan(today).Draft.Count == 2 &&
                store.ReadMealPlan(today.AddDays(1)).Draft.Count == 1 && store.ReadSmartWeek(range, today).Pantry.Single().Amount == 75,
                "Save leaves logs and pantry unchanged");
            Console.WriteLine("Android Plan my week passed for occupied meals, locks, shared stock, stale state and atomic saves.");

            var report = store.ReadNutritionInsights(today.AddDays(1), 7);
            Check(report.Logged == 2 && report.Patterns.Single(p => p.Name == "Protein").Example?.Contains("Oat bowl") == true,
                "Insights from logged foods and saved recipes");
            DiaryEntry Food(int offset, double? protein, double? sodium) =>
                new(0, today.AddDays(offset), "Lunch", "Soup", 100, 321, new Nutrition(300, protein, 60, 10)
                    { Details = new NutritionDetails { Sodium = sodium } });
            var data = new[] { Food(-7, 0, 450), Food(-3, 4, 450), Food(-2, 3, 500), Food(-1, 12, null), Food(0, null, null) };
            DayPlan Targets(DateOnly day) => new(new(300, day == today.AddDays(-1) ? 12 : 20, 60, 10), null);
            var insights = NutritionInsights.Create(today, 7, data, Targets, new(new(true, 350), default),
                new HashSet<string> { "Usda:321" }, [oats]);
            Check(insights.Logged == 4 && insights.Patterns.Length == 2 &&
                insights.Patterns.Single(p => p.Name == "Protein") is { Count: 2, Compared: 3, Above: false, Example: null }
                && insights.Patterns.Single(p => p.Name == "Sodium") is { Count: 2, Compared: 2, Above: true },
                "Incomplete nutrients, changing targets, date range and exclusions");
            Check(store.ReadNutritionInsights(today, 30).Patterns.Length == 0, "Single day is not a trend");
            Console.WriteLine("Android Nutrition insights passed for personal targets, missing data, examples and limits.");

            string path = Path.Combine(AppContext.BaseDirectory, BrandedCatalog.FileName);
            using var input = File.OpenRead(path);
            Check(Convert.ToHexString(SHA256.HashData(input)) == BrandedCatalog.Digest, "USDA asset checksum");
            var catalog = new BrandedCatalog(path);
            Check(catalog.Count == 2010212 && catalog.Barcode("027000612324").Length == 0, "Snapshot and GTIN validation");
            var rows = catalog.Barcode("027000612323");
            var oil = catalog.Load(rows.First());
            Check(rows.Length >= 2 && oil.Key == "2744380" && oil.Barcode == "00027000612323" &&
                oil.Nutrition.Calories == 120 && oil.Nutrition.Details.Ingredients == "100% Soybean Oil" &&
                oil.Nutrition.Details.AddedSugars == 0 && oil.Provenance.Published == new DateOnly(2025, 9, 18),
                "Newest Wesson serving, mL scale and complete label");
            var old = catalog.Load(rows.Single(p => p.Product.Key == "1105904"));
            Check(old.Nutrition.Details.AddedSugars == null && old.Nutrition.Details.Ingredients == "Vegetable Oil",
                "Unknown sugars stay blank and older ingredients stay distinct");
            var hits = catalog.Search("wesson vegetable oil 1 gal");
            Check(hits.Length > 0 && hits[0].Rank < 1000 && hits.Any(hit => hit.Labels.Count > 1 &&
                catalog.Versions(hit).Any(v => catalog.Load(v) == oil)), "Grouped search resolves to barcode label");
            var chips = catalog.Load(catalog.ById(2672241)!);
            Check(chips.Nutrition.Calories == 140 && chips.Nutrition.Details.AddedSugars == null, "FDC lookup and gram serving");
            Check(store.SaveProduct(oil, false) && store.ReadBarcodeProducts(oil.Barcode!).Single() == oil, "USDA save and read");
            string embedded = Path.Combine(dir.FullName, "embedded.bin");
            using (var package = File.Create(embedded))
            {
                package.Write(new byte[513]);
                input.Position = 0;
                input.CopyTo(package);
                package.Write(new byte[32]);
            }
            var apkRange = new BrandedCatalog(embedded, 513, input.Length);
            Check(apkRange.Count == catalog.Count && apkRange.Load(apkRange.Barcode("00027000612323")[0]) == oil,
                "Seek the APK asset at a nonzero file offset");
            try { _ = new BrandedCatalog(embedded, 513, input.Length - 1); throw new InvalidOperationException("Invalid range"); }
            catch (InvalidDataException) { }
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try { catalog.Search("oil", cancelled.Token); throw new InvalidOperationException("Cancelled search"); }
            catch (OperationCanceledException) { }
            Console.WriteLine("Android USDA offline snapshot passed for 2,010,212 records, GTIN, FDC ID, versions, nutrition and persistence.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }
}
