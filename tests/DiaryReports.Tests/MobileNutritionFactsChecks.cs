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
            Console.WriteLine("Android Nutrition Facts checks passed for portion scaling, percentages, saved snapshots, and upgrade from v0.7.1.");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckNutritionFacts(string path)
    {
        var reference = new Nutrition(89, 1.09, 22.84, 0.33)
        {
            Details = new(0.112, 0, 0, 1, 2.6, 12.23, null, 0, 5, 0.26, 358, 22, 27, 0.15, 1)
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

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
