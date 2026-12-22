using System.Globalization;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileNutritionFactsChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-facts-");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            CheckNutritionFacts(Path.Combine(folder.FullName, "diary.sqlite"));
            MobileCanadianFactsChecks.Run();
            CheckNutrientInputs();
            CheckEditedLibraryNutrition(folder.FullName);
            CheckServingMeasurements(folder.FullName);
            Console.WriteLine("Android Nutrition Facts checks passed for portion scaling, percentages, saved snapshots, and upgrade from v0.7.1.");
            Console.WriteLine("Manual nutrient checks passed for custom foods, package labels, totals, and backup restore.");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckServingMeasurements(string folder)
    {
        var measurements = new ServingMeasurements(40, 2.5);
        Require(measurements.Convert(60, PortionUnit.Grams, PortionUnit.Servings) == 1.5
            && measurements.Convert(1.5, PortionUnit.Servings, PortionUnit.Grams) == 60,
            "A known weight converts a portion in either direction.");
        Require(default(ServingMeasurements).Convert(60, PortionUnit.Grams, PortionUnit.Servings) is null
            && new ServingMeasurements(0, -1).HasValues == false
            && ServingMeasurements.TryReadAmount("", null, out var blank) && blank is null
            && !ServingMeasurements.TryReadAmount("0", null, out _)
            && !ServingMeasurements.TryReadAmount("Infinity", null, out _),
            "Missing measurements are allowed, and an entered measurement must be positive and finite.");

        var store = new DiaryStore(Path.Combine(folder, "servings.sqlite"));
        var day = new DateOnly(2026, 12, 26);
        var nutrition = new Nutrition(150, 5, 20, 4)
        {
            Details = default(NutritionDetails) with { ServingMeasurements = measurements, Sodium = 80, VitaminB12 = 0 }
        };
        var food = new CustomFood(Guid.NewGuid().ToString("N"), "Portion oats", "1/2 cup (40 g)", nutrition);
        var label = new SavedProduct("00036000291452", "Portion snack", "1 bar (40 g)", nutrition);
        var legacy = new CustomFood(Guid.NewGuid().ToString("N"), "Old snack", "1 bar (40 g)", new(100, null, null, null));
        store.SaveCustomFood(food, editing: false, food.ForDiary(day, "Breakfast", 60, PortionUnit.Grams));
        store.SaveCustomFood(legacy, editing: false, legacy.ForDiary(day, "Snacks", 0.5));
        Require(store.SaveProduct(label, editing: false), "The label can save a confirmed weight and package count.");
        store.Save(label.ForDiary(day, "Lunch", measurements.PackageCount!.Value));
        store.Save(label.ForDiary(day, "Dinner", 20, PortionUnit.Grams), EntryDestination.Draft);

        var updatedLabel = label with { Nutrition = nutrition with { Details = nutrition.Details with { ServingMeasurements = new(50, 2) } } };
        Require(store.SaveProduct(updatedLabel, editing: true), "Future label portions can use revised measurements.");

        using var archive = new MemoryStream();
        store.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "servings-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        Require(restored.ReadCustomFoods().Single(item => item.Id == food.Id) == food && restored.ReadSavedProduct(label.Key) == updatedLabel,
            "Android backup and restore preserve both libraries' current serving measurements.");
        var entries = restored.ReadDay(day);
        Require(entries.Single(entry => entry.Meal == "Breakfast") is
            { Grams: 60, Serving: "1/2 cup (40 g)", Quantity: null, PortionDescription: "60 g", Nutrition.Calories: 225,
              Nutrition.Details: { Sodium: 120, VitaminB12: 0, Potassium: null, ServingMeasurements.GramsPerServing: 40 } },
            "Logging by grams keeps the weight, exact scaled nutrition, and serving reference together.");
        Require(entries.Single(entry => entry.Meal == "Lunch") is
            { Grams: null, Serving: "1 bar (40 g)", Quantity: 2.5, Nutrition.Calories: 375,
              Nutrition.Details.ServingMeasurements.ServingsPerPackage: 2.5 },
            "A whole package uses its confirmed number of servings and retains that snapshot after the label changes.");
        Require(restored.ReadMealPlan(day).Draft.Single() is { Grams: 20, Nutrition.Calories: 75,
            Nutrition.Details.ServingMeasurements.GramsPerServing: 40 }, "Gram portions in meal plans round-trip with their nutrition.");
        Require(entries.Single(entry => entry.Meal == "Snacks") is { Quantity: 0.5, Nutrition.Calories: 50,
            Nutrition.Details.ServingMeasurements: null }, "Legacy entries continue to use their recorded serving amount.");
        Console.WriteLine("Android serving measurements passed for gram conversions, whole packages, legacy servings, and backup restore.");
    }

    private static void CheckNutritionFacts(string path)
    {
        var reference = new Nutrition(89, 1.09, 22.84, 0.33)
        {
            Details = new(0.112, 0, 0, 1, 2.6, 12.23, null, 0, 5, 0.26, 358, 22, 27, 0.15, 1)
            {
                VitaminC = 60, VitaminB12 = 0, TotalFolate = 16, Copper = 0.002
            }
        };
        var portion = reference.ForGrams(150);
        Require(portion.Calories == 133.5 && portion.Details.Sodium == 1.5 && portion.Details.Potassium == 537
            && portion.Details.VitaminD == 0 && portion.Details.AddedSugars is null, "Scaling keeps missing and zero amounts distinct.");
        var sodium = NutritionFact.Main.Single(fact => fact.Name == "Sodium");
        var cholesterol = NutritionFact.Main.Single(fact => fact.Name == "Cholesterol");
        var sugars = NutritionFact.Main.Single(fact => fact.Name == "Added Sugars");
        var potassium = NutritionFact.VitaminsAndMinerals.Single(fact => fact.Name == "Potassium");
        var magnesium = NutritionFact.VitaminsAndMinerals.Single(fact => fact.Name == "Magnesium");
        var zinc = NutritionFact.VitaminsAndMinerals.Single(fact => fact.Name == "Zinc");
        var selenium = NutritionFact.VitaminsAndMinerals.Single(fact => fact.Name == "Selenium");
        Require(sodium.Format(portion) == ("1.5 mg", "<1%") && cholesterol.Format(portion) == ("0 mg", "0%")
            && sugars.Format(portion) == ("—", "") && potassium.Format(portion) == ("537 mg", "11%"),
            "The label shows amounts and applicable references for the portion.");
        Require(magnesium.Format(portion) == ("40.5 mg", "10%") && zinc.Format(reference) == ("0.15 mg", "1%")
            && selenium.Format(portion) == ("1.5 mcg", "3%"), "Mineral values scale with the portion using their reported units.");
        var vitamins = NutritionFact.VitaminsAndMinerals.ToDictionary(fact => fact.Name);
        Require(vitamins["Vitamin C"].Format(portion) == ("90 mg", "100%")
            && vitamins["Vitamin B12"].Format(portion) == ("0 mcg", "0%")
            && vitamins["Total Folate"].Format(portion) == ("24 mcg", "")
            && vitamins["Copper"].Format(portion) == ("<0.01 mg", "<1%")
            && vitamins["Manganese"].Format(portion) == ("—", ""),
            "The label distinguishes trace, zero, unavailable, and total folate without a DFE percentage.");

        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE entries (id INTEGER PRIMARY KEY AUTOINCREMENT, day TEXT NOT NULL, meal TEXT NOT NULL,
                    name TEXT NOT NULL, grams REAL, food_id INTEGER, calories REAL, protein REAL, carbs REAL, fat REAL,
                    serving TEXT, quantity REAL);
                CREATE INDEX entries_day ON entries (day);
                CREATE TABLE settings (key TEXT PRIMARY KEY, value REAL NOT NULL);
                CREATE TABLE windows_imports (fingerprint TEXT PRIMARY KEY);
                INSERT INTO entries VALUES (12, '2026-12-04', 'Lunch', 'Saved soup', NULL, NULL, 100, 2, 13, 4, '1 cup', 0.5);
                INSERT INTO settings VALUES ('calorie_target', 2000);
                INSERT INTO windows_imports VALUES ('existing Windows import');
                PRAGMA user_version = 1;
                """;
            command.ExecuteNonQuery();
        }

        var store = new DiaryStore(path);
        var day = new DateOnly(2026, 12, 4);
        var oldEntry = store.ReadDay(day).Single();
        Require(oldEntry.Id == 12 && oldEntry.Nutrition == new Nutrition(100, 2, 13, 4)
            && oldEntry.Serving == "1 cup" && oldEntry.Quantity == 0.5, "Upgrading the diary preserves the original logged values.");
        var oldBackup = new WindowsBackup([new("existing Windows import", oldEntry with { Id = 0 })], default);
        Require(store.PreviewImport(oldBackup) == new ImportPreview(0, 1, new DiaryTargets(2000, null, null, null)),
            "The upgrade preserves import deduplication and targets.");

        store.Save(new DiaryEntry(0, day, "Breakfast", "Bananas, raw", 150, 173944, portion));
        var reopened = new DiaryStore(path);
        var saved = reopened.ReadDay(day).Single(entry => entry.FoodId == 173944);
        Require(saved.Grams == 150 && saved.Nutrition == portion, "The logged portion retains its nutrition snapshot.");

        var revised = reference.ForGrams(50);
        reopened.Save(saved with { Grams = 50, Nutrition = revised });
        Require(store.ReadDay(day).Single(entry => entry.Id == saved.Id).Nutrition == revised,
            "Changing a portion replaces its snapshot with the newly calculated amounts.");
    }

    private static void CheckNutrientInputs()
    {
        var editable = NutritionFact.Main.Concat(NutritionFact.VitaminsAndMinerals).Where(fact => fact.Input.HasValue).ToArray();
        Require(editable.Length == DiaryNutrient.Optional.Count &&
            editable.Select(fact => fact.Input!.Value.Key).Distinct(StringComparer.Ordinal).Count() == editable.Length,
            "The form exposes a distinct field for every extra nutrient.");

        var original = new Nutrition(100, 5, 10, 4)
        {
            Details = default(NutritionDetails) with { Copper = 0.0000001, Ingredients = "Oats", Oxalate = 2 }
        };
        var details = original.Details;
        for (int index = 0; index < editable.Length; index++)
            Require(editable[index].ApplyInput($"{index + 0.5}", original, ref details), "An entered amount is valid.");
        var edited = original with { Details = details };
        for (int index = 0; index < editable.Length; index++)
            Require(editable[index].Read(edited) == index + 0.5, $"{editable[index].Name} writes to its own field.");
        Require(details.Ingredients == "Oats" && details.Oxalate == 2,
            "Editing nutrients preserves other stored nutrition details.");

        var copper = editable.Single(fact => fact.Name == "Copper");
        Require(copper.ApplyInput(original.Details.Copper!.Value.ToString(CultureInfo.CurrentCulture), original, ref details)
            && details.Copper == original.Details.Copper, "An existing trace amount round-trips at its original precision.");
        Require(copper.ApplyInput("0", original, ref details) && details.Copper == 0 &&
            copper.ApplyInput(" ", original, ref details) && details.Copper is null &&
            !copper.ApplyInput("-1", original, ref details) &&
            !copper.ApplyInput("1 mg", original, ref details),
            "Optional input distinguishes zero, blank, and invalid amounts.");
    }

    private static void CheckEditedLibraryNutrition(string folder)
    {
        var store = new DiaryStore(Path.Combine(folder, "library.sqlite"));
        var day = new DateOnly(2026, 12, 24);
        var nutrition = new Nutrition(160, 5, 24, 4);
        var details = nutrition.Details;
        foreach (var (key, value) in new (string Key, string? Value)[]
                 {
                     ("Sodium", "80"), ("Fiber", "3"), ("VitaminC", "40"),
                     ("VitaminB12", "0"), ("TotalFolate", "50"), ("Manganese", null)
                 })
        {
            var field = NutritionFact.Main.Concat(NutritionFact.VitaminsAndMinerals).Single(fact => fact.Input?.Key == key);
            Require(field.ApplyInput(value, nutrition, ref details), $"The per-serving {key} amount is valid.");
        }
        nutrition = nutrition with { Details = details };
        var food = new CustomFood(Guid.NewGuid().ToString("N"), "Homemade snack", "1 cup", nutrition);
        var label = new SavedProduct("00036000291452", "Package snack", "1 bar (40 g)", nutrition);
        store.SaveCustomFood(food, editing: false, food.ForDiary(day, "Breakfast", 0.5));
        Require(store.SaveProduct(label, editing: false), "The barcode label saves independently.");
        store.Save(label.ForDiary(day, "Lunch", 1.5));
        var revised = label with { Nutrition = nutrition with { Details = details with { VitaminC = 20 } } };
        Require(store.SaveProduct(revised, editing: true), "The revised per-serving label is saved for future entries.");
        store.SaveDiaryNutrients(DiaryNutrient.Optional.Where(nutrient => nutrient.Id is 16 or 17 or 20).ToArray());

        using var archive = new MemoryStream();
        store.ExportBackup(archive, folder, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "restored-library.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        Require(restored.ReadCustomFoods().Single() == food && restored.ReadSavedProduct(label.Key) == revised,
            "The custom food and revised label preserve their serving definitions and nutrition after restore.");

        var entries = restored.ReadDay(day);
        var breakfast = entries.Single(entry => entry.Meal == "Breakfast");
        var lunch = entries.Single(entry => entry.Meal == "Lunch");
        Require(breakfast.Serving == food.Serving && breakfast.Quantity == 0.5 &&
            breakfast.Nutrition.Details is { Sodium: 40, Fiber: 1.5, VitaminC: 20, VitaminB12: 0, TotalFolate: 25, Manganese: null } &&
            lunch.Serving == label.Serving && lunch.Quantity == 1.5 &&
            lunch.Nutrition.Details is { Sodium: 120, Fiber: 4.5, VitaminC: 60, VitaminB12: 0, TotalFolate: 75, Manganese: null },
            "Logged snapshots retain the scaled amounts from the serving definition used when they were added.");
        var summary = restored.ReadDailyOverview(day, day).Food;
        Require(summary.Meals.Single(meal => meal.Name == "Breakfast").ExtraNutrients[0].Logged.Subtotal == 20 &&
            summary.Meals.Single(meal => meal.Name == "Lunch").ExtraNutrients[0].Logged.Subtotal == 60 &&
            summary.ExtraNutrients[0].Logged.Subtotal == 80 && summary.ExtraNutrients[1].Logged.Subtotal == 0 &&
            summary.ExtraNutrients[2].Logged.Subtotal is null,
            "Diary and meal totals use scaled manual values and preserve reported zero and unavailable data.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
