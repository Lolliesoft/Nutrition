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
        Require(stored == product with { Barcode = gtin }, "A saved label is found by equivalent UPC, EAN, and canonical GTIN values.");
        Require(!other.SaveProduct(product with { Barcode = ean, Name = "Duplicate" }, editing: false)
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

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
