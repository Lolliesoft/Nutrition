using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileSavedMealChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-saved-meals-");
        try
        {
            CheckSavedMeals(Path.Combine(folder.FullName, "diary.sqlite"));
            Console.WriteLine("Android Saved meals passed for upgrades, recorded portions, atomic logging, and removal.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckSavedMeals(string path)
    {
        Execute(path, """
            CREATE TABLE entries (id INTEGER PRIMARY KEY AUTOINCREMENT, day TEXT NOT NULL, meal TEXT NOT NULL,
                name TEXT NOT NULL, grams REAL, food_id INTEGER, calories REAL, protein REAL, carbs REAL, fat REAL,
                serving TEXT, quantity REAL, nutrition_details TEXT);
            CREATE INDEX entries_day ON entries (day);
            CREATE TABLE settings (key TEXT PRIMARY KEY, value REAL NOT NULL);
            CREATE TABLE windows_imports (fingerprint TEXT PRIMARY KEY);
            INSERT INTO entries VALUES
                (1, '2026-12-04', 'After workout', 'Banana', 75, 173944, 66.75, .818, 17.13, .25, NULL, NULL, '{"Sodium":0.75}'),
                (2, '2026-12-04', 'After workout', 'Imported soup', NULL, NULL, 90, NULL, NULL, 3, '1 cup', 0.5, NULL),
                (3, '2026-12-04', 'Lunch', 'Salad', NULL, NULL, 100, NULL, 8, NULL, NULL, NULL, NULL),
                (4, '2026-12-03', 'After workout', 'Earlier food', NULL, NULL, 100, NULL, 12, NULL, NULL, NULL, NULL);
            INSERT INTO settings VALUES ('health_advisor_enabled', 1), ('health_sodium_target_mg', 1800), ('carb_target', 240);
            INSERT INTO windows_imports VALUES ('previous import');
            PRAGMA user_version = 2;
            """);
        var diary = new DiaryStore(path);
        var originalDay = new DateOnly(2026, 12, 4);
        var destination = originalDay.AddDays(2);
        Require(diary.ReadSavedMeals().Count == 0, "A v0.7.8 diary gains an empty saved meals library.");
        var profile = diary.ReadProfileSettings();
        Require(profile.Targets.Carbs == 240 && profile.Advisor.Sodium == new NutrientCheckSettings(true, 1800)
            && profile.Advisor.MealCarbs == default, "The upgrade preserves earlier settings and leaves meal carb checks off.");

        var original = diary.ReadDay(originalDay);
        Require(original.Count == 3 && original[0].Nutrition.Details.Sodium == 0.75, "The upgrade preserves diary data.");
        var previousBackup = new WindowsBackup([new BackupEntry("previous import", original[1])], default);
        Require(diary.PreviewImport(previousBackup).AlreadyImported == 1, "The upgrade preserves import history.");
        diary.SaveMeal(originalDay, "After workout", "  Training lunch  ");
        RequireThrows<InvalidOperationException>(() => diary.SaveMeal(originalDay, "Lunch", "training lunch"),
            "Duplicate saved meal names must be rejected.");
        RequireThrows<InvalidOperationException>(() => diary.SaveMeal(originalDay, "Dinner", "Empty"),
            "An empty diary group cannot leave an empty saved meal.");
        diary.SaveMeal(originalDay, "Lunch", "Empty");
        Require(diary.ReadSavedMeals().Count == 2, "A failed capture leaves the name available to save again.");
        var saved = new DiaryStore(path).ReadSavedMeals().Single(meal => meal.Name == "Training lunch");
        var expected = original.Take(2).Select(entry => entry with { Id = 0, Day = destination }).ToArray();
        Require(saved.SourceMeal == "After workout" && saved.FoodCount == 2
            && diary.ReadSavedMealEntries(saved, destination).SequenceEqual(expected),
            "Capture uses one date and meal and keeps order, portions, IDs, and recorded nutrient values.");

        diary.Save(original[0] with { Grams = 100, Nutrition = new Nutrition(89, 1.09, 22.84, .33) });
        diary.Delete(original[1]);
        Execute(path, """
            CREATE TRIGGER reject_soup BEFORE INSERT ON entries WHEN NEW.name = 'Imported soup'
                BEGIN SELECT RAISE(ABORT, 'Test entry write failure'); END;
            """);
        RequireThrows<SqliteException>(() => diary.AddSavedMeal(saved.Id, destination, "Dinner"),
            "A failed log operation reports its storage error.");
        Require(diary.ReadDay(destination).Count == 0, "A failed log operation rolls back the entire meal.");
        Execute(path, "DROP TRIGGER reject_soup;");

        diary.AddSavedMeal(saved.Id, destination, "Dinner");
        var logged = diary.ReadDay(destination);
        Require(logged.All(entry => entry.Id > original[2].Id && entry.Meal == "Dinner")
            && logged.Select(entry => entry with { Id = 0, Meal = saved.SourceMeal }).SequenceEqual(expected),
            "Logging creates separate editable entries from the original snapshot in the requested group and date.");
        diary.Save(logged[0] with { Meal = "Breakfast" });
        diary.DeleteSavedMeal(saved.Id);
        Require(diary.ReadSavedMealEntries(saved, destination).Count == 0 && diary.ReadSavedMeals().Count == 1
            && diary.ReadDay(destination).Count == 2 && diary.ReadDay(destination)[0].Meal == "Breakfast",
            "Removing a saved meal removes its snapshot while individual diary entries can still be edited.");
        RequireThrows<InvalidOperationException>(() => diary.AddSavedMeal(saved.Id, destination, "Dinner"),
            "A removed snapshot cannot be logged by a stale screen.");
    }

    private static void Execute(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void RequireThrows<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
        }
        catch (Exception error) when (error is T)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
