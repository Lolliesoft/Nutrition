using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileProductChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-products-");
        try
        {
            CheckSavedProducts(Path.Combine(folder.FullName, "diary.sqlite"));
            CheckPortionEdits(Path.Combine(folder.FullName, "portions.sqlite"));
            Console.WriteLine("Android diary portion checks passed for barcode, custom, recipe, catalog and manual entries.");
            Console.WriteLine("Android barcode checks passed for GTIN matching, upgrades, serving snapshots, and saved label edits.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckSavedProducts(string path)
    {
        const string upc = "036000291452";
        const string ean = "0036000291452";
        const string gtin = "00036000291452";
        Require(GlobalTradeItemNumber.Normalize(" 036000-291452 ") == gtin
            && GlobalTradeItemNumber.Normalize(ean) == gtin
            && GlobalTradeItemNumber.Normalize("96385074") == "00000096385074"
            && GlobalTradeItemNumber.Normalize("036000291453") is null,
            "UPC and EAN forms match one product and invalid check digits are rejected.");

        var day = new DateOnly(2026, 12, 4);
        var seeded = new DiaryStore(path);
        var previous = new DiaryEntry(0, day, "After workout", "Imported yogurt", null, null, new Nutrition(80, 3, 10, 1));
        seeded.Save(previous);
        seeded.SaveMeal(day, previous.Meal, "Previous meal");
        var settings = new HealthAdvisorSettings(new(true, 1800), default, new(true, 45));
        seeded.SaveHealthAdvisorSettings(settings);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = MobileIterationChecks.RemoveIterationTables + """
                DROP TABLE open_food_facts_products;
                DROP TABLE water_entries;
                DROP TABLE activity_checkins;
                DROP TABLE weight_checkins;
                DROP TABLE planned_entries;
                DROP TABLE saved_products;
                PRAGMA user_version = 3;
                """;
            command.ExecuteNonQuery();
        }

        var diary = new DiaryStore(path);
        Require(diary.ReadSavedProduct(upc) is null && diary.ReadDay(day).Single().Name == previous.Name
            && diary.ReadSavedMeals().Single().Name == "Previous meal" && diary.ReadHealthAdvisorSettings() == settings,
            "Upgrading from v0.7.9 creates an empty product library and preserves saved meals and diary settings.");

        var product = new SavedProduct(upc, "Example snack", "1 packet (40 g)", new Nutrition(142, 5, 22, null)
        {
            Details = default(NutritionDetails) with { Sodium = 90, SaturatedFat = 0 }
        });
        Require(diary.SaveProduct(product, editing: false), "A new label can be saved against a valid UPC.");
        var other = new DiaryStore(path);
        var stored = other.ReadSavedProduct(ean);
        Require(stored == product with { Key = gtin }, "A saved label is found by equivalent UPC, EAN, and canonical GTIN values.");
        Require(!other.SaveProduct(product with { Key = ean, Name = "Duplicate" }, editing: false)
            && diary.ReadSavedProduct(upc) == stored && diary.ReadDay(day).Count == 1,
            "Saving a label neither adds diary entries nor overwrites a label found by an equivalent code.");

        var serving = stored!.ForDiary(day.AddDays(1), "After workout", 1.5);
        diary.Save(serving);
        var logged = diary.ReadDay(serving.Day).Single();
        Require(logged.Meal == previous.Meal && logged.Quantity == 1.5 && logged.Serving == product.Serving
            && logged.Nutrition == new Nutrition(213, 7.5, 33, null)
                {
                    Details = default(NutritionDetails) with
                    {
                        Sodium = 135,
                        SaturatedFat = 0,
                        ProductSource = new ProductProvenance(ProductSource.MyLabels, gtin)
                    }
                },
            "Logging a fraction or multiple of a package serving scales the quantities and keeps zeros and missing values distinct.");

        var revised = stored with { Name = "Revised snack", Nutrition = new Nutrition(160, null, 30, 4) };
        Require(other.SaveProduct(revised, editing: true) && diary.ReadSavedProduct(upc) == revised,
            "A label edit is used for future lookups.");
        diary.DeleteProduct(gtin);
        Require(other.ReadSavedProduct(upc) is null && !other.SaveProduct(revised, editing: true)
            && diary.ReadDay(serving.Day).Single() == logged,
            "Removing a label preserves the recorded diary snapshot and an edit cannot recreate a removed label.");
    }

    private static void CheckPortionEdits(string path)
    {
        var day = new DateOnly(2026, 12, 23);
        var db = new DiaryStore(path);
        const string barcode = "00036000291452";
        var nutrition = new Nutrition(160, 4, 20, 8)
        {
            Details = new NutritionDetails { Sodium = 120, SaturatedFat = 0, VitaminC = 18, Iron = 2,
                AddedSugars = null, Oxalate = 8, Ingredients = "oats" }
        };
        var label = new SavedProduct(barcode, "Snack", "1 packet", nutrition) { Source = ProductSource.OpenFoodFacts };
        Require(db.SaveProduct(label, editing: false), "Save the barcode label without a weight conversion.");
        db.SaveBarcode(label.ForDiary(day, "Lunch", 1.5), EntryDestination.Diary);
        db.Save(label.ForDiary(day, "Dinner", 1));
        var old = db.ReadDay(day).Single(e => e.Meal == "Lunch");
        var other = db.ReadDay(day).Single(e => e.Meal == "Dinner");
        var library = db.ReadBarcodeProducts(barcode).ToArray();
        var defaults = db.ReadScanDefaults(barcode);
        var resized = old.WithPortion(2.5, PortionUnit.Servings)!;
        Require(resized == (label.ForDiary(day, "Lunch", 2.5) with { Id = old.Id }) &&
            resized.Nutrition is { Calories: 400, Protein: 10, Carbs: 50, Fat: 20, Details: { Sodium: 300,
                VitaminC: 45, Iron: 5, AddedSugars: null, SaturatedFat: 0, Oxalate: 20, ProductSource.Edited: false } },
            "Resize the amount consumed, including all known nutrients without marking the product as edited.");
        Require(db.ReadDay(day).Contains(old) && db.ReadEntryContext(day, EntryDestination.Diary, old.Id).Single() == other,
            "Preview leaves the entry intact and excludes the existing amount from the projected total.");
        db.Save(resized);
        var reopened = new DiaryStore(path);
        var entries = reopened.ReadDay(day);
        Require(entries.Count == 2 && entries.Contains(other) && entries.Contains(resized) &&
            Nutrition.Total(entries).Calories == 560 && library.Length == 1 && defaults.Single().Amount == 1.5 &&
            reopened.ReadBarcodeProducts(barcode).SequenceEqual(library) && reopened.ReadScanDefaults(barcode).SequenceEqual(defaults),
            "Editing one occurrence must not rewrite another meal, the original label or the last scan.");
        Require(resized.WithPortion(1.5, PortionUnit.Servings) == old &&
            old.WithPortion(10, PortionUnit.Grams) == null && old.WithPortion(0, PortionUnit.Servings) == null &&
            old.WithPortion(-1, PortionUnit.Servings) == null && old.WithPortion(double.NaN, PortionUnit.Servings) == null &&
            old.WithPortion(double.MaxValue, PortionUnit.Servings) == null,
            "A second edit uses the recorded quantity. Reject unsafe amounts and unknown conversions.");

        var custom = new CustomFood(Guid.NewGuid().ToString("N"), "My oats", "1 scoop",
            nutrition with { Details = nutrition.Details with { ServingMeasurements = new(40, 4) } });
        db.SaveCustomFood(custom, editing: false, custom.ForDiary(day, "Breakfast", 60, PortionUnit.Grams));
        var breakfast = db.ReadDay(day).Single(e => e.Meal == "Breakfast");
        var scoops = breakfast.WithPortion(2, PortionUnit.Servings)!;
        db.Save(scoops);
        Require(scoops.Grams == null && scoops.Quantity == 2 && scoops.Nutrition.Calories == 320 &&
            scoops.WithPortion(60, PortionUnit.Grams) == breakfast && db.ReadCustomFoods().Single() == custom,
            "Custom food edits retain the original serving definition and can switch between grams and servings.");
        var grams = new DiaryEntry(7, day, "Dinner", "Imported food", 120, 123, nutrition with
            { Details = nutrition.Details with { Corrections = 1 } });
        Require(grams.WithPortion(30, PortionUnit.Grams) is
            { Grams: 30, Quantity: null, FoodId: 123, Nutrition: { Calories: 40, Details: { Sodium: 30, Corrections: 1 } } },
            "Corrected database portions use saved values even when the source changes or cannot be found.");
        var manual = new DiaryEntry(8, day, "Snacks", "One-off", null, null, new Nutrition(null, 5, 0, null));
        Require(manual.WithPortion(1, PortionUnit.Servings) == manual &&
            manual.WithPortion(1.5, PortionUnit.Servings) is
                { Quantity: 1.5, Serving: "1 serving", Nutrition: { Calories: null, Protein: 7.5, Carbs: 0, Fat: null } },
            "A unitless entry represents one original portion. A no-op preserves null metadata.");
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Bowl", 4, null,
            [new RecipeIngredient("Oats", 100, null, null, nutrition)]);
        var bowl = recipe.ForDiary(day, "Lunch", recipe.BatchNutrition, 2, PortionUnit.Servings);
        Require(bowl.WithPortion(.5, PortionUnit.Servings) ==
            recipe.ForDiary(day, "Lunch", recipe.BatchNutrition, .5, PortionUnit.Servings) &&
            (bowl with { LeftoverId = "reserved" }).WithPortion(1, PortionUnit.Servings) == null,
            "Recipe portions scale independently. Reserved batches keep their separate inventory editor.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
